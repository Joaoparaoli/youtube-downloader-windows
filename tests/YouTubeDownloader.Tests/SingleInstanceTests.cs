using Xunit;

namespace YouTubeDownloader.Tests;

public sealed class SingleInstanceTests
{
    [Fact]
    public void TryAcquire_rejects_second_owner_with_same_name()
    {
        var name = "Local\\YTDL-" + Guid.NewGuid().ToString("N");

        Assert.True(SingleInstance.TryAcquire(name, out var first));
        Assert.False(SingleInstance.TryAcquire(name, out var second));

        first!.Dispose();
        Assert.Null(second);
    }
}
