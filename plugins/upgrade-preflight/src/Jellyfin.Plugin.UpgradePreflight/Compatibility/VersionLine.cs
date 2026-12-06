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
    /// <summary>Returns the line a version belongs to.</summary>
    public static VersionLine Of(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return version.Major <= 10
            ? new VersionLine(version.Major, Math.Max(version.Minor, 0))
            : new VersionLine(version.Major, 0);
    }

    /// <summary>Gets the line that follows this one: 10.10 is followed by 10.11, 10.11 by 12, 12 by 13.</summary>
    public VersionLine Next => Major < 10 || (Major == 10 && Minor < 11)
        ? new VersionLine(Major, Minor + 1)
        : new VersionLine(Major <= 10 ? 12 : Major + 1, 0);

    /// <summary>Compares two lines by age.</summary>
    public bool IsOlderThan(VersionLine other) => Major != other.Major ? Major < other.Major : Minor < other.Minor;

    /// <inheritdoc />
    public override string ToString() => Major <= 10
        ? string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.x")
        : string.Create(CultureInfo.InvariantCulture, $"{Major}.x");
}
