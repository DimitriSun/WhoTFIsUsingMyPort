using System.ComponentModel;

namespace Whotfisusingmyport.App;

/// <summary>界面语言。</summary>
public enum UiLanguage
{
    ZhCn,
    En,
}

/// <summary>
/// 本地化服务：简体中文 / English 切换。
/// 每个窗口 ViewModel 暴露 L10n 属性，XAML 用 {Binding L10n.XXX} 绑定；
/// 切换语言时触发 PropertyChanged(string.Empty)，所有绑定自动刷新。
/// </summary>
public sealed class Localization : INotifyPropertyChanged
{
    public static Localization Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? LanguageChanged;

    private UiLanguage _lang = UiLanguage.ZhCn;

    public UiLanguage Language
    {
        get => _lang;
        set
        {
            if (_lang == value) return;
            _lang = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
            LanguageChanged?.Invoke();
        }
    }

    public bool IsEn => _lang == UiLanguage.En;

    public string CurrentLanguageName => IsEn ? "English" : "简体中文";

    private static readonly Dictionary<string, (string Zh, string En)> S = new()
    {
        // 主窗口
        ["main_title"] = ("WhoTFIsUsingMyPort — 端口可视化", "WhoTFIsUsingMyPort — Port Visualizer"),
        ["port_list"] = ("端口列表", "Port List"),
        ["search_watermark"] = ("搜索：端口 / PID / 进程名 / 路径 / 服务", "Search: port / PID / process / path / service"),
        ["only_listening"] = ("只看监听", "Listening only"),
        ["auto_refresh"] = ("自动刷新(1s)", "Auto refresh (1s)"),
        ["refresh"] = ("刷新", "Refresh"),
        ["detective"] = ("端口侦探…", "Port Detective…"),
        ["start_recording"] = ("开始录制", "Start Recording"),
        ["stop_recording"] = ("停止录制", "Stop Recording"),
        ["replay"] = ("回放…", "Replay…"),
        ["topology_snapshot"] = ("拓扑快照", "Topology Snapshot"),
        ["stats"] = ("统计…", "Stats…"),
        ["recordings"] = ("录制文件", "Recordings"),
        ["settings"] = ("设置 / Setting", "设置 / Setting"),

        // 表头
        ["col_protocol"] = ("协议", "Protocol"),
        ["col_state"] = ("状态", "State"),
        ["col_local_addr"] = ("本地地址", "Local Address"),
        ["col_local_port"] = ("本地端口", "Local Port"),
        ["col_remote"] = ("远程地址:端口", "Remote Addr:Port"),
        ["col_pid"] = ("PID", "PID"),
        ["col_process"] = ("进程名", "Process"),
        ["col_path"] = ("进程路径", "Process Path"),
        ["col_service"] = ("服务", "Service"),
        ["col_size"] = ("大小", "Size"),
        ["col_modified"] = ("修改时间", "Modified"),
        ["col_filename"] = ("文件名", "File Name"),
        ["col_conn_count"] = ("连接数", "Connections"),
        ["col_listen_count"] = ("监听端口", "Listening Ports"),

        // 主窗口状态
        ["status_ready"] = ("就绪", "Ready"),
        ["status_not_recording"] = ("未在录制", "Not recording"),
        ["status_recording"] = ("● 录制中 {0} · {1} · 新建 {2} / 关闭 {3}", "● Recording {0} · {1} · New {2} / Closed {3}"),
        ["status_stopped"] = ("已停止：{0} · 新建 {1} / 关闭 {2}", "Stopped: {0} · New {1} / Closed {2}"),
        ["status_updated"] = ("更新于 {0} · 连接 {1} · 监听 {2} · 新建 {3}/分 · 累计 {4}", "Updated {0} · Conn {1} · Listen {2} · New {3}/min · Total {4}"),
        ["status_capture_failed"] = ("采集失败: {0}", "Capture failed: {0}"),

        // 端口侦探
        ["detective_title"] = ("端口侦探", "Port Detective"),
        ["detective_watermark"] = ("输入端口号 (0-65535)", "Enter port (0-65535)"),
        ["detective_query"] = ("查询", "Query"),
        ["detective_hint"] = ("输入端口号，点击查询。", "Enter a port number and click Query."),
        ["detective_invalid"] = ("无效端口号（0-65535）。", "Invalid port (0-65535)."),
        ["detective_report"] = ("端口 {0} 报告（{1}）", "Port {0} report ({1})"),
        ["detective_listeners"] = ("— 监听者 ({0}) —", "— Listeners ({0}) —"),
        ["detective_no_listener"] = ("  （无进程在监听此端口）", "  (nothing is listening on this port)"),
        ["detective_conns"] = ("— 相关连接 ({0}) —", "— Related connections ({0}) —"),
        ["detective_procs"] = ("— 进程 —", "— Processes —"),
        ["detective_path_unavail"] = ("(不可用：可能已退出或权限不足)", "(unavailable: exited or no permission)"),
        ["detective_path"] = ("路径: {0}", "Path: {0}"),
        ["detective_cmd"] = ("命令行: {0}", "Command line: {0}"),
        ["detective_started"] = ("启动: {0}", "Started: {0}"),
        ["detective_services"] = ("服务: {0}", "Services: {0}"),
        ["detective_excluded"] = ("[!] 该端口位于 Windows 动态保留段 {0}-{1}（Hyper-V/WSL 常见），进程可能无法正常绑定此端口。", "[!] Port is in the Windows reserved range {0}-{1} (common with Hyper-V/WSL); processes may fail to bind it."),
        ["detective_timewait"] = ("[i] 存在 TIME_WAIT 残留连接（旧连接尚未完全释放，通常几十秒后消失）。", "[i] TIME_WAIT leftovers detected (old connections not fully released; usually gone in tens of seconds)."),
        ["detective_failed"] = ("查询失败: {0}", "Query failed: {0}"),
        ["detective_more"] = ("  ... 共 {0} 条", "  ... {0} total"),

        // 设置
        ["settings_title"] = ("设置", "Settings"),
        ["settings_dir"] = ("录制目录", "Recording directory"),
        ["settings_browse"] = ("浏览…", "Browse…"),
        ["settings_interval"] = ("采集间隔（秒）", "Capture interval (seconds)"),
        ["settings_language"] = ("语言 / Language", "语言 / Language"),
        ["settings_lang_zh"] = ("简体中文", "简体中文"),
        ["settings_lang_en"] = ("English", "English"),
        ["settings_hint"] = ("录制文件默认存到程序根目录 recordings\\，可改为其他路径。间隔越小越精细、文件越大。", "Recordings are saved under recordings\\ next to the app by default. Smaller interval = finer but larger files."),
        ["settings_save"] = ("保存", "Save"),
        ["settings_cancel"] = ("取消", "Cancel"),

        // 回放
        ["replay_title"] = ("录制回放", "Replay"),
        ["replay_open"] = ("打开录制文件…", "Open recording…"),
        ["replay_play"] = ("▶ 播放", "▶ Play"),
        ["replay_pause"] = ("⏸ 暂停", "⏸ Pause"),
        ["replay_show_ext"] = ("显示外部", "Show external"),
        ["replay_fold_sys"] = ("折叠系统", "Fold system"),
        ["replay_tab_topo"] = ("拓扑", "Topology"),
        ["replay_tab_conns"] = ("连接表", "Connections"),
        ["replay_no_file"] = ("未打开录制文件", "No recording loaded"),
        ["replay_file_info"] = ("{0} · 事件 {1} · 关键帧 {2}", "{0} · events {1} · keyframes {2}"),
        ["replay_loaded"] = ("已加载 {0}", "Loaded {0}"),
        ["replay_load_failed"] = ("加载失败: {0}", "Load failed: {0}"),
        ["replay_open_hint"] = ("打开一个录制文件开始回放", "Open a recording to start replay"),
        ["replay_status"] = ("时刻 {0} · 连接 {1} · 监听 {2} · 节点 {3} · 边 {4}", "Time {0} · Conn {1} · Listen {2} · Nodes {3} · Edges {4}"),
        ["replay_speed"] = ("速度 {0}x", "Speed {0}x"),

        // 拓扑
        ["topo_title"] = ("拓扑快照", "Topology Snapshot"),
        ["topo_hint"] = ("当前状态的拓扑快照（箭头 = 发起方 → 监听方，粗细 = 连接数）", "Snapshot of current state (arrow = initiator → listener, thickness = connections)"),
        ["topo_status"] = ("快照 {0} · 连接 {1} · 监听 {2} · 节点 {3} · 边 {4}", "Snapshot {0} · Conn {1} · Listen {2} · Nodes {3} · Edges {4}"),
        ["topo_capturing"] = ("采集中…", "Capturing…"),
        ["topo_failed"] = ("快照失败: {0}", "Snapshot failed: {0}"),
        ["topo_no_data"] = ("（无数据）", "(no data)"),

        // 聚合模式
        ["mode_proc_path"] = ("按进程路径", "By process path"),
        ["mode_proc_name"] = ("按进程名", "By process name"),
        ["mode_port"] = ("按端口", "By port"),
        ["mode_port_proc"] = ("按端口（带进程名）", "By port (with process)"),
        ["mode_remote_net"] = ("按远程网段", "By remote subnet"),

        // 统计
        ["stats_title"] = ("统计", "Stats"),
        ["stats_live"] = ("实时统计", "Live stats"),
        ["stats_recording"] = ("录制统计", "Recording stats"),
        ["stats_open"] = ("打开录制文件…", "Open recording…"),
        ["stats_export_csv"] = ("导出事件 CSV", "Export events CSV"),
        ["stats_export_json"] = ("导出 JSON", "Export JSON"),
        ["stats_export_live"] = ("导出实时 CSV", "Export live CSV"),
        ["stats_agg_title"] = ("连接数聚合", "Connection aggregation"),
        ["stats_dim_proc"] = ("按进程", "By process"),
        ["stats_dim_port"] = ("按端口", "By port"),
        ["stats_live_summary"] = ("快照 {0} · 连接 {1} · 监听 {2} · 进程 {3} · 新建/2s {4}", "Snapshot {0} · Conn {1} · Listen {2} · Proc {3} · New/2s {4}"),
        ["stats_rec_summary"] = ("时长 {0} · 事件 {1} · 关键帧 {2} · 进程 {3} · 文件 {4} KB", "Dur {0} · Events {1} · Keyframes {2} · Proc {3} · File {4} KB"),
        ["stats_legend_conns"] = ("连接数", "Connections"),
        ["stats_legend_rate"] = ("新连接/秒", "New conns/s"),

        // 录制文件管理
        ["recs_title"] = ("录制文件", "Recordings"),
        ["recs_open_dir"] = ("打开目录", "Open folder"),
        ["recs_delete"] = ("删除", "Delete"),
        ["recs_dir_text"] = ("录制目录: {0}", "Recording dir: {0}"),
        ["recs_delete_confirm"] = ("确定删除 {0}？", "Delete {0}?"),
        ["recs_delete_failed"] = ("删除失败: {0}", "Delete failed: {0}"),
        ["recs_confirm"] = ("确认", "Confirm"),
        ["recs_alert"] = ("提示", "Info"),
    };

