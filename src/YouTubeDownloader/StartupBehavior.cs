namespace YouTubeDownloader;

internal static class StartupBehavior
{
    public static bool ShouldStartHidden(IEnumerable<string> arguments) =>
        arguments.Any(argument => string.Equals(argument, "--background", StringComparison.OrdinalIgnoreCase));
}
