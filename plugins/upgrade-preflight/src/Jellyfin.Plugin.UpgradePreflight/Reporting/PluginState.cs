using System;
using System.Text.Json;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.UpgradePreflight.Reporting;

/// <summary>
/// A plugin's status and auto-update setting as they will be after the next restart.
/// </summary>
/// <remarks>
/// After an admin installs, updates or disables a plugin, Jellyfin sets its in-memory
/// status to Restart and its in-memory AutoUpdate to false (PluginManager.ProcessAlternative
/// and ChangePluginState), until the server restarts. The real values are in meta.json on
/// disk, so for a plugin in the Restart state we read them from there.
/// </remarks>
internal static class PluginState
{
    /// <summary>Returns the effective state.</summary>
    /// <param name="memoryStatus">Status the plugin manager reports.</param>
    /// <param name="memoryAutoUpdate">AutoUpdate the plugin manager reports.</param>
    /// <param name="readMetaJson">Reads meta.json; returns null if it cannot be read. Only called for the Restart state.</param>
    public static (PluginStatus Status, bool AutoUpdate) Effective(PluginStatus memoryStatus, bool memoryAutoUpdate, Func<string?> readMetaJson)
    {
        ArgumentNullException.ThrowIfNull(readMetaJson);
        if (memoryStatus != PluginStatus.Restart)
        {
            return (memoryStatus, memoryAutoUpdate);
        }

        var json = readMetaJson();
        return json is null ? (PluginStatus.Active, true) : Parse(json);
    }

    /// <summary>
    /// Reads "status" and "autoUpdate" from meta.json text. Missing or unreadable values mean
    /// Active and true, which are Jellyfin's defaults for a freshly installed package.
    /// </summary>
    public static (PluginStatus Status, bool AutoUpdate) Parse(string metaJson)
    {
        var status = PluginStatus.Active;
        var autoUpdate = true;
        try
        {
            using var doc = JsonDocument.Parse(metaJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return (status, autoUpdate);
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, "autoUpdate", StringComparison.OrdinalIgnoreCase))
                {
                    autoUpdate = prop.Value.ValueKind != JsonValueKind.False;
                }
                else if (string.Equals(prop.Name, "status", StringComparison.OrdinalIgnoreCase))
                {
                    status = ParseStatus(prop.Value);
                }
            }
        }
        catch (JsonException)
        {
        }

        // A file on disk never legitimately says Restart; treat it as Active.
        return (status == PluginStatus.Restart ? PluginStatus.Active : status, autoUpdate);
    }

    private static PluginStatus ParseStatus(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String
            && Enum.TryParse<PluginStatus>(value.GetString(), ignoreCase: true, out var named)
            && Enum.IsDefined(named))
        {
            return named;
        }

        if (value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var number)
            && Enum.IsDefined(typeof(PluginStatus), number))
        {
            return (PluginStatus)number;
        }

        return PluginStatus.Active;
    }
}
