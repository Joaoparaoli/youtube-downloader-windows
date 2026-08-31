using Xunit;

namespace YouTubeDownloader.Tests;

public class AppPathsTests
{
    [Fact]
    public void Create_builds_and_creates_expected_directories()
    {
        var docs = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var paths = AppPaths.Create(docs, @"C:\App");
            Assert.Equal(Path.Combine(docs, "YouTube Downloader", "Vídeos"), paths.Video);
            Assert.Equal(Path.Combine(docs, "YouTube Downloader", "Áudios"), paths.Audio);
            Assert.True(Directory.Exists(paths.Video));
            Assert.True(Directory.Exists(paths.Audio));
            Assert.Equal(@"C:\App\tools\yt-dlp.exe", paths.YtDlp);
            Assert.Equal(@"C:\App\tools\ffmpeg\ffprobe.exe", paths.Ffprobe);
            Assert.Equal(@"C:\App\tools\deno\deno.exe", paths.Deno);
        }
        finally { if (Directory.Exists(docs)) Directory.Delete(docs, true); }
    }
}
