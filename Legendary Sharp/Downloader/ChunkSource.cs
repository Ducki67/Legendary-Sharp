using System.Buffers;
using System.Net;
using System.Net.NetworkInformation;
using Legendary_Sharp.Downloader.Manifest;

namespace Legendary_Sharp.Downloader;

internal enum ChunkPresence
{
    Present,
    Gone,
    Unreachable
}

internal sealed class ChunkSource : IDisposable
{
    private const string CloudFolder = "/CloudDir";
    private const string ContentFolder = "/Content";

    private static readonly TimeSpan LongestBackoff = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ReachTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

    private readonly HttpClient _client;
    private readonly string[] _mirrors;
    private readonly string[] _contentMirrors;
    private readonly int _attempts;
    private readonly TimeSpan _stallTimeout;
    private readonly SpeedLimiter? _limiter;

    private readonly CancellationTokenSource _closing = new();
    private readonly Lock _reconnectGate = new();

    private long _transferred;
    private int _cursor;
    private int _offline;
    private Task? _reconnect;

    public ChunkSource(IReadOnlyList<string> mirrors, int connections, TimeSpan stallTimeout, int attempts = 10,
        SpeedLimiter? limiter = null)
    {
        if (mirrors.Count == 0) throw new ArgumentException("At least one mirror is required.", nameof(mirrors));

        _mirrors = [.. mirrors.Select(mirror => mirror.TrimEnd('/'))];
        _contentMirrors = [.. _mirrors.Select(ContentMirror)];
        _attempts = Math.Max(_mirrors.Length, attempts);
        _stallTimeout = stallTimeout;
        _limiter = limiter;

        var handler = new SocketsHttpHandler
        {
            MaxConnectionsPerServer = Math.Max(8, connections * 2),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
            AutomaticDecompression = DecompressionMethods.None,
            EnableMultipleHttp2Connections = true,
            ConnectTimeout = TimeSpan.FromSeconds(15)
        };

        _client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("LegendarySharp/1.0");
    }

    public long Transferred => Interlocked.Read(ref _transferred);

    public bool IsOffline => Volatile.Read(ref _offline) == 1;

    public async Task<byte[]> FetchAsync(ChunkInfo chunk, BuildManifest manifest, CancellationToken cancellation)
    {
        var path = chunk.BuildPath(manifest.FeatureLevel);
        var mirrors = Mirrors(manifest);
        var gone = new bool[mirrors.Length];
        var start = (int)((uint)Interlocked.Increment(ref _cursor) % (uint)mirrors.Length);
        var failures = 0;
        Exception? last = null;

        for (var attempt = 0; attempt < _attempts; attempt++)
        {
            if (Array.TrueForAll(gone, value => value)) break;

            var index = (start + attempt) % mirrors.Length;
            if (gone[index]) continue;

            try
            {
                var payload = await GetAsync($"{mirrors[index]}/{path}", cancellation).ConfigureAwait(false);
                var data = ChunkFile.Unpack(payload, chunk, verify: true);
                Interlocked.Add(ref _transferred, payload.Length);
                return data;
            }
            catch (HttpRequestException error) when (IsGone(error.StatusCode))
            {
                gone[index] = true;
                last = error;
            }
            catch (Exception error) when (!cancellation.IsCancellationRequested)
            {
                last = error;

                if ((IsConnectionError(error) || failures >= 2) &&
                    !await ReachableAsync(mirrors, cancellation).ConfigureAwait(false))
                {
                    await WaitForInternetAsync(mirrors, cancellation).ConfigureAwait(false);
                    failures = 0;
                    attempt--;
                    continue;
                }

                await Task.Delay(Backoff(failures++), cancellation).ConfigureAwait(false);
            }
        }

        if (Array.TrueForAll(gone, value => value))
            throw new ChunkMissingException($"Epic no longer hosts {path}.");

        throw new ChunkDownloadException(
            $"Could not download a chunk after {_attempts} tries, the last error was: {last?.Message}", last);
    }

    public async Task<byte[]> GetAsync(string url, CancellationToken cancellation)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        stall.CancelAfter(_stallTimeout);

        try
        {
            using var response = await _client
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token)
                .ConfigureAwait(false);

            response.EnsureSuccessStatusCode();

