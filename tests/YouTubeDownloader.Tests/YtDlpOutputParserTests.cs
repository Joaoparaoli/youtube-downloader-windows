using Xunit;

namespace YouTubeDownloader.Tests;

public class YtDlpOutputParserTests
{
    [Theory]
    [InlineData("[download]  42.5% of 10.00MiB", 42)]
    [InlineData("[Merger] Merging formats", null)]
    public void Parse_returns_percent_when_available(string line, int? percent)
    {
        var result = YtDlpOutputParser.Parse(line);

        Assert.Equal(percent, result.Percent);
        Assert.Equal(line, result.Status);
    }
}
