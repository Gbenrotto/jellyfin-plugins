using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.CanTheyWatch.Checks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Globalization;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CanTheyWatch.Reporting;

/// <summary>A list the admin can pick.</summary>
/// <param name="Id">Item id.</param>
/// <param name="Name">Display name.</param>
/// <param name="Kind">Playlist, Collection or Series.</param>
public sealed record ListChoice(Guid Id, string Name, string Kind);

/// <summary>
/// The only class that reads Jellyfin. Turns a list and a user into <see cref="ItemFacts"/>
/// for the rules. Reads only: it never saves an item, a user or a file.
/// </summary>
public class FactsCollector
{
    /// <summary>How long one file existence check may take before the storage counts as not answering.</summary>
    internal static readonly TimeSpan FileCheckTimeout = TimeSpan.FromSeconds(5);

    /// <summary>After this many timeouts in one report, the remaining file checks are skipped.</summary>
    internal const int MaxFileTimeouts = 3;

    private readonly ILibraryManager _library;
    private readonly IUserManager _users;
    private readonly IMediaSourceManager _mediaSources;
    private readonly ILocalizationManager _localization;
    private readonly ILogger<FactsCollector> _logger;

    /// <summary>Initializes a new instance of the <see cref="FactsCollector"/> class.</summary>
    public FactsCollector(
        ILibraryManager library,
        IUserManager users,
        IMediaSourceManager mediaSources,
        ILocalizationManager localization,
        ILogger<FactsCollector> logger)
    {
        _library = library;
        _users = users;
        _mediaSources = mediaSources;
        _localization = localization;
        _logger = logger;
    }

    /// <summary>Gets the user, or null if there is none with that id.</summary>
    public User? FindUser(Guid userId) => _users.GetUserById(userId);

    /// <summary>Gets the list item if it is a playlist, collection or series; otherwise null.</summary>
    public BaseItem? FindList(Guid listId)
        => _library.GetItemById(listId) is { } item && KindOf(item) is not null ? item : null;

