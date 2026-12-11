using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace XIVFleetCompanion.Windows;

// Settings → Backups for a shared database, as the app's: where they go, a second copy, how many to keep, the daily one,
// Back up now, the list with Test and Restore, Restore from a file, and Get the backup tools. (The fleet file's backups
// are on the Status page.)
public partial class MainWindow
{
    private readonly FileDialogManager backupDialog = new();
    private PgBackups.Settings? backupDraft;
    private string backupDraftError = "";
    private string? confirmRestore;
    private bool restoreAsked;

    private readonly Every<(PgBackups.Settings Settings, PgBackups.LastResult? Last)> backupSettingsNow = new(TimeSpan.FromSeconds(3));

    // A folder's backups, read away from the game's thread (a folder on a NAS, OneDrive or a PC that's off can be slow or
    // not answer): every 10 seconds, when the folder changes, and when a backup or restore ends. The last list read shows
    // meanwhile. Reachable is false when the folder couldn't be found (a second copy on a PC that's off).
    private sealed class FolderBackups
    {
        private List<PgBackups.Backup> list = new();
        private string folder = "";
        private DateTime at = DateTime.MinValue;
        private volatile bool listing;
        private bool wasBusy;
        public bool Reachable { get; private set; } = true;

        public void Forget() => at = DateTime.MinValue;

        public List<PgBackups.Backup> Get(string wanted, bool busy)
        {
            var due = wanted != folder || DateTime.UtcNow - at > TimeSpan.FromSeconds(10) || (wasBusy && !busy);
            wasBusy = busy;
            if (due && !listing)
            {
                if (wanted != folder) { list = new(); Reachable = true; }
                listing = true;
                folder = wanted;
                at = DateTime.UtcNow;
                Task.Run(() =>
                {
                    try
                    {
                        Reachable = wanted.Length == 0 || Directory.Exists(wanted);
                        list = PgBackups.List(wanted);
                    }
                    catch (Exception) { /* listed again next time */ }
                    finally { listing = false; }
                });
            }
            return list;
        }
    }

    private readonly FolderBackups sharedBackups = new(), sharedCopies = new();
    private string backupSaved = "";

    private void BackupsChanged()
    {
        backupSettingsNow.Forget();
        sharedBackups.Forget();
        sharedCopies.Forget();
    }

    private static string BackupSize(long? bytes) => bytes is long b ? $"{b / 1048576.0:0.0} MB" : "";
    private static string BackupWhen(DateTime at) => at.ToString("g", CultureInfo.CurrentCulture);