    public string Get(string key) => S.TryGetValue(key, out var v) ? (IsEn ? v.En : v.Zh) : key;

    // ---- 绑定属性（供 XAML {Binding L10n.XXX}）----
    public string MainTitle => Get("main_title");
    public string PortList => Get("port_list");
    public string SearchWatermark => Get("search_watermark");
    public string OnlyListening => Get("only_listening");
    public string AutoRefresh => Get("auto_refresh");
    public string Refresh => Get("refresh");
    public string Detective => Get("detective");
    public string StartRecording => Get("start_recording");
    public string StopRecording => Get("stop_recording");
    public string Replay => Get("replay");
    public string TopologySnapshot => Get("topology_snapshot");
    public string Stats => Get("stats");
    public string Recordings => Get("recordings");
    public string Settings => Get("settings");

    public string ColProtocol => Get("col_protocol");
    public string ColState => Get("col_state");
    public string ColLocalAddr => Get("col_local_addr");
    public string ColLocalPort => Get("col_local_port");
    public string ColRemote => Get("col_remote");
    public string ColPid => Get("col_pid");
    public string ColProcess => Get("col_process");
    public string ColPath => Get("col_path");
    public string ColService => Get("col_service");
    public string ColSize => Get("col_size");
    public string ColModified => Get("col_modified");
    public string ColFilename => Get("col_filename");
    public string ColConnCount => Get("col_conn_count");
    public string ColListenCount => Get("col_listen_count");

