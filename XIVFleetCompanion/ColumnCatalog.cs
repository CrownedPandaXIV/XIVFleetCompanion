using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace XIVFleetCompanion
{
    /// <summary>
    /// The master list of extra columns a table can offer, as the app's (shared/column-catalog.js), and the query that
    /// reads them. A table shows rows about one kind of thing (its subject): a character or a Free Company. Rows that
    /// belong to a character (subs, retainers) use the character's columns through their owner. Values are read only
    /// for the extra columns someone has added.
    /// </summary>
    public static class ColumnCatalog
    {
        public enum Subject { Character, Fc }
        public enum Kind { Text, Number, Date }

        /// <summary>One extra column: Select is SQL over the aliases its subject's joins give; Needs names those joins.</summary>
        public sealed record Entry(string Key, string Label, string Group, Kind Type, string Select, params string[] Needs);

        public const string FcChestCeruleumItemId = "10155"; // Ceruleum Tank

        // Character: s = the character's current row, h = housing, k = city name, rg = retainers' gil, sb = subs built,
        // cc = ceruleum in the character's FC chest.
        public static readonly IReadOnlyList<Entry> CharacterColumns = new List<Entry>
        {
            new("x_world", "World", "Character", Kind.Text, "s.world"),
            new("x_account", "Account", "Character", Kind.Text, "s.account_label"),
            new("x_gil", "Gil", "Character", Kind.Number, "s.gil"),
            new("x_ceruleum", "Ceruleum", "Character", Kind.Number, "s.ceruleum"),
            new("x_repair_kits", "Repair Kits", "Character", Kind.Number, "s.repair_kits"),
            new("x_retainers", "Retainers", "Character", Kind.Number, "s.retainer_count"),
            new("x_retainer_gil", "Retainer Gil (total)", "Character", Kind.Number, "rg.gil", "rg"),
            new("x_submarines", "Submarines", "Character", Kind.Number, "s.submarine_count"),
            new("x_subs_built", "Subs Built", "Character", Kind.Number, "sb.n", "sb"),
            new("x_sub_slots", "Sub Slots", "Character", Kind.Number, "s.num_sub_slots"),
            new("x_last_synced", "Last Synced", "Character", Kind.Date, "s.last_synced_at"),
            new("x_house", "House", "Character", Kind.Text,
                "CASE WHEN h.has_house THEN coalesce(k.city_name, 'City ' || h.house_city) || ' W' || h.house_ward || ' P' || h.house_plot END", "h", "k"),
            new("x_fc_name", "Free Company", "Free Company", Kind.Text, "h.fc_name", "h"),
            new("x_fc_leader", "FC Leader", "Free Company", Kind.Text, "h.fc_master", "h"),
            new("x_fc_points", "FC Points", "Free Company", Kind.Number, "h.fc_points", "h"),
            new("x_fc_rank", "FC Rank", "Free Company", Kind.Number, "h.fc_rank", "h"),
            new("x_fc_members", "FC Members", "Free Company", Kind.Number, "h.total_members", "h"),
            new("x_fc_chest_ceruleum", "Ceruleum in FC Chest", "Free Company", Kind.Number, "cc.n", "cc"),
        };

        // Free Company: ids = every FC known, f = its latest housing row, m = tracked members' totals (characters whose
        // current Free Company this is), mr = those members' retainer gil, cc = ceruleum in the FC chest.
        public static readonly IReadOnlyList<Entry> FcColumns = new List<Entry>
        {
            new("x_fc_rank", "Rank", "Free Company", Kind.Number, "f.fc_rank", "f"),
            new("x_fc_founded", "Founded", "Free Company", Kind.Date, "f.fc_founding_date", "f"),
            new("x_account", "Account", "Free Company", Kind.Text, "m.account", "m"),
            new("x_members_tracked", "Tracked Members", "Members' totals", Kind.Number, "m.n", "m"),
            new("x_members_gil", "Gil (members total)", "Members' totals", Kind.Number, "m.gil", "m"),
            new("x_members_ceruleum", "Ceruleum (members total)", "Members' totals", Kind.Number, "m.ceruleum", "m"),
            new("x_members_repair_kits", "Repair Kits (members total)", "Members' totals", Kind.Number, "m.repair_kits", "m"),
            new("x_members_retainers", "Retainers (members total)", "Members' totals", Kind.Number, "m.retainers", "m"),
            new("x_members_retainer_gil", "Retainer Gil (members total)", "Members' totals", Kind.Number, "mr.gil", "mr"),
            new("x_members_submarines", "Submarines (members total)", "Members' totals", Kind.Number, "m.subs", "m"),
            new("x_chest_ceruleum", "Ceruleum (in FC chest)", "FC chest", Kind.Number, "cc.n", "cc"),
        };

        public static IReadOnlyList<Entry> For(Subject subject) => subject == Subject.Fc ? FcColumns : CharacterColumns;

        // The ceruleum tanks in an FC chest's stacks (fc.: the stack's alias, or none).
        private static string ChestTanks(string at = "") =>
            $"CAST({at}item_id AS TEXT) = '{FcChestCeruleumItemId}' AND {at}sorted_container BETWEEN 20000 AND 20004";

        private static readonly (string Name, string Sql)[] CharacterJoins =
        {
            ("h", "LEFT JOIN companion_character_housing h ON h.cid = s.cid"),
            ("k", "LEFT JOIN housing_key_city_lookup k ON k.city_id = h.house_city"),
            ("rg", "LEFT JOIN LATERAL (SELECT sum(rl.gil)::bigint AS gil FROM companion_retainer_lookup rl WHERE rl.owner_cid = s.cid) rg ON true"),
            ("sb", "LEFT JOIN LATERAL (SELECT count(*)::int AS n FROM companion_submarine_snapshot sub WHERE sub.cid = s.cid AND sub.level > 0) sb ON true"),
            ("cc", "LEFT JOIN LATERAL (SELECT sum(fc.quantity)::bigint AS n FROM companion_fc_inventory_snapshot fc WHERE fc.fc_id = s.fc_id AND " + ChestTanks("fc.") + ") cc ON true"),
        };

        // The fleet file has no LATERAL: each total worked out per character and joined, with the same zeros (a count of
        // nothing is 0, a sum of nothing empty).
        private static readonly (string Name, string Sql)[] FileCharacterJoins =
        {
            CharacterJoins[0],
            CharacterJoins[1],
            ("rg", "LEFT JOIN (SELECT owner_cid, sum(gil) AS gil FROM companion_retainer_lookup GROUP BY owner_cid) rg ON rg.owner_cid = s.cid"),
            ("sb", "LEFT JOIN (SELECT c.cid, (SELECT count(*) FROM companion_submarine_snapshot sub WHERE sub.cid = c.cid AND sub.level > 0) AS n FROM companion_character_current c) sb ON sb.cid = s.cid"),
            ("cc", "LEFT JOIN (SELECT fc_id, sum(quantity) AS n FROM companion_fc_inventory_snapshot WHERE " + ChestTanks() + " GROUP BY fc_id) cc ON cc.fc_id = s.fc_id"),
        };

        private static readonly (string Name, string Sql)[] FcJoins =
        {
            ("f", @"LEFT JOIN (SELECT DISTINCT ON (fc_id) fc_id, fc_rank, fc_founding_date FROM companion_character_housing
                WHERE fc_id IS NOT NULL ORDER BY fc_id, updated_at DESC) f ON f.fc_id = ids.id"),
            ("m", @"LEFT JOIN LATERAL (SELECT count(*)::int AS n, sum(gil)::bigint AS gil, sum(ceruleum)::bigint AS ceruleum,
                sum(repair_kits)::bigint AS repair_kits, sum(retainer_count)::bigint AS retainers,
                sum(submarine_count)::bigint AS subs, (array_agg(DISTINCT account_label))[1] AS account
                FROM cur WHERE cur.fc_id = ids.id) m ON true"),
            ("mr", @"LEFT JOIN LATERAL (SELECT sum(rl.gil)::bigint AS gil FROM companion_retainer_lookup rl
                WHERE rl.owner_cid IN (SELECT cid FROM cur WHERE cur.fc_id = ids.id)) mr ON true"),
            ("cc", "LEFT JOIN LATERAL (SELECT sum(fc.quantity)::bigint AS n FROM companion_fc_inventory_snapshot fc WHERE fc.fc_id = ids.id AND " + ChestTanks("fc.") + ") cc ON true"),
        };

        private static readonly (string Name, string Sql)[] FileFcJoins =
        {
            ("f", @"LEFT JOIN (SELECT h.fc_id, h.fc_rank, h.fc_founding_date FROM companion_character_housing h
                WHERE h.fc_id IS NOT NULL AND h.updated_at = (SELECT max(h2.updated_at) FROM companion_character_housing h2 WHERE h2.fc_id = h.fc_id)
                GROUP BY h.fc_id) f ON f.fc_id = ids.id"),
            ("m", @"LEFT JOIN (SELECT i.id AS fc_id, count(cur.cid) AS n, sum(cur.gil) AS gil, sum(cur.ceruleum) AS ceruleum,
                sum(cur.repair_kits) AS repair_kits, sum(cur.retainer_count) AS retainers, sum(cur.submarine_count) AS subs,
                min(cur.account_label) AS account
                FROM ids i LEFT JOIN cur ON cur.fc_id = i.id GROUP BY i.id) m ON m.fc_id = ids.id"),
            ("mr", @"LEFT JOIN (SELECT cur.fc_id, sum(rl.gil) AS gil FROM companion_retainer_lookup rl JOIN cur ON rl.owner_cid = cur.cid
                GROUP BY cur.fc_id) mr ON mr.fc_id = ids.id"),
            ("cc", "LEFT JOIN (SELECT fc_id, sum(quantity) AS n FROM companion_fc_inventory_snapshot WHERE " + ChestTanks() + " GROUP BY fc_id) cc ON cc.fc_id = ids.id"),
        };

        /// <summary>The query for these columns of every character or Free Company: an id column, then one per column.</summary>
        public static string Sql(Subject subject, IReadOnlyList<Entry> columns, bool file)
        {
            var needed = columns.SelectMany(c => c.Needs).ToHashSet();
            var joins = subject == Subject.Fc ? (file ? FileFcJoins : FcJoins) : (file ? FileCharacterJoins : CharacterJoins);
            var joinSql = string.Join("\n", joins.Where(j => needed.Contains(j.Name)).Select(j => j.Sql));
            var selects = string.Join(", ", columns.Select(c => $"{c.Select} AS \"{c.Key}\""));
            if (subject == Subject.Character)
                return $"SELECT {(file ? "CAST(s.cid AS TEXT)" : "s.cid::text")} AS id, {selects}\nFROM companion_character_current s\n{joinSql}";
            return $@"WITH cur AS (SELECT cid, fc_id, gil, ceruleum, repair_kits, retainer_count, submarine_count, account_label
                FROM companion_character_current WHERE fc_id IS NOT NULL),
            ids AS (SELECT fc_id AS id FROM companion_character_housing WHERE fc_id IS NOT NULL
                UNION SELECT fc_id FROM companion_character_current WHERE fc_id IS NOT NULL)
            SELECT {(file ? "CAST(ids.id AS TEXT)" : "ids.id::text")} AS id, {selects}
            FROM ids
            {joinSql}";
        }

        private static readonly Regex Lead = new(@"-?\d+(?:\.\d+)?", RegexOptions.CultureInvariant);

        /// <summary>A value as the column's type: a number (one stored as text, "Rank 8": its first number), a time in UTC,
        /// or text; null for none.</summary>
        public static object? Shape(DbDataReader r, int i, Kind type)
        {
            if (r.IsDBNull(i)) return null;
            var raw = r.GetValue(i);
            switch (type)
            {
                case Kind.Number:
                    if (raw is string s)
                    {
                        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) return parsed;
                        var m = Lead.Match(s);
                        return m.Success ? double.Parse(m.Value, CultureInfo.InvariantCulture) : null;
                    }
                    return Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                case Kind.Date:
                    return Db.Time(r, i);
                default:
                    return Convert.ToString(raw, CultureInfo.InvariantCulture);
            }
        }

        /// <summary>The chosen columns of every character or Free Company, by id ("123"), then by column key.</summary>
        public static async Task<Dictionary<string, Dictionary<string, object?>>> Read(DbConnection conn, Subject subject, IEnumerable<string> keys)
        {
            var wanted = keys.ToHashSet();
            var columns = For(subject).Where(c => wanted.Contains(c.Key)).ToList();
            var values = new Dictionary<string, Dictionary<string, object?>>();
            if (columns.Count == 0) return values;
            await using var cmd = Db.Cmd(Sql(subject, columns, Db.IsFile(conn)), conn);
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                var entry = new Dictionary<string, object?>();
                for (var i = 0; i < columns.Count; i++) entry[columns[i].Key] = Shape(r, i + 1, columns[i].Type);
                values[r.GetString(0)] = entry;
            }
            return values;
        }

        /// <summary>A value as its cell reads: a number with separators, a local date and time, or the text; "—" for none.</summary>
        public static string Format(object? value) => value switch
        {
            null => "—",
            double d => d == Math.Floor(d) ? d.ToString("N0", CultureInfo.CurrentCulture) : d.ToString("#,0.###", CultureInfo.CurrentCulture),
            DateTime t => t.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
            _ => value.ToString() ?? "—",
        };
    }

    /// <summary>
    /// The extra columns' values while tables show them: each table says which it shows as it's drawn (Want), and the
    /// values of every column wanted are read in the background, again every minute while wanted.
    /// </summary>
    public sealed class ColumnExtras
    {
        public static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

        private sealed class State
        {
            public readonly HashSet<string> Wanted = new();
            public HashSet<string> Loaded = new();
            public Dictionary<string, Dictionary<string, object?>> Values = new();
            public DateTime AskedAt = DateTime.MinValue;
            public bool Reading;
            public string? Error;
        }

        private readonly object gate = new();
        private readonly Dictionary<ColumnCatalog.Subject, State> states = new()
        {
            [ColumnCatalog.Subject.Character] = new State(),
            [ColumnCatalog.Subject.Fc] = new State(),
        };
        private readonly Func<Func<DbConnection, Task>, Task> run;

        /// <param name="run">Runs a read on a connection of its own (FleetReader's).</param>
        public ColumnExtras(Func<Func<DbConnection, Task>, Task> run) => this.run = run;

        /// <summary>A table shows these extra columns: read them when they haven't been yet, or not for a minute.</summary>
        public void Want(ColumnCatalog.Subject subject, IEnumerable<string> keys)
        {
            string[] read;
            lock (gate)
            {
                var s = states[subject];
                foreach (var k in keys) s.Wanted.Add(k);
                if (s.Wanted.Count == 0 || s.Reading) return;
                if (s.Wanted.IsSubsetOf(s.Loaded) && DateTime.UtcNow - s.AskedAt < Every) return;
                // A failed read is tried again after a minute, not at every frame.
                if (s.Error != null && DateTime.UtcNow - s.AskedAt < Every) return;
                s.Reading = true;
                s.AskedAt = DateTime.UtcNow;
                read = s.Wanted.ToArray();
            }
            Task.Run(async () =>
            {
                Dictionary<string, Dictionary<string, object?>>? values = null;
                string? error = null;
                try
                {
                    await run(async conn => values = await ColumnCatalog.Read(conn, subject, read));
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }
                lock (gate)
                {
                    var s = states[subject];
                    s.Reading = false;
                    s.Error = error;
                    if (values != null)
                    {
                        s.Values = values;
                        s.Loaded = read.ToHashSet();
                    }
                }
            });
        }

        /// <summary>A column's value for one character or Free Company: loaded false while it's still being read.</summary>
        public (object? Value, bool Loaded) Get(ColumnCatalog.Subject subject, string? id, string key)
        {
            lock (gate)
            {
                var s = states[subject];
                if (!s.Loaded.Contains(key)) return (null, s.Error != null);
                return (id != null && s.Values.TryGetValue(id, out var entry) && entry.TryGetValue(key, out var v) ? v : null, true);
            }
        }

        /// <summary>Why the last read failed (null: it didn't).</summary>
        public string? Error(ColumnCatalog.Subject subject)
        {
            lock (gate) return states[subject].Error;
        }
    }
}
