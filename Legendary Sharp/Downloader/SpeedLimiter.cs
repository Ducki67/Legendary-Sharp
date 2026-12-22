namespace Legendary_Sharp.Downloader;

internal sealed class SpeedLimiter
{
    private const double Mebibyte = 1024d * 1024d;
    private const double BurstSeconds = 0.1d;

    private readonly Lock _gate = new();

    private double _bytesPerSecond;
    private long _next;

    public double MiBPerSecond
    {
        get => Volatile.Read(ref _bytesPerSecond) / Mebibyte;
        set
        {
            lock (_gate)
            {
                var bytes = Math.Max(0d, value) * Mebibyte;
                if (bytes.Equals(_bytesPerSecond)) return;

                Volatile.Write(ref _bytesPerSecond, bytes);
                _next = TimeProvider.System.GetTimestamp();
            }
        }
    }

    public bool IsOn => Volatile.Read(ref _bytesPerSecond) > 0d;

    public int WorkerCap => IsOn ? Math.Max(1, (int)Math.Ceiling(MiBPerSecond * 1.5d)) : int.MaxValue;

    public Task TakeAsync(int bytes, CancellationToken cancellation)
    {
        var wait = Reserve(bytes);
        return wait > TimeSpan.Zero ? Task.Delay(wait, cancellation) : Task.CompletedTask;
    }

    private TimeSpan Reserve(int bytes)
    {
        lock (_gate)
        {
            if (_bytesPerSecond <= 0d) return TimeSpan.Zero;

            var frequency = TimeProvider.System.TimestampFrequency;
            var now = TimeProvider.System.GetTimestamp();

            _next = Math.Max(_next, now - (long)(BurstSeconds * frequency));
            _next += (long)(bytes / _bytesPerSecond * frequency);
            return TimeSpan.FromSeconds((double)(_next - now) / frequency);
        }
    }
}