    public string StatusReady => Get("status_ready");
    public string StatusNotRecording => Get("status_not_recording");
    public string StatusRecording => Get("status_recording");
    public string StatusStopped => Get("status_stopped");
    public string StatusUpdated => Get("status_updated");
    public string StatusCaptureFailed => Get("status_capture_failed");

    public string DetectiveTitle => Get("detective_title");
    public string DetectiveWatermark => Get("detective_watermark");
    public string DetectiveQuery => Get("detective_query");
    public string DetectiveHint => Get("detective_hint");
    public string DetectiveInvalid => Get("detective_invalid");
    public string DetectiveReport => Get("detective_report");
    public string DetectiveListeners => Get("detective_listeners");
    public string DetectiveNoListener => Get("detective_no_listener");
    public string DetectiveConns => Get("detective_conns");
    public string DetectiveProcs => Get("detective_procs");
    public string DetectivePathUnavail => Get("detective_path_unavail");
    public string DetectivePath => Get("detective_path");
    public string DetectiveCmd => Get("detective_cmd");
    public string DetectiveStarted => Get("detective_started");
    public string DetectiveServices => Get("detective_services");
    public string DetectiveExcluded => Get("detective_excluded");
    public string DetectiveTimewait => Get("detective_timewait");
    public string DetectiveFailed => Get("detective_failed");
    public string DetectiveMore => Get("detective_more");

