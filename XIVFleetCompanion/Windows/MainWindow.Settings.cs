using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

namespace XIVFleetCompanion.Windows;

// The Settings page's part shared with the app (saved in the database, so the app and every PC's plugin use the same):
// What do you run?, Live Market Prices, the repair kit cost and the Warnings, as the app's Settings → General. Each is
// saved with the same checks as the app's (FleetEdits), and read back through fleet_settings_view.
public partial class MainWindow
{
    private static readonly (string Value, string Label)[] PlayChoices =
    {
        ("auto", "Work it out from my characters"), ("both", "Subs and retainers"), ("subs", "Subs only"), ("retainers", "Retainers only"),
    };

    // The boxes as typed; they follow what's read until changed here, and again once saved.
    private int kitsBox, ceruleumBox, houseBox = 7, notSyncedBox = 30;
    private bool warningsTyped;
    private DateTime? settingsShownAt;
    // A choice just saved here, shown until the next read has it.
    private (string? Play, bool? Live, DateTime At) settingsPending;

    private void DrawSharedSettings()
    {
        if (!ImGui.CollapsingHeader(WithApp ? "Shared with the app###sharedSettings" : "Fleet settings###sharedSettings", ImGuiTreeNodeFlags.DefaultOpen)) return;
        Colored(Dim, WithApp ? "Saved in the database: the app and every PC's plugin use the same." : "Saved in the fleet file: every game on this PC uses the same.");
        var read = reader.Settings;
        if (read.Data is not { } st)
        {
            Colored(read.Error != null ? Amber : Dim, read.Error ?? "Loading...");
            return;
        }
        if (read.Error != null) Colored(Amber, read.Error);
        if (settingsShownAt != read.At)
        {
            if (!warningsTyped)
                (kitsBox, ceruleumBox, houseBox, notSyncedBox) = ((int)st.RepairKitThreshold, (int)st.CeruleumThreshold, st.HouseWarnDays, st.NotSyncedMinutes);
            settingsShownAt = read.At;
        }
        var pending = DateTime.Now - settingsPending.At < TimeSpan.FromSeconds(15) && !(read.At > settingsPending.At);
        var width = 110 * ImGuiHelpers.GlobalScale;

        // What do you run?
        ImGui.Spacing();
        Ui.Text("What do you run?");
        ImGui.SameLine();
        var choice = pending && settingsPending.Play != null ? settingsPending.Play : st.PlayChoice;
        ImGui.SetNextItemWidth(230 * ImGuiHelpers.GlobalScale);
        using (var combo = Ui.Combo("##playStyle", Array.Find(PlayChoices, c => c.Value == choice).Label ?? choice))
        {
            if (combo)
                foreach (var (value, label) in PlayChoices)
                    if (Ui.Selectable(label, value == choice) && value != choice)
                    {
                        settingsPending = (value, null, DateTime.Now);
                        reader.Edit("What do you run?", c => FleetEdits.SavePlayStyle(c, value));
                    }
        }
        var names = st.PlayStyle switch { "subs" => "subs only", "retainers" => "retainers only", _ => "subs and retainers" };
        Colored(Dim, $"Your characters have {st.SubsBuilt} sub{(st.SubsBuilt == 1 ? "" : "s")} built and {st.RetainersWithClass} retainer{(st.RetainersWithClass == 1 ? "" : "s")} with a class. Showing: {names}.");
        Note("Tabs and Summary sections for what you do not run are left out. With subs only, the Retainers page is left out; with retainers only, Salvage, Subs, Supplies, Parts, Route Optimization and the Sub Calculator pages are.");

        // Live Market Prices.
        ImGui.Spacing();
        Ui.Text("Live Market Prices");
        var live = pending && settingsPending.Live is { } l ? l : st.LivePrices;
        if (Ui.Checkbox("Use live prices from Universalis", ref live))
        {
            var on = live;
            settingsPending = (null, on, DateTime.Now);
            reader.Edit("Live Market Prices", async c => { await FleetEdits.SaveLivePrices(c, on); return null; });
        }
        // As the app's note ("the plugin" where it says "the app").
        Note("Universalis (universalis.app) collects market board prices from players. With this on, the plugin asks it for the listings and "
              + "the last week's sales of each item on the character's home world, data center and region. The market price is the cheapest "
              + "listing, skipping a lone listing far below the others and checked against those sales. It's shown next to the vendor prices: "
              + "the market value of loot and venture rewards on the Income page, which of your listings someone sells cheaper on the "
              + "Gil & Market page, and the Sub Calculator's loot. The Parts page's Shopping List shows what its parts and materials cost to "
              + "buy from the cheapest listings (on the world, data center or region you pick there). Only item numbers and world, data center "
              + "or region names are sent. Prices are kept for 30 minutes. Items not sold on the market board (such as salvage) keep their vendor price.");

        // Warnings.
        ImGui.Spacing();
        Ui.Text("Warnings");
        void Box(string label, string id, ref int value, string after)
        {
            Ui.Text(label);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(width);
            if (Ui.InputInt($"##{id}", ref value, 0)) warningsTyped = true;
            if (after.Length > 0)
            {
                ImGui.SameLine();
                Ui.Text(after);
            }
        }
        ImGui.Indent();
        {
            // Repair kits and ceruleum on one row, as the app's.
            Box("Low repair kits below", "lowKits", ref kitsBox, "");
            ImGui.SameLine(0, 16 * ImGuiHelpers.GlobalScale);
            Box("Low ceruleum below", "lowCeruleum", ref ceruleumBox, "");
            Box("FC house not entered for", "houseDays", ref houseBox, "days");
            Box("A character counts as not synced when it is", "notSynced", ref notSyncedBox, "minutes behind the rest of its account");
            // As the app's: one line under the boxes.
            Note("Used by the Summary and the Character Roster's red numbers and not-synced marks. 0 turns a low-supply warning off; the house warning is 1 to 44 days (the game demolishes at 45); not synced is 10 to 1440 minutes.");
            if (ImGui.Button("Save##warnings"))
            {
                var (k, c2, h, n) = (kitsBox, ceruleumBox, houseBox, notSyncedBox);
                reader.Edit("the Warnings", c => FleetEdits.SaveWarnings(c, k, c2, h, n), error => { if (error == null) warningsTyped = false; });
            }
            if (warningsTyped)
            {
                ImGui.SameLine();
                if (ImGui.Button("Undo changes"))
                {
                    warningsTyped = false;
                    settingsShownAt = null;
                }
                ImGui.SameLine();
                Colored(Amber, "Not saved yet");
            }
        }
        ImGui.Unindent();
        EditLine();
    }

