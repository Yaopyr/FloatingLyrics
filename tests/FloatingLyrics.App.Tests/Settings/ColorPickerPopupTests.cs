using System.Windows.Media;
using FloatingLyrics.App.Settings.Controls;

namespace FloatingLyrics.App.Tests.Settings;

public class ColorPickerPopupTests
{
    [Fact]
    public void ToOpaque_StripsAlpha()
    {
        var source = Color.FromArgb(0x80, 0x12, 0x34, 0x56);

        Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), ColorPickerPopup.ToOpaque(source));
    }
}
