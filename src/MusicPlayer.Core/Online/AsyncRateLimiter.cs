namespace MusicPlayer.Core.Online;

/// <summary>串行限速器：保证两次请求间隔 >= interval（在线接口负责使用策略）。</summary>
public sealed class AsyncRateLimiter(TimeSpan interval)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _last = DateTime.MinValue;

    public async Task WaitAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var elapsed = DateTime.UtcNow - _last;
            if (elapsed < interval)
            {
                await Task.Delay(interval - elapsed, ct);
            }
            _last = DateTime.UtcNow;
        }
        finally
        {
            _gate.Release();
        }
    }
}
