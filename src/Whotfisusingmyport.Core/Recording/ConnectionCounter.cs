namespace Whotfisusingmyport.Core.Recording;

/// <summary>
/// 连接计数：新建/关闭累计数、当前连接数、最近 60 秒窗口内的速率。
/// 实时模式与录制模式共用。
/// </summary>
public sealed class ConnectionCounter
{
    private readonly Queue<(DateTime T, int Connects, int Closes)> _ticks = new();

    public int TotalConnects { get; private set; }
    public int TotalCloses { get; private set; }
    public int Current { get; private set; }

    /// <summary>最近 60 秒窗口内新建连接数（即"每分钟新建速率"）。</summary>
    public int ConnectsPerMinute => _ticks.Sum(t => t.Connects);

    /// <summary>最近 60 秒窗口内关闭连接数。</summary>
    public int ClosesPerMinute => _ticks.Sum(t => t.Closes);

    public void Tick(int connects, int closes, int current)
    {
        TotalConnects += connects;
        TotalCloses += closes;
        Current = current;
        var now = DateTime.UtcNow;
        _ticks.Enqueue((now, connects, closes));
        while (_ticks.Count > 0 && (now - _ticks.Peek().T).TotalSeconds > 60)
            _ticks.Dequeue();
    }
}