    // ---- Import Fight Club Data (as the app's Settings → Data) ----

    private readonly FileDialogManager fightClubDialog = new();
    private FightClubImport.ReadResult? fightClubRead;
    private string fightClubFile = "";
    private HashSet<int> fightClubTicked = new();
    private string fightClubLabel = "";
    private volatile bool fightClubReading;
    private string? fightClubDone;

    private void DrawFightClubImport()
    {
        fightClubDialog.Draw();
        if (!ImGui.CollapsingHeader("Fight Club Data")) return;
        Colored(Dim, "Route Optimization, Parts and Income use Fight Club's route spreadsheet: the routes, what they make and the builds they need. " +
                     "Open it, save it as an Excel file (File → Download → Microsoft Excel (.xlsx)), then import that file here." + (WithApp ? " Saved in the database, for the app too." : ""));
        if (ImGui.Button("Open Fight Club's spreadsheet"))
            Process.Start(new ProcessStartInfo(FightClubImport.SpreadsheetUrl) { UseShellExecute = true });
        ImGui.SameLine();
        using (ImRaii.Disabled(fightClubReading || reader.Editing))
        {
            if (ImGui.Button("Import Fight Club Data"))
            {
                fightClubDone = null;
                fightClubDialog.OpenFileDialog("Choose Fight Club's spreadsheet (.xlsx)", ".xlsx", (picked, paths) =>
                {
                    if (!picked || paths.Count == 0) return;
                    var path = paths[0];
                    fightClubRead = null;
                    fightClubReading = true;
                    // Read away from the game's thread; shown once it's all there.
                    Task.Run(() =>
                    {
                        try
                        {
                            var read = FightClubImport.ReadFile(path);
                            fightClubTicked = read.Rows.Where(r => !r.HasIssue).Select(r => r.RowNumber).ToHashSet();
                            fightClubFile = Path.GetFileName(path);
                            fightClubLabel = "";
                            fightClubRead = read;
                        }
                        catch (Exception ex)
                        {
                            Plugin.Log.Warning($"Fight Club import: {ex}");
                            fightClubRead = FightClubImport.CouldNotRead(ex.Message);
                        }
                        finally
                        {
                            fightClubReading = false;
                        }
                    });
                }, 1, null);
            }
        }
        if (fightClubReading) Colored(Dim, "Reading the file...");
        if (fightClubDone != null) Colored(fightClubDone.StartsWith("Imported", StringComparison.Ordinal) ? Green : Amber, fightClubDone);

        if (fightClubRead is not { } read) return;
        if (!read.Success)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Wrapped($"{fightClubFile}: {read.Error}");
            if (read.Stage == "structural") Colored(Dim, $"Columns found in the file: {(read.ActualHeaders.Count > 0 ? string.Join(", ", read.ActualHeaders) : "(none)")}");
            if (ImGui.Button("Close##fightClub")) fightClubRead = null;
            return;
        }
        Ui.Text($"From {fightClubFile}:");
        if (read.MissingOptional.Count > 0)
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Wrapped($"This file has no column for {string.Join(", ", read.MissingOptional)}. Those are left blank for every row.");
        Ui.Text("Patch label (optional)");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(160 * ImGuiHelpers.GlobalScale);
        ImGui.InputTextWithHint("##fightClubLabel", "e.g. Patch 7.5", ref fightClubLabel, 40);
        var count = read.Rows.Count(r => fightClubTicked.Contains(r.RowNumber));
        Colored(Dim, $"{count} of {read.Rows.Count} rows will be imported. This replaces all the Fight Club data there is now. Rows with a problem start unticked.");

