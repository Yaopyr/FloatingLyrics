using FloatingLyrics.Core.Updates;

namespace FloatingLyrics.Core.Tests.Updates;

public class UpdateVersionTests
{
    [Theory]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData("V1.2.3", 1, 2, 3)]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData("1.2", 1, 2, 0)]
    [InlineData("1.2.3+abc123", 1, 2, 3)]
    [InlineData("1.2.3.4", 1, 2, 3)]
    [InlineData("v1.2.3-beta.1", 1, 2, 3)]
    public void TryParse_AcceptsTagsAndMetadata(string text, int major, int minor, int patch)
    {
        Assert.True(UpdateVersion.TryParse(text, out var version));
        Assert.Equal(new UpdateVersion(major, minor, patch), version);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("latest")]
    [InlineData("v1")]
    [InlineData("1..2")]
    [InlineData("1.2.3.4.5")]
    [InlineData("-1.2.3")]
    public void TryParse_RejectsInvalidValues(string text)
    {
        Assert.False(UpdateVersion.TryParse(text, out _));
    }

    [Fact]
    public void Compare_OrdersByNumericParts()
    {
        Assert.True(UpdateVersion.TryParse("1.2.0", out var older));
        Assert.True(UpdateVersion.TryParse("1.10.0", out var newer));
        Assert.True(newer.CompareTo(older) > 0);
        Assert.True(older.CompareTo(newer) < 0);
        Assert.Equal(0, older.CompareTo(new UpdateVersion(1, 2, 0)));
    }
}
