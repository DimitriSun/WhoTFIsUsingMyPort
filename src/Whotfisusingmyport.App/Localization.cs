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
/// 每个 ViewModel 暴露 L10n 属性，XAML 用 {Binding L10n.XXX} 绑定；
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
    // 中文界面显示 EN，英文界面显示 中，方便点击切换到目标语言
    public string LangToggleLabel => IsEn ? "中" : "EN";

    private static readonly Dictionary<string, (string Zh, string En)> S = new()
    {
        // 主窗口与顶栏导航（Fiddler 风格一体化工作台）
        ["main_title"] = ("WhoTFIsUsingMyPort — 端口可视化工作台", "WhoTFIsUsingMyPort — Port Workbench"),
        ["tab_ports"] = ("端口", "Ports"),
        ["tab_topology"] = ("拓扑", "Topology"),
        ["tab_detective"] = ("侦探", "Detective"),
        ["tab_replay"] = ("回放", "Replay"),
        ["tab_stats"] = ("统计", "Stats"),
        ["tab_recordings"] = ("录制", "Recordings"),

        ["port_list"] = ("端口列表", "Port List"),
        ["search_watermark"] = ("搜索：端口 / PID / 进程名 / 路径 / 地址 / 服务", "Filter: port / PID / process / path / address / service"),
        ["only_listening"] = ("只看监听", "Listening"),
        ["filter_all"] = ("全部", "All"),
        ["filter_tcp"] = ("TCP", "TCP"),
        ["filter_udp"] = ("UDP", "UDP"),
        ["filter_external"] = ("仅外网", "External"),
        ["auto_refresh"] = ("自动刷新", "Auto 1s"),
        ["refresh"] = ("刷新", "Refresh"),
        ["detective"] = ("端口侦探", "Port Detective"),
        ["start_recording"] = ("开始录制", "Record"),
        ["stop_recording"] = ("停止录制", "Stop Rec"),
        ["replay"] = ("回放", "Replay"),
        ["topology_snapshot"] = ("拓扑", "Topology"),
        ["stats"] = ("统计", "Stats"),
        ["recordings"] = ("录制文件", "Recordings"),
        ["settings"] = ("设置", "Settings"),
        ["theme_dark"] = ("深色", "Dark"),
        ["theme_light"] = ("浅色", "Light"),
        ["minimize_tray"] = ("托盘", "Tray"),
        ["minimize_tray_tip"] = ("最小化到系统托盘（后台继续录制）", "Minimize to tray (keeps recording in background)"),

        // 指标概览
        ["kpi_connections"] = ("连接", "CONNECTIONS"),
        ["kpi_listeners"] = ("监听", "LISTENERS"),
        ["kpi_external"] = ("外网", "EXTERNAL"),
        ["kpi_rate"] = ("新建/分", "NEW/MIN"),

        // 右键菜单与进程操作
        ["ctx_detective"] = ("端口侦探分析", "Inspect in Detective"),
        ["ctx_locate_topo"] = ("在拓扑中定位", "Locate in Topology"),
        ["ctx_copy_addr"] = ("复制本地地址:端口", "Copy Local Addr:Port"),
        ["ctx_copy_cmd"] = ("复制命令行", "Copy Command Line"),
        ["ctx_open_folder"] = ("打开进程所在目录", "Open Process Folder"),
        ["ctx_kill_proc"] = ("结束进程…", "End Process…"),

        // 结束进程二次确认
        ["kill_title"] = ("确认结束进程", "Confirm End Process"),
        ["kill_confirm_btn"] = ("结束进程", "End Process"),
        ["kill_cancel_btn"] = ("取消", "Cancel"),
        ["kill_tree_option"] = ("同时结束子进程树", "Also terminate child process tree"),
        ["kill_sys_warning"] = ("警告：该进程属于 Windows 系统关键或核心服务进程，强行结束可能导致系统不稳定或蓝屏！", "Warning: This is a Windows system/core service process. Terminating it may cause system instability!"),
        ["kill_kernel_blocked"] = ("无法结束内核/系统进程 (PID 0 / 4)。", "Cannot terminate kernel/system process (PID 0 / 4)."),
        ["kill_details"] = ("进程: {0} (PID {1})\n路径: {2}\n受影响监听端口: {3}", "Process: {0} (PID {1})\nPath: {2}\nListening ports: {3}"),
        ["kill_success"] = ("已结束进程 {0} (PID {1})", "Terminated {0} (PID {1})"),
        ["kill_failed"] = ("结束进程失败: {0}", "Failed to terminate process: {0}"),

        // 托盘
        ["tray_show"] = ("显示主窗口", "Show Window"),
        ["tray_start_rec"] = ("开始后台录制", "Start Background Recording"),
        ["tray_stop_rec"] = ("停止录制", "Stop Recording"),
        ["tray_exit"] = ("退出程序", "Exit"),
        ["tray_tip_idle"] = ("WhoTFIsUsingMyPort — 运行中", "WhoTFIsUsingMyPort — Running"),
        ["tray_tip_rec"] = ("WhoTFIsUsingMyPort — 后台录制中 ({0})", "WhoTFIsUsingMyPort — Recording ({0})"),

        // 表头
        ["col_protocol"] = ("协议", "Proto"),
        ["col_state"] = ("状态", "State"),
        ["col_local_addr"] = ("本地地址", "Local Addr"),
        ["col_local_port"] = ("端口", "Port"),
        ["col_remote"] = ("远程地址:端口", "Remote"),
        ["col_pid"] = ("PID", "PID"),
        ["col_process"] = ("进程", "Process"),
        ["col_path"] = ("路径", "Path"),
        ["col_service"] = ("服务", "Service"),
        ["col_size"] = ("大小", "Size"),
        ["col_modified"] = ("修改时间", "Modified"),
        ["col_filename"] = ("文件名", "File Name"),
        ["col_conn_count"] = ("连接数", "Connections"),
        ["col_listen_count"] = ("监听端口", "Listeners"),

        // 主窗口状态
        ["status_ready"] = ("就绪", "Ready"),
        ["status_not_recording"] = ("未录制", "Idle"),
        ["status_recording"] = ("● 录制中 {0} · {1} · +{2}/-{3}", "● REC {0} · {1} · +{2}/-{3}"),
        ["status_stopped"] = ("已停止：{0} · +{1}/-{2}", "Stopped: {0} · +{1}/-{2}"),
        ["status_updated"] = ("更新于 {0} · TCP/UDP {1} · 监听 {2} · 新建 {3}/分 · 累计 {4}", "Updated {0} · Entries {1} · Listen {2} · {3}/min · Total {4}"),
        ["status_capture_failed"] = ("采集失败: {0}", "Capture failed: {0}"),

        // 端口侦探
        ["detective_title"] = ("端口侦探", "Port Detective"),
        ["detective_watermark"] = ("输入端口号 (0-65535)，按 Enter 查询", "Enter port (0-65535) and press Enter"),
        ["detective_query"] = ("查询", "Query"),
        ["detective_hint"] = ("输入端口号查询监听者、连接、进程、命令行、系统服务、保留段与 TIME_WAIT。", "Enter a port to inspect listeners, connections, process command line, services, reserved ranges & TIME_WAIT."),
        ["detective_invalid"] = ("无效端口号（0-65535）。", "Invalid port (0-65535)."),
        ["detective_report"] = ("端口 {0} 诊断报告（{1}）", "Port {0} Diagnostic ({1})"),
        ["detective_listeners"] = ("监听者 ({0})", "Listeners ({0})"),
        ["detective_no_listener"] = ("无进程正在监听此端口", "No process is listening on this port"),
        ["detective_conns"] = ("相关连接 ({0})", "Related Connections ({0})"),
        ["detective_procs"] = ("关联进程", "Related Processes"),
        ["detective_path_unavail"] = ("(不可用：可能已退出或权限不足)", "(unavailable: exited or no permission)"),
        ["detective_path"] = ("路径: {0}", "Path: {0}"),
        ["detective_cmd"] = ("命令行: {0}", "Cmd: {0}"),
        ["detective_started"] = ("启动时间: {0}", "Started: {0}"),
        ["detective_services"] = ("系统服务: {0}", "Services: {0}"),
        ["detective_excluded"] = ("该端口位于 Windows 动态保留段 {0}-{1}（Hyper-V / WSL 常见），进程可能无法绑定。", "Port falls inside Windows reserved range {0}-{1} (Hyper-V / WSL); binding may fail."),
        ["detective_timewait"] = ("检测到 TIME_WAIT 残留连接（旧连接尚未完全释放，通常几十秒后消失）。", "TIME_WAIT leftovers detected (usually cleared within tens of seconds)."),
        ["detective_failed"] = ("查询失败: {0}", "Query failed: {0}"),
        ["detective_more"] = ("... 共 {0} 条连接", "... {0} total connections"),
        ["detective_verdict_busy"] = ("端口已被占用", "Port In Use"),
        ["detective_verdict_reserved"] = ("系统保留段占用", "System Reserved"),
        ["detective_verdict_timewait"] = ("TIME_WAIT 冷却中", "TIME_WAIT Cooldown"),
        ["detective_verdict_free"] = ("端口当前空闲", "Port Available"),

        // 设置
        ["settings_title"] = ("设置", "Settings"),
        ["settings_dir"] = ("录制保存目录", "Recording Directory"),
        ["settings_browse"] = ("浏览…", "Browse…"),
        ["settings_interval"] = ("采集间隔（秒）", "Capture Interval (sec)"),
        ["settings_language"] = ("界面语言 / Language", "Language / 界面语言"),
        ["settings_theme"] = ("配色主题", "Color Theme"),
        ["settings_tray"] = ("关闭窗口时最小化到系统托盘（保持后台录制）", "Minimize to system tray on close (keeps background recording)"),
        ["settings_layout"] = ("默认拓扑布局", "Default Topology Layout"),
        ["settings_lang_zh"] = ("简体中文", "简体中文"),
        ["settings_lang_en"] = ("English", "English"),
        ["settings_hint"] = ("录制文件以流式 JSONL 写入，随时中断仍可回放。间隔越小记录越细、体积越大。", "Recordings use streaming JSONL (crash-safe). Smaller interval = finer detail, larger files."),
        ["settings_save"] = ("保存设置", "Save"),
        ["settings_cancel"] = ("取消", "Cancel"),

        // 回放
        ["replay_title"] = ("录制回放", "Replay"),
        ["replay_open"] = ("打开录制…", "Open…"),
        ["replay_play"] = ("▶ 播放", "▶ Play"),
        ["replay_pause"] = ("⏸ 暂停", "⏸ Pause"),
        ["replay_show_ext"] = ("外网", "External"),
        ["replay_fold_sys"] = ("折叠系统", "Fold Sys"),
        ["replay_tab_topo"] = ("拓扑视图", "Topology"),
        ["replay_tab_conns"] = ("连接切片", "Connections"),
        ["replay_no_file"] = ("未打开录制文件", "No recording loaded"),
        ["replay_file_info"] = ("{0} · 事件 {1} · 关键帧 {2}", "{0} · {1} events · {2} keyframes"),
        ["replay_loaded"] = ("已加载 {0}", "Loaded {0}"),
        ["replay_load_failed"] = ("加载失败: {0}", "Load failed: {0}"),
        ["replay_open_hint"] = ("打开一个录制文件，或从「录制」标签页双击直接回放", "Open a recording file or launch one from the Recordings tab"),
        ["replay_status"] = ("时刻 {0} · 连接 {1} · 监听 {2} · 节点 {3} · 边 {4}", "Time {0} · Conn {1} · Listen {2} · Nodes {3} · Edges {4}"),
        ["replay_speed"] = ("回放倍速 {0}x", "Speed {0}x"),
        ["dialog_open_rec"] = ("打开录制文件", "Open Recording"),
        ["dialog_jsonl"] = ("JSONL 录制文件", "JSONL Recording"),
        ["dialog_all_files"] = ("所有文件", "All Files"),
        ["dialog_export_events"] = ("导出事件 CSV", "Export Events CSV"),
        ["dialog_export_json"] = ("导出结构化 JSON", "Export JSON"),
        ["dialog_export_live"] = ("导出实时连接表 CSV", "Export Live Connections CSV"),
        ["dialog_csv"] = ("CSV 文件", "CSV File"),
        ["dialog_json"] = ("JSON 文件", "JSON File"),

        // 拓扑
        ["topo_title"] = ("拓扑视图", "Topology"),
        ["topo_hint"] = ("滚轮缩放 · 拖拽平移 · 点击节点查看详情 · 双击进入侦探", "Wheel zoom · Drag pan · Click node for details · Double-click to inspect"),
        ["topo_status"] = ("快照 {0} · 连接 {1} · 监听 {2} · 节点 {3} · 边 {4}", "Snapshot {0} · Conn {1} · Listen {2} · Nodes {3} · Edges {4}"),
        ["topo_capturing"] = ("正在刷新快照…", "Refreshing snapshot…"),
        ["topo_failed"] = ("快照失败: {0}", "Snapshot failed: {0}"),
        ["topo_no_data"] = ("暂无拓扑数据", "No topology data"),
        ["topo_search"] = ("定位端口 / 进程…", "Locate port / process…"),
        ["topo_fit"] = ("适应视图", "Fit"),
        ["topo_layout_layered"] = ("泳道分层", "Layered"),
        ["topo_layout_grouped"] = ("分组网格", "Grouped Grid"),
        ["topo_layout_force"] = ("力导向", "Force"),
        ["topo_system_label"] = ("系统服务", "System"),
        ["topo_external_label"] = ("外网", "External"),
        ["topo_inspector_title"] = ("节点详情", "NODE INSPECTOR"),
        ["topo_inspector_empty"] = ("点击画布中的任意节点查看详情", "Select a node to inspect details"),
        ["topo_inspector_kind_proc"] = ("本地进程", "Local Process"),
        ["topo_inspector_kind_port"] = ("监听端口", "Listening Port"),
        ["topo_inspector_kind_ext"] = ("外部目标", "External Target"),
        ["topo_inspector_weight"] = ("关联连接权重", "Connection Weight"),
        ["topo_inspector_group"] = ("所属进程", "Owner Process"),
        ["topo_inspector_close"] = ("关闭", "Close"),

        // 聚合模式
        ["mode_proc_path"] = ("按进程路径", "By Path"),
        ["mode_proc_name"] = ("按进程名", "By Process"),
        ["mode_port"] = ("按端口", "By Port"),
        ["mode_port_proc"] = ("按端口(含进程)", "Port + Process"),
        ["mode_remote_net"] = ("按远程网段", "Remote /24"),

        // 统计
        ["stats_title"] = ("统计", "Stats"),
        ["stats_live"] = ("实时监控", "Live"),
        ["stats_recording"] = ("录制分析", "Recording"),
        ["stats_open"] = ("打开录制…", "Open…"),
        ["stats_export_csv"] = ("导出事件 CSV", "Events CSV"),
        ["stats_export_json"] = ("导出 JSON", "Export JSON"),
        ["stats_export_live"] = ("导出实时 CSV", "Live CSV"),
        ["stats_agg_title"] = ("连接数聚合", "Aggregation"),
        ["stats_dim_proc"] = ("按进程", "By Process"),
        ["stats_dim_port"] = ("按端口", "By Port"),
        ["stats_live_summary"] = ("快照 {0} · 连接 {1} · 监听 {2} · 进程 {3} · 新建 {4}/s", "Snap {0} · Conn {1} · Listen {2} · Proc {3} · +{4}/s"),
        ["stats_rec_summary"] = ("时长 {0} · 事件 {1} · 关键帧 {2} · 进程 {3} · {4:F1} KB", "Dur {0} · Events {1} · Keyframes {2} · Procs {3} · {4:F1} KB"),
        ["stats_legend_conns"] = ("连接数", "Connections"),
        ["stats_legend_rate"] = ("新连接/秒", "New/sec"),
        ["stats_state_dist"] = ("连接状态分布", "Connection States"),
        ["stats_top_procs"] = ("TOP 活跃进程", "Top Processes"),
        ["stats_trend"] = ("连接趋势", "Connection Trend"),

        // 录制文件管理
        ["recs_title"] = ("录制文件", "Recordings"),
        ["recs_open_dir"] = ("打开目录", "Open Folder"),
        ["recs_delete"] = ("删除", "Delete"),
        ["recs_dir_text"] = ("目录: {0}", "Dir: {0}"),
        ["recs_delete_confirm"] = ("确定永久删除录制文件 {0}？", "Permanently delete recording {0}?"),
        ["recs_delete_failed"] = ("删除失败: {0}", "Delete failed: {0}"),
        ["recs_confirm"] = ("确认删除", "Confirm Delete"),
        ["recs_alert"] = ("提示", "Notice"),

        // 第二阶段：端口段体检 / 父进程链 / 进程树 / 拓扑导出图片
        ["view_flat_list"] = ("列表", "List"),
        ["view_proc_tree"] = ("进程树", "Process Tree"),
        ["tree_expand_all"] = ("展开全部", "Expand All"),
        ["tree_collapse_all"] = ("折叠全部", "Collapse All"),
        ["col_listening_ports"] = ("监听端口", "Listening Ports"),
        ["col_external_count"] = ("外网", "External"),

        ["detective_range_watermark"] = ("单端口 / 端口段 / 列表，如 8080、8000-8020、3000,5173,6379", "Port / range / list, e.g. 8080, 8000-8020, 3000,5173"),
        ["detective_dev_check"] = ("常用开发端口体检", "Dev Ports Check"),
        ["detective_range_summary"] = ("已检查 {0} 个端口 · 空闲 {1} · 占用 {2} · 系统保留 {3} · TIME_WAIT {4}", "Checked {0} ports · Free {1} · Busy {2} · Reserved {3} · TIME_WAIT {4}"),
        ["detective_range_limit"] = ("单次端口段体检最多支持 256 个端口，请缩小范围。", "Batch check supports up to 256 ports at once; please narrow the range."),
        ["detective_parent_chain"] = ("父进程链: {0}", "Parent chain: {0}"),
        ["detective_status_free"] = ("空闲", "Available"),
        ["detective_status_busy"] = ("占用", "In Use"),
        ["detective_status_reserved"] = ("系统保留", "Reserved"),
        ["detective_status_timewait"] = ("TIME_WAIT", "TIME_WAIT"),
        ["detective_col_status"] = ("诊断状态", "Status"),
        ["detective_col_detail"] = ("详情 / 占用者", "Detail / Owner"),
        ["detective_click_row_hint"] = ("双击或点击行查看该端口完整诊断", "Click a row to inspect full port details"),

        ["topo_export"] = ("导出图片", "Export"),
        ["topo_export_png"] = ("导出 PNG (2x 高清)", "Export PNG (2x HD)"),
        ["topo_export_svg"] = ("导出 SVG (矢量)", "Export SVG (Vector)"),
        ["topo_export_ok"] = ("已导出拓扑图：{0}", "Exported topology: {0}"),
        ["topo_export_failed"] = ("导出失败: {0}", "Export failed: {0}"),
        ["dialog_export_png"] = ("导出拓扑 PNG 图片", "Export Topology PNG"),
        ["dialog_export_svg"] = ("导出拓扑 SVG 矢量图", "Export Topology SVG"),
        ["dialog_png"] = ("PNG 图片", "PNG Image"),
        ["dialog_svg"] = ("SVG 矢量图", "SVG Vector"),
    };

    public string Get(string key) => S.TryGetValue(key, out var v) ? (IsEn ? v.En : v.Zh) : key;

    // ---- 绑定属性 ----
    public string MainTitle => Get("main_title");
    public string TabPorts => Get("tab_ports");
    public string TabTopology => Get("tab_topology");
    public string TabDetective => Get("tab_detective");
    public string TabReplay => Get("tab_replay");
    public string TabStats => Get("tab_stats");
    public string TabRecordings => Get("tab_recordings");

    public string PortList => Get("port_list");
    public string SearchWatermark => Get("search_watermark");
    public string OnlyListening => Get("only_listening");
    public string FilterAll => Get("filter_all");
    public string FilterTcp => Get("filter_tcp");
    public string FilterUdp => Get("filter_udp");
    public string FilterExternal => Get("filter_external");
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
    public string ThemeDark => Get("theme_dark");
    public string ThemeLight => Get("theme_light");
    public string MinimizeTray => Get("minimize_tray");
    public string MinimizeTrayTip => Get("minimize_tray_tip");

    public string KpiConnections => Get("kpi_connections");
    public string KpiListeners => Get("kpi_listeners");
    public string KpiExternal => Get("kpi_external");
    public string KpiRate => Get("kpi_rate");

    public string CtxDetective => Get("ctx_detective");
    public string CtxLocateTopo => Get("ctx_locate_topo");
    public string CtxCopyAddr => Get("ctx_copy_addr");
    public string CtxCopyCmd => Get("ctx_copy_cmd");
    public string CtxOpenFolder => Get("ctx_open_folder");
    public string CtxKillProc => Get("ctx_kill_proc");

    public string KillTitle => Get("kill_title");
    public string KillConfirmBtn => Get("kill_confirm_btn");
    public string KillCancelBtn => Get("kill_cancel_btn");
    public string KillTreeOption => Get("kill_tree_option");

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
    public string SettingsTheme => Get("settings_theme");
    public string SettingsTray => Get("settings_tray");
    public string SettingsLayout => Get("settings_layout");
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
    public string TopoSearch => Get("topo_search");
    public string TopoFit => Get("topo_fit");
    public string TopoInspectorTitle => Get("topo_inspector_title");
    public string TopoInspectorEmpty => Get("topo_inspector_empty");
    public string TopoInspectorWeight => Get("topo_inspector_weight");
    public string TopoInspectorGroup => Get("topo_inspector_group");
    public string TopoInspectorClose => Get("topo_inspector_close");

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
    public string StatsStateDist => Get("stats_state_dist");
    public string StatsTopProcs => Get("stats_top_procs");
    public string StatsTrend => Get("stats_trend");

    public string RecsTitle => Get("recs_title");
    public string RecsOpenDir => Get("recs_open_dir");
    public string RecsDelete => Get("recs_delete");
    public string RecsDirText => Get("recs_dir_text");
    public string RecsDeleteConfirm => Get("recs_delete_confirm");
    public string RecsDeleteFailed => Get("recs_delete_failed");
    public string RecsConfirm => Get("recs_confirm");
    public string RecsAlert => Get("recs_alert");

    // Phase 2 bindings
    public string ViewFlatList => Get("view_flat_list");
    public string ViewProcTree => Get("view_proc_tree");
    public string TreeExpandAll => Get("tree_expand_all");
    public string TreeCollapseAll => Get("tree_collapse_all");
    public string ColListeningPorts => Get("col_listening_ports");
    public string ColExternalCount => Get("col_external_count");

    public string DetectiveRangeWatermark => Get("detective_range_watermark");
    public string DetectiveDevCheck => Get("detective_dev_check");
    public string DetectiveColStatus => Get("detective_col_status");
    public string DetectiveColDetail => Get("detective_col_detail");
    public string DetectiveClickRowHint => Get("detective_click_row_hint");

    public string TopoExport => Get("topo_export");
    public string TopoExportPng => Get("topo_export_png");
    public string TopoExportSvg => Get("topo_export_svg");
}
