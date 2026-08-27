# Linux 二期采集层调研（M5 产出）

目标：Windows 一期完成后，Linux 上复用同一套 UI/录制/回放，仅替换采集层。
代码侧抽象已就位：`PortCollector` 实现 `IPortDataSource`（`Core/PortCollector.cs`），
Linux 提供 `LinuxPortDataSource : IPortDataSource` 即可。

## 数据源对照

| 能力 | Windows 一期实现 | Linux 二期方案 |
|---|---|---|
| TCP/UDP 连接表 + PID | IP Helper API `GetExtendedTcpTable/UdpTable` | `ss -tulnp`（root 或 `CAP_NET_ADMIN`）或直接读 `/proc/net/tcp{,6}`、`/proc/net/udp{,6}`（无 PID） |
| PID 归属 | 表中自带 OwningPid | netlink sock_diag（推荐，`ss` 同款）或 inode→/proc/*/fd 扫描（慢） |
| 进程路径/命令行 | WMI Win32_Process + Process.MainModule | `/proc/<pid>/exe`（readlink）、`/proc/<pid>/cmdline`（NUL 分隔） |
| 进程名 | Process.ProcessName | `/proc/<pid>/comm` |
| 启动时间 | Process.StartTime | `/proc/<pid>/stat` 第 22 字段（boot 时间偏移） |
| 服务名映射 | WMI Win32_Service | 无直接等价（systemd 服务与 socket 无 PID 强绑定）；可用 `/etc/services` 端口→服务名 |
| 保留端口段 | netsh excludedportrange | 无此概念；临时端口范围读 `/proc/sys/net/ipv4/ip_local_port_range` |

## 关键差异与难点

1. **权限模型**：`/proc/net/tcp` 人人可读，但**其他用户的 socket 的 PID 归属需要 root**（netlink sock_diag 限制）。
   Linux 版同样需要提权（`sudo`）才完整——与 Windows 的"每次启动提权"对齐。
2. **无 netstat 依赖**：`.NET` 直接读 `/proc/net/*`（文本格式，`File.ReadLines` 即可，无需 P/Invoke）；
   解析 hex 地址/端口：`0100007F:1F90` → 127.0.0.1:8080（小端反转）。
3. **sock_diag**：`ss` 依赖 netlink；C# 里可 P/Invoke libc `socket(AF_NETLINK)`，或退化为 inode 扫描。
   建议一期 Linux 直接 `ss -tulnp` 解析（简单可靠），二期再上 netlink。
4. **IPv6**：`/proc/net/tcp6` 地址为 32 位 hex 组，需按 16 字节反转。
5. **容器/PID namespace**：容器内看到的 PID 是 namespace 内的——与 Windows 语义不同，文档注明即可。
6. **Avalonia on Linux**：需要 `webkit2gtk` 之外的 Skia 路径（Avalonia 用 Skia 渲染，不需要 webkit）；
   依赖 `libSkiaSharp` + X11/Wayland。Server 无 GUI 时用 `--headless` 模式。

## 无头模式（Server Core / 无 GUI 服务器）

M5 已实现 `--headless`：

```
WhoTFIsUsingMyPort.exe --headless record 60 C:\recordings   # 录 60 秒
WhoTFIsUsingMyPort.exe --headless snapshot out.json          # 一次快照
```

Server Core 场景：计划任务/脚本调用 headless 录制，回放到有桌面的机器用 GUI 打开文件即可。

## 落地顺序（二期）

1. `LinuxPortDataSource`：读 `/proc/net/*` + `/proc/<pid>/*`，实现 `IPortDataSource`
2. 进程路径/命令行解析（readlink/comm/cmdline）
3. 权限：检测非 root 时提示降级（同 Windows 的"路径不可用"）
4. 拓扑/回放/统计 UI 无需改动（数据模型一致）
5. 打包：`dotnet publish -r linux-x64 --self-contained`（Avalonia 原生支持）
