using System.Globalization;

namespace Starter.Features.Update;

// major.minor.patch from a release tag (v1.5.2) or the exe's own version (1.5.1+sha, 2.0.0-rc.1).
// anything after a - or + is dropped, because latest never points at a prerelease
public readonly record struct ReleaseVersion(int Major, int Minor, int Patch)
{
    const int PARTS = 3;

    public static ReleaseVersion? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var core = text.Trim().TrimStart('v');
        var cut = core.IndexOfAny(['-', '+']);
        var parts = (cut < 0 ? core : core[..cut]).Split('.');
        if (parts.Length != PARTS || !TryNumber(parts[0], out var major) || !TryNumber(parts[1], out var minor) || !TryNumber(parts[2], out var patch))
        {
            return null;
        }

        return new ReleaseVersion(major, minor, patch);
    }

    public bool IsNewerThan(ReleaseVersion other) =>
        (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch)) > 0;

    public bool IsDevBuild => this == new ReleaseVersion(0, 0, 0);

    public override string ToString() => $"{Major}.{Minor}.{Patch}";

    static bool TryNumber(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
