namespace YouTubeDownloader;

internal sealed record AppPaths(
    string Root,
    string Video,
    string Audio,
    string YtDlp,
    string FfmpegDirectory,
    string Ffprobe,
    string Deno)
{
    public static AppPaths Create(string documentsPath, string appDirectory)
    {
        var root = Path.Combine(documentsPath, "YouTube Downloader");
        var video = Directory.CreateDirectory(Path.Combine(root, "Vídeos")).FullName;
        var audio = Directory.CreateDirectory(Path.Combine(root, "Áudios")).FullName;
        var tools = Path.Combine(appDirectory, "tools");
        var ffmpeg = Path.Combine(tools, "ffmpeg");
        return new(
            root,
            video,
            audio,
            Path.Combine(tools, "yt-dlp.exe"),
            ffmpeg,
            Path.Combine(ffmpeg, "ffprobe.exe"),
            Path.Combine(tools, "deno", "deno.exe"));
    }
}
