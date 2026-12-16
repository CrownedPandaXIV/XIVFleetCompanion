using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace XIVFleetCompanion;

/// <summary>
/// Whether this copy's "Fleet" entry is still the info bar's live one. After the plugin updates, the old copy's
/// entry is removed a little later (Dalamud doesn't remove it at once), and the new copy can be handed that entry: it
/// then stays in the bar's list while marked for removal, and the "Fleet" line disappears until the game restarts.
/// Dalamud keeps that mark to itself (ShouldBeRemoved), so it is read by name; if a Dalamud update renames it, only
/// the list is checked, as before.
/// </summary>
public static class InfoBarEntry
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>Why the entry isn't the live one (null: it is): no longer in the bar's list, or marked for removal.</summary>
    public static string? NotLive(object? entry, IEnumerable<object> entries)
    {
        if (entry == null || !entries.Any(e => ReferenceEquals(e, entry))) return "it was no longer in the info bar";
        if (Flag(entry, "ShouldBeRemoved") == true) return "it was marked for removal (the copy before the update removing it)";
        return null;
    }

    /// <summary>A true/false property read by name; null when there's none (or it can't be read).</summary>
    public static bool? Flag(object entry, string name)
    {
        try { return entry.GetType().GetProperty(name, Any)?.GetValue(entry) as bool?; }
        catch { return null; }
    }
}
