using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Jellyfin.Plugin.UpgradePreflight.Compatibility;

/// <summary>
/// The version the admin plans to upgrade to: either a whole line ("12", meaning the
/// newest 12.x) or an exact version ("12.4").
/// </summary>
public sealed record UpgradeTarget(VersionLine Line, Version? Exact)
{
    /// <summary>Gets a value indicating whether the target is a whole line rather than an exact version.</summary>
    public bool IsWholeLine => Exact is null;

    /// <summary>
    /// Gets the version used as "the new server's version" when imitating Jellyfin's own checks.
    /// For a whole line we have no exact number, so we use the highest possible version on it.
    /// </summary>
    public Version EffectiveServerVersion => Exact
        ?? (Line.Major <= 10
            ? new Version(Line.Major, Line.Minor, int.MaxValue, int.MaxValue)
            : new Version(Line.Major, int.MaxValue, int.MaxValue, int.MaxValue));

    /// <summary>
    /// Parses what the admin typed. "13" or "12.x" mean the whole line (for 10.x lines,
    /// "10.11" is the whole line). Anything with more parts is an exact version.
    /// Returns false for text that is not a plausible Jellyfin version.
    /// </summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out UpgradeTarget? target)
    {
        target = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var t = text.Trim();
        if (t.StartsWith('v') || t.StartsWith('V'))
        {
            t = t[1..];
        }

        if (t.EndsWith(".x", StringComparison.OrdinalIgnoreCase))
        {
            t = t[..^2];
        }

        var parts = t.Split('.');
        if (parts.Length > 4)
        {
            return false;
        }

        var numbers = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]) || numbers[i] > 9999)
            {
                return false;
            }
        }

        var major = numbers[0];
        if (major < 10 || major == 11 || major > 99)
        {
            // Jellyfin went from 10.x straight to 12; anything else is a typo.
            return false;
        }

        var lineOnly = major <= 10 ? numbers.Length <= 2 : numbers.Length == 1;
        if (lineOnly)
        {
            if (major <= 10 && numbers.Length == 1)
            {
                return false; // "10" alone does not name a line.
            }

            target = new UpgradeTarget(new VersionLine(major, major <= 10 ? numbers[1] : 0), null);
            return true;
        }

        var exact = new Version(
            numbers[0],
            numbers.Length > 1 ? numbers[1] : 0,
            numbers.Length > 2 ? numbers[2] : 0,
            numbers.Length > 3 ? numbers[3] : 0);
        target = new UpgradeTarget(VersionLine.Of(exact), exact);
        return true;
    }

    /// <summary>The next line after a server version: 10.11 is followed by 12, otherwise major + 1.</summary>
    public static UpgradeTarget NextLineAfter(Version server)
    {
        ArgumentNullException.ThrowIfNull(server);
        var current = VersionLine.Of(server);
        var nextMajor = current.Major <= 10 ? 12 : current.Major + 1;
        return new UpgradeTarget(new VersionLine(nextMajor, 0), null);
    }

    /// <inheritdoc />
    public override string ToString() => Exact?.ToString() ?? Line.ToString();
}
