using Xunit;

namespace YouTubeDownloader.Tests;

public class UrlValidatorTests
{
    [Theory]
    [InlineData("https://youtu.be/abc", true)]
    [InlineData("http://youtube.com/watch?v=abc", true)]
    [InlineData("", false)]
    [InlineData("youtube.com/watch?v=abc", false)]
    [InlineData("file:///C:/temp/a", false)]
    public void IsValidHttpUrl_accepts_only_absolute_http_urls(string value, bool expected)
        => Assert.Equal(expected, UrlValidator.IsValidHttpUrl(value));
}
