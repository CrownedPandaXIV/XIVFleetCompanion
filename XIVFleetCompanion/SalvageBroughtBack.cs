using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace XIVFleetCompanion
{
    // Salvage brought back, as the app's (characters/salvage-brought-back.js): the salvage every voyage recorded brought
    // back (companion_voyage_loot, from Submarine Tracker), at the fixed salvage prices, since the first voyage that
    // brought any. It doesn't drop when salvage is sold or moved to another character, unlike what's held. On the
    // Salvage page (with each month on hover and a figure per account) and the Summary, under what's held.

    /// <summary>What was read: Value null before any voyage brought salvage back.</summary>
    public sealed record BroughtBackRead(BroughtBack? Value);

    public sealed record BroughtBackPart(string Key, string? Label, double Gil, long Pieces, int Voyages);

    /// <summary>Since: the first voyage that brought salvage back (UTC). Voyages: every voyage since then. Months: oldest
    /// first, local time (Key "2026-10", Label "Oct 2026"). Accounts: by name, no label (Ungrouped) last.</summary>
    public sealed record BroughtBack(DateTime Since, double Gil, long Pieces, int Voyages, List<BroughtBackPart> Months, List<BroughtBackPart> Accounts)
    {
        public string SinceText => Since.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

        /// <summary>The hover: one line a month.</summary>
        public string MonthsText => string.Join("\n", new[] { "Brought back each month:" }.Concat(Months.Select(m =>
            $"{m.Label}: {N(m.Gil)} gil ({Count(m.Pieces, "piece", "pieces")}, {Count(m.Voyages, "voyage", "voyages")})")));

        /// <summary>The Salvage page's line.</summary>
        public string Line => $"Brought back since {SinceText}: {N(Gil)} gil, {Count(Pieces, "piece", "pieces")} from {Count(Voyages, "voyage", "voyages")}.";

        /// <summary>A figure per account, when there's more than one.</summary>
        public string? AccountsLine => Accounts.Count < 2 ? null : string.Join(" · ", Accounts.Select(a => $"{a.Label ?? "Ungrouped"}: {N(a.Gil)} gil"));

        private static string N(double v) => Math.Round(v).ToString("N0", CultureInfo.InvariantCulture);
        private static string Count(long n, string one, string many) => $"{n.ToString("N0", CultureInfo.InvariantCulture)} {(n == 1 ? one : many)}";
    }

    public static class SalvageBroughtBack
    {
        /// <summary>Salvage's fixed prices (the Salvage page's).</summary>
        public static readonly IReadOnlyDictionary<int, int> Prices = new SortedDictionary<int, int>
        {
            [22500] = 8000, [22501] = 9000, [22502] = 10000, [22503] = 13000, [22504] = 27000, [22505] = 28500, [22506] = 30000, [22507] = 34500,
        };

        private static readonly string[] MonthNames = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };

        /// <summary>One row per voyage, with its salvage pieces and their gil, and the account of the character its Free
        /// Company's chest is counted on (the views' holders: the FC's leader when tracked, else the first in roster order).</summary>
        public static string Sql(bool file)
        {
            var ids = string.Join(", ", Prices.Keys);
            string PiecesOf(string item, string count) => $"CASE WHEN l.{item} IN ({ids}) THEN coalesce(l.{count}, 0) ELSE 0 END";
            string GilOf(string item, string count) => $"CASE l.{item} {string.Join(" ", Prices.Select(p => $"WHEN {p.Key} THEN {p.Value}"))} ELSE 0 END * coalesce(l.{count}, 0)";
            var c = file ? "" : " COLLATE \"C\"";
            return $@"
WITH holders AS (
  SELECT fc_id, cid FROM (
    SELECT CAST(c.fc_id AS TEXT) AS fc_id, c.cid,
           row_number() OVER (PARTITION BY c.fc_id
             ORDER BY CASE WHEN h.fc_master IS NOT NULL AND c.name IS NOT NULL AND lower(c.name) = lower(h.fc_master) THEN 0 ELSE 1 END,
                      so.sort_index NULLS LAST, c.name{c} NULLS LAST, CAST(c.cid AS TEXT){c}) AS rn
    FROM companion_character_current c
    LEFT JOIN character_sort_order so ON so.cid = c.cid
    LEFT JOIN companion_character_housing h ON h.cid = c.cid AND h.fc_id = c.fc_id
    WHERE c.fc_id IS NOT NULL AND c.fc_id <> 0) ranked
  WHERE rn = 1
),
voyages AS (
  SELECT CAST(l.fc_id AS TEXT) AS fc_id, l.sub_register, l.returned_at,
         sum({PiecesOf("primary_item", "primary_count")} + {PiecesOf("additional_item", "additional_count")}) AS salvage_pieces,
         sum({GilOf("primary_item", "primary_count")} + {GilOf("additional_item", "additional_count")}) AS gil
  FROM companion_voyage_loot l
  GROUP BY l.fc_id, l.sub_register, l.returned_at
)
SELECT v.returned_at, v.salvage_pieces, v.gil, ch.account_label
FROM voyages v
LEFT JOIN holders ho ON ho.fc_id = v.fc_id
LEFT JOIN companion_character_current ch ON ch.cid = ho.cid";
        }

        public static async Task<BroughtBackRead> ReadAll(DbConnection conn) => new(await Read(conn));

        public static async Task<BroughtBack?> Read(DbConnection conn)
        {
            var rows = new List<(DateTime At, long Pieces, double Gil, string? Account)>();
            await using var cmd = Db.Cmd(Sql(Db.IsFile(conn)), conn);
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                var account = r.IsDBNull(3) ? null : Convert.ToString(r.GetValue(3), CultureInfo.InvariantCulture);
                rows.Add((Db.Time(r, 0), r.IsDBNull(1) ? 0 : Convert.ToInt64(r.GetValue(1), CultureInfo.InvariantCulture),
                    r.IsDBNull(2) ? 0 : Convert.ToDouble(r.GetValue(2), CultureInfo.InvariantCulture), string.IsNullOrEmpty(account) ? null : account));
            }
            return Work(rows);
        }

        /// <summary>The totals from the voyages (At in UTC); null before any voyage brought salvage back.</summary>
        public static BroughtBack? Work(IEnumerable<(DateTime At, long Pieces, double Gil, string? Account)> voyages)
        {
            var all = voyages.ToList();
            var withSalvage = all.Where(v => v.Pieces > 0).ToList();
            if (withSalvage.Count == 0) return null;
            var since = withSalvage.Min(v => v.At);
            var counted = all.Where(v => v.At >= since).ToList();
            var months = counted.GroupBy(v => { var l = v.At.ToLocalTime(); return (l.Year, l.Month); })
                .OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Month)
                .Select(g => new BroughtBackPart($"{g.Key.Year:D4}-{g.Key.Month:D2}", $"{MonthNames[g.Key.Month - 1]} {g.Key.Year}", g.Sum(v => v.Gil), g.Sum(v => v.Pieces), g.Count()))
                .ToList();
            var accounts = counted.GroupBy(v => v.Account ?? "")
                .OrderBy(g => g.Key == "" ? 1 : 0).ThenBy(g => g.Key, StringComparer.CurrentCulture)
                .Select(g => new BroughtBackPart(g.Key, g.Key == "" ? null : g.Key, g.Sum(v => v.Gil), g.Sum(v => v.Pieces), g.Count()))
                .ToList();
            return new BroughtBack(since, counted.Sum(v => v.Gil), counted.Sum(v => v.Pieces), counted.Count, months, accounts);
        }
    }
}
