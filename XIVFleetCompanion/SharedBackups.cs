using Npgsql;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace XIVFleetCompanion
{
    /// <summary>
    /// Settings → Backups for a shared database, as the app's Settings → Backups: Back up now, the daily backup, the
    /// list with Test and Restore, Restore from a file, and Get the backup tools. The settings and the tools are the
    /// app's own (in %APPDATA%\XIV Fleet Companion), so a PC with both shares them. The app makes its daily backup with
    /// a Windows scheduled task; where that isn't set up (no app on this PC), a running game makes it instead, once it's
    /// due (and only one game, if several are running).
    /// </summary>
    public sealed class SharedBackups
    {
        public static string Folder => Path.GetDirectoryName(FileDatabase.DefaultPath)!;
        public static string SettingsFile => Path.Combine(Folder, "backups.json");
        public static string ToolsDir => Path.Combine(Folder, "postgres-tools");
        public const string AppTaskName = "XIV Fleet Companion backup";

        private readonly Func<PgLogin?> login;
        private readonly Func<bool> isShared;
        private readonly Action<string> log;
        private readonly Action restored;
        private DateTime nextDailyLook;
        // Daily backups that failed in a row (each waits longer before trying again), and the last failure logged.
        private int dailyFailures;
        private string? loggedDailyFailure;
        private bool? appTask;
        private DateTime appTaskLookedAt;

        /// <param name="restored">Called after every restore attempt, whatever came of it.</param>
        public SharedBackups(Func<PgLogin?> login, Func<bool> isShared, Action<string> log, Action? restored = null)
        {
            this.login = login;
            this.isShared = isShared;
            this.log = log;
            this.restored = restored ?? (() => { });
        }

        public bool Busy { get; private set; }

        /// <summary>What the last thing done said (or what's happening now).</summary>
        public string? Status { get; private set; }

        public bool StatusOk { get; private set; } = true;

        /// <summary>The last test's table counts (null before one).</summary>
        public List<PgBackups.TableCount>? TestRows { get; private set; }

        public PgBackups.Tools? Tools { get; private set; }
        public string? ToolsError { get; private set; }
        public bool ToolsLooked { get; private set; }

        /// <summary>Whether the app's scheduled task makes the daily backup on this PC (null: not known yet).</summary>
        public bool? AppTask => appTask;

        public (PgBackups.Settings Settings, PgBackups.LastResult? Last) Load() => PgBackups.Load(SettingsFile);

        /// <summary>Saves settings from the window: null when saved, else why not.</summary>
        public string? Save(PgBackups.Settings input)
        {
            var (s, error) = PgBackups.Validate(input);
            if (s == null) return error;
            PgBackups.Save(SettingsFile, s);
            ToolsLooked = false;
            return null;
        }

        /// <summary>Looks for PostgreSQL's tools again (after the bin folder changes, or the tools are fetched).</summary>
        public void FindTools()
        {
            ToolsLooked = true;
            var chosen = Load().Settings.PgBin;
            Task.Run(async () =>
            {
                var (tools, error) = await PgBackups.FindTools(chosen, ToolsDir);
                Tools = tools;
                ToolsError = error;
            });
        }

        private void Start(string doing, Func<PgBackups.Tools, PgLogin, Task<(bool Ok, string Message)>> work)
        {
            if (Busy) return;
            Busy = true;
            Status = doing;
            StatusOk = true;
            Task.Run(async () =>
            {
                try
                {
                    var l = login();
                    if (l == null) throw new InvalidOperationException("The database isn't set up yet (Settings → Database).");
                    var (tools, error) = await PgBackups.FindTools(Load().Settings.PgBin, ToolsDir, await PgBackups.ServerMajor(l));
                    Tools = tools;
                    ToolsError = error;
                    ToolsLooked = true;
                    if (tools == null) throw new InvalidOperationException(error);
                    var (ok, message) = await work(tools, l);
                    Status = message;
                    StatusOk = ok;
                }
                catch (Exception e)
                {
                    Status = e.Message;
                    StatusOk = false;
                }
                finally
                {
                    Busy = false;
                }
            });
        }

        private async Task<(bool, string)> MakeBackup(PgBackups.Tools tools, PgLogin l)
        {
            var settings = Load().Settings;
            var r = await PgBackups.BackupNow(tools, l, settings, DateTime.Now);
            PgBackups.SaveLast(SettingsFile, new PgBackups.LastResult(r.Ok, new DateTimeOffset(r.At).ToUnixTimeMilliseconds(), r.Message, r.File));
            return (r.Ok && r.CopyError == null, r.Message);
        }

        public void BackUpNow() => Start("Backing up...", MakeBackup);

        public void Test(string file)
        {
            TestRows = null;
            Start("Testing the backup (loading it into a temporary database)...", async (tools, l) =>
            {
                var r = await PgBackups.Test(tools, l, file);
                TestRows = r.Rows;
                return (r.Ok, r.Message);
            });
        }

        public void Restore(string file) => Start("Restoring (backing up the database as it is first)...", async (tools, l) =>
        {
            var check = await PgBackups.CheckFile(tools, file);
            if (check != null) return (false, check);
            try
            {
                var r = await PgBackups.Restore(tools, l, Load().Settings, file, DateTime.Now);
                return (r.Ok, r.Message);
            }
            finally
            {
                restored();
            }
        });

        /// <summary>Get the backup tools: PostgreSQL's zip for the database's version, only the tools kept.</summary>
        public void GetTools(string connectionString)
        {
            if (Busy) return;
            Busy = true;
            Status = "Asking the database which PostgreSQL version it runs...";
            StatusOk = true;
            Task.Run(async () =>
            {
                try
                {
                    int version;
                    await using (var c = new NpgsqlConnection(connectionString))
                    {
                        await c.OpenAsync();
                        await using var cmd = new NpgsqlCommand("SHOW server_version_num", c);
                        version = int.Parse((string)(await cmd.ExecuteScalarAsync())!, System.Globalization.CultureInfo.InvariantCulture);
                    }
                    var (file, message) = PgBackups.ChooseDownload(version);
                    if (file == null) throw new InvalidOperationException(message);
                    var (bin, v, error) = await PgBackups.GetTools(file, ToolsDir, Path.Combine(Path.GetTempPath(), "xiv-fleet-downloads"), text => Status = $"PostgreSQL {file.Version}'s backup tools (about {file.SizeMb} MB): {text}");
                    if (bin == null) throw new InvalidOperationException(error);
                    Status = $"Got the backup tools: {v}.";
                    StatusOk = true;
                    var (tools, toolsError) = await PgBackups.FindTools(Load().Settings.PgBin, ToolsDir);
                    Tools = tools;
                    ToolsError = toolsError;
                    ToolsLooked = true;
                }
                catch (Exception e)
                {
                    Status = e.Message;
                    StatusOk = false;
                }
                finally
                {
                    Busy = false;
                }
            });
        }

        /// <summary>Called every frame: once a minute, makes the daily backup if it's due, the database is shared, and the
        /// app's scheduled task doesn't make it on this PC.</summary>
        public void Tick(DateTime now)
        {
            if (now < nextDailyLook || Busy) return;
            nextDailyLook = now.AddMinutes(1);
            if (!isShared()) return;
            Busy = true;
            // The settings file and the backups folder are read in the background too: the folder can be on a
            // network drive or a synced folder, slow to list, and this runs on the game's thread.
            Task.Run(async () =>
            {
                var ok = true;
                var looked = false;
                string? failure = null;
                try
                {
                    var settings = Load().Settings;
                    if (!settings.Enabled || !PgBackups.Due(settings, PgBackups.List(settings.Folder), now)) return;
                    looked = true;
                    // The app's task makes it, unless the task hasn't for a day past due (the PC asleep at that time,
                    // or the app removed but its task left behind).
                    if (await AppTaskInstalled() && !Overdue(PgBackups.List(settings.Folder), DateTime.Now)) return;
                    // Only one game at a time: the others find it's done once they get the folder.
                    Directory.CreateDirectory(settings.Folder);
                    FileStream gate;
                    try { gate = new FileStream(Path.Combine(settings.Folder, "backup.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                    catch (IOException) { return; }
                    using (gate)
                    {
                        if (!PgBackups.Due(settings, PgBackups.List(settings.Folder), DateTime.Now)) return;
                        var l = login();
                        if (l == null) return;
                        var (tools, error) = await PgBackups.FindTools(settings.PgBin, ToolsDir, await PgBackups.ServerMajor(l));
                        if (tools == null)
                        {
                            PgBackups.SaveLast(SettingsFile, new PgBackups.LastResult(false, DateTimeOffset.Now.ToUnixTimeMilliseconds(), error ?? "", null));
                            ok = false;
                            failure = error ?? "the backup tools weren't found";
                            return;
                        }
                        var (made, message) = await MakeBackup(tools, l);
                        ok = made;
                        if (!made) failure = message;
                        if (made || message != loggedDailyFailure) log($"Daily backup: {message}");
                        Status = $"Daily backup: {message}";
                        StatusOk = made;
                    }
                }
                catch (Exception e)
                {
                    ok = false;
                    failure = e.Message;
                    if (e.Message != loggedDailyFailure) log($"Daily backup failed: {e.Message}");
                }
                finally
                {
                    // A failure (the database PC asleep, the tools missing) is tried again after 30 minutes, then an hour,
                    // two, four at most, not every minute; and logged once until it changes.
                    // Nothing due: nothing to count.
                    if (ok) { if (looked) { dailyFailures = 0; loggedDailyFailure = null; } }
                    else
                    {
                        dailyFailures++;
                        loggedDailyFailure = failure;
                        nextDailyLook = DateTime.Now.AddMinutes(Math.Min(240, 30 * Math.Pow(2, Math.Min(dailyFailures - 1, 3))));
                    }
                    Busy = false;
                }
            });
        }

        /// <summary>No backup for more than a day past when one was due: the app's task isn't making them.</summary>
        public static bool Overdue(IEnumerable<PgBackups.Backup> backups, DateTime now)
            => !backups.Any(b => b.TakenAt >= now.AddHours(-48));

        // Whether the app's daily scheduled task is set up on this PC (looked at once an hour).
        private async Task<bool> AppTaskInstalled()
        {
            if (!OperatingSystem.IsWindows()) return false;
            if (appTask is bool known && DateTime.Now - appTaskLookedAt < TimeSpan.FromHours(1)) return known;
            var r = await PgBackups.Run("schtasks.exe", new[] { "/Query", "/TN", AppTaskName });
            appTask = r.Ok;
            appTaskLookedAt = DateTime.Now;
            return r.Ok;
        }

        /// <summary>Looks whether the app's task is set up, for the window to say which makes the daily backup.</summary>
        /// Called every frame while Backups is open: one look at a time (not one schtasks.exe a frame until it answers),
        /// then once an hour, keeping the last answer meanwhile.
        public void LookForAppTask()
        {
            if (lookingForAppTask) return;
            var again = appTask != null ? TimeSpan.FromHours(1) : TimeSpan.FromMinutes(1); // a failed look: tried again in a minute
            if (DateTime.Now - appTaskLookedAt < again && DateTime.Now >= appTaskLookedAt) return;
            lookingForAppTask = true;
            Task.Run(async () =>
            {
                try
                {
                    if (!OperatingSystem.IsWindows()) { appTask = false; return; }
                    var r = await PgBackups.Run("schtasks.exe", new[] { "/Query", "/TN", AppTaskName });
                    appTask = r.Ok;
                }
                catch (Exception)
                {
                    // looked at again next time
                }
                finally
                {
                    appTaskLookedAt = DateTime.Now;
                    lookingForAppTask = false;
                }
            });
        }
        private volatile bool lookingForAppTask;
    }
}
