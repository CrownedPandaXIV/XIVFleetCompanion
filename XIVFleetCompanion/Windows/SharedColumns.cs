using System;
using System.Collections.Generic;
using System.Linq;

namespace XIVFleetCompanion.Windows;

/// <summary>The tables' column choices as shared with the app and the other PCs (ColumnChoices): what the database last
/// said, and a choice just made here until the database says the same (or for two minutes, if it never does).</summary>
internal static class SharedColumns
{
    /// <summary>The choices last read from the database (null: not read, or the database doesn't have them yet).</summary>
    public static IReadOnlyDictionary<string, ColumnChoice>? FromDatabase { get; set; }

    /// <summary>Saves a choice for the app and the other PCs (shown null: back to the table's own columns).</summary>
    public static Action<string, IReadOnlyList<string>?, IReadOnlyCollection<string>, IReadOnlyList<string>>? Save { get; set; }

    private static readonly Dictionary<string, (ColumnChoice? Choice, DateTime At)> pending = new();

    /// <summary>A table's shared choice: Has false when nothing is shared for it (its own saved choice applies), else
    /// the choice (null: reset to the table's own columns).</summary>
    public static (bool Has, ColumnChoice? Choice) Get(string table)
    {
        var saved = FromDatabase != null && FromDatabase.TryGetValue(table, out var c) ? c : null;
        if (pending.TryGetValue(table, out var p))
        {
            if (DateTime.Now - p.At < TimeSpan.FromMinutes(2) && !Same(saved, p.Choice)) return (true, p.Choice);
            pending.Remove(table);
        }
        return saved != null ? (true, saved) : (false, null);
    }

    /// <summary>A choice made here: shown at once, and saved for everyone.</summary>
    public static void Choose(string table, IReadOnlyList<string>? shown, IReadOnlyCollection<string> labels, IReadOnlyList<string> known)
    {
        var before = FromDatabase != null && FromDatabase.TryGetValue(table, out var c) ? c : null;
        pending[table] = (shown == null ? null : ColumnChoices.Merge(before, shown, labels, known), DateTime.Now);
        Save?.Invoke(table, shown, labels, known);
    }

    private static bool Same(ColumnChoice? a, ColumnChoice? b) =>
        a == null || b == null ? a == b : a.Shown.SequenceEqual(b.Shown) && a.Known.SequenceEqual(b.Known);
}
