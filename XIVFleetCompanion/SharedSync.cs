using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;

namespace XIVFleetCompanion
{
    /// <summary>
    /// Characters synced by more than one setup of the plugin, as the app's characters/shared-sync.js: each sync stamps a
    /// character with the label of the setup that sent it and replaces its subs with what that setup's AutoRetainer knows,
    /// so two setups that both know a character (an old copy left in one AutoRetainer) keep overwriting each other. The
    /// database logs every account label change (companion_character_changes), and such a character's label keeps going
    /// back to one it had: Account 1 -> Account 2 -> Account 1. A label renamed once, or twice to new names, is not this.
    /// The fleet file keeps no such log, so there it finds none (as the app).
    /// </summary>
    public static class SharedSync
    {
        public const int WindowDays = 3;

        public sealed record Change(string Cid, DateTime ChangedAt, string? OldValue, string? NewValue);

        /// <summary>A character whose label went back to one it had: each label it switched between (in the order first
        /// seen), how many switches, and the newest.</summary>
        public sealed record Character(string Cid, List<string> Labels, int Switches, DateTime Last);

        /// <summary>The characters whose label went back to one it had before, newest switch first.</summary>
        public static List<Character> SharedCharacters(IEnumerable<Change> changes)
        {
            var found = new List<Character>();
            foreach (var group in changes.GroupBy(c => c.Cid))
            {
                var list = group.OrderBy(c => c.ChangedAt).ToList();
                var had = new HashSet<string>();
                var labels = new List<string>();
                var back = false;
                foreach (var c in list)
                {
                    var from = c.OldValue ?? "";
                    var to = c.NewValue ?? "";
                    if (!labels.Contains(from)) labels.Add(from);
                    had.Add(from);
                    if (had.Contains(to)) back = true;
                    if (!labels.Contains(to)) labels.Add(to);
                }
                if (back) found.Add(new Character(group.Key, labels, list.Count, list[^1].ChangedAt));
            }
            return found.OrderByDescending(c => c.Last).ThenBy(c => c.Cid, StringComparer.Ordinal).ToList();
        }

        /// <summary>The characters synced by more than one setup in the last <see cref="WindowDays"/> days.</summary>
        public static async Task<List<Character>> Read(DbConnection conn)
        {
            if (Db.IsFile(conn)) return new List<Character>();
            await using (var has = Db.Cmd("SELECT to_regclass('companion_character_changes') IS NOT NULL", conn))
            {
                if (await has.ExecuteScalarAsync() is not true) return new List<Character>();
            }
            var changes = new List<Change>();
            await using var cmd = Db.Cmd($@"SELECT cid::text, changed_at, old_value, new_value FROM companion_character_changes
                WHERE field = 'account_label' AND changed_at > now() - interval '{WindowDays} days'", conn);
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                changes.Add(new Change(r.GetString(0), r.GetDateTime(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)));
            return SharedCharacters(changes);
        }
    }
}
