using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using XIVFleetCompanion.Setup;

namespace XIVFleetCompanion.Windows;

// Settings as the app's: tabs General, Database, Backups, Data and Setup Help, each with the same sections in the same
// order. In the plugin only: Syncing, Characters and FC Tracker's file (General), and Move your fleet (Database).
public partial class MainWindow
{
    public enum SettingsPage { General, Database, Backups, Data, SetupHelp }

    private static readonly (SettingsPage Page, string Label)[] SettingsPages =
    {
        (SettingsPage.General, "General"), (SettingsPage.Database, "Database"), (SettingsPage.Backups, "Backups"),
        (SettingsPage.Data, "Data"), (SettingsPage.SetupHelp, "Setup Help"),
    };

    // A tab to switch to on the next frame (a link such as "Setup Help", or opening Settings at a tab).
    private SettingsPage? settingsPageWanted;
    private SettingsPage? settingsPageShown;

    /// <summary>Opens Settings at one of its tabs.</summary>
    public void OpenSettingsPage(SettingsPage page)
    {
        settingsPageWanted = page;
        if (shown != Tab.Settings) OpenAt(Tab.Settings);
    }

    private void DrawSettingsTabs()
    {
        using var bar = ImRaii.TabBar("##settingsTabs");
        if (!bar) return;
        foreach (var (page, label) in SettingsPages)
        {
            var wanted = settingsPageWanted == null && settingsPageShown == null && plugin.Configuration.SettingsPage == page.ToString()
                         || settingsPageWanted == page;
            var flags = wanted ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
            using var item = ImRaii.TabItem($"{label}##settings{page}", flags);
            if (!item) continue;
            if (settingsPageShown != page)
            {
                settingsPageShown = page;
                // Connections in Use is read again each time the Database tab is opened.
                if (page == SettingsPage.Database) connectionsAsked = false;
                if (plugin.Configuration.SettingsPage != page.ToString())
                {
                    plugin.Configuration.SettingsPage = page.ToString();
                    plugin.Configuration.Save();
                }
            }
            using var child = ImRaii.Child($"##settingsBody{page}", Vector2.Zero, false);
            if (!child) continue;
            switch (page)
            {
                case SettingsPage.General: DrawGeneralSettings(); break;
                case SettingsPage.Database: DrawDatabaseSettings(); break;
                case SettingsPage.Backups: DrawBackupSettings(); break;
                case SettingsPage.Data: DrawDataSettings(); break;
                case SettingsPage.SetupHelp: DrawSetupHelp(); break;
            }
        }
        settingsPageWanted = null;
    }

    // ---- General ----

    private void DrawGeneralSettings()
    {
        if (settings.ConnectFirst)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Text("This PC isn't connected to the database yet: enter its details in");
            ImGui.SameLine(0, ImGui.CalcTextSize(" ").X);
            if (Ui.LinkButton("Settings → Database##connectFirst")) OpenSettingsPage(SettingsPage.Database);
        }
        // In the plugin only (where the app has This PC shows): what this game syncs, and which characters.
        Heading("Syncing");
        settings.DrawSyncSettings();
        Heading("Characters");
        settings.DrawCharacters();
        settings.DrawFcTrackerFile();

