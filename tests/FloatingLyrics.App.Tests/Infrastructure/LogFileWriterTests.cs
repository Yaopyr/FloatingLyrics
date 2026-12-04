using System.IO;
using FloatingLyrics.App.Infrastructure;

namespace FloatingLyrics.App.Tests.Infrastructure;

/// <summary>
/// The log writer must keep diagnostics in restricted launch contexts, where
/// %APPDATA%\Roaming is not writable, without changing the normal path.
/// </summary>
public class LogFileWriterTests
{
    [Fact]
    public void TryAppend_WhenPrimaryIsNotWritable_FallsBackAndSticks()
    {
        var root = CreateRoot();
        try
        {
            var primary = Path.Combine(root, "primary");
            File.WriteAllText(primary, "a file, not a directory");
            var fallback = Path.Combine(root, "fallback");
            var writer = new LogFileWriter(primary, fallback);

            Assert.True(writer.TryAppend("app-test.log", "first\n"));
            Assert.Equal(fallback, writer.ActiveDirectory);
            Assert.True(writer.TryAppend("app-test.log", "second\n"));

            var content = File.ReadAllText(Path.Combine(fallback, "app-test.log"));
            Assert.Contains("first", content);
            Assert.Contains("second", content);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TryAppend_WhenPrimaryIsWritable_KeepsPrimary()
    {
        var root = CreateRoot();
        try
        {
            var primary = Path.Combine(root, "primary");
            var fallback = Path.Combine(root, "fallback");
            var writer = new LogFileWriter(primary, fallback);

            Assert.True(writer.TryAppend("app-test.log", "line\n"));

            Assert.Equal(primary, writer.ActiveDirectory);
            Assert.True(File.Exists(Path.Combine(primary, "app-test.log")));
            Assert.False(Directory.Exists(fallback));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TryAppend_WhenPrimaryIsTemporarilyLocked_DoesNotSwitchToFallback()
    {
        var root = CreateRoot();
        try
        {
            var primary = Path.Combine(root, "primary");
            Directory.CreateDirectory(primary);
            var fallback = Path.Combine(root, "fallback");
            var logFile = Path.Combine(primary, "app-test.log");
            var writer = new LogFileWriter(primary, fallback);

            using (new FileStream(logFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.True(writer.TryAppend("app-test.log", "locked\n"));
            }

            // A transient sharing violation must not move the writer for good.
            Assert.Equal(primary, writer.ActiveDirectory);
            Assert.True(File.Exists(Path.Combine(fallback, "app-test.log")));

            Assert.True(writer.TryAppend("app-test.log", "unlocked\n"));
            Assert.Contains("unlocked", File.ReadAllText(logFile));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "fl-log-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
