namespace Legendary_Sharp.Downloader;

internal readonly record struct DownloadProgress(
    long DownloadedBytes,
    long TotalDownloadBytes,
    long WrittenBytes,
    long TotalWriteBytes,
    int FilesDone,
    int FilesTotal,
    int ChunksDone,
    int ChunksTotal,
    int ActiveWorkers,
    int CachedChunks,
    double BytesPerSecond,
    double WriteBytesPerSecond,
    TimeSpan Elapsed,
    TimeSpan Eta,
    string CurrentFile,
    int WorkerLimit = 0,
    string Easing = "",
    double SpeedLimit = 0d,
    string Step = "")
{
    public const long WorkPerFile = 256L << 10;

    public long WorkDone => Work(WrittenBytes, FilesDone);

    public long WorkTotal => Work(TotalWriteBytes, FilesTotal);

    public bool IsChecking => Step.Length > 0;

    public bool IsWriting => !IsChecking && TotalDownloadBytes > 0 && DownloadedBytes >= TotalDownloadBytes && FilesDone < FilesTotal;

    public double Fraction =>
        Share(DownloadedBytes, TotalDownloadBytes, WrittenBytes, TotalWriteBytes, FilesDone, FilesTotal);

    public static double Share(long downloaded, long totalDownload, long written, long totalWrite, int files, int totalFiles)
    {
        var work = Work(totalWrite, totalFiles);
        var network = totalDownload > 0 ? (double)downloaded / totalDownload : 1d;
        var disk = work > 0 ? (double)Work(written, files) / work : 1d;
        return Math.Clamp(Math.Min(network, disk), 0d, 1d);
    }

    private static long Work(long bytes, int files) => bytes + files * WorkPerFile;

    public string Activity => IsChecking ? Step : IsWriting ? "writing files" : "downloading";
}