            var length = response.Content.Headers.ContentLength;
            await using var body = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
            using var target = length is > 0 and < int.MaxValue
                ? new MemoryStream((int)length.Value)
                : new MemoryStream();

            var buffer = ArrayPool<byte>.Shared.Rent(1 << 16);

            try
            {
                int read;
                while ((read = await body.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0)
                {
                    target.Write(buffer, 0, read);

                    if (_limiter is { IsOn: true })
                    {
                        stall.CancelAfter(Timeout.InfiniteTimeSpan);
                        await _limiter.TakeAsync(read, cancellation).ConfigureAwait(false);
                    }

                    stall.CancelAfter(_stallTimeout);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            if (length is { } expected && target.Length != expected)
                throw new IOException($"{Host(url)} closed the connection after {target.Length} of {expected} bytes.");

            return target.Length == target.Capacity ? target.GetBuffer() : target.ToArray();
        }
        catch (OperationCanceledException error) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"{Host(url)} stopped responding for {_stallTimeout.TotalSeconds:0} seconds.", error);
        }
    }

    public async Task<ChunkPresence> ProbeAsync(ChunkInfo chunk, BuildManifest manifest, CancellationToken cancellation)
    {
        var path = chunk.BuildPath(manifest.FeatureLevel);
        var mirrors = Mirrors(manifest);
        var start = (int)((uint)Interlocked.Increment(ref _cursor) % (uint)mirrors.Length);
        var answered = false;

        for (var turn = 0; turn < mirrors.Length; turn++)
        {
            var mirror = mirrors[(start + turn) % mirrors.Length];
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            stall.CancelAfter(_stallTimeout);

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Head, $"{mirror}/{path}");
                using var response = await _client
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token)
                    .ConfigureAwait(false);

                if (response.IsSuccessStatusCode) return ChunkPresence.Present;
                if (IsGone(response.StatusCode)) answered = true;
            }
            catch (Exception error) when (!cancellation.IsCancellationRequested &&
                                          error is HttpRequestException or OperationCanceledException or IOException)
            {
            }
        }

        return answered ? ChunkPresence.Gone : ChunkPresence.Unreachable;
    }

    private Task WaitForInternetAsync(string[] mirrors, CancellationToken cancellation)
    {
        Task reconnect;

        lock (_reconnectGate)
        {
            if (_reconnect is null || _reconnect.IsCompleted) _reconnect = Task.Run(() => ReconnectAsync(mirrors));
            reconnect = _reconnect;
        }

        return reconnect.WaitAsync(cancellation);
    }

    private async Task ReconnectAsync(string[] mirrors)
    {
        Volatile.Write(ref _offline, 1);

        try
        {
            while (!await ReachableAsync(mirrors, _closing.Token).ConfigureAwait(false))
                await Task.Delay(ReconnectDelay, _closing.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            Volatile.Write(ref _offline, 0);
        }
    }

    private async Task<bool> ReachableAsync(string[] mirrors, CancellationToken cancellation)
    {
        if (!NetworkInterface.GetIsNetworkAvailable()) return false;

        foreach (var mirror in mirrors)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(ReachTimeout);

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Head, mirror + "/");
                using var response = await _client
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                    .ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException)
            {
            }
        }

        return false;
    }

    private static bool IsConnectionError(Exception error) =>
        error is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError };

    private string[] Mirrors(BuildManifest manifest) => manifest.IsContentBuild ? _contentMirrors : _mirrors;

    private static string ContentMirror(string mirror) =>
        mirror.EndsWith(CloudFolder, StringComparison.OrdinalIgnoreCase)
            ? mirror[..^CloudFolder.Length] + ContentFolder + CloudFolder
            : mirror;

    private static TimeSpan Backoff(int failures)
    {
        var delay = TimeSpan.FromMilliseconds(500 * Math.Pow(2, Math.Min(failures, 5)));
        return delay < LongestBackoff ? delay : LongestBackoff;
    }

    private static string Host(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;

    private static bool IsGone(HttpStatusCode? status) =>
        status is HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.Gone;

    public void Dispose()
    {
        _closing.Cancel();
        _client.Dispose();
        _closing.Dispose();
    }
}

internal class ChunkDownloadException(string message, Exception? inner = null) : Exception(message, inner);

internal sealed class ChunkMissingException(string message) : ChunkDownloadException(message);
