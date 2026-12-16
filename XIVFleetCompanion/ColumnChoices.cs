using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace XIVFleetCompanion;

/// <summary>A table's chosen columns, shared by the app and every PC: the columns shown, in order, and the ones the table
/// had when they were chosen (a column added since shows until it's hidden). A table's own columns by label, as the app's
/// and the plugin's keys differ but their labels match (the parity check); one added from the master list by its key
/// ("x_gil"), the same on both, as its label can be one of the table's own.</summary>
public sealed record ColumnChoice(List<string> Shown, List<string> Known);

/// <summary>The tables' column choices, kept in the database (tier3_settings "columns:&lt;table&gt;", as the app's
/// ipc/column-choices.js), so the app and the plugin show the same columns.</summary>
public static class ColumnChoices
{
    public const string Prefix = "columns:";

    // The app's names for the plugin's tables where they differ.
    private static readonly Dictionary<string, string> AppNames = new()
    {
        ["fcs"] = "fcDirectory",
        ["inventoryCharacters"] = "characterInventory",
        ["inventoryFcs"] = "fcInventory",
        ["inventoryTotals"] = "fleetInventory",
        ["marketUnsold"] = "marketListings",
        ["parts"] = "partsDetail",
        ["partsCraft"] = "partsSummary",
    };

    /// <summary>The name a table's choice is shared under: the app's table name. The plugin's tables with prices
    /// ("Live", "Priced") or Look ahead ("Ahead") are the app's one table with those columns added.</summary>
    public static string SharedName(string tableId)
    {
        var name = tableId;
        foreach (var ending in new[] { "Live", "Priced", "Ahead" })
            if (name.Length > ending.Length && name.EndsWith(ending, StringComparison.Ordinal)) { name = name[..^ending.Length]; break; }
        return AppNames.TryGetValue(name, out var app) ? app : name;
    }

    public static ColumnChoice? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            List<string>? List(string name) => root.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList() : null;
            var shown = List("shown");
            return shown == null ? null : new ColumnChoice(shown, List("known") ?? new List<string>());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string Write(ColumnChoice choice) => JsonSerializer.Serialize(new { shown = choice.Shown, known = choice.Known });

    /// <summary>A new choice made on one table (shown: its labels in order; labels: every column it has; known: its own
    /// columns), keeping what the saved choice says about columns this table doesn't have (another version of it, with
    /// prices or Look ahead, or the other side's): each stays after the column it followed.</summary>
    public static ColumnChoice Merge(ColumnChoice? old, IReadOnlyList<string> shown, IReadOnlyCollection<string> labels, IEnumerable<string> known)
    {
        var result = shown.Distinct().ToList();
        if (old != null)
        {
            var have = new HashSet<string>(labels);
            for (var i = 0; i < old.Shown.Count; i++)
            {
                var label = old.Shown[i];
                if (have.Contains(label) || result.Contains(label)) continue;
                var before = old.Shown.Take(i).LastOrDefault(result.Contains);
                result.Insert(before == null ? 0 : result.IndexOf(before) + 1, label);
            }
        }
        var knownAll = (old?.Known ?? new List<string>()).Concat(known).Distinct().ToList();
        return new ColumnChoice(result, knownAll);
    }
}
