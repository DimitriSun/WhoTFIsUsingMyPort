using System.Text;
using Whotfisusingmyport.Core;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>端口侦探：输入端口号，一次说清监听者/连接/进程/服务/保留段。</summary>
public sealed class PortDetectiveViewModel : ObservableObject
{
    private readonly PortReportService _service = new();
    private string _portInput;
    private string _report = "输入端口号，点击查询。";

    public PortDetectiveViewModel(int? initialPort = null)
    {
        _portInput = initialPort?.ToString() ?? "";
        QueryCommand = new RelayCommand(async () => await QueryAsync());
    }

    public string PortInput
    {
        get => _portInput;
        set => Set(ref _portInput, value);
    }

    public string Report
    {
        get => _report;
        set => Set(ref _report, value);
    }

    public RelayCommand QueryCommand { get; }

    private async Task QueryAsync()
    {
        if (!int.TryParse(PortInput.Trim(), out int port) || port < 0 || port > 65535)
        {
            Report = "无效端口号（0-65535）。";
            return;
        }

        try
        {
            var r = await Task.Run(() => _service.Build(port));
            var sb = new StringBuilder();
            sb.AppendLine($"端口 {port} 报告（{DateTime.Now:HH:mm:ss}）");
            sb.AppendLine();

            if (r.ExcludedRange is { } range)
                sb.AppendLine($"[!] 该端口位于 Windows 动态保留段 {range.Start}-{range.End}（Hyper-V/WSL 常见），进程可能无法正常绑定此端口。");
            if (r.InTimeWait)
                sb.AppendLine("[i] 存在 TIME_WAIT 残留连接（旧连接尚未完全释放，通常几十秒后消失）。");

            sb.AppendLine();
            sb.AppendLine($"— 监听者 ({r.Listeners.Count}) —");
            foreach (var l in r.Listeners)
                sb.AppendLine($"  {l.Protocol} {l.Address}:{l.Port}  PID {l.Pid}{(l.IsIpv6 ? " [IPv6]" : "")}");
            if (r.Listeners.Count == 0)
                sb.AppendLine("  （无进程在监听此端口）");

            sb.AppendLine();
            sb.AppendLine($"— 相关连接 ({r.Connections.Count}) —");
            foreach (var c in r.Connections.Take(50))
                sb.AppendLine($"  {c.Protocol} {c.State}  {c.LocalAddress}:{c.LocalPort} → {c.RemoteAddress}:{c.RemotePort}  PID {c.Pid}");
            if (r.Connections.Count > 50)
                sb.AppendLine($"  ... 共 {r.Connections.Count} 条");

            sb.AppendLine();
            sb.AppendLine("— 进程 —");
            foreach (var p in r.RelatedProcesses)
            {
                sb.AppendLine($"  PID {p.Pid}  {p.Name}");
                sb.AppendLine($"    路径: {p.Path ?? "(不可用：可能已退出或权限不足)"}");
                if (!string.IsNullOrEmpty(p.CommandLine))
                    sb.AppendLine($"    命令行: {p.CommandLine}");
                if (p.StartTime is { } st)
                    sb.AppendLine($"    启动: {st:yyyy-MM-dd HH:mm:ss}");
            }

            if (r.Services.Count > 0)
                sb.AppendLine($"服务: {string.Join(", ", r.Services)}");

            Report = sb.ToString();
        }
        catch (Exception ex)
        {
            Report = $"查询失败: {ex.Message}";
        }
    }
}
