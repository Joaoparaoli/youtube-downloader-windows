using Xunit;

namespace YouTubeDownloader.Tests;

public sealed class StartupBehaviorTests
{
    [Theory]
    [InlineData("--background", true)]
    [InlineData("--BACKGROUND", true)]
    [InlineData("", false)]
    [InlineData("--other", false)]
    public void ShouldStartHidden_recognizes_only_background_switch(string argument, bool expected)
    {
        var arguments = string.IsNullOrEmpty(argument) ? [] : new[] { argument };

        Assert.Equal(expected, StartupBehavior.ShouldStartHidden(arguments));
    }
}
