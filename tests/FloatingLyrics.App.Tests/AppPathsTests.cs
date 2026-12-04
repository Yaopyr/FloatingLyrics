using System.IO;
using FloatingLyrics.App;

namespace FloatingLyrics.App.Tests;

public class AppPathsTests
{
    [Fact]
    public void TryCreateDirectory_CreatesMissingDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "fl-paths-" + Guid.NewGuid().ToString("N"));
        try
        {
            var nested = Path.Combine(root, "a", "b");

            Assert.True(AppPaths.TryCreateDirectory(nested));
            Assert.True(Directory.Exists(nested));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void TryCreateDirectory_ReturnsFalse_WhenPathIsAFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "fl-paths-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var file = Path.Combine(root, "file");
            File.WriteAllText(file, "x");

            Assert.False(AppPaths.TryCreateDirectory(Path.Combine(file, "child")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
