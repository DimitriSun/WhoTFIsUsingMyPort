using System.Text.Json;

namespace Whotfisusingmyport.Core.Recording;

/// <summary>回读后的录制文件（内存模型，M3 回放页在此基础上做时间轴重建）。</summary>
public sealed class RecordingFile
{
    public RecHeader? Header { get; set; }
    public List<RecEvent> Events { get; } = new();
    public List<RecProcess> Processes { get; } = new();
    public List<RecKeyframe> Keyframes { get; } = new();
}

/// <summary>
/// JSONL 录制文件读取：逐行解析；容忍末尾不完整行（中断残留）自动停止。
/// FileShare.ReadWrite：录制过程中也能读。
/// </summary>
public static class RecordingReader
{
    public static RecordingFile Read(string path)
    {
        var file = new RecordingFile();
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var sr = new StreamReader(fs);
        string? line;
        while ((line = sr.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(line); }
            catch (JsonException) { break; } // 尾行残缺（中断残留）→ 停止

            using (doc)
            {
                try
                {
                    var root = doc.RootElement;
                    switch (root.GetProperty("t").GetString())
                    {
                        case "H": file.Header = ParseHeader(root); break;
                        case "E": file.Events.Add(ParseEvent(root)); break;
                        case "P": file.Processes.Add(ParseProcess(root)); break;
                        case "K": file.Keyframes.Add(ParseKeyframe(root)); break;
                    }
                }
                catch (JsonException) { break; }
            }
        }
        return file;
    }

    private static RecHeader ParseHeader(JsonElement r) => new(
        r.GetProperty("machine").GetString() ?? "",
        r.GetProperty("os").GetString() ?? "",
        r.GetProperty("tz").GetString() ?? "",
        r.GetProperty("interval").GetDouble(),
        r.GetProperty("start").GetString() ?? "");

    private static RecEvent ParseEvent(JsonElement r) => new(
        r.GetProperty("ts").GetString() ?? "",
        r.GetProperty("ty").GetString() ?? "",
        r.GetProperty("proto").GetString() ?? "",
        r.GetProperty("la").GetString() ?? "",
        r.GetProperty("lp").GetInt32(),
        GetStr(r, "ra"),
        GetInt(r, "rp"),
        GetStr(r, "state"),
        r.GetProperty("pid").GetInt32());

    private static RecProcess ParseProcess(JsonElement r) => new(
        r.GetProperty("pid").GetInt32(),
        r.GetProperty("name").GetString() ?? "",
        GetStr(r, "path"),
        GetStr(r, "cmd"),
        GetStr(r, "start"));

    private static RecKeyframe ParseKeyframe(JsonElement r)
    {
        List<RecEvent>? conns = null;
        List<RecKeyListener>? listeners = null;
        List<RecProcess>? procs = null;

        if (r.TryGetProperty("conns", out var c))
        {
            conns = new List<RecEvent>();
            foreach (var e in c.EnumerateArray())
                conns.Add(new RecEvent(r.GetProperty("ts").GetString() ?? "", "conn",
                    e.GetProperty("p").GetString() ?? "", e.GetProperty("la").GetString() ?? "",
                    e.GetProperty("lp").GetInt32(), GetStr(e, "ra"), GetInt(e, "rp"),
                    GetStr(e, "st"), e.GetProperty("pid").GetInt32()));
        }
        if (r.TryGetProperty("listeners", out var l))
        {
            listeners = new List<RecKeyListener>();
            foreach (var e in l.EnumerateArray())
                listeners.Add(new RecKeyListener(e.GetProperty("p").GetString() ?? "",
                    e.GetProperty("a").GetString() ?? "", e.GetProperty("pt").GetInt32(),
                    e.GetProperty("pid").GetInt32()));
        }
        if (r.TryGetProperty("procs", out var p))
        {
            procs = new List<RecProcess>();
            foreach (var e in p.EnumerateArray())
                procs.Add(new RecProcess(e.GetProperty("pid").GetInt32(),
                    e.GetProperty("name").GetString() ?? "", GetStr(e, "path"),
                    GetStr(e, "cmd"), GetStr(e, "start")));
        }
        return new RecKeyframe(r.GetProperty("ts").GetString() ?? "", conns, listeners, procs);
    }

    private static string? GetStr(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? GetInt(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
}
