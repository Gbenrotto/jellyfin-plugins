using System;
using System.Globalization;

namespace Jellyfin.Plugin.UpgradePreflight.Compatibility;

/// <summary>
/// A Jellyfin release line: the set of server versions that share a plugin ABI.
/// </summary>
/// <remarks>
/// Before 12.0 Jellyfin numbered releases 10.x, and ABI breaks happened at the minor
/// number (10.10 to 10.11). From 12.0 the "10." prefix was dropped, so a line is the
/// major number (12.x, 13.x). This is a convention, not something the server enforces:
/// the server only refuses a plugin whose targetAbi is newer than itself.
/// </remarks>
public readonly record struct VersionLine(int Major, int Minor)
{
    /// <summary>Gets the first version of the line, e.g. 12.0.0.0 or 10.11.0.0.</summary>
    public Version Floor => new(Major, Minor, 0, 0);

    /// <summary>Returns the line a version belongs to.</summary>
    public static VersionLine Of(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return version.Major <= 10
            ? new VersionLine(version.Major, Math.Max(version.Minor, 0))
            : new VersionLine(version.Major, 0);
    }

    /// <inheritdoc />
    public override string ToString() => Major <= 10
        ? string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.x")
        : string.Create(CultureInfo.InvariantCulture, $"{Major}.x");
}
