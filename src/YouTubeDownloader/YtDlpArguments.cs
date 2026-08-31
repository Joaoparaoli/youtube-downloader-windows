namespace YouTubeDownloader;

internal static class YtDlpArguments
{
    public static IReadOnlyList<string> Build(DownloadMode mode, string url, AppPaths p)
    {
        var output = Path.Combine(
            mode == DownloadMode.Video ? p.Video : p.Audio,
            "%(title)s [%(id)s].%(ext)s");
        var arguments = new List<string>
        {
            "--ignore-config",
            "--no-plugin-dirs",
            "--no-js-runtimes",
            "--js-runtimes",
            $"deno:{p.Deno}",
            "--newline",
            "--no-playlist",
            "--ffmpeg-location",
            p.FfmpegDirectory,
            "-o",
            output
        };

        if (mode == DownloadMode.Video)
        {
            arguments.AddRange(["-f", "bv*+ba/b", "--merge-output-format", "mp4"]);
        }
        else
        {
            arguments.AddRange(["-x", "--audio-format", "mp3", "--audio-quality", "0"]);
        }

        arguments.Add(url);
        return arguments;
    }
}
