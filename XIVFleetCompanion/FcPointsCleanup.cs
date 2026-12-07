using System.Data.Common;
using System.Threading.Tasks;

namespace XIVFleetCompanion
{
    /// <summary>
    /// One-time clean-up of FC points recorded as 0 by mistake (plugin before 2.7.5): just after AutoRetainer logs a
    /// character in, FC Tracker can give 0 for a Free Company whose points it hasn't read yet, and that 0 was recorded, so
    /// Trends dipped by the Free Company's whole points for an hour or so. Takes out of the Trends history an FC points 0
    /// with real (above 0) points before and after it for the same Free Company (or FC leader); a 0 with nothing real
    /// after it, and everything else, stays. Once per database, on PostgreSQL and the fleet file alike: the app does the
    /// same (db/fc-points-cleanup.js) under the same marker, so whichever runs first does it and the other skips it.
    /// </summary>
    public static class FcPointsCleanup
    {
        public const string DoneKey = "fc_points_zeros_cleanup_done";

        private const string DeleteSql = @"
            DELETE FROM companion_metric_history
            WHERE metric = 'fc_points' AND value = 0
              AND EXISTS (SELECT 1 FROM companion_metric_history b
                          WHERE b.subject_type = companion_metric_history.subject_type AND b.subject_id = companion_metric_history.subject_id
                            AND b.metric = 'fc_points' AND b.recorded_at < companion_metric_history.recorded_at AND b.value > 0)
              AND EXISTS (SELECT 1 FROM companion_metric_history a
                          WHERE a.subject_type = companion_metric_history.subject_type AND a.subject_id = companion_metric_history.subject_id
                            AND a.metric = 'fc_points' AND a.recorded_at > companion_metric_history.recorded_at AND a.value > 0)";

        /// <summary>Runs it unless it has run on this database already: how many rows went, or null when it had run.</summary>
        public static async Task<int?> RunOnceAsync(DbConnection conn, double now)
        {
            var file = Db.IsFile(conn);
            await using var tx = await conn.BeginTransactionAsync();
            await using (var cmd = Db.Cmd("SELECT 1 FROM fleet_economics_settings WHERE setting_key = @key", conn, tx))
            {
                Db.Add(cmd, "key", DoneKey);
                if (await cmd.ExecuteScalarAsync() != null) return null;
            }
            var removed = await Db.Exec(conn, DeleteSql, tx);
            await Db.Exec(conn, file
                    ? "INSERT INTO fleet_economics_settings (setting_key, setting_value, updated_at) VALUES (@key, 1, @now) ON CONFLICT (setting_key) DO NOTHING"
                    : "INSERT INTO fleet_economics_settings (setting_key, setting_value, updated_at) VALUES (@key, 1, now()) ON CONFLICT (setting_key) DO NOTHING",
                tx, ("key", DoneKey), ("now", now));
            await tx.CommitAsync();
            return removed;
        }
    }
}