        var height = Math.Min(read.Rows.Count + 1, 12) * ImGui.GetFrameHeightWithSpacing() + 8;
        using (var table = Ui.Table("##fightClubRows", 6, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingFixedFit, new Vector2(0, height)))
        {
            if (table)
            {
                Ui.ScrollFreeze(0, 1);
                Ui.SetupColumn("##tick");
                Ui.SetupColumn("Row");
                Ui.SetupColumn("Route");
                Ui.SetupColumn("Rec Build");
                Ui.SetupColumn("Gil/Hr");
                Ui.SetupColumn("Problem", ImGuiTableColumnFlags.WidthStretch);
                Ui.HeadersRow();
                foreach (var row in read.Rows)
                {
                    Ui.NextRow();
                    Ui.NextColumn();
                    var on = fightClubTicked.Contains(row.RowNumber);
                    if (Ui.Checkbox($"##fc{row.RowNumber}", ref on))
                    {
                        if (on) fightClubTicked.Add(row.RowNumber); else fightClubTicked.Remove(row.RowNumber);
                    }
                    Ui.NextColumn();
                    RightNumber(row.RowNumber);
                    Ui.NextColumn();
                    if (row.Data["route"] is string route) Ui.Text(route); else Colored(Dim, "(blank)");
                    Ui.NextColumn();
                    if (row.Data["rec_build_notes"] is string build) Ui.Text(build); else Colored(Dim, "—");
                    Ui.NextColumn();
                    if (row.Data["gil_hr"] is double gil) Tinted(Palette.Gil, gil.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)); else Colored(Dim, "—");
                    Ui.NextColumn();
                    if (row.HasIssue)
                        using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                            Ui.Wrapped(string.Join("; ", row.Issues));
                }
            }
        }
        using (ImRaii.Disabled(count == 0 || reader.Editing))
        {
            if (ImGui.Button($"Import {count} route{(count == 1 ? "" : "s")}"))
            {
                var rows = read.Rows.Where(r => fightClubTicked.Contains(r.RowNumber)).ToList();
                var label = fightClubLabel.Trim();
                reader.Edit("the Fight Club data", async c =>
                {
                    await FightClubImport.Commit(c, rows, label);
                    return null;
                }, error =>
                {
                    fightClubDone = error == null ? $"Imported {rows.Count} route{(rows.Count == 1 ? "" : "s")}." : $"Import failed: {error}";
                    if (error == null) fightClubRead = null;
                });
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel##fightClub")) fightClubRead = null;
    }
}
