using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Whotfisusingmyport.Core;
using Whotfisusingmyport.Core.Collectors;
using Whotfisusingmyport.Core.Export;
using Whotfisusingmyport.Core.Model;
using Whotfisusingmyport.Core.Recording;
using Whotfisusingmyport.Core.Replay;
using Whotfisusingmyport.Core.Topology;

// 采集层验证工具（无 GUI，普通权限即可运行）。
// 用法:
//   Probe.dll                          → 采集快照统计
//   Probe.dll <port>                   → 端口侦探报告
//   Probe.dll record <秒数> [目录]      → 录制引擎端到端验证（含真实连接事件）
//   Probe.dll topology [目录]           → 拓扑构建 + 导出验证

if (args.Length >= 2 && args[0] == "record")
{
    await RecordTest(int.Parse(args[1]), args.Length >= 3 ? args[2] : "recordings");
    return;
}

if (args.Length >= 1 && args[0] == "topology")
{
    TopologyAndExportTest();
    return;
}

var sw = Stopwatch.StartNew();
var collector = new PortCollector();
var snap = collector.Capture();
sw.Stop();

Console.WriteLine($"== 采集耗时 {sw.ElapsedMilliseconds} ms ==");
Console.WriteLine($"连接总数: {snap.Connections.Count}");
Console.WriteLine($"监听端口: {snap.Listeners.Count} (TCP {snap.Listeners.Count(l => l.Protocol == Protocol.Tcp)} + UDP {snap.Listeners.Count(l => l.Protocol == Protocol.Udp)})");
Console.WriteLine($"进程数:   {snap.Processes.Count}");
Console.WriteLine();

Console.WriteLine("-- 前 12 条监听 --");
foreach (var l in snap.Listeners.OrderBy(l => l.Port).Take(12))
{
    var p = snap.Processes.TryGetValue(l.Pid, out var d) ? d : null;
    var path = p?.Path ?? "(路径不可用)";
    Console.WriteLine($"{l.Protocol,-3} {l.Address,16}:{l.Port,-6} {l.Pid,-7} {p?.Name,-22} {path}");
}
Console.WriteLine();

Console.WriteLine("-- 状态分布 --");
foreach (var g in snap.Connections.GroupBy(c => c.State).OrderByDescending(g => g.Count()))
    Console.WriteLine($"  {g.Key,-14} {g.Count()}");
Console.WriteLine();

int missing = snap.Processes.Values.Count(p => p.Path is null);
Console.WriteLine($"-- 缺失路径的进程数: {missing} / {snap.Processes.Count} --");
Console.WriteLine("  (非提权运行时，SYSTEM 等进程的路径不可见属正常；正式 GUI 每次启动提权)");
Console.WriteLine();

if (args.Length > 0 && int.TryParse(args[0], out int port))
{
    Console.WriteLine($"== 端口 {port} 侦探报告 ==");
    var svc = new PortReportService();
    var r = svc.Build(port);
    Console.WriteLine($"监听者: {r.Listeners.Count}  相关连接: {r.Connections.Count}  进程: {r.RelatedProcesses.Count}");
    if (r.ExcludedRange is { } rg) Console.WriteLine($"[!] 在保留段 {rg.Start}-{rg.End} 内");
    if (r.InTimeWait) Console.WriteLine("[i] 有 TIME_WAIT 残留");
    foreach (var p in r.RelatedProcesses)
        Console.WriteLine($"  PID {p.Pid} {p.Name}  路径: {p.Path ?? "(无)"}");
}

static async Task RecordTest(int seconds, string dir)
{
    var rec = new Recorder();
    rec.Start(new RecorderOptions
    {
        Directory = dir,
        Interval = TimeSpan.FromMilliseconds(500),
        KeyframeInterval = TimeSpan.FromSeconds(3),
    });
    Console.WriteLine($"录制开始: {rec.CurrentFilePath}");

    // 制造真实连接事件：临时监听保持打开，结束前 2 秒才关闭
    // → 录制前半段监听存在（listen_start），结束时刻监听已消失（listen_stop）
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    Console.WriteLine($"测试端口: {port}（制造 5 次连接，2 秒后关闭监听）");
    var acceptTask = Task.Run(async () =>
    {
        var accepted = 0;
        while (accepted < 5)
        {
            using var _ = await listener.AcceptTcpClientAsync();
            accepted++;
        }
    });
    for (int i = 0; i < 5; i++)
    {
        using var c = new TcpClient();
        await c.ConnectAsync(IPAddress.Loopback, port);
        await Task.Delay(150);
    }
    await acceptTask;

    await Task.Delay(Math.Max(0, seconds * 1000 - 2000));
    listener.Stop(); // listen_stop 事件
    await Task.Delay(1500); // 让停止事件被采集到

    rec.Stop();
    Console.WriteLine($"录制停止: 新建={rec.Counter.TotalConnects} 关闭={rec.Counter.TotalCloses} 当前={rec.Counter.Current}");

    var file = RecordingReader.Read(rec.CurrentFilePath!);
    Console.WriteLine($"回读: 头={file.Header is not null} 事件={file.Events.Count} 进程={file.Processes.Count} 关键帧={file.Keyframes.Count}");
    Console.WriteLine($"  header: machine={file.Header?.Machine} interval={file.Header?.IntervalSeconds}");

    var testEvents = file.Events.Where(e => e.Lp == port || e.Rp == port).ToList();
    Console.WriteLine($"测试端口相关事件: {testEvents.Count}");
    foreach (var e in testEvents.Take(14))
    {
        var remote = e.Ra is null ? "-" : $"{e.Ra}:{e.Rp}";
        var state = e.State is null ? "" : $" [{e.State}]";
        Console.WriteLine($"  {e.Ty,-12} {e.Proto} {e.La}:{e.Lp} → {remote}{state} pid={e.Pid}");
    }

    var kf = file.Keyframes.FirstOrDefault();
    Console.WriteLine($"关键帧样本: conns={kf?.Conns?.Count} listeners={kf?.Listeners?.Count} procs={kf?.Procs?.Count}");

    // 回放重建验证：监听打开期间应存在；EndTime（listen_stop 之后）应消失
    var engine = new ReplayEngine(file);
    var sMid = engine.Reconstruct(engine.StartTime.AddSeconds(1));
    var sEnd = engine.Reconstruct(engine.EndTime);
    bool hasMid = sMid.Listeners.Any(l => l.Port == port);
    bool hasEnd = sEnd.Listeners.Any(l => l.Port == port);
    Console.WriteLine($"回放重建: 中途(+1s) 连接={sMid.Connections.Count} 监听={sMid.Listeners.Count} 测试端口监听={hasMid}");
    Console.WriteLine($"           末尾(EndTime) 连接={sEnd.Connections.Count} 监听={sEnd.Listeners.Count} 测试端口监听={hasEnd}");
    Console.WriteLine($"           断言: 中途存在={hasMid} 末尾消失={!hasEnd} → {(hasMid && !hasEnd ? "PASS" : "FAIL")}");

    // 逐行 JSON 校验（中断可读性：每行必须独立可解析）
    int bad = 0, total = 0;
    foreach (var line in File.ReadLines(rec.CurrentFilePath!))
    {
        total++;
        try { JsonDocument.Parse(line); }
        catch { bad++; }
    }
    Console.WriteLine($"文件行数: {total}  损坏行: {bad}");

    var size = new FileInfo(rec.CurrentFilePath!).Length;
    Console.WriteLine($"文件大小: {size / 1024.0:F1} KB");
}

