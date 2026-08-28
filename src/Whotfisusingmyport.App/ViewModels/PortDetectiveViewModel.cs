using System.Text;
using Whotfisusingmyport.Core;

namespace Whotfisusingmyport.App.ViewModels;

/// <summary>端口侦探：输入端口号，一次说清监听者/连接/进程/服务/保留段。</summary>
public sealed class PortDetectiveViewModel : ObservableObject
{
    private readonly PortReportService _service = new();
    private string _portInput;
    private string _report;

    public PortDetectiveViewModel(int? initialPort = null)
    {
        _portInput = initialPort?.ToString() ?? "";
        _report = Localization.Instance.Get("detective_hint");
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

    private string T(string key) => Localization.Instance.Get(key);

    private async Task QueryAsync()
    {
        if (!int.TryParse(PortInput.Trim(), out int port) || port < 0 || port > 65535)
        {
            Report = T("detective_invalid");
            return;
        }

        try
        {
            var r = await Task.Run(() => _service.Build(port));
            var sb = new StringBuilder();
            sb.AppendLine(string.Format(T("detective_report"), port, DateTime.Now.ToString("HH:mm:ss")));
            sb.AppendLine();

            if (r.ExcludedRange is { } range)
                sb.AppendLine(string.Format(T("detective_excluded"), range.Start, range.End));
            if (r.InTimeWait)
                sb.AppendLine(T("detective_timewait"));

            sb.AppendLine();
            sb.AppendLine(string.Format(T("detective_listeners"), r.Listeners.Count));
            foreach (var l in r.Listeners)
                sb.AppendLine($"  {l.Protocol} {l.Address}:{l.Port}  PID {l.Pid}{(l.IsIpv6 ? " [IPv6]" : "")}");
            if (r.Listeners.Count == 0)
                sb.AppendLine(T("detective_no_listener"));

            sb.AppendLine();
            sb.AppendLine(string.Format(T("detective_conns"), r.Connections.Count));
            foreach (var c in r.Connections.Take(50))
                sb.AppendLine($"  {c.Protocol} {c.State}  {c.LocalAddress}:{c.LocalPort} → {c.RemoteAddress}:{c.RemotePort}  PID {c.Pid}");
            if (r.Connections.Count > 50)
                sb.AppendLine(string.Format(T("detective_more"), r.Connections.Count));

            sb.AppendLine();
            sb.AppendLine(T("detective_procs"));
            foreach (var p in r.RelatedProcesses)
            {
                sb.AppendLine($"  PID {p.Pid}  {p.Name}");
                sb.AppendLine($"    {string.Format(T("detective_path"), p.Path ?? T("detective_path_unavail"))}");
                if (!string.IsNullOrEmpty(p.CommandLine))
                    sb.AppendLine($"    {string.Format(T("detective_cmd"), p.CommandLine)}");
                if (p.StartTime is { } st)
                    sb.AppendLine($"    {string.Format(T("detective_started"), st.ToString("yyyy-MM-dd HH:mm:ss"))}");
            }

            if (r.Services.Count > 0)
                sb.AppendLine(string.Format(T("detective_services"), string.Join(", ", r.Services)));

            Report = sb.ToString();
        }
        catch (Exception ex)
        {
            Report = string.Format(T("detective_failed"), ex.Message);
        }
    }
}
