using System.Reflection;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// Read-only facts shown in the about block (design doc section 7, item 62).
/// Kept free of UI types so both the inline about card and the
/// <c>[⋯]</c> menu dialog read the same values.
/// </summary>
internal static class AboutInfo
{
    /// <summary>The public repository shown as a clickable link in the about card.</summary>
    public const string RepositoryUrl = "https://github.com/Yaopyr/FloatingLyrics";

    /// <summary>
    /// Informational version with the source revision suffix stripped, falling
    /// back to the assembly version when no attribute is present.
    /// </summary>
    public static string Version()
    {
        var assembly = typeof(AboutInfo).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            return informational.Split('+')[0];
        }

        return assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    }

    /// <summary>Per-user configuration folder; also opened by the menu entry.</summary>
    public static string ConfigPath() => AppPaths.Root;

    /// <summary>Full path of the configuration file shown in the about block.</summary>
    public static string ConfigFile() => AppPaths.ConfigFile;

    public static string TechStack() => ".NET 10 · WPF · SMTC";

    public static string PrivacyNotice() =>
        @"本应用不要求登录，不保存账号 Cookie；播放进度以只读方式读取网易云客户端（64 位）进程内存，不写内存、不起远程线程、不注入 DLL。歌词优先读取本机 local-lyrics 目录中的同名文件，其余通过匿名公开接口 music.163.com、kugou.com、lrclib.net 搜索与获取；除访问上述歌词来源外，不包含任何遥测、统计或数据上传。配置仅保存在本机（%APPDATA%\FloatingLyrics）。";
}