static void TopologyAndExportTest()
{
    Console.WriteLine("== 拓扑构建 + 导出验证 ==");
    var collector = new PortCollector();
    var snap = collector.Capture();

    var state = new ReplayState { Ts = snap.CapturedAt };
    state.Connections.AddRange(snap.Connections);
    state.Listeners.AddRange(snap.Listeners);
    foreach (var (k, v) in snap.Processes) state.Processes[k] = v;

    foreach (var mode in new[]
             {
                 AggregateMode.ProcessPath, AggregateMode.ProcessName,
                 AggregateMode.Port, AggregateMode.PortWithProcess, AggregateMode.RemoteNet,
             })
    {
        var g = TopologyBuilder.Build(state, mode, showExternal: true, foldSystem: true);
        Console.WriteLine($"  {mode,-13}: 节点={g.Nodes.Count,3} 边={g.Edges.Count,3} 内部={g.InternalConnCount,3} 外部={g.ExternalConnCount,3}");
    }

    // 端口（带进程名）模式节点抽样
    var gpp = TopologyBuilder.Build(state, AggregateMode.PortWithProcess, true, true);
    Console.WriteLine("  -- 端口（带进程名）节点抽样 --");
    foreach (var n in gpp.Nodes.Where(n => n.Kind == "port").Take(6))
        Console.WriteLine($"    [{n.Kind}] {n.Label.Replace("\n", " | ")}  w={n.Weight}");

    // 采样拓扑内容（进程路径模式）
    var gp = TopologyBuilder.Build(state, AggregateMode.ProcessPath, true, true);
    Console.WriteLine("  -- 前 6 条边 --");
    foreach (var e in gp.Edges.Take(6))
        Console.WriteLine($"    {e.From} → {e.To}  x{e.Count}{(e.PortLabel is null ? "" : $" @{e.PortLabel}")}");
    Console.WriteLine("  -- 节点抽样 --");
    foreach (var n in gp.Nodes.Take(8))
        Console.WriteLine($"    [{n.Kind}] {n.Label}  w={n.Weight}");

    // 导出验证
    string? recFile = null;
    foreach (var dir in new[]
             {
                 Path.Combine(AppContext.BaseDirectory, "recordings"),
                 Path.Combine(Directory.GetCurrentDirectory(), ".probe-recordings"),
             })
    {
        if (Directory.Exists(dir))
        {
            recFile = Directory.GetFiles(dir, "*.jsonl").FirstOrDefault();
            if (recFile is not null) break;
        }
    }
    if (recFile is null)
    {
        Console.WriteLine("  （无录制文件，跳过导出验证；先用 record 命令录一段）");
        return;
    }
    var file = RecordingReader.Read(recFile);
    var csvPath = Path.Combine(AppContext.BaseDirectory, "export_test_events.csv");
    var jsonPath = Path.Combine(AppContext.BaseDirectory, "export_test.json");
    var connCsv = Path.Combine(AppContext.BaseDirectory, "export_test_conns.csv");
    ExportService.WriteEventsCsv(csvPath, file);
    ExportService.WriteRecordingJson(jsonPath, file);
    ExportService.WriteConnectionsCsv(connCsv, snap.Connections, snap.Processes);
    Console.WriteLine($"  导出: events.csv {new FileInfo(csvPath).Length} B / recording.json {new FileInfo(jsonPath).Length} B / conns.csv {new FileInfo(connCsv).Length} B");
    Console.WriteLine("  -- CSV 头 3 行 --");
    foreach (var l in File.ReadLines(csvPath).Take(3)) Console.WriteLine($"    {l}");
    using var jdoc = JsonDocument.Parse(File.ReadAllText(jsonPath));
    Console.WriteLine($"  JSON 校验: OK（eventCount={jdoc.RootElement.GetProperty("eventCount").GetInt32()}）");
    File.Delete(csvPath); File.Delete(jsonPath); File.Delete(connCsv);
    Console.WriteLine("  PASS");
}
