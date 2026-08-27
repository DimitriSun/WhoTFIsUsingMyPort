using System.Text;
using System.Text.Json;
using Whotfisusingmyport.Core.Model;
using Whotfisusingmyport.Core.Recording;

namespace Whotfisusingmyport.Core.Export;

/// <summary>导出服务：CSV / JSON。</summary>
public static class ExportService
{
    /// <summary>导出连接表 CSV（含进程信息）。</summary>
    public static void WriteConnectionsCsv(
        string path,
        IEnumerable<ConnectionInfo> conns,
        IReadOnlyDictionary<int, ProcessDetail>? procs = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("协议,状态,本地地址,本地端口,远程地址,远程端口,PID,进程名,进程路径");
        foreach (var c in conns)
        {
            var p = procs is not null && procs.TryGetValue(c.Pid, out var d) ? d : null;
            sb.AppendLine(string.Join(",",
                Csv(c.Protocol.ToString().ToUpperInvariant()),
                Csv(c.State),
                Csv(c.LocalAddress.ToString()),
                c.LocalPort,
                Csv(c.RemoteAddress?.ToString() ?? ""),
                c.RemotePort?.ToString() ?? "",
                c.Pid,
                Csv(p?.Name ?? ""),
                Csv(p?.Path ?? "")));
        }
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>导出录制事件 CSV。</summary>
    public static void WriteEventsCsv(string path, RecordingFile file)
    {
        var sb = new StringBuilder();
        sb.AppendLine("时间,类型,协议,本地,本地端口,远程,远程端口,状态,PID");
        foreach (var e in file.Events)
        {
            sb.AppendLine(string.Join(",",
                Csv(e.Ts),
                Csv(e.Ty),
                Csv(e.Proto),
                Csv(e.La),
                e.Lp,
                Csv(e.Ra ?? ""),
                e.Rp?.ToString() ?? "",
                Csv(e.State ?? ""),
                e.Pid));
        }
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>导出录制文件的结构化 JSON（头/进程/事件/关键帧）。</summary>
    public static void WriteRecordingJson(string path, RecordingFile file)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var w = new Utf8JsonWriter(fs, new System.Text.Json.JsonWriterOptions { Indented = true });
        w.WriteStartObject();
        w.WritePropertyName("header");
        if (file.Header is null) w.WriteNullValue();
        else
        {
            w.WriteStartObject();
            w.WriteString("machine", file.Header.Machine);
            w.WriteString("os", file.Header.Os);
            w.WriteString("tz", file.Header.Tz);
            w.WriteNumber("interval", file.Header.IntervalSeconds);
            w.WriteString("start", file.Header.StartedAt);
            w.WriteEndObject();
        }
        w.WriteNumber("eventCount", file.Events.Count);
        w.WriteNumber("processCount", file.Processes.Count);
        w.WriteNumber("keyframeCount", file.Keyframes.Count);

        w.WritePropertyName("events");
        w.WriteStartArray();
        foreach (var e in file.Events)
        {
            w.WriteStartObject();
            w.WriteString("ts", e.Ts);
            w.WriteString("ty", e.Ty);
            w.WriteString("proto", e.Proto);
            w.WriteString("la", e.La);
            w.WriteNumber("lp", e.Lp);
            w.WriteString("ra", e.Ra);
            w.WriteNumber("rp", e.Rp ?? 0);
            w.WriteString("state", e.State);
            w.WriteNumber("pid", e.Pid);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
        w.Flush();
    }

    private static string Csv(string s) =>
        s.Contains(',') || s.Contains('"') || s.Contains('\n')
            ? "\"" + s.Replace("\"", "\"\"") + "\""
            : s;
}