    public string SettingsTitle => Get("settings_title");
    public string SettingsDir => Get("settings_dir");
    public string SettingsBrowse => Get("settings_browse");
    public string SettingsInterval => Get("settings_interval");
    public string SettingsLanguage => Get("settings_language");
    public string SettingsHint => Get("settings_hint");
    public string SettingsSave => Get("settings_save");
    public string SettingsCancel => Get("settings_cancel");

    public string ReplayTitle => Get("replay_title");
    public string ReplayOpen => Get("replay_open");
    public string ReplayPlay => Get("replay_play");
    public string ReplayPause => Get("replay_pause");
    public string ReplayShowExt => Get("replay_show_ext");
    public string ReplayFoldSys => Get("replay_fold_sys");
    public string ReplayTabTopo => Get("replay_tab_topo");
    public string ReplayTabConns => Get("replay_tab_conns");
    public string ReplayNoFile => Get("replay_no_file");
    public string ReplayFileInfo => Get("replay_file_info");
    public string ReplayLoaded => Get("replay_loaded");
    public string ReplayLoadFailed => Get("replay_load_failed");
    public string ReplayOpenHint => Get("replay_open_hint");
    public string ReplayStatus => Get("replay_status");
    public string ReplaySpeed => Get("replay_speed");

    public string TopoTitle => Get("topo_title");
    public string TopoHint => Get("topo_hint");
    public string TopoStatus => Get("topo_status");
    public string TopoCapturing => Get("topo_capturing");
    public string TopoFailed => Get("topo_failed");
    public string TopoNoData => Get("topo_no_data");

    public string ModeProcPath => Get("mode_proc_path");
    public string ModeProcName => Get("mode_proc_name");
    public string ModePort => Get("mode_port");
    public string ModePortProc => Get("mode_port_proc");
    public string ModeRemoteNet => Get("mode_remote_net");

    public string StatsTitle => Get("stats_title");
    public string StatsLive => Get("stats_live");
    public string StatsRecording => Get("stats_recording");
    public string StatsOpen => Get("stats_open");
    public string StatsExportCsv => Get("stats_export_csv");
    public string StatsExportJson => Get("stats_export_json");
    public string StatsExportLive => Get("stats_export_live");
    public string StatsAggTitle => Get("stats_agg_title");
    public string StatsDimProc => Get("stats_dim_proc");
    public string StatsDimPort => Get("stats_dim_port");
    public string StatsLiveSummary => Get("stats_live_summary");
    public string StatsRecSummary => Get("stats_rec_summary");
    public string StatsLegendConns => Get("stats_legend_conns");
    public string StatsLegendRate => Get("stats_legend_rate");

    public string RecsTitle => Get("recs_title");
    public string RecsOpenDir => Get("recs_open_dir");
    public string RecsDelete => Get("recs_delete");
    public string RecsDirText => Get("recs_dir_text");
    public string RecsDeleteConfirm => Get("recs_delete_confirm");
    public string RecsDeleteFailed => Get("recs_delete_failed");
    public string RecsConfirm => Get("recs_confirm");
    public string RecsAlert => Get("recs_alert");
}
