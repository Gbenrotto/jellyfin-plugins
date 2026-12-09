using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Jellyfin.Plugin.UpgradePreflight.Compatibility;

/// <summary>
/// The version the admin plans to upgrade to: a whole line ("12", meaning the newest 12.x),
/// an exact version ("12.4"), or the newest patch of a version ("12.4.x").
/// </summary>
/// <param name="Line">The target's release line.</param>
/// <param name="Exact">The version typed, padded with zeros; null for a whole line.</param>
/// <param name="OpenFrom">For "12.4.x": the index of the first part left open (2); 0 when the version is exact.</param>
public sealed record UpgradeTarget(VersionLine Line, Version? Exact, int OpenFrom = 0)
{
    /// <summary>Gets a value indicating whether the target is a whole line rather than an exact version.</summary>
    public bool IsWholeLine => Exact is null;

    /// <summary>
    /// Gets the newest server version the target can mean: <see cref="Exact"/> itself, or for
    /// "12.4.x" every newer patch of 12.4. Null for a whole line.
    /// </summary>
    public Version? UpperBound => Exact is null || OpenFrom == 0
        ? Exact
        : new Version(
            Exact.Major,
            OpenFrom <= 1 ? int.MaxValue : Exact.Minor,
            OpenFrom <= 2 ? int.MaxValue : Exact.Build,
            int.MaxValue);

    /// <summary>
    /// Parses what the admin typed.
    /// Lines: "13", "13.x", "12", and for the old numbering "10.11" or "10.11.x".
    /// Exact versions: anything with more parts, e.g. "12.4" or "10.11.6".
    /// Newest patch of a version: an exact version followed by ".x", e.g. "12.4.x".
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

        var open = t.EndsWith(".x", StringComparison.OrdinalIgnoreCase);
        if (open)
        {
            t = t[..^2];
        }

        var parts = t.Split('.');
        if (parts.Length > 4)
        {
            return false;
        }

        var n = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i]) || n[i] > 9999)
            {
                return false;
            }
        }

        var major = n[0];
        if (major == 10)
        {
            // Old numbering: the line is 10.minor, so "10" alone names nothing,
            // and 10.11 was the last line before 12.
            if (parts.Length == 1 || n[1] > 11)
            {
                return false;
            }

            target = parts.Length == 2
                ? new UpgradeTarget(new VersionLine(10, n[1]), null)
                : new UpgradeTarget(new VersionLine(10, n[1]), new Version(10, n[1], n[2], n[3]), OpenAt(open, parts.Length));
            return true;
        }

        if (major >= 12 && major <= 99)
        {
            target = parts.Length == 1
                ? new UpgradeTarget(new VersionLine(major, 0), null)
                : new UpgradeTarget(new VersionLine(major, 0), new Version(major, n[1], n[2], n[3]), OpenAt(open, parts.Length));
            return true;
        }

        // Jellyfin went from 10.x straight to 12; anything else is a typo.
        return false;
    }

    /// <summary>The default target: the next line after the server's.</summary>
    public static UpgradeTarget NextLineAfter(Version server)
    {
        ArgumentNullException.ThrowIfNull(server);
        return new UpgradeTarget(VersionLine.Of(server).Next, null);
    }

    /// <summary>
    /// Says why a target makes no sense for this server, or returns null if it is fine.
    /// A target must be a later line, the server's own line as a whole (meaning its newest
    /// patch), or an exact version newer than the server.
    /// </summary>
    public string? ProblemFor(Version server)
    {
        ArgumentNullException.ThrowIfNull(server);
        var serverLine = VersionLine.Of(server);
        if (Line.IsOlderThan(serverLine))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{this} is older than this server ({server}).");
        }

        if (UpperBound is not null && UpperBound <= server)
        {
            return string.Create(CultureInfo.InvariantCulture, $"This server is already on {server}; choose a newer version.");
        }

        return null;
    }

    /// <summary>
    /// Whether a release with this targetAbi will load on the target server. Jellyfin only checks
    /// a floor (server >= targetAbi). For a whole line we do not know the exact future version, so
    /// any targetAbi on that line counts.
    /// </summary>
    public bool Accepts(Version abi)
    {
        ArgumentNullException.ThrowIfNull(abi);
        if (UpperBound is not null)
        {
            return abi <= UpperBound;
        }

        // Whole line: anything declared for this line or an older one.
        return !Line.IsOlderThan(VersionLine.Of(abi));
    }

    /// <inheritdoc />
    public override string ToString()
    {
        if (Exact is null)
        {
            return Line.ToString();
        }

        if (OpenFrom > 0)
        {
            return Exact.ToString(OpenFrom) + ".x";
        }

        // Show "12.4" or "10.11.6", not "12.4.0.0".
        return Exact.Revision > 0 ? Exact.ToString()
            : Exact.Build > 0 ? Exact.ToString(3)
            : Exact.ToString(2);
    }

    // "12.4.x" leaves parts from index 2 open; a four-part version has nothing left to open.
    private static int OpenAt(bool open, int typedParts) => open && typedParts < 4 ? typedParts : 0;
}