    // As the app's Settings → Backups: the same order, labels and notes. Forced by the medium: the daily backup is made by
    // a running game (the app's by a Windows scheduled task), and the app's old-PowerShell-task note and log are the app's.
    private void DrawSharedBackups()
    {
        if (plugin.Configuration.FleetStore != FleetStoreChoice.SharedDatabase) return;
        if (!ImGui.CollapsingHeader("Backups of the shared database")) return;
        var b = plugin.Backups;
        backupDialog.Draw();
        if (!b.ToolsLooked) b.FindTools();
        b.LookForAppTask();
        // The settings file at most every few seconds (and straight after Save, Back up now or Restore), not every frame.
        var (saved, last) = backupSettingsNow.Get(b.Load);
        var d = backupDraft ??= saved;
        var scale = ImGuiHelpers.GlobalScale;
        var tools = b.Tools;

        Note("Copies of the whole database, made every day on this PC with PostgreSQL's own tools. Turn this on on the PC that has the database, " +
             "or on any PC once it has the backup tools. The app and the plugin make the same backups (on a PC with both, they share them). " +
             "Everything here is for this PC only.");

        // What happened last.
        if (last == null) Ui.Text("No backup made on this PC yet.");
        else if (last.Ok)
        {
            long? size = null;
            try { if (last.File != null && File.Exists(last.File)) size = new FileInfo(last.File).Length; } catch { /* shown without a size */ }
            var when = BackupWhen(DateTimeOffset.FromUnixTimeMilliseconds(last.At).LocalDateTime);
            Ui.Text(size is long ? $"Last backup: {when} ({BackupSize(size)})" : $"Last backup: {when}");
        }
        else
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Wrapped($"The last backup failed ({BackupWhen(DateTimeOffset.FromUnixTimeMilliseconds(last.At).LocalDateTime)}): {last.Message}");

        // The tools.
        if (tools == null && b.ToolsError != null)
            using (ImRaii.PushColor(ImGuiCol.Text, Amber)) Ui.Wrapped(b.ToolsError);
        if (tools == null || tools.FromApp)
        {
            using (ImRaii.Disabled(b.Busy))
            {
                if (ImGui.Button(tools == null ? "Get the backup tools" : "Get the backup tools again"))
                {
                    var (connection, _) = PostgresWriter.BuildConnectionString(plugin.Configuration.UseRemoteConnection);
                    if (connection != null) b.GetTools(connection);
                }
            }
            Note(tools != null
                ? "For when the database moves to a newer PostgreSQL: gets the tools for the version it runs now."
                : $"For a PC without PostgreSQL. Downloads PostgreSQL from its maker in the version the database runs (about {PgBackups.ToolDownloads.Min(x => x.SizeMb)} to " +
                  $"{PgBackups.ToolDownloads.Max(x => x.SizeMb)} MB, once), keeps the 11 MB backups and restores need, and deletes the rest. Nothing is installed.");
        }

        // The settings.
        ImGui.Spacing();
        var enabled = d.Enabled;
        if (Ui.Checkbox("Back up every day at##backupDaily", ref enabled)) d = backupDraft = d with { Enabled = enabled };
        ImGui.SameLine();
        var time = d.Time;
        ImGui.SetNextItemWidth(70 * scale);
        if (ImGui.InputText("##backupTime", ref time, 5)) d = backupDraft = d with { Time = time };
        Note(b.AppTask == true
            ? "The app's scheduled task makes the daily backup on this PC (the game leaves it to the app)."
            : "Made by a running game on this PC when it's due (or as soon as a game starts after that time). With the app on this PC, its scheduled task can make it instead, with no game running.");

        void FolderRow(string label, string id, string value, Action<string> set, string dialogTitle, bool clear)
        {
            ImGui.AlignTextToFramePadding();
            Ui.Text(label);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(320 * scale);
            if (ImGui.InputText($"##{id}", ref value, 260)) set(value);
            ImGui.SameLine();
            using (ImRaii.Disabled(b.Busy))
            {
                if (ImGui.Button($"Browse...##{id}Pick"))
                    backupDialog.OpenFolderDialog(dialogTitle, (ok, path) => { if (ok) set(path); });
            }
            if (clear && value.Length > 0)
            {
                ImGui.SameLine();
                using (ImRaii.Disabled(b.Busy))
                {
                    if (ImGui.Button($"Clear##{id}Clear")) set("");
                }
            }
        }
        FolderRow("Backup folder", "backupFolder", d.Folder, v => backupDraft = (backupDraft ?? saved) with { Folder = v }, "Folder for the backups", false);
        if (saved.Folder.Length > 0)
        {
            ImGui.SameLine();
            if (ImGui.Button("Open##backupOpen") && Directory.Exists(saved.Folder))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{saved.Folder}\"") { UseShellExecute = true });
        }
        FolderRow("Second copy (optional)", "backupCopy", d.CopyFolder, v => backupDraft = (backupDraft ?? saved) with { CopyFolder = v }, "Folder for a second copy (another PC or drive)", true);
        Note("A second copy somewhere other than this PC protects against losing the PC itself: another PC's shared folder, a USB drive, " +
             "or a folder synced to OneDrive or Google Drive. If it cannot be reached, the backup itself is still made.");
        d = backupDraft ?? saved;
        ImGui.AlignTextToFramePadding();
        Ui.Text("Keep the newest");
        ImGui.SameLine();
        var keep = d.Keep;
        ImGui.SetNextItemWidth(100 * scale);
        if (Ui.InputInt("##backupKeep", ref keep, 1)) d = backupDraft = d with { Keep = keep };
        ImGui.SameLine();
        Ui.Text("backups in each folder");
        FolderRow("PostgreSQL's tools folder", "backupBin", d.PgBin, v => backupDraft = (backupDraft ?? saved) with { PgBin = v }, "Choose PostgreSQL's \"bin\" folder", false);
        Note((tools != null ? $"Found: {tools.Version}{(tools.Bin.Length > 0 ? $" in {tools.Bin}" : "")}{(tools.FromApp ? " (from Get the backup tools)" : "")}. " : "") +
             "Leave it blank unless they are not found: it is the \"bin\" folder of PostgreSQL's install, with pg_dump.exe in it.");

        // Save, Undo changes, Back up now.
        d = backupDraft ?? saved;
        var changed = d != saved;
        if (ImGui.Button("Save##backupSave"))
        {
            backupDraftError = b.Save(d) ?? "";
            BackupsChanged();
            if (backupDraftError.Length == 0)
            {
                backupDraft = null;
                backupSaved = $"Saved.{(d.Enabled ? $" Backs up every day at {d.Time}." : "")}";
            }
            else backupSaved = "";
        }
        if (changed)
        {
            ImGui.SameLine();
            if (ImGui.Button("Undo changes##backupUndo")) { backupDraft = null; backupDraftError = ""; }
        }
        ImGui.SameLine();
        using (ImRaii.Disabled(b.Busy || changed || saved.Folder.Length == 0 || tools == null))
        {
            if (ImGui.Button("Back up now")) { backupSaved = ""; b.BackUpNow(); BackupsChanged(); }
        }
        if (changed)
        {
            ImGui.SameLine();
            Colored(Dim, "Save first.");
        }
        if (backupDraftError.Length > 0)
            using (ImRaii.PushColor(ImGuiCol.Text, Amber)) Ui.Wrapped(backupDraftError);
        else if (b.Status != null)
            using (ImRaii.PushColor(ImGuiCol.Text, b.Busy ? Palette.Dim : b.StatusOk ? Green : Amber)) Ui.Wrapped(b.Status);
        else if (backupSaved.Length > 0) Colored(Green, backupSaved);

        // The backups there are.
        ImGui.Spacing();
        Ui.Text($"Backups in {(saved.Folder.Length > 0 ? saved.Folder : "the backup folder")}");
        using (ImRaii.Disabled(b.Busy || tools == null || saved.Folder.Length == 0))
        {
            if (ImGui.Button("Restore from a file..."))
                backupDialog.OpenFileDialog("Choose a backup (.dump)", ".dump,.*", (ok, paths) => { if (ok && paths.Count > 0) confirmRestore = paths[0]; }, 1, null);
        }
        ImGui.SameLine();
        Colored(Dim, saved.Folder.Length > 0
            ? "A backup from anywhere else, such as a USB drive or another PC's backup folder."
            : "Choose and save a backup folder first: the database as it is now is backed up there before restoring.");
        var list = sharedBackups.Get(saved.Folder, b.Busy);
        if (list.Count == 0) Colored(Dim, "No backups in that folder yet.");
        else
        {
            using var table = Ui.Table("##sharedBackups", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit);
            if (table)
            {
                foreach (var h in new[] { "Taken", "Size", "" }) Ui.SetupColumn(h);
                Ui.HeadersRow();
                foreach (var backup in list)
                {
                    using var id = ImRaii.PushId(backup.Name);
                    Ui.NextRow();
                    Ui.NextColumn();
                    Ui.Text(BackupWhen(backup.TakenAt));
                    Ui.NextColumn();
                    TableCells.Right(BackupSize(backup.Size));
                    Ui.NextColumn();
                    using (ImRaii.Disabled(b.Busy || tools == null))
                    {
                        if (ImGui.SmallButton("Test")) { backupSaved = ""; b.Test(backup.File); }
                        ImGui.SameLine();
                        if (ImGui.SmallButton("Restore...")) confirmRestore = backup.File;
                    }
                }
            }
        }
        if (saved.CopyFolder.Length > 0)
        {
            var copies = sharedCopies.Get(saved.CopyFolder, b.Busy);
            if (!sharedCopies.Reachable)
                Colored(Amber, $"Second copies in {saved.CopyFolder}: that folder can't be reached right now (is the PC it's on switched off?).");
            else
                Colored(Dim, $"Second copies in {saved.CopyFolder}: {copies.Count}{(copies.Count > 0 ? $", newest {BackupWhen(copies[0].TakenAt)}" : "")}.");
        }
        Note("Test loads a backup into a temporary database and compares it with the live one; nothing is changed.");

        // Restoring asks first.
        if (confirmRestore != null && !restoreAsked)
        {
            ImGui.OpenPopup("restoreSharedBackup");
            restoreAsked = true;
        }
        using var popup = ImRaii.Popup("restoreSharedBackup");
        if (!popup)
        {
            confirmRestore = null;
            restoreAsked = false;
            return;
        }
        var picked = list.FirstOrDefault(x => x.File == confirmRestore);
        Ui.Text(picked != null ? $"Restore the backup from {BackupWhen(picked.TakenAt)}?" : $"Restore {Path.GetFileName(confirmRestore ?? "")}?");
        Ui.Wrapped("The whole database goes back to how it was then: everything recorded since (by every PC) is replaced.");
        Ui.Wrapped("First, the database as it is now is backed up, so this can be undone by restoring that backup. If anything goes wrong while restoring, nothing is changed.");
        if (ImGui.Button("Restore"))
        {
            if (confirmRestore != null) { backupSaved = ""; b.Restore(confirmRestore); BackupsChanged(); }
            confirmRestore = null;
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
        {
            confirmRestore = null;
            ImGui.CloseCurrentPopup();
        }
    }
}
