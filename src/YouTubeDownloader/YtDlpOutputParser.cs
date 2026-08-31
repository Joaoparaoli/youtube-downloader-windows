using System.Globalization;
using System.Text.RegularExpressions;

namespace YouTubeDownloader;

internal static partial class YtDlpOutputParser
{
    [GeneratedRegex(@"\[download\]\s+(\d+(?:\.\d+)?)%")]
    private static partial Regex PercentRegex();

    public static DownloadProgress Parse(string line)
    {
        var match = PercentRegex().Match(line);
        var percent = match.Success
            ? (int?)Math.Clamp((int)double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), 0, 100)
            : null;

        return new(percent, line);
    }
}
