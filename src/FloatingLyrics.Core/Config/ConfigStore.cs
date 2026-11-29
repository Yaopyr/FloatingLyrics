using System.Text.Json;
using System.Text.Json.Serialization;

namespace FloatingLyrics.Core.Config;

public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public ConfigStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = path;
    }

    public string Path { get; }

    public AppConfig Load()
    {
        if (!File.Exists(Path))
        {
            return AppConfig.CreateDefault();
        }

        try
        {
            var json = File.ReadAllText(Path);
            var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions)
                ?? throw new JsonException("Configuration root is null.");
            config.Normalize();
            return config;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            BackupCorruptFile();
            return AppConfig.CreateDefault();
        }
    }

    /// <summary>
    /// Canonical JSON used to detect no-op reloads: an external touch that does
    /// not change any setting must not rebuild the lyric overlay.
    /// </summary>
    public static string Serialize(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return JsonSerializer.Serialize(config, JsonOptions);
    }

    public void Save(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var directory = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = Path + ".tmp";
        try
        {
            var json = Serialize(config);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, Path, overwrite: true);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    private void BackupCorruptFile()
    {
        try
        {
            var directory = System.IO.Path.GetDirectoryName(Path);
            var fileName = System.IO.Path.GetFileName(Path);
            var name = System.IO.Path.GetFileNameWithoutExtension(fileName);
            var extension = System.IO.Path.GetExtension(fileName);
            var timestamp = DateTime.Now.ToString("yyyyMMddHHmmss");

            var backupPath = System.IO.Path.Combine(directory ?? string.Empty, $"{name}.bad-{timestamp}{extension}");
            var suffix = 2;
            while (File.Exists(backupPath))
            {
                backupPath = System.IO.Path.Combine(
                    directory ?? string.Empty,
                    $"{name}.bad-{timestamp}-{suffix}{extension}");
                suffix++;
            }

            File.Move(Path, backupPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep the original file if it is locked; the caller still receives defaults.
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort cleanup of the temporary file.
        }
    }
}
