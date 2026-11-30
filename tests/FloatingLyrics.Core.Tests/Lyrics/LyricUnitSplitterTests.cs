namespace FloatingLyrics.Core.Lyrics;

public class LyricUnitSplitterTests
{
    [Fact]
    public void Split_CjkPerChar_SplitsPunctuation_AndMarksSpaces()
    {
        var units = LyricUnitSplitter.Split("你好，world!");
        Assert.Equal(new[] { "你", "好", "，", "world", "!" }, units.Select(u => u.Text));
        Assert.Equal(new[] { false, false, false, true, false }, units.Select(u => u.SpaceBefore));
    }

    [Fact]
    public void Split_LatinWords_Accumulate_AndKeepSpaces()
    {
        var units = LyricUnitSplitter.Split("don't stop now");
        Assert.Equal(new[] { "don't", "stop", "now" }, units.Select(u => u.Text));
        Assert.Equal(new[] { false, true, true }, units.Select(u => u.SpaceBefore));
    }

    [Fact]
    public void Split_ApostropheAndHyphen_StayInsideWords()
    {
        var units = LyricUnitSplitter.Split("don't x-ray");
        Assert.Equal(new[] { "don't", "x-ray" }, units.Select(u => u.Text));
        Assert.Equal(new[] { false, true }, units.Select(u => u.SpaceBefore));
    }

    [Fact]
    public void Split_ConsecutivePunctuation_EachBecomesAUnit()
    {
        var units = LyricUnitSplitter.Split("wow... really?!");
        Assert.Equal(
            new[] { "wow", ".", ".", ".", "really", "?", "!" },
            units.Select(u => u.Text));
        Assert.Equal(
            new[] { false, false, false, false, true, false, false },
            units.Select(u => u.SpaceBefore));
    }

    [Fact]
    public void Split_CjkQuotes_AreStandaloneUnits()
    {
        var units = LyricUnitSplitter.Split("「你好」");
        Assert.Equal(new[] { "「", "你", "好", "」" }, units.Select(u => u.Text));
        Assert.All(units, unit => Assert.False(unit.SpaceBefore));
    }

    [Fact]
    public void Split_LeadingPunctuation_IsStandalone_AndEmojiIsSeparate()
    {
        var units = LyricUnitSplitter.Split("，你好😀");
        Assert.Equal(new[] { "，", "你", "好", "😀" }, units.Select(u => u.Text));
        Assert.All(units, unit => Assert.False(unit.SpaceBefore));
    }

    [Fact]
    public void Split_BlankText_ReturnsEmpty()
    {
        Assert.Empty(LyricUnitSplitter.Split(string.Empty));
        Assert.Empty(LyricUnitSplitter.Split("   "));
    }
}
