namespace YouTubeDownloader;

internal sealed class ApplicationExitCoordinator(
    Func<bool> isDownloadActive,
    Func<Task> cancelDownloadAsync)
{
    public async Task<bool> TryPrepareExitAsync(Func<bool> confirmCancellation)
    {
        if (!isDownloadActive())
        {
            return true;
        }

        if (!confirmCancellation())
        {
            return false;
        }

        await cancelDownloadAsync();
        return true;
    }
}
