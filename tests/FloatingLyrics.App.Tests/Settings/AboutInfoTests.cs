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
            "本应用不要求登录，不保存账号 Cookie；播放进度以只读方式读取网易云客户端（64 位）进程内存，不写内存、不起远程线程、不注入 DLL。歌词优先读取本机 local-lyrics 目录中的同名文件，其余通过匿名公开接口 music.163.com、kugou.com、lrclib.net 搜索与获取；除访问上述歌词来源外，不包含任何遥测、统计或数据上传。配置仅保存在本机（%APPDATA%\\FloatingLyrics）。",
            AboutInfo.PrivacyNotice());
    }
}