    /// <summary>All playlists, collections and series, sorted by kind then name.</summary>
    public IReadOnlyList<ListChoice> ListChoices()
    {
        var items = _library.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = new[] { BaseItemKind.Playlist, BaseItemKind.BoxSet, BaseItemKind.Series },
            Recursive = true,
            IsVirtualItem = false
        });

        return items
            .Select(i => new ListChoice(i.Id, i.Name ?? string.Empty, KindOf(i) ?? string.Empty))
            .Where(c => c.Kind.Length > 0)
            .OrderBy(c => c.Kind, StringComparer.Ordinal)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Playlist, Collection or Series; null for anything else.</summary>
    public static string? KindOf(BaseItem item) => item switch
    {
        Playlist => "Playlist",
        BoxSet => "Collection",
        Series => "Series",
        _ => null
    };

    /// <summary>
    /// Works out the required language: the admin's setting if there is one, otherwise the
    /// user's own preferred audio language. Returns every code that counts as that language.
    /// </summary>
    public CheckSettings Settings(User user, int minimumHeight, string adminLanguage)
    {
        var wanted = !string.IsNullOrWhiteSpace(adminLanguage) ? adminLanguage.Trim() : user.AudioLanguagePreference?.Trim();
        if (string.IsNullOrEmpty(wanted))
        {
            return new CheckSettings { MinimumHeight = minimumHeight };
        }

        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { wanted };
        var label = wanted;
        var culture = _localization.FindLanguageInfo(wanted);
        if (culture is not null)
        {
            label = culture.DisplayName;
            if (!string.IsNullOrEmpty(culture.TwoLetterISOLanguageName))
            {
                codes.Add(culture.TwoLetterISOLanguageName);
            }

            foreach (var three in culture.ThreeLetterISOLanguageNames ?? Array.Empty<string>())
            {
                if (!string.IsNullOrEmpty(three))
                {
                    codes.Add(three);
                }
            }

            if (!string.IsNullOrEmpty(culture.Name))
            {
                codes.Add(culture.Name);
            }
        }

        return new CheckSettings { MinimumHeight = minimumHeight, RequiredLanguageLabel = label, RequiredLanguageCodes = codes };
    }

    /// <summary>Account settings that affect every item. The flag is true when the account cannot watch at all.</summary>
    public static (List<string> Warnings, bool Blocking) UserWarnings(User user)
    {
        var warnings = new List<string>();
        var blocking = false;
        if (user.HasPermission(PermissionKind.IsDisabled))
        {
            warnings.Add("This account is disabled, so it cannot sign in.");
            blocking = true;
        }

        if (!user.HasPermission(PermissionKind.EnableMediaPlayback))
        {
            warnings.Add("This account is not allowed to play media.");
            blocking = true;
        }

        if (user.AccessSchedules.Count > 0)
        {
            warnings.Add("This account has viewing hours set, so it is blocked at some times of day.");
        }

        if (!user.HasPermission(PermissionKind.EnableRemoteAccess))
        {
            warnings.Add("This account can only watch on the home network.");
        }

        return (warnings, blocking);
    }

    /// <summary>The entries of the list in order, expanded to playable items and cut at the limit.</summary>
    /// <returns>The entries and whether the list was cut short.</returns>
    public (List<Entry> Entries, bool Truncated) Entries(BaseItem list, bool includeSpecials, int maxItems)
    {
        var entries = new List<Entry>();
        if (list is Series series)
        {
            entries.AddRange(Episodes(series.Id, includeSpecials));
        }
        else if (list is Folder folder)
        {
            foreach (var link in folder.LinkedChildren ?? Array.Empty<LinkedChild>())
            {
                var target = Resolve(link);
                if (target is null)
                {
                    entries.Add(Entry.Dangling(DanglingName(link)));
                }
                else
                {
                    entries.AddRange(Expand(target, includeSpecials));
                }

                if (entries.Count > maxItems)
                {
                    break;
                }
            }
        }

        var truncated = entries.Count > maxItems;
        if (truncated)
        {
            entries.RemoveRange(maxItems, entries.Count - maxItems);
        }

        return (entries, truncated);
    }

    /// <summary>Gathers the facts for one entry. Never throws for a bad item: the caller catches and reports it.</summary>
    public async Task<ItemFacts> FactsAsync(Entry entry, User user, FileCheckBudget budget, CancellationToken cancellationToken)
    {
        if (entry.Item is null)
        {
            return new ItemFacts { Name = entry.Name, IsDangling = true };
        }

        var item = entry.Item;
        if (item.IsVirtualItem)
        {
            return new ItemFacts { Id = item.Id, Name = entry.Name, IsMissingEpisode = true };
        }

        var visible = item.IsVisibleStandalone(user);
        var streams = _mediaSources.GetMediaStreams(item.Id);
        var video = streams.FirstOrDefault(s => s.Type == MediaStreamType.Video);
        var audio = streams.Where(s => s.Type == MediaStreamType.Audio).ToList();

        return new ItemFacts
        {
            Id = item.Id,
            Name = entry.Name,
            IsVisible = visible,
            HiddenReason = visible ? null : ExplainHidden(item, user),
            File = await FileStateAsync(item, budget, cancellationToken).ConfigureAwait(false),
            ExpectsVideo = item is Video,
            HasVideoStream = video is not null,
            VideoHeight = video?.Height,
            VideoWidth = video?.Width,
            RunTimeTicks = item.RunTimeTicks,
            HasAudioStream = audio.Count > 0,
            AudioLanguages = audio.Select(a => a.Language ?? string.Empty).ToList()
        };
    }

    /// <summary>
    /// Names the likely reason Jellyfin hides an item. Jellyfin's own check
    /// (<see cref="BaseItem.IsVisibleStandalone"/>) decides; this only explains it, by asking
    /// Jellyfin's public checks one rule at a time in the order Jellyfin applies them.
    /// </summary>
    internal string? ExplainHidden(BaseItem item, User user)
    {
        if (!item.IsParentalAllowed(user, true))
        {
            return ParentalReason(item, user, null);
        }

        if (!item.IsParentalAllowed(user, false))
        {
            var allowed = user.GetPreference(PreferenceKind.AllowedTags);
            return string.Format(
                CultureInfo.InvariantCulture,
                "This user only sees items tagged {0}, and this item has none of those tags.",
                string.Join(", ", allowed.Select(t => "\"" + t + "\"")));
        }

        foreach (var parent in item.GetParents())
        {
            if (!parent.IsVisible(user, true))
            {
                return ParentalReason(parent, user, parent.Name);
            }
        }

        var libraries = _library.GetCollectionFolders(item);
        if (libraries.Count > 0)
        {
            var open = _library.GetUserRootFolder().GetChildren(user, true).Select(f => f.Id).ToHashSet();
            if (!libraries.Any(l => open.Contains(l.Id)))
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "It is in the library \"{0}\", which this user cannot open.",
                    libraries[0].Name);
            }
        }

        return null;
    }

    private static string ParentalReason(BaseItem item, User user, string? parentName)
    {
        var prefix = parentName is null ? string.Empty : "Its parent \"" + parentName + "\" is hidden. ";
        var tags = item.GetInheritedTags();
        // 10.11 matches tags ignoring case; 12.x also ignores accents and punctuation. Try both.
        var blockedTags = user.GetPreference(PreferenceKind.BlockedTags);
        var blocked = blockedTags.FirstOrDefault(b => tags.Contains(b, StringComparer.OrdinalIgnoreCase))
            ?? blockedTags.FirstOrDefault(b => tags.Any(t => LooseTag(t) == LooseTag(b)));
        if (blocked is not null)
        {
            return prefix + "It has the tag \"" + blocked + "\", which is blocked for this user.";
        }

        var rating = !string.IsNullOrEmpty(item.CustomRatingForComparison) ? item.CustomRatingForComparison : item.OfficialRatingForComparison;
        if (string.IsNullOrEmpty(rating))
        {
            return prefix + "It has no age rating, and this user is set to block unrated items.";
        }

        if (item.GetParentalRatingScore() is null)
        {
            return prefix + "Its rating \"" + rating + "\" is not one Jellyfin recognises, so it counts as unrated, and this user blocks unrated items.";
        }

        return prefix + "Rated " + rating + ", above this user's maximum rating.";
    }

    /// <summary>Lower case, no accents, letters and digits only: "Sci-Fi" and "scifi" match.</summary>
    internal static string LooseTag(string tag)
    {
        var decomposed = (tag ?? string.Empty).Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }

        return sb.ToString();
    }

    private BaseItem? Resolve(LinkedChild link)
    {
        if (link.ItemId is { } id && id != Guid.Empty && _library.GetItemById(id) is { } byId)
        {
            return byId;
        }

        // Entries saved by older Jellyfin versions may carry only a path. 12.x marks Path obsolete
        // but still reads it the same way, so we do too.
#pragma warning disable CS0618
        var path = link.Path;
#pragma warning restore CS0618
        return string.IsNullOrEmpty(path) ? null : _library.FindByPath(path, null);
    }

    private static string DanglingName(LinkedChild link)
    {
#pragma warning disable CS0618
        var path = link.Path;
#pragma warning restore CS0618
        return string.IsNullOrEmpty(path) ? "(deleted item)" : "(deleted) " + Path.GetFileName(path);
    }

    private IEnumerable<Entry> Expand(BaseItem target, bool includeSpecials)
    {
        switch (target)
        {
            case Series s:
                return Episodes(s.Id, includeSpecials);
            case Season season:
                return Episodes(season.Id, includeSpecials: true);
            case Folder f when target is not BoxSet:
                return f.GetRecursiveChildren(c => !c.IsFolder).Select(c => new Entry(c, DisplayName(c)));
            case BoxSet b:
                return (b.LinkedChildren ?? Array.Empty<LinkedChild>())
                    .Select(Resolve)
                    .Where(c => c is not null && !c.IsFolder)
                    .Select(c => new Entry(c!, DisplayName(c!)));
            default:
                return new[] { new Entry(target, DisplayName(target)) };
        }
    }

    /// <summary>
    /// Every episode under a series or season, missing ones included, in season and episode
    /// order. Read without a user, so episodes the user cannot see are still listed.
    /// </summary>
    private IEnumerable<Entry> Episodes(Guid ancestorId, bool includeSpecials)
    {
        var episodes = _library.GetItemList(new InternalItemsQuery
        {
            AncestorIds = new[] { ancestorId },
            IncludeItemTypes = new[] { BaseItemKind.Episode },
            Recursive = true
        });

        return episodes
            .Where(e => includeSpecials || e.ParentIndexNumber != 0)
            .OrderBy(e => e.ParentIndexNumber ?? int.MaxValue)
            .ThenBy(e => e.IndexNumber ?? int.MaxValue)
            .ThenBy(e => e.Name, StringComparer.Ordinal)
            .Select(e => new Entry(e, DisplayName(e)));
    }

    internal static string DisplayName(BaseItem item)
    {
        if (item is Episode e)
        {
            var code = e.ParentIndexNumber is { } s && e.IndexNumber is { } n
                ? string.Format(CultureInfo.InvariantCulture, " S{0:00}E{1:00}", s, n)
                : string.Empty;
            return (e.SeriesName ?? string.Empty) + code + " " + (e.Name ?? string.Empty);
        }

        return item.ProductionYear is { } year
            ? string.Format(CultureInfo.InvariantCulture, "{0} ({1})", item.Name, year)
            : item.Name ?? string.Empty;
    }

    private async Task<FileState> FileStateAsync(BaseItem item, FileCheckBudget budget, CancellationToken cancellationToken)
    {
        if (!item.IsFileProtocol || string.IsNullOrEmpty(item.Path))
        {
            return FileState.NotLocal;
        }

        if (budget.Exhausted)
        {
            return FileState.TimedOut;
        }

        var path = item.Path;
        try
        {
            // A sleeping NAS can block File.Exists for a long time; never let one item stall the report.
            var found = await Task.Run(() => File.Exists(path) || Directory.Exists(path), cancellationToken)
                .WaitAsync(FileCheckTimeout, cancellationToken)
                .ConfigureAwait(false);
            return found ? FileState.Found : FileState.Missing;
        }
        catch (TimeoutException)
        {
            budget.RecordTimeout();
            _logger.LogWarning("Can They Watch: storage did not answer within {Seconds}s for item {ItemId}", FileCheckTimeout.TotalSeconds, item.Id);
            return FileState.TimedOut;
        }
    }

    /// <summary>One entry of a list: an item, or a name for an entry that points at nothing.</summary>
    /// <param name="Item">The item, or null.</param>
    /// <param name="Name">Display name.</param>
    public sealed record Entry(BaseItem? Item, string Name)
    {
        /// <summary>An entry whose item is gone.</summary>
        public static Entry Dangling(string name) => new(null, name);
    }
}

/// <summary>Counts storage timeouts in one report, so a dead mount costs seconds, not minutes.</summary>
public sealed class FileCheckBudget
{
    private int _timeouts;

    /// <summary>Gets a value indicating whether too many checks timed out to keep trying.</summary>
    public bool Exhausted => Volatile.Read(ref _timeouts) >= FactsCollector.MaxFileTimeouts;

    /// <summary>Records one timeout.</summary>
    public void RecordTimeout() => Interlocked.Increment(ref _timeouts);
}