        Heading("Look");
        settings.DrawLook();
        // The settings shared with the app (What do you run?, Live Market Prices, Warnings) need the database.
        if (!settings.ConnectFirst) DrawSharedSettings();
        DrawUpdates();
        DrawCredits();
    }

    // ---- Updates, with What's new (the app's Updates; Dalamud keeps the plugin up to date) ----

    private bool whatsNewOpen;
    private List<ChangelogVersion>? recentChanges;
    private sealed record ChangelogVersion(string Version, string Date, List<(int Depth, string Text)> Lines);

    private void DrawUpdates()
    {
        Heading("Updates");
        Ui.Text($"This is version {Plugin.VersionText}.");
        Note("Dalamud keeps the plugin up to date by itself.");
        if (ImGui.Button(whatsNewOpen ? "Hide what's new" : "What's new"))
        {
            whatsNewOpen = !whatsNewOpen;
            recentChanges ??= ReadChangelog(8);
        }
        ImGui.SameLine();
        Colored(Dim, "What changed in this version and the few before it.");
        if (!whatsNewOpen || recentChanges == null) return;
        var height = 320 * ImGuiHelpers.GlobalScale;
        using var box = ImRaii.Child("##whatsNew", new Vector2(0, height), true);
        if (!box) return;
        if (recentChanges.Count == 0) Colored(Dim, "The changelog couldn't be read.");
        foreach (var v in recentChanges)
        {
            ImGui.Spacing();
            Tinted(headingColor, $"Version {v.Version}" + (v.Date.Length > 0 ? $" · {v.Date}" : ""));
            foreach (var (depth, text) in v.Lines)
            {
                if (depth < 0)
                {
                    Colored(softColor, text);
                    continue;
                }
                ImGui.Indent((depth + 1) * 12 * ImGuiHelpers.GlobalScale);
                Ui.Bullet(text);
                ImGui.Unindent((depth + 1) * 12 * ImGuiHelpers.GlobalScale);
            }
        }
    }

    // The newest versions in the plugin's changelog (CHANGELOG.md, built into the plugin): each "## 2.7.19 - 2026-12-11", its
    // "### Changed" groups (depth -1) and its points (depth 0) and sub-points (depth 1), with ** and ` taken out.
    private static List<ChangelogVersion> ReadChangelog(int count)
    {
        var versions = new List<ChangelogVersion>();
        try
        {
            using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("CHANGELOG.md");
            if (stream == null) return versions;
            using var reader = new StreamReader(stream);
            ChangelogVersion? current = null;
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                var head = Regex.Match(line, @"^## \[?([0-9][^\] ]*)\]?(?:\s*[-–]\s*(.*))?$");
                if (head.Success)
                {
                    if (versions.Count == count) break;
                    current = new ChangelogVersion(head.Groups[1].Value, head.Groups[2].Value.Trim(), new List<(int, string)>());
                    versions.Add(current);
                    continue;
                }
                if (current == null || line.Trim().Length == 0) continue;
                var plain = line.Replace("**", "").Replace("`", "");
                if (line.StartsWith("### ")) current.Lines.Add((-1, plain[4..].Trim()));
                else if (Regex.IsMatch(line, @"^\s*- ")) current.Lines.Add((Math.Min(1, (line.Length - line.TrimStart().Length) / 2), plain.Trim()[2..]));
                else if (current.Lines.Count > 0)
                {
                    // A point carried on to the next line.
                    var (depth, text) = current.Lines[^1];
                    current.Lines[^1] = (depth, $"{text} {plain.Trim()}");
                }
            }
        }
        catch (Exception e)
        {
            Plugin.Log.Warning($"Fleet Companion: the changelog couldn't be read — {e.Message}");
        }
        return versions;
    }

    // ---- Database ----

    private void DrawDatabaseSettings()
    {
        var store = plugin.Configuration.FleetStore;
        if (store == FleetStoreChoice.ThisPc)
        {
            // As the app's The fleet file.
            Heading("The fleet file");
            Note("This PC keeps its fleet in the plugin's file, not a shared database. Every game on this PC reads and edits the same file, " +
                 "and the app on this PC does too, so nothing needs setting up here.");
            Colored(Dim, "File:");
            ImGui.SameLine();
            Ui.Wrapped(FileDatabase.DefaultPath);
            var health = plugin.Keeper.Health;
            if (health != null)
                using (ImRaii.PushColor(ImGuiCol.Text, health.Ok ? Palette.Dim : Amber))
                    Ui.Wrapped(health.Text);
            DrawMoveFleet();
            return;
        }
        if (store == FleetStoreChoice.SharedDatabase)
        {
            Heading("Database Connection");
            settings.DrawDatabaseConnection(() => OpenSettingsPage(SettingsPage.SetupHelp));
            DrawNewDatabase();
            DrawMoveDatabase();
            DrawLeftovers();
            if (ConnectionWorks)
            {
                DrawConnectionsInUse();
                Heading("Speed Check");
                plugin.SpeedTestPage.DrawSection();
            }
        }
        if (store == FleetStoreChoice.NotChosen) Colored(Dim, "Choose where your fleet is kept first (the Summary page asks).");
        DrawMoveFleet();
    }

    // ---- Backups and Data ----

    private void DrawBackupSettings()
    {
        if (plugin.OnThisPc)
        {
            // As the app's Backups of the fleet file.
            Heading("Backups of the fleet file");
            DrawFileBackups();
            return;
        }
        if (plugin.Configuration.FleetStore != FleetStoreChoice.SharedDatabase)
        {
            Colored(Dim, "Choose where your fleet is kept first (the Summary page asks).");
            return;
        }
        DrawSharedBackups();
    }

    private void DrawDataSettings()
    {
        DrawFightClubImport();
        DrawSubCalculatorData();
    }

    // ---- Setup Help ----

    private static readonly (string Key, string Label)[] SetupHelpPages =
    {
        ("connect", "Connect another PC"), ("plugin", "The plugin"), ("tailscale", "Tailscale"), ("problem", "Found a problem?"),
    };
    private string setupHelpPage = "connect";
    private string tailscaleTestAddress = "";
    private bool tailscaleTestAddressSet;
    private string tailscaleTestResult = "";
    private volatile bool tailscaleTesting;

    private void DrawSetupHelp()
    {
        // As the app's: Set up this PC, then the four pages, then Remove everything.
        if (ImGui.Button("Set up this PC")) setupFormOpen = !setupFormOpen;
        ImGui.SameLine();
        Colored(Dim, "Installs what this PC needs (PostgreSQL, Tailscale) and sets it up, step by step.");
        if (setupFormOpen)
        {
            using (ImRaii.PushIndent())
                DrawSetupThisPcForm();
            ImGui.Spacing();
        }
        ImGui.Spacing();
        foreach (var (key, label) in SetupHelpPages)
        {
            var active = setupHelpPage == key;
            using (ImRaii.PushColor(ImGuiCol.Button, ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonActive], active))
            {
                if (ImGui.Button($"{label}##setupPage{key}")) setupHelpPage = key;
            }
            ImGui.SameLine();
        }
        ImGui.NewLine();
        ImGui.Spacing();
        switch (setupHelpPage)
        {
            case "connect": DrawConnectAnotherPc(); break;
            case "plugin": DrawSetupPlugin(); break;
            case "tailscale": DrawSetupTailscale(); break;
            case "problem": DrawFoundAProblem(); break;
        }
        ImGui.Spacing();
        DrawRemoveEverything();
    }

    // A line to type or paste somewhere, with its own Copy button.
    private void CopyLine(string text)
    {
        var shown = text;
        ImGui.SetNextItemWidth(Math.Min(ImGui.CalcTextSize(text).X + 16 * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X - 80 * ImGuiHelpers.GlobalScale));
        ImGui.InputText($"##copy{text}", ref shown, 400, ImGuiInputTextFlags.ReadOnly);
        ImGui.SameLine();
        if (ImGui.Button($"Copy##copyButton{text}")) ImGui.SetClipboardText(text);
    }

    private static readonly (string Name, string By, string Need, string? Repo, string What)[] CompanionPlugins =
    {
        ("AutoRetainer", "kawaii, NightmareXIV and the Puni.sh team", "required", "https://love.puni.sh/ment.json",
            "Your characters, retainers, subs, gil, ceruleum and repair kits. Nothing syncs without it."),
        ("Allagan Tools", "Critical_Impact", "recommended", null, "Everything in your bags, your retainers' and the FC chest."),
        ("FC Tracker", "erdelf", "optional", "https://puni.sh/api/repository/erdelf",
            "Free Company houses, and when each was last entered (for the house warnings)."),
        ("Submarine Tracker", "Infi", "optional", null, "What every voyage brought back, for the Income page's loot per voyage."),
    };
    private const string PluginRepo = "https://raw.githubusercontent.com/CrownedPandaXIV/XIVFleetCompanion-Releases/main/repo.json";

    private static void Numbered(int n, string text)
    {
        Ui.Text($"{n}.");
        ImGui.SameLine();
        Ui.Wrapped(text);
    }

    // Setup Help → The plugin, as the app's.
    private void DrawSetupPlugin()
    {
        Ui.Wrapped("The plugin runs inside the game (through Dalamud, the plugin system of XIVLauncher). While you play, or while AutoRetainer runs " +
                   "your characters, it sends your characters, subs, retainers and inventories to the database. Install it on every PC that plays " +
                   "the game; a PC that only shows the app doesn't need it.");
        SubHeading("1. Add the repositories");
        Numbered(1, "In the game, type /xlsettings and open the Experimental tab.");
        Numbered(2, "Under Custom Plugin Repositories, paste each address into the empty box and click +:");
        using (ImRaii.PushIndent())
        {
            Colored(softColor, "XIV Fleet Companion");
            CopyLine(PluginRepo);
            foreach (var p in CompanionPlugins.Where(p => p.Repo != null))
            {
                Colored(softColor, p.Name + (p.Need == "optional" ? " (optional)" : ""));
                CopyLine(p.Repo!);
            }
        }
        Numbered(3, "Tick Enabled next to each, then click Save and Close.");
        SubHeading("2. Install them");
        Ui.Wrapped("Type /xlplugins, search for XIV Fleet Companion and click Install. Install the plugins it works with the same way:");
        using (var table = ImRaii.Table("##companionPlugins", 4, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg))
        {
            if (table)
            {
                ImGui.TableSetupColumn("##name");
                ImGui.TableSetupColumn("##need");
                ImGui.TableSetupColumn("##what", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("##from");
                foreach (var p in CompanionPlugins)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); Ui.Text(p.Name);
                    ImGui.TableNextColumn(); Ui.Text(p.Need);
                    ImGui.TableNextColumn(); Ui.Wrapped(p.What);
                    ImGui.TableNextColumn(); Colored(Dim, p.Repo != null ? "from the repository above" : "in Dalamud's own list");
                }
            }
        }
        Note("Only playing retainers? You can skip Submarine Tracker. Dalamud keeps them all up to date from then on.");
        Ui.Wrapped("XIV Fleet Companion couldn't work without these plugins. A big thank you to their makers: " +
                   string.Join(", ", CompanionPlugins.Select(p => $"{p.By} ({p.Name})")) + ".");
        SubHeading("3. Connect it to the database");
        Numbered(1, "Type /xivfleet and open its Settings → Database.");
        Numbered(2, "Enter the address, port, database name, username and password: the same as on this PC (see Connect another PC). The password is kept in Windows Credential Manager.");
        Numbered(3, "Under Characters (Settings → General), choose who to sync: everyone AutoRetainer knows (the default), or only the ones you tick.");
        SubHeading("4. Check it");
        Numbered(1, "Type /xivfleet check: it lists, character by character, what the plugin can see and what to open in the game to fill any gaps.");
        Numbered(2, "The PCs page (here or in the app) shows every PC running the plugin, its version and when it last synced.");
    }

    // Setup Help → Tailscale, as the app's, with its connection test.
    private void DrawSetupTailscale()
    {
        var saved = SavedConnection();
        var addresses = Addresses();
        var databaseHere = saved != null && WindowsSetup.IsThisPc(saved.Host, addresses);
        if (!tailscaleTestAddressSet)
        {
            tailscaleTestAddress = !databaseHere && saved != null ? saved.Host : "";
            tailscaleTestAddressSet = true;
        }
        Ui.Wrapped("Tailscale links your PCs privately over the internet, as if they were on the same home network. The app and the plugin on any " +
                   "of your PCs can then reach the database PC wherever they are, with nothing to change on your router. It's free for personal use. " +
                   "All your PCs on one home network? You can skip Tailscale and use the database PC's home network address instead.");
        var (_, tsHere) = OperatingSystem.IsWindows() ? DetectHere() : (false, false);
        Note($"This PC: {(tsHere && tailscale is { SignedIn: true } ? "Tailscale is running." : "Tailscale isn't running (or isn't installed).")}");
        SubHeading("1. Make an account");
        Numbered(1, "Go to tailscale.com, click Get started and sign up (a Google, Microsoft or GitHub login works).");
        SubHeading("2. Install it on every PC");
        Numbered(1, "Download Tailscale for Windows from tailscale.com/download and install it on the database PC and on every PC that runs the app or the game.");
        Numbered(2, "On each one, click the Tailscale icon by the clock and Log in with the same account. PCs on different accounts can't see each other.");
        SubHeading("3. Find the database PC's address");
        Numbered(1, "On the database PC, open Setup Help → Connect another PC (in the app or here): the Tailscale address is shown there (it looks like 100.x.x.x).");
        Numbered(2, "Or click the Tailscale icon by the clock on the database PC: its address is at the top of the menu.");
        Numbered(3, "Use that as the address in the app and the plugin on your other PCs.");
        SubHeading("4. Test the connection");
        Note("On the PC you're setting up, type the database PC's address. The test uses the database name, username and password saved on this PC.");
        ImGui.AlignTextToFramePadding();
        Ui.Text("Address");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(160 * ImGuiHelpers.GlobalScale);
        ImGui.InputTextWithHint("##tailscaleTest", "100.x.x.x", ref tailscaleTestAddress, 100);
        ImGui.SameLine();
        using (ImRaii.Disabled(tailscaleTesting))
        {
            if (ImGui.Button("Test connection"))
            {
                var address = tailscaleTestAddress.Trim();
                if (saved == null) tailscaleTestResult = "Enter the database's details in Settings → Database first: the test uses them.";
                else if (address.Length == 0) tailscaleTestResult = "Type the database PC's address first.";
                else
                {
                    tailscaleTesting = true;
                    tailscaleTestResult = "Testing...";
                    Task.Run(async () =>
                    {
                        try
                        {
                            await using var c = await DatabaseAdmin.Open(address, saved.Port, saved.Database, saved.User, saved.Password, 10);
                            tailscaleTestResult = $"Connected: this PC can reach the database at {address}.";
                        }
                        catch (Exception e)
                        {
                            tailscaleTestResult = SyncFailure.Describe(e);
                        }
                        finally { tailscaleTesting = false; }
                    });
                }
            }
        }
        if (tailscaleTestResult.Length > 0) Ui.Wrapped(tailscaleTestResult);
        SubHeading("If other PCs can't connect");
        Note("On the database PC, Setup Help → Connect another PC → Let other PCs connect does all of this for you. To do it by hand instead (once, on the database PC):");
        Numbered(1, "Let PostgreSQL listen for other PCs. Open postgresql.conf in PostgreSQL's data folder (usually C:\\Program Files\\PostgreSQL\\<version>\\data) " +
                    "in Notepad, run as administrator. Find the listen_addresses line and change it to:");
        using (ImRaii.PushIndent()) CopyLine("listen_addresses = '*'");
        Numbered(2, "Let your PCs in. In pg_hba.conf in the same folder, add this line at the end (it lets in any of your Tailscale PCs, with the password):");
        using (ImRaii.PushIndent())
        {
            CopyLine("host all all 100.64.0.0/10 scram-sha-256");
            Ui.Text("For PCs on your home network instead, add:");
            CopyLine("host all all 192.168.0.0/16 scram-sha-256");
        }
        Numbered(3, "Restart PostgreSQL: open Services from the Start menu, right-click the one named postgresql-x64-… and click Restart.");
        Numbered(4, "Open the firewall. Right-click the Start button, open Terminal (Admin) and paste:");
        using (ImRaii.PushIndent())
            CopyLine($"New-NetFirewallRule -DisplayName \"PostgreSQL\" -Direction Inbound -Protocol TCP -LocalPort {saved?.Port ?? 5432} -Action Allow");
    }
}
