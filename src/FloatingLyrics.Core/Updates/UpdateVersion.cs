using System.Globalization;

namespace FloatingLyrics.Core.Updates;

/// <summary>
/// A three-part release version (major.minor.patch) parsed from a git tag or
/// assembly informational version. Pre-release suffixes and build metadata are
/// ignored; only the numeric release part is compared.
/// </summary>
public readonly record struct UpdateVersion(int Major, int Minor, int Patch)
    : IComparable<UpdateVersion>
{
    public static bool TryParse(string? value, out UpdateVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim();
        if (text.StartsWith('v') || text.StartsWith('V'))
        {
            text = text[1..];
        }

        var plus = text.IndexOf('+');
        if (plus >= 0)
        {
            text = text[..plus];
        }

        var dash = text.IndexOf('-');
        if (dash >= 0)
        {
            text = text[..dash];
        }

        var parts = text.Split('.');
        if (parts.Length is < 2 or > 4)
        {
            return false;
        }

        var numbers = new int[3];
        for (var i = 0; i < parts.Length && i < 3; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || number < 0)
            {
                return false;
            }

            numbers[i] = number;
        }

        version = new UpdateVersion(numbers[0], numbers[1], numbers[2]);
        return true;
    }

    public int CompareTo(UpdateVersion other)
    {
        var major = Major.CompareTo(other.Major);
        if (major != 0)
        {
            return major;
        }

        var minor = Minor.CompareTo(other.Minor);
        return minor != 0 ? minor : Patch.CompareTo(other.Patch);
    }

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}
