using System;
using System.Collections.Generic;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.CanTheyWatch.Configuration;

/// <summary>A list and a user to check, saved so the weekly task re-checks them.</summary>
public class SavedCheck
{
    /// <summary>Gets or sets the playlist, collection or series id.</summary>
    public Guid ListId { get; set; }

    /// <summary>Gets or sets the user id.</summary>
    public Guid UserId { get; set; }
}

/// <summary>
/// Settings, stored by Jellyfin as XML. Holds ids and numbers only: no names, no secrets.
/// Values are clamped when read (see <see cref="Clamp"/>), so a hand-edited file cannot
/// push the plugin outside its limits.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>The largest list the plugin checks in one report.</summary>
    public const int MaxItemsLimit = 10000;

    /// <summary>Gets or sets the minimum resolution as a 16:9 height (for example 1080). 0 means none.</summary>
    public int MinimumHeight { get; set; }

    /// <summary>
    /// Gets or sets the language every item must have audio in, as an ISO 639 code or name
    /// (for example "eng"). Empty means use each user's own preferred audio language.
    /// </summary>
    public string RequiredLanguage { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether series reports include specials (season 0).</summary>
    public bool IncludeSpecials { get; set; }

    /// <summary>Gets or sets the most items checked per report.</summary>
    public int MaxItems { get; set; } = 2000;

    /// <summary>Gets or sets the saved list and user pairs. Not a list type Jellyfin can mangle: a plain array.</summary>
    public SavedCheck[] SavedChecks { get; set; } = Array.Empty<SavedCheck>();

    /// <summary>Brings every value inside its allowed range.</summary>
    public void Clamp()
    {
        MinimumHeight = MinimumHeight <= 0 ? 0 : Math.Clamp(MinimumHeight, 144, 4320);
        MaxItems = Math.Clamp(MaxItems, 1, MaxItemsLimit);
        RequiredLanguage = (RequiredLanguage ?? string.Empty).Trim();
        if (RequiredLanguage.Length > 64)
        {
            RequiredLanguage = string.Empty;
        }

        var seen = new HashSet<(Guid, Guid)>();
        var kept = new List<SavedCheck>();
        foreach (var c in SavedChecks ?? Array.Empty<SavedCheck>())
        {
            if (c is not null && c.ListId != Guid.Empty && c.UserId != Guid.Empty && seen.Add((c.ListId, c.UserId)) && kept.Count < 100)
            {
                kept.Add(c);
            }
        }

        SavedChecks = kept.ToArray();
    }
}
