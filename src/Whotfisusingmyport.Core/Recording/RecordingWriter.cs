using System.Text.Json;

namespace Whotfisusingmyport.Core.Recording;

/// <summary>
/// 流式 JSONL 写入器：每行一条记录（H/E/P/K），文件句柄常开。
/// FileShare.Read 允许录制过程中外部读取（中断后可直接读回）。
/// </summary>
public sealed class RecordingWriter : IDisposable
{
    private readonly FileStream _stream;
    private readonly Utf8JsonWriter _json;

    public RecordingWriter(string path)
    {
        _stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        _json = new Utf8JsonWriter(_stream);
        LastFlush = DateTime.UtcNow;
    }

    public DateTime LastFlush { get; private set; }

    public string? Path => _stream.Name;

    public void WriteHeader(RecHeader h)
    {
        StartLine();
        _json.WriteStartObject();
        _json.WriteString("t", "H");
        _json.WriteString("machine", h.Machine);
        _json.WriteString("os", h.Os);
        _json.WriteString("tz", h.Tz);
        _json.WriteNumber("interval", h.IntervalSeconds);
        _json.WriteString("start", h.StartedAt);
        _json.WriteEndObject();
        EndLine();
    }

    public void WriteProcess(RecProcess p)
    {
        StartLine();
        _json.WriteStartObject();
        _json.WriteString("t", "P");
        _json.WriteNumber("pid", p.Pid);
        _json.WriteString("name", p.Name);
        _json.WriteString("path", p.Path);
        _json.WriteString("cmd", p.Cmd);
        _json.WriteString("start", p.StartedAt);
        _json.WriteEndObject();
        EndLine();
    }

    public void WriteEvent(RecEvent e)
    {
        StartLine();
        _json.WriteStartObject();
        _json.WriteString("t", "E");
        _json.WriteString("ts", e.Ts);
        _json.WriteString("ty", e.Ty);
        _json.WriteString("proto", e.Proto);
        _json.WriteString("la", e.La);
        _json.WriteNumber("lp", e.Lp);
        _json.WriteString("ra", e.Ra);
        _json.WriteNumber("rp", e.Rp ?? 0);
        _json.WriteString("state", e.State);
        _json.WriteNumber("pid", e.Pid);
        _json.WriteEndObject();
        EndLine();
    }

    public void WriteKeyframe(RecKeyframe k)
    {
        StartLine();
        _json.WriteStartObject();
        _json.WriteString("t", "K");
        _json.WriteString("ts", k.Ts);
        if (k.Conns is not null)
        {
            _json.WritePropertyName("conns");
            _json.WriteStartArray();
            foreach (var c in k.Conns)
            {
                _json.WriteStartObject();
                _json.WriteString("p", c.Proto);
                _json.WriteString("la", c.La);
                _json.WriteNumber("lp", c.Lp);
                _json.WriteString("ra", c.Ra);
                _json.WriteNumber("rp", c.Rp ?? 0);
                _json.WriteString("st", c.State);
                _json.WriteNumber("pid", c.Pid);
                _json.WriteEndObject();
            }
            _json.WriteEndArray();
        }
        if (k.Listeners is not null)
        {
            _json.WritePropertyName("listeners");
            _json.WriteStartArray();
            foreach (var l in k.Listeners)
            {
                _json.WriteStartObject();
                _json.WriteString("p", l.Proto);
                _json.WriteString("a", l.Addr);
                _json.WriteNumber("pt", l.Port);
                _json.WriteNumber("pid", l.Pid);
                _json.WriteEndObject();
            }
            _json.WriteEndArray();
        }
        if (k.Procs is not null)
        {
            _json.WritePropertyName("procs");
            _json.WriteStartArray();
            foreach (var p in k.Procs)
            {
                _json.WriteStartObject();
                _json.WriteNumber("pid", p.Pid);
                _json.WriteString("name", p.Name);
                _json.WriteString("path", p.Path);
                _json.WriteString("cmd", p.Cmd);
                _json.WriteString("start", p.StartedAt);
                _json.WriteEndObject();
            }
            _json.WriteEndArray();
        }
        _json.WriteEndObject();
        EndLine();
    }

    /// <summary>flush 到文件流（必要时到磁盘）。调用方按节奏调用（如 500ms）。</summary>
    public void Flush(bool toDisk = false)
    {
        _stream.Flush(toDisk);
        LastFlush = DateTime.UtcNow;
    }

    public void Dispose()
    {
        _json.Dispose();
        _stream.Dispose();
    }

    private void StartLine() => _json.Reset(_stream);

    private void EndLine()
    {
        _json.Flush();
        _stream.WriteByte((byte)'\n');
    }
}
