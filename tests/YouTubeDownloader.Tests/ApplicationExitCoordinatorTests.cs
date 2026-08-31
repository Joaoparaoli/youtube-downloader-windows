using Xunit;

namespace YouTubeDownloader.Tests;

public sealed class ApplicationExitCoordinatorTests
{
    [Fact]
    public async Task TryPrepareExitAsync_keeps_running_download_when_exit_is_declined()
    {
        var cancellationCalls = 0;
        var coordinator = new ApplicationExitCoordinator(
            isDownloadActive: () => true,
            cancelDownloadAsync: () =>
            {
                cancellationCalls++;
                return Task.CompletedTask;
            });

        var canExit = await coordinator.TryPrepareExitAsync(confirmCancellation: () => false);

        Assert.False(canExit);
        Assert.Equal(0, cancellationCalls);
    }

    [Fact]
    public async Task TryPrepareExitAsync_waits_for_download_cancellation_before_allowing_exit()
    {
        var cancellation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = new ApplicationExitCoordinator(
            isDownloadActive: () => true,
            cancelDownloadAsync: () => cancellation.Task);

        var preparation = coordinator.TryPrepareExitAsync(confirmCancellation: () => true);

        Assert.False(preparation.IsCompleted);
        cancellation.SetResult();
        Assert.True(await preparation);
    }

    [Fact]
    public async Task TryPrepareExitAsync_allows_idle_exit_without_confirmation_or_cancellation()
    {
        var confirmationCalls = 0;
        var cancellationCalls = 0;
        var coordinator = new ApplicationExitCoordinator(
            isDownloadActive: () => false,
            cancelDownloadAsync: () =>
            {
                cancellationCalls++;
                return Task.CompletedTask;
            });

        var canExit = await coordinator.TryPrepareExitAsync(() =>
        {
            confirmationCalls++;
            return false;
        });

        Assert.True(canExit);
        Assert.Equal(0, confirmationCalls);
        Assert.Equal(0, cancellationCalls);
    }
}
