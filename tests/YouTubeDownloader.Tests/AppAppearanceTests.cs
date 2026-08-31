using System.Drawing;
using Xunit;

namespace YouTubeDownloader.Tests;

public sealed class AppAppearanceTests
{
    [Fact]
    public void Light_theme_uses_accessible_neutral_surfaces_and_red_primary_action()
    {
        Assert.Equal(Color.FromArgb(255, 255, 255), AppAppearance.Surface);
        Assert.Equal(Color.FromArgb(246, 247, 249), AppAppearance.Background);
        Assert.Equal(Color.FromArgb(224, 0, 0), AppAppearance.PrimaryRed);
        Assert.Equal(Color.White, AppAppearance.OnPrimary);
        Assert.Equal(Color.FromArgb(31, 35, 40), AppAppearance.TextPrimary);
    }
}
