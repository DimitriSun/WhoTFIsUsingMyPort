using System.Text.Json;
using Whotfisusingmyport.Core;
using Whotfisusingmyport.Core.Recording;

namespace Whotfisusingmyport.App;

/// <summary>
/// 无头模式（--headless）：无 GUI 运行，供 Server Core / 自动化 / 脚本使用。
/// 用法:
///   WhoTFIsUsingMyPort.exe --headless record <秒数> [目录]
///   WhoTFIsUsingMyPort.exe --headless snapshot [输出json路径]
/// </summary>
internal static class Headless
{
    public static void Run(string[] args)
    {
        try
        {
            if (args.Length >= 1 && args[0] == "record")
            {
                int seconds = args.Length >= 2 ? int.Parse(args[1]) : 30;
                string dir = args.Length >= 3 ? args[2] : Path.Combine(AppContext.BaseDirectory, "recordings");
                var rec = new Recorder();
                rec.Start(new RecorderOptions { Directory = dir, Interval = TimeSpan.FromSeconds(1) });
                Console.WriteLine($"[headless] recording {seconds}s -> {rec.CurrentFilePath}");
                Thread.Sleep(seconds * 1000);
                rec.Stop();
                Console.WriteLine($"[headless] done: connects={rec.Counter.TotalConnects} closes={rec.Counter.TotalCloses} file={rec.CurrentFilePath}");
            }
            else if (args.Length >= 1 && args[0] == "snapshot")
            {
                var snap = new PortCollector().Capture();
                var json = JsonSerializer.Serialize(new
                {
                    at = snap.CapturedAt,
                    connections = snap.Connections.Count,
                    listeners = snap.Listeners.Count,
                    processes = snap.Processes.Count,
                    missingPaths = snap.Processes.Values.Count(p => p.Path is null),
                });
                Console.WriteLine($"[headless] snapshot: {json}");
                if (args.Length >= 2)
                    File.WriteAllText(args[1], json + Environment.NewLine);
            }
            else
            {
                Console.WriteLine("[headless] usage:");
                Console.WriteLine("  --headless record <秒数> [录制目录]");
                Console.WriteLine("  --headless snapshot [输出json路径]");
                Environment.ExitCode = 2;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[headless] error: {ex.Message}");
            Environment.ExitCode = 1;
        }
    }
}
