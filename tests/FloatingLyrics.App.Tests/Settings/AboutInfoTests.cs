using FloatingLyrics.App.Settings;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// The about block's source of truth. The strings are the ones from design doc
/// section 7, item 62; the config path is the per-user folder that the
/// "open config directory" action opens.
/// </summary>
public class AboutInfoTests
{
    [Fact]
    public void Version_IsNotEmpty()
    {
        Assert.False(string.IsNullOrWhiteSpace(AboutInfo.Version()));
    }

    [Fact]
    public void ConfigPath_EndsWithTheApplicationFolder()
    {
        Assert.EndsWith("FloatingLyrics", AboutInfo.ConfigPath());
    }

    [Fact]
    public void ConfigFile_EndsWithTheConfigurationFileName()
    {
        Assert.EndsWith("config.json", AboutInfo.ConfigFile());
    }

    [Fact]
    public void TechStack_MatchesTheDesign()
    {
        Assert.Equal(".NET 10 · WPF · SMTC", AboutInfo.TechStack());
    }

    [Fact]
    public void PrivacyNotice_MatchesTheDesign()
    {
        Assert.Equal(
            "本应用仅访问 music.163.com 获取正在播放的歌曲与歌词信息，无需登录，不包含任何遥测、统计或数据上传。配置仅保存在本机（%APPDATA%\\FloatingLyrics）。",
            AboutInfo.PrivacyNotice());
    }
}
