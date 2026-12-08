using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;

namespace XIVFleetCompanion
{
    /// <summary>
    /// The notes above the PCs page's table, as the app's (ipc/details.js get-pcs, characters/owner-skips.js): the
    /// database moved here from another PC and which games haven't switched over yet; accounts whose characters sync
    /// but no game has reported for; and characters no game syncs (the game a character last logged in on keeps
    /// syncing without it, usually because its AutoRetainer no longer has it).
    /// </summary>
    public static class PcNotes
    {
        /// <summary>The oldest plugin the app works with (the app's shared/plugin-version.js MIN_PLUGIN_VERSION).</summary>
        public const string MinPluginVersion = "0.14.0";
        /// <summary>How far behind its game's last sync a character must be to count: well over any sync interval.</summary>
        public static readonly TimeSpan Grace = TimeSpan.FromHours(1);
        /// <summary>Only games that have synced in this long count as still syncing.</summary>
        public static readonly TimeSpan Active = TimeSpan.FromHours(24);

        public sealed record Moved(string From, DateTime At, List<string> Waiting);
        public sealed record Unreported(string Account, int Characters, DateTime? LastSynced);
        public sealed record Skip(string Cid, string Name, string World, string Pc, string Label);
        public sealed record Notes(Moved? Moved, List<Unreported> Unreported, List<Skip> Skips);

        public sealed record CharacterLogin(string Cid, string Name, string World, DateTime? LastSynced, string? LoginPc, string? LoginLabel);

        /// <summary>The characters whose game is syncing without them, by name (the app's ownerSkips).</summary>
        public static List<Skip> OwnerSkips(IEnumerable<CharacterLogin> characters, IEnumerable<PcRow> setups, DateTime now)
        {
            var lastSync = new Dictionary<(string, string), DateTime>();
            foreach (var s in setups)
                if (s.LastSync is DateTime at) lastSync[(s.Pc, s.Account)] = at;
            var found = new List<Skip>();
            foreach (var c in characters)
            {
                if (string.IsNullOrEmpty(c.LoginPc)) continue;
                if (!lastSync.TryGetValue((c.LoginPc, c.LoginLabel ?? ""), out var setupAt)) continue;
                var charAt = c.LastSynced ?? DateTime.MinValue;
                if (now - setupAt <= Active && setupAt - charAt > Grace)
                    found.Add(new Skip(c.Cid, c.Name, c.World, c.LoginPc, c.LoginLabel ?? ""));
            }
            return found.OrderBy(s => s.Name, StringComparer.CurrentCulture).ToList();
        }

        /// <summary>When a game was last heard from: its last sync or its last read, whichever is newer.</summary>
        public static DateTime? LastSeen(PcRow p) =>
            p.LastSync is DateTime s && p.LastRead is DateTime r ? (s > r ? s : r) : p.LastSync ?? p.LastRead;

        /// <summary>The games that haven't been heard from since the move, as the PCs page names them.</summary>
        public static List<string> WaitingSince(IEnumerable<PcRow> pcs, DateTime movedAt) =>
            pcs.Where(p => LastSeen(p) is not DateTime seen || seen < movedAt)
                .Select(p => p.Account.Length > 0 ? $"{p.Pc} ({p.Account})" : p.Pc).ToList();

        public static async Task<Notes> Read(DbConnection conn)
        {
            var pcs = await FleetReader.ReadPcs(conn);
            var file = Db.IsFile(conn);

            // Accounts whose characters sync but no game has reported for.
            var unreported = new List<Unreported>();
            var reported = pcs.Select(p => p.Account).ToHashSet();
            await using (var cmd = Db.Cmd(@"SELECT coalesce(account_label, '') AS account_label, count(*) AS characters, max(last_synced_at) AS last_synced_at
                FROM companion_character_current GROUP BY coalesce(account_label, '') ORDER BY 1", conn))
            await using (var r = await cmd.ExecuteReaderAsync())
            {
                while (await r.ReadAsync())
                {
                    var account = r.IsDBNull(0) ? "" : Convert.ToString(r.GetValue(0), CultureInfo.InvariantCulture) ?? "";
                    if (reported.Contains(account)) continue;
                    unreported.Add(new Unreported(account, Convert.ToInt32(r.GetValue(1), CultureInfo.InvariantCulture), FleetReader.TimeAt(r, 2)));
                }
            }

            // Characters no game syncs.
            var characters = new List<CharacterLogin>();
            try
            {
                await using var cmd = Db.Cmd(@"SELECT c.cid, c.name, c.world, c.last_synced_at, l.pc_name, l.account_label
                    FROM companion_character_current c JOIN companion_character_login l ON l.cid = c.cid", conn);
                await using var r = await cmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                    characters.Add(new CharacterLogin(Convert.ToString(r.GetValue(0), CultureInfo.InvariantCulture) ?? "",
                        r.IsDBNull(1) ? "" : r.GetString(1), r.IsDBNull(2) ? "" : r.GetString(2), FleetReader.TimeAt(r, 3),
                        r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5)));
            }
            catch (Exception ex) when (ex is PostgresException { SqlState: "42P01" } || ex.Message.Contains("no such table", StringComparison.OrdinalIgnoreCase))
            {
                // A database without the logins yet: none found.
            }
            var skips = OwnerSkips(characters, pcs, DateTime.Now);

            // Moved here from another PC (the fleet file never moves between servers).
            Moved? moved = null;
            if (!file)
            {
                try
                {
                    await using var cmd = Db.Cmd("SELECT state, from_host, moved_at FROM companion_database_move WHERE id = 1", conn);
                    await using var r = await cmd.ExecuteReaderAsync();
                    if (await r.ReadAsync() && !r.IsDBNull(0) && r.GetString(0) == "arrived" && FleetReader.TimeAt(r, 2) is DateTime at)
                        moved = new Moved(r.IsDBNull(1) ? "" : r.GetString(1), at, WaitingSince(pcs, at));
                }
                catch (PostgresException ex) when (ex.SqlState == "42P01" || ex.SqlState == "42703")
                {
                    // A database without the move note (or its from_host and moved_at) yet.
                }
            }
            return new Notes(moved, unreported, skips);
        }
    }
}
