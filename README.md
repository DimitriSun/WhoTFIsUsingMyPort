# WhoTFIsUsingMyPort

Windows 端口可视化工作台：一眼看清「这个端口是谁在用、谁拉起了它、谁在和谁通信」。

- **原生轻量**：.NET 8 + Avalonia + SkiaSharp + LiveCharts2，单 exe 无浏览器依赖，极简 / PE 环境可用
- **一体化工作台**：Fiddler 风格顶部导航（无侧边栏），去卡片化的冷色系 **石墨炭灰 × 普鲁士钢蓝**（Material Design 3 + Windows Metro 扁平布局），支持深浅主题一键切换与中英文双语切换
- **完整可见性**：启动 UAC 提权，支持查看 SYSTEM 进程路径、命令行、父进程链与 Windows 服务映射
- **高性能拓扑引擎**：SkiaSharp 直绘 + 后台异步布局 + 视口裁剪 + 路径合批，数百端口流畅缩放、拖拽与探查
- 详细方案与迭代记录：[docs/PLAN.md](docs/PLAN.md) · Linux 调研：[docs/LINUX.md](docs/LINUX.md)

## 核心功能

| 模块 | 说明 |
|---|---|
| **端口总览** | TCP 连接 + UDP 监听全量展示、常见服务端口标签（MySQL/Redis/Postgres/Vite 等）、`全部/TCP/UDP/只看监听/仅外网` 快捷筛选与搜索；右键支持侦探、拓扑定位、复制命令行、打开目录、**带二次确认的结束进程** |
| **进程树视图** | 在端口页一键切换「列表 / 进程树」，基于 `ParentPid` 呈现父子进程层级与监听端口汇总，支持展开/折叠与进程树级终止 |
| **高性能拓扑** | SkiaSharp 交互式画布（滚轮定点缩放、平移、节点拖拽、1-hop 邻域聚焦、进程组折叠/展开、搜索定位、右侧节点检查器）；支持 **泳道分层 / 分组网格 / Barnes-Hut 力导向** 三种布局与五维聚合，支持一键导出 **PNG (2x) / SVG 矢量图** |
| **端口侦探** | 支持**单端口**（监听者、连接、进程、命令行、**父进程链**、服务、IPv4/IPv6 TCP/UDP 系统保留段、TIME_WAIT）与**端口段体检**（如 `8000-8020`、`3000,5173,6379` 及一键「常用开发端口体检」） |
| **录制与托盘** | 流式 JSONL 落盘（500ms flush、中断可读、30s 关键帧），支持**最小化到系统托盘后台持续录制**，托盘菜单实时展示录制状态 |
| **回放分析** | 时间轴拖拽/悬停预览/播放/变速（1x/2x/4x）/事件标记、二分加速状态重建、Skia 拓扑与连接切片联动，支持导出任意时刻 PNG/SVG |
| **统计与导出** | 实时监控（无闪烁增量更新：状态分布环形图、TOP 进程柱状图、连接趋势）+ 录制分析（线性采样趋势/速率 + 进程/端口聚合表）；支持导出事件 CSV、结构化 JSON、实时连接 CSV |
| **无头模式** | `--headless record/snapshot`（Server Core / 脚本自动化可用） |

## 构建与发布

```powershell
# 直接使用本地 .NET 8 SDK 构建（需外网 nuget.org；若走本地镜像请用 tools\build.ps1）
dotnet build WhoTFIsUsingMyPort.sln -c Release

# 使用仓库脚本构建（本地 .dotnet + 本地 HTTP NuGet 镜像）
powershell -ExecutionPolicy Bypass -File tools\build.ps1

# 发布自包含单文件 exe（dist\WhoTFIsUsingMyPort.exe）
powershell -ExecutionPolicy Bypass -File tools\publish.ps1
```

## 运行

```powershell
# GUI（触发 UAC 提权）
.\src\Whotfisusingmyport.App\bin\Release\net8.0\WhoTFIsUsingMyPort.exe

# 无头模式
.\dist\WhoTFIsUsingMyPort.exe --headless record 60
.\dist\WhoTFIsUsingMyPort.exe --headless snapshot out.json
```

## 目录结构

```text
src/
  Whotfisusingmyport.Core/   采集层(IPortDataSource + 进程缓存/终止) + 录制/回放/拓扑/导出
  Whotfisusingmyport.App/    Avalonia 一体化工作台（主题/Skia 拓扑/端口与进程树/侦探/回放/统计/录制）
  Whotfisusingmyport.Probe/  无 GUI 验证工具（采集/录制回放/拓扑/端口侦探）
tools/
  build.ps1 / publish.ps1 / mirror_feed.py / download-sdk.js / make-icon.ps1
dist/                        发布产物
docs/                        PLAN.md 方案与迭代记录 · LINUX.md Linux 调研
```
