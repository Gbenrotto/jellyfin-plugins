using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.CanTheyWatch.Reporting;

/// <summary>
/// Keeps the last report for each list and user in one JSON file in the plugin's own data
/// folder, so the page opens without re-checking. The file name is fixed; no path ever comes
/// from a request. Written to a temporary file and then moved over the old one, so a crash
/// mid-write leaves the old file. A file that cannot be read is ignored and replaced.
/// </summary>
public sealed class ReportStore
{
    /// <summary>The file name inside the data folder.</summary>
    public const string FileName = "reports.json";

    /// <summary>How many reports are kept; the oldest go first.</summary>
    public const int MaxReports = 200;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private readonly string _path;
    private readonly object _gate = new();
    private Dictionary<string, ReadinessReport>? _reports;

    /// <summary>Initializes a new instance of the <see cref="ReportStore"/> class.</summary>
    /// <param name="dataFolder">The plugin's data folder.</param>
    public ReportStore(string dataFolder)
    {
        _path = Path.Combine(dataFolder, FileName);
    }

    /// <summary>Gets the saved report for a list and user, or null.</summary>
    public ReadinessReport? Get(Guid listId, Guid userId)
    {
        lock (_gate)
        {
            return Load().TryGetValue(Key(listId, userId), out var r) ? r : null;
        }
    }

    /// <summary>Saves a report, replacing the previous one for the same list and user.</summary>
    public void Put(ReadinessReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        lock (_gate)
        {
            var all = Load();
            all[Key(report.ListId, report.UserId)] = report;
            if (all.Count > MaxReports)
            {
                foreach (var old in all.OrderBy(kv => kv.Value.GeneratedUtc).Take(all.Count - MaxReports).ToList())
                {
                    all.Remove(old.Key);
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(all, JsonOptions));
            File.Move(temp, _path, overwrite: true);
        }
    }

    /// <summary>Deletes the file. Used on uninstall.</summary>
    /// <param name="dataFolder">The plugin's data folder.</param>
    public static void DeleteFile(string dataFolder)
    {
        try
        {
            File.Delete(Path.Combine(dataFolder, FileName));
            File.Delete(Path.Combine(dataFolder, FileName + ".tmp"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing useful to do; Jellyfin is removing the plugin anyway.
        }
    }

    private static string Key(Guid listId, Guid userId) => listId.ToString("N") + ":" + userId.ToString("N");

    private Dictionary<string, ReadinessReport> Load()
    {
        if (_reports is not null)
        {
            return _reports;
        }

        try
        {
            _reports = File.Exists(_path)
                ? JsonSerializer.Deserialize<Dictionary<string, ReadinessReport>>(File.ReadAllText(_path), JsonOptions)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            _reports = null;
        }

        return _reports ??= new Dictionary<string, ReadinessReport>();
    }
}
