using Xunit;

namespace YouTubeDownloader.Tests;

public class YtDlpArgumentsTests
{
    [Fact]
    public void Build_video_requests_best_mp4_and_no_playlist()
    {
        var p = new AppPaths("R", "V", "A", "Y", "F", "P", "D");
        var args = YtDlpArguments.Build(DownloadMode.Video, "https://youtu.be/x", p);

        Assert.Equal(
        [
            "--ignore-config",
            "--no-plugin-dirs",
            "--no-js-runtimes",
            "--js-runtimes", "deno:D",
            "--newline",
            "--no-playlist",
            "--ffmpeg-location", "F",
            "-o", Path.Combine("V", "%(title)s [%(id)s].%(ext)s"),
            "-f", "bv*+ba/b",
            "--merge-output-format", "mp4",
            "https://youtu.be/x"
        ], args);
    }

    [Fact]
    public void Build_audio_requests_high_quality_mp3()
    {
        var p = new AppPaths("R", "V", "A", "Y", "F", "P", "D");
        var args = YtDlpArguments.Build(DownloadMode.Audio, "https://youtu.be/x", p);

        Assert.Equal(
        [
            "--ignore-config",
            "--no-plugin-dirs",
            "--no-js-runtimes",
            "--js-runtimes", "deno:D",
            "--newline",
            "--no-playlist",
            "--ffmpeg-location", "F",
            "-o", Path.Combine("A", "%(title)s [%(id)s].%(ext)s"),
            "-x",
            "--audio-format", "mp3",
            "--audio-quality", "0",
            "https://youtu.be/x"
        ], args);
    }
}
