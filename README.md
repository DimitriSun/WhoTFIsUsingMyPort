# whoTFisusingmyport

Windows 端口可视化工具：一眼看清"这个端口是谁在用、谁在和谁通信"。

- 原生桌面应用（.NET 8 + Avalonia），单 exe，无浏览器依赖，极简/PE 环境可用
- 每次启动提权（UAC），可显示 SYSTEM 进程的完整路径/命令行
- 列表页 / 端口侦探 / 流式录制 / 回放（时间轴+拓扑）/ 统计（LiveCharts2）/ 导出
- 详细方案：[docs/PLAN.md](docs/PLAN.md) · Linux 调研：[docs/LINUX.md](docs/LINUX.md)

## 功能

| 功能 | 说明 |
|---|---|
| 端口列表 | 端口/PID/进程名/路径/状态/地址；只看监听、搜索过滤、1s 自动刷新 |
| 端口侦探 | 输入端口 → 监听者+进程+路径+命令行+服务+保留段+TIME_WAIT |
| 录制 | 流式 JSONL（中断可读）、30s 关键帧、默认存 `recordings\` |
| 回放 | 时间轴拖拽/播放/变速、拓扑箭头图（四维聚合+折叠系统）、连接表时间切片 |
| 拓扑快照 | 当前状态一键渲染箭头图 |
| 统计 | 实时/录制：状态分布饼图、TOP 进程、连接趋势（LiveCharts2） |
| 导出 | 事件 CSV / 结构化 JSON / 连接表 CSV |
| 无头模式 | `--headless record/snapshot`（Server Core/脚本可用） |

## 构建与发布

```powershell
# 构建（自动拉起本地 NuGet 镜像源；本机 Schannel 故障故 NuGet 走 HTTP 镜像）
powershell -ExecutionPolicy Bypass -File tools\build.ps1

# 发布自包含单文件 exe（dist\WhoTFIsUsingMyPort.exe，~90MB）
powershell -ExecutionPolicy Bypass -File tools\publish.ps1
```

## 运行

```powershell
# GUI（触发 UAC 提权）
.\dist\WhoTFIsUsingMyPort.exe

# 无头模式
.\dist\WhoTFIsUsingMyPort.exe --headless record 60
.\dist\WhoTFIsUsingMyPort.exe --headless snapshot out.json
```

## 目录结构

```
src/
  Whotfisusingmyport.Core/   采集层(IPortDataSource) + 录制/回放/拓扑/导出
  Whotfisusingmyport.App/    Avalonia 界面（列表/侦探/回放/统计/文件管理）
  Whotfisusingmyport.Probe/  无 GUI 验证工具（record/topology/端口侦探）
tools/
  build.ps1 / publish.ps1 / mirror_feed.py / make-icon.ps1
dist/                        发布产物
docs/                        PLAN.md 方案 · LINUX.md Linux 调研
```
