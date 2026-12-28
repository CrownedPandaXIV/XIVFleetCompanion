using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Lumina.Excel.Sheets;
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

namespace XIVFleetCompanion.Windows;

public partial class MainWindow : Window, IDisposable
{
    private readonly string submarineImagePath;
    private readonly Plugin plugin;

    // Status window state
    private string connectionTestResult = "";
    private bool connectionTestRunning = false;

    // Whether Postgres is configured and AutoRetainer / AllaganTools answer. Checked every few
    // seconds while the window is open, not on every frame (each check reads Windows Credential
    // Manager or calls another plugin).
    private static readonly TimeSpan StatusRefresh = TimeSpan.FromSeconds(3);
    private DateTime statusCheckedAt = DateTime.MinValue;
    private bool statusRemote;
    private bool postgresConfigured;
    private bool autoRetainerReady;
    private bool allaganToolsReady;
    // Optional plugins: null when Dalamud could not be asked.
    private bool? fcTrackerRunning;
    private bool? subTrackerRunning;

    /// <summary>The main window's pages, chosen in its sidebar (2.x: one window for everything).</summary>
    public enum Tab { Summary, Subs, Supplies, Parts, Roster, Retainers, Fcs, Inventory, Salvage, Income, Market, Pcs, Check, SpeedTest, Status, Settings, Routes, Trends, Planner, BuildFinder, RouteFinder, Compare, Levelling }

    private readonly SettingsTab settings;
    private readonly FleetReader reader;
    private Tab shown = Tab.Summary;
    private string subsFilter = "";
    // The look's colours and the frame border, pushed in PreDraw and popped in PostDraw.
    private IDisposable? themeColors;
    private IDisposable? frameBorder;

    // "###" keeps the window's ImGui ID fixed while the title shows the version.
    public MainWindow(Plugin plugin, string submarineImagePath)
        : base($"XIV Fleet Companion v{Plugin.VersionText}###XIVFleetCompanionMain")
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(520, 380),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };
        Size = new Vector2(860, 560);
        SizeCondition = ImGuiCond.FirstUseEver;

        this.submarineImagePath = submarineImagePath;
        this.plugin = plugin;
        TableCells.Gil = GilCell;
        settings = new SettingsTab(plugin);
        reader = plugin.Fleet;
        // Column choices are saved for the app and the other PCs too (SharedColumns, ColumnChoices).
        var fleet = reader;
        SharedColumns.Save = (table, shown, labels, known) =>
            fleet.SaveColumnsSoon(table, conn => FleetEdits.SaveColumnChoice(conn, table, shown, labels, known));
    }

    public void Dispose()
    {
        settings.Dispose();
        // Work still running in the background (Route Finder, Compare Builds, Levelling Plan) stops, rather than
        // carrying on after the plugin is gone.
        foreach (var cancel in new[] { rfCancel, cmpCancel, lvCancel })
        {
            if (cancel == null) continue;
            try { cancel.Cancel(); } catch (ObjectDisposedException) { }
            cancel.Dispose();
        }
        rfCancel = cmpCancel = lvCancel = null;
    }

    /// <summary>Opens the window at a page.</summary>
    public void OpenAt(Tab tab)
    {
        IsOpen = true;
        Show(tab);
        BringToFront();
    }

    private void Show(Tab tab)
    {
        if (tab == Tab.Settings && shown != Tab.Settings)
        {
            settings.OnShown();
            // Not connected yet: Settings opens at the Database tab, where the details go.
            if (settings.ConnectFirst && settingsPageWanted == null) settingsPageWanted = SettingsPage.Database;
        }
        shown = tab;
    }

    public override void OnOpen()
    {
        if (shown == Tab.Settings) settings.OnShown();
        reader.ReadIfDue(everything: true);
    }

    // The look (Settings → Look) applies to this window only.
    public override void PreDraw()
    {
        themeColors = Theme.Push(plugin.Configuration.Theme);
        // A thin edge round boxes, buttons and checkboxes, as the app's: an empty checkbox stays visible on any row.
        frameBorder = ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, 1f);
        // Headings and box titles in the look's colours (they're drawn by static helpers).
        var palette = Palette;
        headingColor = palette.Heading;
        Ui.LinkColor = Theme.Link(plugin.Configuration.Theme);
        Ui.SoftColor = Palette.Dim;
        softColor = palette.Dim;
    }
    private static Vector4? headingColor;
    // The look's heading colour, or the text colour in a look without one (for the tables' account headings).
    internal static Vector4 HeadingColorOrText => headingColor ?? ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
    private static Vector4 softColor = new(0.62f, 0.64f, 0.68f, 1f);
    public override void PostDraw()
    {
        // Popped in the order pushed, the last first.
        frameBorder?.Dispose();
        frameBorder = null;
        themeColors?.Dispose();
        themeColors = null;
    }

    private StatusColors Palette => Theme.Status(plugin.Configuration.Theme, plugin.Configuration.ColourBlindStatus);

    public override void Draw()
    {
        SharedColumns.FromDatabase = reader.ColumnChoicesRead.Data;
        var folded = plugin.Configuration.SidebarFolded;
        var width = (folded ? 46f : 210f) * ImGuiHelpers.GlobalScale;
        var sidebarBg = Theme.SidebarBg(plugin.Configuration.Theme);
        using (ImRaii.PushColor(ImGuiCol.ChildBg, sidebarBg ?? Vector4.Zero, sidebarBg.HasValue))
        using (var side = ImRaii.Child("##sidebar", new Vector2(width, 0), true))
        {
            if (side.Success) DrawSidebar(folded);
        }
        ImGui.SameLine();
        TableExportUi.Draw();
        TableExportUi.Page = PageNames.TryGetValue(shown, out var pageName) ? pageName : "";
        TableExportUi.Heading = "";
        using var page = ImRaii.Child("##page", Vector2.Zero, false);
        if (!page.Success) return;
        if (NeedsStoreChoice)
        {
            DrawStoreChoice();
            return;
        }
        DrawPageHeader();
        switch (shown)
        {
            case Tab.Summary: DrawSummary(); break;
            case Tab.Subs: DrawSubs(); break;
            case Tab.Routes: DrawRoutes(); break;
            case Tab.Planner: DrawPlanner(); break;
            case Tab.BuildFinder: DrawBuildFinder(); break;
            case Tab.RouteFinder: DrawRouteFinder(); break;
            case Tab.Compare: DrawCompare(); break;
            case Tab.Levelling: DrawLevelling(); break;
            case Tab.Supplies: DrawSupplies(); break;
            case Tab.Parts: DrawParts(); break;
            case Tab.Roster: DrawRoster(); break;
            case Tab.Retainers: DrawRetainers(); break;
            case Tab.Fcs: DrawFcs(); break;
            case Tab.Inventory: DrawInventory(); break;
            case Tab.Salvage: DrawSalvage(); break;
            case Tab.Income: DrawIncome(); break;
            case Tab.Market: DrawMarket(); break;
            case Tab.Trends: DrawTrends(); break;
            case Tab.Pcs: DrawPcs(); break;
            case Tab.Check: plugin.CheckPage.DrawPage(); break;
            case Tab.SpeedTest: plugin.SpeedTestPage.DrawPage(); break;
            case Tab.Status: DrawStatus(); break;
            case Tab.Settings:
                DrawSettingsTabs();
                break;
        }
        DrawRemoveConfirm();
        DrawTrendDetailBox();
    }

    // --- The sidebar: the submarine, the pages in groups with what needs attention beside them, and this PC's sync. ---

    // Each page's name, as the sidebar shows it (an export's file name starts with it).
    private static readonly Dictionary<Tab, string> PageNames = new()
    {
        [Tab.Summary] = "Summary", [Tab.Trends] = "Trends", [Tab.Subs] = "Subs", [Tab.Routes] = "Route Optimization", [Tab.Parts] = "Parts",
        [Tab.Supplies] = "Supplies", [Tab.Salvage] = "Salvage", [Tab.Roster] = "Character Roster", [Tab.Retainers] = "Retainers",
        [Tab.Fcs] = "Free Companies", [Tab.Inventory] = "Inventory", [Tab.Income] = "Income", [Tab.Market] = "Gil & Market", [Tab.Pcs] = "PCs", [Tab.Planner] = "Voyage Planner", [Tab.RouteFinder] = "Route Finder", [Tab.BuildFinder] = "Build Finder", [Tab.Compare] = "Compare Builds", [Tab.Levelling] = "Levelling Plan",
    };

    // The sidebar's groups (the app's sidebar has the same).
    private static readonly string[] Groups = { "Overview", "Submarines", "Sub Calculator", "Characters", "Gil", "Tools", "System" };

    /// <summary>Whether a page is shown for what the player runs (the app's shared/play-style.js hiddenViews).</summary>
    public static bool PageUsed(Tab tab, bool subs, bool retainers) => tab switch
    {
        Tab.Salvage or Tab.Subs or Tab.Supplies or Tab.Parts or Tab.Routes
            or Tab.Planner or Tab.RouteFinder or Tab.BuildFinder or Tab.Compare or Tab.Levelling => subs,
        Tab.Retainers => retainers,
        _ => true,
    };

    private void DrawSidebar(bool folded)
    {
        var p = Palette;
        var config = plugin.Configuration;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        reader.ReadIfDue();

        // Fold or unfold, top right.
        var foldIcon = folded ? FontAwesomeIcon.AngleDoubleRight : FontAwesomeIcon.AngleDoubleLeft;
        if (!folded) ImGui.SetCursorPosX(ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() + ImGui.GetCursorPosX());
        if (ImGuiComponents.IconButton("##fold", foldIcon))
        {
            config.SidebarFolded = !folded;
            config.Save();
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(folded ? "Show the sidebar" : "Fold the sidebar down to its icons");

        // The submarine.
        var image = Plugin.TextureProvider.GetFromFile(submarineImagePath).GetWrapOrDefault();
        if (image != null)
        {
            var side = (folded ? 30f : 110f) * ImGuiHelpers.GlobalScale;
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (ImGui.GetContentRegionAvail().X - side) / 2));
            ImGui.Image(image.Handle, new Vector2(side, side));
        }
        ImGui.Spacing();

        // What each page's line says beside it.
        var back = FleetReader.SubsBack(reader.Subs.Data, now);
        var alerts = reader.Alerts.Data;
        var low = alerts?.Where(a => a.Kind is "low_ceruleum" or "low_repair_kits").Select(a => a.Subject).Distinct().Count() ?? 0;
        var attention = back + (alerts?.Count ?? 0);
        var statusProblem = plugin.SyncProblem != null || plugin.SyncWarning != null || plugin.SameLabelAsAnotherGame || plugin.Keeper.Problem != null || plugin.Keeper.LastResult is { Newer: true } || (plugin.AutoRetainer != null && !SafeReady());
        var notSynced = alerts?.Count(a => a.Kind == "not_synced") ?? 0;
        var venturesDone = reader.RetainerCounts.Data?.VenturesDone ?? 0;
        var housesAtRisk = alerts?.Count(a => a.Kind == "house") ?? 0;
        var setupsToCheck = alerts?.Count(a => a.Kind == "autoretainer") ?? 0;
        // What do you run? (Settings): pages for what isn't run are left out, as in the app.
        var uses = reader.Settings.Data;
        var subsOn = uses?.UsesSubs ?? true;
        var retainersOn = uses?.UsesRetainers ?? true;
        // As the Summary: the subs only when they are run, and characters no longer synced left out of the ready list.
        if (!subsOn) attention -= back;
        var readyList = subsOn ? SubsReadyNow().Where(r => RosterOf(r.Sub.Cid)?.BehindMinutes == null).ToList() : new();
        var readyForParts = readyList.Count;
        attention += readyForParts;
        if (!PageUsed(shown, subsOn, retainersOn)) shown = Tab.Summary;

        foreach (var group in Groups)
        {
            // Retainers only: no Submarines group at all.
            if ((group == "Submarines" || group == "Sub Calculator") && !subsOn) continue;
            var open = true;
            if (!folded)
            {
                ImGui.Spacing();
                using (ImRaii.PushColor(ImGuiCol.Text, p.Dim))
                    open = ImGui.TreeNodeEx($"{group.ToUpperInvariant()}##group{group}", ImGuiTreeNodeFlags.DefaultOpen | ImGuiTreeNodeFlags.NoTreePushOnOpen | ImGuiTreeNodeFlags.SpanAvailWidth);
            }
            else
            {
                ImGui.Separator();
            }
            if (!open) continue;
            switch (group)
            {
                case "Overview":
                    Entry(Tab.Summary, FontAwesomeIcon.ClipboardList, "Summary", folded, attention > 0 ? attention.ToString() : null, attention > 0 ? p.Warn : p.Dim,
                        attention > 0 ? $"{attention} thing{(attention == 1 ? "" : "s")} need{(attention == 1 ? "s" : "")} attention" : "Nothing needs you");
                    Entry(Tab.Trends, FontAwesomeIcon.ChartLine, "Trends", folded, null, p.Dim, "Gil, supplies, FC points and salvage over time");
                    break;
                case "Submarines":
                    if (subsOn) Entry(Tab.Subs, FontAwesomeIcon.Ship, "Subs", folded, back > 0 ? $"{back} back" : null, p.Good, back > 0 ? $"{back} back and waiting" : null);
                    var toSwitch = subsOn && reader.Routes.Data != null ? Suboptimal().Count : 0;
                    if (subsOn) Entry(Tab.Routes, FontAwesomeIcon.Route, "Route Optimization", folded, toSwitch > 0 ? $"{toSwitch} to switch" : null, p.Warn,
                        toSwitch > 0 ? $"{toSwitch} sub{(toSwitch == 1 ? " isn't" : "s aren't")} on the best route for {(toSwitch == 1 ? "its" : "their")} rank" : "Subs not on Fight Club's best route for their rank");
                    if (subsOn) Entry(Tab.Parts, FontAwesomeIcon.Wrench, "Parts", folded, readyForParts > 0 ? $"{readyForParts} ready" : null, p.Good,
                        readyForParts > 0 ? PartsPlanner.ReadyText(readyList) : "What each sub's next build needs");
                    if (subsOn) Entry(Tab.Supplies, FontAwesomeIcon.GasPump, "Supplies", folded, low > 0 ? $"{low} low" : null, p.Warn, low > 0 ? $"{low} character{(low == 1 ? "" : "s")} low" : null);
                    if (subsOn) Entry(Tab.Salvage, FontAwesomeIcon.Recycle, "Salvage", folded, null, p.Dim, "The salvage each character holds");
                    break;
                case "Sub Calculator":
                    Entry(Tab.Planner, FontAwesomeIcon.Calculator, "Voyage Planner", folded, null, p.Dim, "Try a build and a route: stats, voyage, loot, gil and wear");
                    Entry(Tab.RouteFinder, FontAwesomeIcon.Route, "Route Finder", folded, null, p.Dim, "The best routes for a build, and what your Free Company can explore next");
                    Entry(Tab.BuildFinder, FontAwesomeIcon.Search, "Build Finder", folded, null, p.Dim, "The builds that get what you want from chosen sectors");
                    Entry(Tab.Compare, FontAwesomeIcon.Columns, "Compare Builds", folded, null, p.Dim, "Up to three builds side by side, on one route or each on its best");
                    Entry(Tab.Levelling, FontAwesomeIcon.ChartLine, "Levelling Plan", folded, null, p.Dim, "A sub's routes and time from its rank to a target rank");
                    break;
                case "Characters":
                    Entry(Tab.Roster, FontAwesomeIcon.Users, "Character Roster", folded, notSynced > 0 ? $"{notSynced} not synced" : null, p.Warn,
                        notSynced > 0 ? $"{notSynced} character{(notSynced == 1 ? "" : "s")} no longer synced" : null);
                    if (retainersOn) Entry(Tab.Retainers, FontAwesomeIcon.UserTie, "Retainers", folded, venturesDone > 0 ? $"{venturesDone} done" : null, p.Good,
                        venturesDone > 0 ? $"{venturesDone} venture{(venturesDone == 1 ? "" : "s")} done" : null);
                    Entry(Tab.Fcs, FontAwesomeIcon.Home, "Free Companies", folded, housesAtRisk > 0 ? $"{housesAtRisk} house{(housesAtRisk == 1 ? "" : "s")}" : null, p.Warn,
                        housesAtRisk > 0 ? $"{housesAtRisk} house{(housesAtRisk == 1 ? "" : "s")} not entered for a while" : null);
                    Entry(Tab.Inventory, FontAwesomeIcon.BoxOpen, "Inventory", folded, null, p.Dim, "What the fleet holds, and Where is it?");
                    break;
                case "Gil":
                    Entry(Tab.Income, FontAwesomeIcon.Coins, "Income", folded, null, p.Dim, "Real income from the subs, and venture rewards");
                    var undercutNow = reader.Market.Data is { Live: { Error: null } } marketNow ? marketCache.Undercut(marketNow) : 0;
                    Entry(Tab.Market, FontAwesomeIcon.Store, "Gil & Market", folded, undercutNow > 0 ? $"{undercutNow} undercut" : null, p.Warn,
                        undercutNow > 0 ? $"{undercutNow} listing{(undercutNow == 1 ? " is" : "s are")} undercut on its world" : "Gil per account, and listings unsold for a while");
                    break;
                case "Tools":
                    Entry(Tab.Check, FontAwesomeIcon.Search, "Check what I can see", folded, null, p.Dim, null);
                    // (The speed test from 2.0's testing is only /xivfleet speedtest now.)
                    break;
                case "System":
                    Entry(Tab.Pcs, FontAwesomeIcon.Desktop, "PCs", folded, setupsToCheck > 0 ? setupsToCheck.ToString() : null, p.Warn,
                        setupsToCheck > 0 ? $"{setupsToCheck} game{(setupsToCheck == 1 ? "" : "s")} without AutoRetainer running" : null);
                    Entry(Tab.Status, FontAwesomeIcon.Plug, "Status", folded, statusProblem ? "!" : null, p.Warn, statusProblem ? "Something needs a look" : null);
                    Entry(Tab.Settings, FontAwesomeIcon.Cog, "Settings", folded, null, p.Dim, null);
                    break;
            }
        }

        // This PC's sync, at the foot.
        var line = plugin.SyncProblem != null ? "Not syncing" :
            config.LastSyncTimestamp.HasValue ? $"Synced {FleetReader.Ago(config.LastSyncTimestamp.Value, DateTime.Now)}{(plugin.SyncWarning != null ? ", partly" : "")}" : "Not synced yet";
        var lineColor = plugin.SyncProblem != null || plugin.SyncWarning != null ? p.Warn : p.Dim;
        var height = ImGui.GetTextLineHeightWithSpacing();
        var y = ImGui.GetWindowHeight() - height - ImGui.GetStyle().WindowPadding.Y;
        if (y > ImGui.GetCursorPosY()) ImGui.SetCursorPosY(y);
        if (folded)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            using (ImRaii.PushColor(ImGuiCol.Text, plugin.SyncProblem != null || plugin.SyncWarning != null ? p.Warn : config.Enabled ? p.Good : p.Dim))
                Ui.Text(FontAwesomeIcon.Sync.ToIconString());
        }
        else
        {
            using (ImRaii.PushColor(ImGuiCol.Text, lineColor))
                Ui.Text(config.Enabled ? line : "Syncing is off");
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(plugin.SyncProblem != null ? $"Not syncing ({plugin.SyncProblemAt:t}): {plugin.SyncProblem}" :
                !config.Enabled ? "Turn syncing on in Settings." :
                $"This PC syncs every {config.SyncIntervalMinutes} minute(s). {line}."
                + (plugin.SyncWarning != null ? $"\n{plugin.SyncWarning}" : "")
                + (plugin.SyncedElsewhere > 0 ? $"\n{plugin.SyncedElsewhere} character(s) are synced by another PC or account, where they last logged in." : ""));
    }

    private bool SafeReady()
    {
        try { return plugin.AutoRetainer!.Ready; }
        catch { return false; }
    }

    // One page in the sidebar: its icon and name, and what needs attention beside it (badge). Folded: the icon only,
    // with the name and the badge when hovered.
    private void Entry(Tab tab, FontAwesomeIcon icon, string label, bool folded, string? badge, Vector4 badgeColor, string? hover)
    {
        var start = ImGui.GetCursorPos();
        var rowHeight = ImGui.GetTextLineHeight() * 1.5f;
        if (Ui.Selectable($"##page{tab}", shown == tab, ImGuiSelectableFlags.None, new Vector2(0, rowHeight))) Show(tab);
        var hovered = ImGui.IsItemHovered();
        // A look with a glow (Princess): the page shown glows, and its edge is lit.
        if (shown == tab && Theme.Glow(plugin.Configuration.Theme) is { } glow)
        {
            var draw = ImGui.GetWindowDrawList();
            var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            for (var i = 1; i <= 4; i++)
                draw.AddRect(min - new Vector2(i, i), max + new Vector2(i, i), ImGui.GetColorU32(glow with { W = 0.22f / i }), 4f * ImGuiHelpers.GlobalScale, ImDrawFlags.None, 2f);
            draw.AddRectFilled(min, new Vector2(min.X + 3 * ImGuiHelpers.GlobalScale, max.Y), ImGui.GetColorU32(glow));
        }
        var after = ImGui.GetCursorPos();
        var pad = (rowHeight - ImGui.GetTextLineHeight()) / 2;
        ImGui.SetCursorPos(new Vector2(start.X + 6 * ImGuiHelpers.GlobalScale, start.Y + pad));
        using (ImRaii.PushFont(UiBuilder.IconFont))
        using (ImRaii.PushColor(ImGuiCol.Text, badgeColor, folded && badge != null))
            Ui.Text(icon.ToIconString());
        if (!folded)
        {
            ImGui.SameLine(start.X + 30 * ImGuiHelpers.GlobalScale);
            Ui.Text(label);
            if (badge != null)
            {
                ImGui.SameLine();
                using (ImRaii.PushColor(ImGuiCol.Text, badgeColor))
                    Ui.Text($"· {badge}");
            }
        }
        ImGui.SetCursorPos(after);
        if (hovered && (folded || hover != null))
            ImGui.SetTooltip(folded ? (hover != null ? $"{label}: {hover}" : label) : hover!);
    }

    // The credits (Settings → General).
    private void DrawCredits()
    {
        // As the app's Credits (Settings → General).
        Heading("Credits");
        Ui.Wrapped("XIV Fleet Companion couldn't work without these plugins. A big thank you to the people who make them:");
        foreach (var p in CompanionPlugins)
            Ui.Bullet($"{p.Name} by {p.By}");
        Colored(Dim, "How to install them:");
        ImGui.SameLine(0, ImGui.CalcTextSize(" ").X);
        if (Ui.LinkButton("Setup Help → The plugin##creditsHelp"))
        {
            setupHelpPage = "plugin";
            OpenSettingsPage(SettingsPage.SetupHelp);
        }
    }

    private void RefreshStatus()
    {
        var remote = plugin.Configuration.UseRemoteConnection;
        if (remote == statusRemote && DateTime.UtcNow - statusCheckedAt < StatusRefresh)
            return;
        statusRemote = remote;
        statusCheckedAt = DateTime.UtcNow;

        postgresConfigured = PostgresCredentialStore.Load(remote) != null;
        try
        {
            autoRetainerReady = plugin.AutoRetainer != null && plugin.AutoRetainer.Ready;
        }
        catch
        {
            autoRetainerReady = false;
        }
        allaganToolsReady = plugin.AllaganTools?.IsReady() ?? false;
        fcTrackerRunning = Plugin.IsPluginLoaded("FCTracker");
        subTrackerRunning = Plugin.IsPluginLoaded("SubmarineTracker");
    }

    // An optional plugin's line: "running", "not running (optional)", or "can't tell" when Dalamud could not be asked.
    private static string OptionalLine(string name, bool? running) =>
        $"{name}: " + (running == true ? "running" : running == false ? "not running (optional)" : "can't tell");

    private void DrawStatus()
    {
        RefreshStatus();

        Ui.Text($"Sync interval: {plugin.Configuration.SyncIntervalMinutes} minute(s){(plugin.Configuration.SyncAfterLogout ? ", and right after a character logs out" : "")}.");

        if (ImGui.Button("Check what I can see"))
        {
            plugin.OpenCheck();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Goes through every character and shows what AutoRetainer, Allagan Tools and FC Tracker have for it, without writing anything (also /xivfleet check).");

        ImGui.Spacing();

        // --- Fleet Companion Status ---
        using (ImRaii.PushId("FleetStatus"))
        {
            Ui.Text("Fleet Companion Status");
            ImGui.Spacing();

            // The same switch as Settings' "Sync this game's fleet", with the same name.
            var enabled = plugin.Configuration.Enabled;
            if (Ui.Checkbox("Sync this game's fleet##status", ref enabled))
            {
                plugin.Configuration.Enabled = enabled;
                plugin.Configuration.Save();
            }

            Ui.Text(plugin.Configuration.LastSyncTimestamp.HasValue
                ? $"Last sync: {plugin.Configuration.LastSyncTimestamp.Value:g}"
                : "Last sync: never");

            // Characters this setup's AutoRetainer knows that last logged in on another setup (another account).
            var elsewhere = plugin.SyncedElsewhere;
            if (elsewhere > 0)
                Ui.Wrapped($"{elsewhere} character{(elsewhere == 1 ? "" : "s")} last played in another game, so that game syncs {(elsewhere == 1 ? "it" : "them")} instead.");

            // The database's version: this plugin brings it up to date itself (DatabaseUpkeep), as the app does.
            var keeper = plugin.Keeper;
            if (keeper.Problem != null || keeper.LastResult is { Newer: true } || keeper.LastFile is { Newer: true })
            {
                using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                    Ui.Wrapped(keeper.StatusText);
            }
            else
                Ui.Wrapped(keeper.StatusText);

            // Why syncing isn't getting through right now (the database PC is off, a wrong password...).
            var problem = plugin.SyncProblem;
            if (problem != null)
            {
                using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                    Ui.Wrapped($"Not syncing ({plugin.SyncProblemAt:t}): {problem}");
            }

            // Two games on this PC with the same label share one setup: their PCs-page row and logins overwrite each other.
            if (plugin.SameLabelAsAnotherGame)
            {
                using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                    Ui.Wrapped(string.IsNullOrWhiteSpace(plugin.Configuration.AccountLabel)
                        ? "Another game on this PC also syncs with no Account Label. Give each game its own Account Label in Settings (for example, the account's name), or they keep overwriting each other's status."
                        : $"Another game on this PC also syncs as \"{plugin.Configuration.AccountLabel}\". Give each game its own Account Label in Settings, or they keep overwriting each other's status.");
            }
            // Only once more than one setup syncs this fleet (the PCs page's list): then it's needed to tell them apart.
            else if (string.IsNullOrWhiteSpace(plugin.Configuration.AccountLabel) && reader.Pcs.Data is { Count: > 1 })
            {
                using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                    Ui.Wrapped("More than one game syncs this fleet: give this one an Account Label in Settings (for example, the account's name), so they can be told apart.");
            }

            ImGui.Spacing();
            Ui.Text("Connections:");

            if (plugin.OnThisPc)
                DrawFileStatus();
            else if (plugin.Configuration.FleetStore == FleetStoreChoice.NotChosen)
                Ui.Bullet("Fleet data: not chosen yet (open the Summary to choose)");
            else
            {
                Ui.Bullet(postgresConfigured ? "Database: set up" : "Database: not set up yet (Settings → Database)");
            }
            Ui.Bullet(autoRetainerReady ? "AutoRetainer: running" : "AutoRetainer: not running");
            Ui.Bullet(allaganToolsReady ? "Allagan Tools: running" : "Allagan Tools: not running");
            Ui.Bullet(OptionalLine("FC Tracker", fcTrackerRunning));
            Ui.Bullet(OptionalLine("Submarine Tracker", subTrackerRunning));

            if (!plugin.OnThisPc)
            {
                ImGui.Spacing();

                using (ImRaii.Disabled(connectionTestRunning))
                {
                    if (ImGui.Button("Test Database Connection"))
                    {
                        connectionTestRunning = true;
                        connectionTestResult = "Testing...";

                        Task.Run(async () =>
                        {
                            var result = await PostgresConnectionTester.TestConnectionAsync(plugin.Configuration.UseRemoteConnection);
                            connectionTestResult = result;
                            connectionTestRunning = false;
                        });
                    }
                }

                Ui.Wrapped(connectionTestResult);
            }
        }

    }

    // --- 2.0: the fleet, from the database's ready-made views (FleetReader) ---

    // The status colors of the chosen look (Theme.cs).
    private Vector4 Amber => Palette.Warn;
    private Vector4 Red => Palette.Danger;
    private Vector4 Green => Palette.Good;
    private Vector4 Dim => Palette.Dim;

    // Text in a color that says what it is (gil, an address, an FC's name), or plain when the look has none.
    private static void Tinted(Vector4? color, string text)
    {
        if (color is Vector4 c) Colored(c, text); else Ui.Text(text);
    }

    private static void Colored(Vector4 color, string text)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, color))
            Ui.Text(text);
    }

    internal static void Heading(string text)
    {
        ImGui.Spacing();
        ImGui.Spacing();
        using (Plugin.HeadingFont?.Push())
            Tinted(headingColor, text);
        TableExportUi.Heading = text;
    }


    // "Label: 1,234 gil" with the amount in gil's gold (plain in a look without one).
    private void GilLine(string label, double gil, string after = "")
    {
        Ui.Text(label);
        ImGui.SameLine(0, ImGui.CalcTextSize(" ").X);
        Tinted(Palette.Gil, $"{Number((long)Math.Round(gil))} gil");
        if (after.Length > 0)
        {
            ImGui.SameLine(0, 0);
            Ui.Text(after);
        }
    }

    // A line made of pieces, each in its own colour (null: plain): gil amounts in gil's gold among other text.
    private static void Runs(params (string Text, Vector4? Color)[] runs)
    {
        for (var i = 0; i < runs.Length; i++)
        {
            if (i > 0) ImGui.SameLine(0, 0);
            Tinted(runs[i].Color, runs[i].Text);
        }
    }
    private static (string, Vector4?) T(string text, Vector4? color = null) => (text, color);
    // "1,234 gil" (or with another ending) in gil's gold.
    private (string, Vector4?) GilRun(double gil, string ending = " gil") => ($"{Number((long)Math.Round(gil))}{ending}", Palette.Gil);
    // The app's summary cards, side by side: each a dim label, a large figure and a dim note (pieces, gil in gold).
    private static void SummaryCards(string id, params (string Label, (string, Vector4?)[] Value, (string, Vector4?)[]? Note)[] cards)
    {
        ImGui.Spacing();
        using (var table = ImRaii.Table(id, cards.Length, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX))
        {
            if (table)
                foreach (var (label, value, note) in cards)
                {
                    ImGui.TableNextColumn();
                    Colored(softColor, label);
                    using (Plugin.FigureFont?.Push())
                        Runs(value);
                    if (note != null) Runs(note.Select(r => (r.Item1, r.Item2 ?? (Vector4?)softColor)).ToArray());
                }
        }
        ImGui.Spacing();
    }
    // A field with its label above it in the soft colour, as the app's labelled fields; put SameLine between groups.
    private static void LabelAbove(string label, System.Action field)
    {
        using (ImRaii.Group())
        {
            // Drawn, with room kept for it, rather than as text: text placed beside a field drops a few pixels to line up with
            // the field's text, which put every label (and its field) after the first a little lower than the first.
            var size = ImGui.CalcTextSize(label);
            ImGui.GetWindowDrawList().AddText(ImGui.GetCursorScreenPos(), ImGui.GetColorU32(softColor), label);
            ImGui.Dummy(size);
            field();
        }
    }

    // A heading as Heading's, with a small dim note after it on the same line, sitting on the heading's baseline (the
    // app's "<h2>Route <span class="count">2 of 5 sectors</span></h2>").
    private void HeadingWithNote(string text, string note)
    {
        Heading(text);
        if (note.Length == 0) return;
        var bigHeight = ImGui.GetItemRectSize().Y;
        ImGui.SameLine(0, 8 * ImGuiHelpers.GlobalScale);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Math.Max(0, bigHeight - ImGui.GetTextLineHeight() - 1 * ImGuiHelpers.GlobalScale));
        Colored(Dim, note);
    }

    // A heading made of pieces (a gil amount in gold).
    private static void HeadingRuns(params (string Text, Vector4? Color)[] runs)
    {
        ImGui.Spacing();
        Runs(runs.Select(r => (r.Text, r.Color ?? headingColor)).ToArray());
        // Named by its first piece, as the app's heading text before any span ("Loot per Voyage: 1,234 gil a day" -> "Loot per Voyage").
        TableExportUi.Heading = runs.Length > 0 ? runs[0].Text.Trim().TrimEnd(':').Trim() : "";
    }

    // When it was read, and why the last read failed (the last good numbers stay shown), in the app's words: "Loading..."
    // before the first read, "Failed to load: why", or "Could not update: why. Showing what was loaded before."
    private void ReadLine<T>(FleetRead<T> read, TimeSpan every) where T : class
    {
        if (read.Error != null)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Wrapped(read.Data == null ? $"Failed to load: {read.Error}" : $"Could not update: {read.Error}. Showing what was loaded before.");
        }
        else if (read.Data == null) Colored(Dim, "Loading...");
        if (read.At.HasValue)
            Colored(Dim, $"Updated {FleetReader.Ago(read.At.Value, DateTime.Now)} (every {(every.TotalMinutes == 1 ? "minute" : every.TotalMinutes > 1 ? $"{every.TotalMinutes:0} minutes" : $"{every.TotalSeconds:0} seconds")}).");
    }

    // Each page's header, as the app's: the page's name, and Refresh at the right (the Roster says how to reorder).
    private void DrawPageHeader()
    {
        var title = shown switch
        {
            Tab.Settings => "Settings",
            Tab.Check => "Check what I can see",
            Tab.Status => "Status",
            Tab.SpeedTest => "Speed Check",
            _ => PageNames.TryGetValue(shown, out var name) ? name : "",
        };
        // The page's name in the larger heading font, as the app's page titles.
        using (Plugin.HeadingFont?.Push())
            Tinted(headingColor, title);
        if (shown == Tab.Settings)
        {
            ImGui.SameLine(0, 12 * ImGuiHelpers.GlobalScale);
            Colored(Dim, $"Version {Plugin.VersionText}");
        }
        else if (shown is not (Tab.Check or Tab.SpeedTest))
        {
            var label = reader.Busy ? "Loading..." : "Refresh";
            var width = ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2;
            ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - width));
            RefreshButton();
        }
        if (shown == Tab.Roster) Colored(Dim, "Each character's latest data from the plugin. Drag rows to reorder.");
        ImGui.Spacing();
    }

    private void RefreshButton()
    {
        using (ImRaii.Disabled(reader.Busy))
        {
            if (ImGui.Button(reader.Busy ? "Loading..." : "Refresh"))
            {
                reader.ReadIfDue(everything: true);
                reader.ForgetTrends(); // the charts too, as the app's one Refresh
            }
        }
        Hover("Reload what is on screen from the database. The plugin sends new data on its own schedule.");
    }

    private static string Days(double? days, double? perDay) =>
        perDay == null ? "—" : days == null ? "never" : days.Value < 10 ? days.Value.ToString("0.0") : days.Value.ToString("0");

    private Vector4? DaysColor(double? days) => days == null ? null : days < 3 ? Red : days < 7 ? Amber : null;

    // A character's Characters-list row (its low-supply warnings), by character id; kept until the list is read again.
    private List<RosterRow>? rosterIndexed;
    private Dictionary<long, RosterRow> rosterByCid = new();
    private RosterRow? RosterOf(long cid)
    {
        var list = reader.Roster.Data;
        if (!ReferenceEquals(list, rosterIndexed))
        {
            rosterIndexed = list;
            rosterByCid = new Dictionary<long, RosterRow>();
            foreach (var r in list ?? new List<RosterRow>()) rosterByCid[r.Cid] = r;
        }
        return rosterByCid.GetValueOrDefault(cid);
    }

    // One decimal under 100, whole numbers with separators above (as the app's).
    private static string PerDay(double? perDay) => perDay == null ? "—" : perDay.Value < 100 ? perDay.Value.ToString("0.0") : perDay.Value.ToString("N0");

    private void DrawSummary()
    {
        reader.ReadIfDue(withLists: true); // the Free Companies, characters and retainers for the tables below
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // When each part was read, on one line (each on hover), and anything that couldn't be read.
        SummaryReadLine();
        SharedSyncWarning();

        // Only what the player runs (Settings → What do you run?), as the app's Summary.
        var subsOn = reader.Settings.Data?.UsesSubs ?? true;
        var retainersOn = reader.Settings.Data?.UsesRetainers ?? true;

        // What needs you, worst first: subs back and waiting (counted live), then the database's alerts.
        Heading("Needs Attention");
        var back = subsOn ? FleetReader.SubsBack(reader.Subs.Data, now) : 0;
        var alerts = reader.Alerts.Data;
        if (back > 0) Colored(Green, $"{back} sub{(back == 1 ? " is" : "s are")} back and waiting to be collected (Subs page)");
        // Characters no longer synced keep their old subs; they are left out here, as in the alerts (as the app's).
        var ready = subsOn ? SubsReadyNow().Where(r => RosterOf(r.Sub.Cid)?.BehindMinutes == null).ToList() : new();
        if (ready.Count > 0) Colored(Green, $"{PartsPlanner.ReadyText(ready)} (Parts page)");
        if (alerts != null)
        {
            foreach (var alert in alerts)
            {
                using (ImRaii.PushColor(ImGuiCol.Text, alert.Level == "danger" ? Red : Amber))
                    Ui.Wrapped($"{alert.Subject}: {alert.Detail}");
            }
            if (back == 0 && ready.Count == 0 && alerts.Count == 0) Colored(Green, "Nothing needs you right now.");
        }
        else if (reader.Alerts.Error == null) Colored(Dim, "Loading...");
        if (!subsOn) SummaryWarningsLine(false);

        // Subs, Retainers and Supplies side by side: the main number large, the rest beneath it, then buttons to the pages.
        ImGui.Spacing();
        using (var boxes = Ui.Table("##summaryBoxes", (subsOn ? 2 : 0) + (retainersOn ? 1 : 0), ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX))
        {
            if (boxes)
            {
                if (subsOn)
                {
                    Ui.NextColumn();
                    SummarySubsBox(back, now);
                }
                if (retainersOn)
                {
                    Ui.NextColumn();
                    SummaryRetainersBox(now);
                }
                if (subsOn)
                {
                    Ui.NextColumn();
                    SummarySuppliesBox();
                }
            }
        }

        if (subsOn) SummaryReadyParts(ready);

        // As the app's Summary: the FC houses, low supplies and idle retainers, each only when something is in it.
        var houses = SummaryHouses();
        if (houses.Count > 0)
        {
            Heading("FC Houses Not Entered Recently");
            ImGui.SameLine();
            if (ImGui.Button("View Free Companies##summaryFcs")) Show(Tab.Fcs);
            SummaryHousesTable.DrawControls();
            SummaryHousesTable.Draw(houses, fitRows: true);
        }
        var low = subsOn ? SummaryLowSupplies() : new();
        if (low.Count > 0)
        {
            Heading("Low Repair Kits / Ceruleum");
            SummaryLowTable.DrawControls();
            SummaryLowTable.Draw(low, fitRows: true);
        }
        var idle = retainersOn ? SummaryIdleRetainers() : new();
        if (idle.Count > 0)
        {
            Heading("Retainers Without a Venture");
            SummaryIdleTable.DrawControls();
            SummaryIdleTable.Draw(idle, fitRows: true);
        }

        // As the app's Summary: a small trend line for each fleet-wide value (Trends page).
        DrawTrendTiles();
    }

    // As the app's Summary: the subs ready for new parts, one part to a line.
    private void SummaryReadyParts(List<(PartNeed Sub, List<PartNeed> Parts)> ready)
    {
        Heading("Subs Ready for New Parts");
        var partsData = reader.Parts.Data;
        if (partsData == null) Colored(Dim, reader.Parts.Error == null ? "Loading..." : "");
        else if (ready.Count == 0) Ui.Text("No sub has reached the rank of its next build, and no new sub to build.");
        else
        {
            SummaryReadyTable.DrawControls();
            SummaryReadyTable.Draw(ready, fitRows: true);
        }
    }

    private FleetTable<(PartNeed Sub, List<PartNeed> Parts)>? summaryReadyTable;

    // As the app's: the character, the sub, its rank ("new" for one not built yet) and its new parts, one to a line.
    private FleetTable<(PartNeed Sub, List<PartNeed> Parts)> SummaryReadyTable => summaryReadyTable ??= new FleetTable<(PartNeed Sub, List<PartNeed> Parts)>(
        "summaryReadySubs", plugin.Configuration, new List<FleetColumn<(PartNeed Sub, List<PartNeed> Parts)>>
    {
        new("character", "Character", r => CharacterCell(r.Sub.Character, r.Sub.World), r => r.Sub.Character, Locked: true),
        new("sub", "Sub", r => Ui.Text(r.Sub.SubName), r => r.Sub.SubName),
        new("rank", "Rank", r =>
        {
            if (r.Sub.IsNew) { TableCells.Right("new", Dim); Hover("A sub not built yet: its first build"); }
            else RightNumber(r.Sub.Rank);
        }, r => r.Sub.IsNew ? 0 : r.Sub.Rank),
        // The class, then the slot ("Shark Hull"), and where it comes from, softer.
        new("parts", "New parts", r =>
        {
            foreach (var x in r.Parts)
            {
                Ui.Text($"{x.Needed} {x.Slot}");
                ImGui.SameLine();
                Colored(x.ToCraft ? Amber : Dim, $"({(x.ToCraft ? "to craft" : $"spare in {x.SpareLocation}")})");
            }
        }),
    })
        .WithExtras(reader.Extras, ColumnCatalog.Subject.Character, r => r.Sub.Cid.ToString(CultureInfo.InvariantCulture), "x_world", "x_account", "x_ceruleum", "x_repair_kits");

    // A box's buttons to the pages its figures come from, on as few lines as fit.
    private void BoxLinks(params (string Label, Tab Tab)[] links)
    {
        var style = ImGui.GetStyle();
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        ImGui.Spacing();
        for (var i = 0; i < links.Length; i++)
        {
            var width = ImGui.CalcTextSize(links[i].Label).X + style.FramePadding.X * 2;
            if (i > 0)
            {
                ImGui.SameLine();
                if (ImGui.GetCursorScreenPos().X + width > right) ImGui.NewLine();
            }
            if (ImGui.Button($"{links[i].Label}##summaryLink")) Show(links[i].Tab);
        }
    }

    // The warning settings in one line, with the way to change them (Settings), as the app's.
    private void SummaryWarningsLine(bool subsOn)
    {
        var s = reader.Settings.Data;
        string N(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        var supplies = !subsOn ? "" :
            (s is { RepairKitThreshold: > 0 } ? $"repair kits below {N(s.RepairKitThreshold)}" : "low repair kits: off") + ", " +
            (s is { CeruleumThreshold: > 0 } ? $"ceruleum below {N(s.CeruleumThreshold)}" : "low ceruleum: off") + ", ";
        var text = $"Warnings: {supplies}FC house not entered for {s?.HouseWarnDays ?? 7} days.";
        var button = ImGui.CalcTextSize("Change in Settings").X + ImGui.GetStyle().FramePadding.X * 2 + ImGui.GetStyle().ItemSpacing.X;
        // The button after the sentence, as the app's, or under it when they don't fit on one line.
        var oneLine = ImGui.CalcTextSize(text).X + button <= ImGui.GetContentRegionAvail().X;
        using (ImRaii.PushColor(ImGuiCol.Text, Dim))
        {
            if (oneLine) { ImGui.AlignTextToFramePadding(); Ui.Text(text); }
            else Ui.Wrapped(text);
        }
        if (oneLine) ImGui.SameLine();
        if (ImGui.Button("Change in Settings##summaryWarnings")) Show(Tab.Settings);
    }

    // A box's title (softer), then its main figure large.
    private static void BoxTitle(string title, string figure, Vector4? color)
    {
        Colored(softColor, title);
        using (Plugin.FigureFont?.Push())
            Tinted(color, figure);
    }

    private void SummarySubsBox(int back, long now)
    {
        var subs = reader.Subs.Data;
        if (subs == null)
        {
            BoxTitle("Subs", "—", null);
            if (reader.Subs.Error != null) Colored(Amber, "Couldn't read the subs.");
        }
        else
        {
            BoxTitle("Subs", back > 0 ? $"{back} back" : "None back", back > 0 ? Green : null);
            var outNow = subs.Where(x => x.ReturnTime > now).ToList();
            var inPort = subs.Count(x => x.ReturnTime <= 0);
            Ui.Text(outNow.Count == 0 ? "None out" : $"{Number(outNow.Count)} out, the next back in {FleetReader.Countdown(outNow.Min(x => x.ReturnTime) - now)}");
            if (inPort > 0) Colored(Amber, $"{Number(inPort)} in port (not sent out)");
            // The subs not on their best route, and the gil a day switching them would add (Route Optimization).
            if (reader.Routes.Data is { } routes)
            {
                var switchable = Suboptimal();
                if (switchable.Count == 0) Colored(Dim, SubRoutes.NothingToSwitch(routes.Subs));
                else
                {
                    var more = switchable.Sum(x => x.Gain > 0 ? x.Gain!.Value : 0);
                    Runs(T($"{Number(switchable.Count)} route{(switchable.Count == 1 ? "" : "s")} to switch", Amber), T(more > 0 ? ", about " : ""), more > 0 ? GilRun(more, "") : T(""), T(more > 0 ? " more a day" : ""));
                }
            }
            // The parts to craft (Parts page).
            if (reader.Parts.Data is { } partsData)
            {
                var craft = partsData.Needs.Count(n => n.ToCraft && RosterOf(n.Cid)?.BehindMinutes == null);
                if (craft > 0) Colored(Amber, $"{Number(craft)} part{(craft == 1 ? "" : "s")} to craft");
                else Colored(Dim, "No parts to craft");
            }
            // The fleet-wide salvage held (the Salvage page has each character's).
            if (reader.Salvage.Data is { } salvage)
            {
                Runs(T("Salvage Held: "), GilRun(salvage.Sum(x => x.Gil)));
                BroughtBackLines(full: false);
            }
        }
        BoxLinks(("View Subs", Tab.Subs), ("View Route Optimization", Tab.Routes), ("View Parts", Tab.Parts));
    }

    private void SummaryRetainersBox(long now)
    {
        var counts = reader.RetainerCounts.Data;
        if (counts == null) BoxTitle("Retainers", "—", null);
        else
        {
            BoxTitle("Retainers", counts.VenturesDone > 0 ? $"{Number(counts.VenturesDone)} venture{(counts.VenturesDone == 1 ? "" : "s")} done" : "No ventures done",
                counts.VenturesDone > 0 ? Green : null);
            Ui.Text($"{Number(counts.Retainers)} retainer{(counts.Retainers == 1 ? "" : "s")} with a class");
            // Back within an hour: from the retainers themselves once read (the counts don't have it).
            var soon = SummaryRetainersShown()?.Count(r => r.HasVenture && r.VentureEndsAt > now && r.VentureEndsAt - now <= 3600);
            Ui.Text(soon is int n ? $"{Number(counts.Away)} out, {Number(n)} back within an hour" : $"{Number(counts.Away)} out");
            if (counts.Idle > 0) Colored(Amber, $"{Number(counts.Idle)} without a venture");
            // The rewards over the Income window, at what a vendor pays.
            var ventures = reader.Ventures.Data;
            if (ventures != null && ventures.Rows.Count == 0) Colored(Dim, "No venture rewards recorded yet (AutoRetainer: \"Record statistics\")");
            else if (ventures != null)
            {
                var perDay = marketCache.VentureSummaries(ventures.Rows, ventures.WindowDays, VendorPrice).Sum(v => v.PerDay);
                Runs(T("Ventures: "), GilRun(perDay, ""), T(" a day"));
                Hover($"The last {ventures.WindowDays} days of venture rewards, at what a vendor pays (Income page).");
                // With live prices, the same rewards at the cheapest listing on each character's world, data center and region.
                if (VentureMarketPerDay(ventures.Rows, ventures.WindowDays) is { } market)
                    Runs(new[] { T("Market: ", Dim) }.Concat(Universalis.Scopes.SelectMany((sc, i) => new[] { T(i > 0 ? ", " : "", Dim), GilRun(market.Values.Sum(v => v[sc]), ""),
                        T($" ({(sc == "world" ? "World" : sc == "dc" ? "DC" : "Region")})", Dim) })).ToArray());
                LivePricesNote();
            }
            // Listings unsold for a while (Gil & Market page).
            if (reader.Market.Data is { } marketRead)
            {
                var unsold = marketRead.Listings.Where(l => l.Stale).ToList();
                var undercut = marketCache.Undercut(marketRead);
                Vector4? tone = unsold.Count > 0 || undercut > 0 ? Amber : null;
                Runs(T($"{Number(unsold.Count)} unsold for {marketRead.Settings.StaleDays}+ days (", tone), GilRun(unsold.Sum(l => l.Value), ""), T(")", tone),
                    T(undercut > 0 ? $" · {undercut} undercut" : "", Amber));
            }
        }
        BoxLinks(("View Retainers", Tab.Retainers), ("View Income", Tab.Income), ("View Gil & Market", Tab.Market));
    }

    private void SummarySuppliesBox()
    {
        // The low counts are the Low Repair Kits / Ceruleum table's characters, as the app's.
        var lowRows = reader.Roster.Data == null ? null : SummaryLowSupplies();
        if (lowRows == null) BoxTitle("Supplies", "—", null);
        else
        {
            var lowCeruleum = lowRows.Count(r => r.LowCeruleum);
            var lowRepairKits = lowRows.Count(r => r.LowRepairKits);
            var low = lowCeruleum + lowRepairKits;
            BoxTitle("Supplies", low == 0 ? "Nobody low" : $"{Number(low)} low", low == 0 ? Green : Amber);
            if (lowCeruleum > 0) Colored(Amber, $"{Number(lowCeruleum)} character{(lowCeruleum == 1 ? "" : "s")} low on ceruleum");
            if (lowRepairKits > 0) Colored(Amber, $"{Number(lowRepairKits)} character{(lowRepairKits == 1 ? "" : "s")} low on repair kits");
            if (reader.Summary.Data?.SoonestRunsOutDays is double soonest)
                Colored(soonest < 3 ? Red : soonest < 7 ? Amber : Green, $"The first runs out in {FcCredits.DaysText(soonest).ToLowerInvariant()}");
        }
        SummaryWarningsLine(true);
        BoxLinks(("View Supplies", Tab.Supplies));
    }

    // --- The Summary's tables, each only when something is in it (as the app's). ---

    // FC houses nobody has entered for the warning setting's days or more (or with no date), most at risk first.
    private List<FcRow> SummaryHouses() =>
        (reader.Fcs.Data ?? new List<FcRow>()).Where(f => f.HasHouse && f.HouseLevel != "ok")
            .OrderByDescending(f => f.HouseDays ?? int.MaxValue).ToList();

    // Characters below a supply warning, leaving out those with no sub built or no longer synced (as the app's).
    private List<RosterRow> SummaryLowSupplies() =>
        (reader.Roster.Data ?? new List<RosterRow>()).Where(r => r.SubsBuilt > 0 && r.BehindMinutes == null && (r.LowCeruleum || r.LowRepairKits)).ToList();

    // The retainers with a class of the characters still synced, in the Roster's order; null until read.
    private List<RetainerRow>? SummaryRetainersShown()
    {
        if (reader.Retainers.Data is not { } read || reader.Roster.Data is not { } roster) return null;
        var behind = roster.Where(r => r.BehindMinutes != null).Select(r => (r.Character, r.World)).ToHashSet();
        return read.Retainers.Where(r => r.Job > 0 && !behind.Contains((r.Owner, r.World))).ToList();
    }

    private List<RetainerRow> SummaryIdleRetainers() =>
        (SummaryRetainersShown() ?? new List<RetainerRow>()).Where(r => !r.HasVenture)
            .OrderBy(r => r.SortIndex).ThenBy(r => r.Owner, StringComparer.CurrentCulture).ThenBy(r => r.Name, StringComparer.CurrentCulture).ToList();

    private FleetTable<FcRow>? summaryHousesTable;
    private FleetTable<RosterRow>? summaryLowTable;
    private FleetTable<RetainerRow>? summaryIdleTable;

    private Vector4 HouseLevelColor(string? level) => level switch { "danger" or "unknown" => Red, "warn" => Amber, _ => Green };

    private FleetTable<FcRow> SummaryHousesTable => summaryHousesTable ??= new FleetTable<FcRow>("summaryHouses", plugin.Configuration, new List<FleetColumn<FcRow>>
    {
        new("fc", "Free Company", f =>
        {
            if (f.Name.Length > 0) Tinted(Palette.Fc, f.Name); else Colored(Dim, "—");
            if (GameNames.World(f.HomeWorld) is { Length: > 0 } world)
            {
                ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
                Colored(Dim, world);
            }
        }, f => f.Name, Locked: true),
        new("account", "Account", f => Ui.Text(f.Account.Length > 0 ? f.Account : "—"), f => f.Account),
        new("house", "House", f => { if (f.House != null) Tinted(Palette.Address, f.House); else Colored(Dim, "—"); }, f => f.House ?? ""),
        new("lastEntered", "Last entered", f =>
        {
            Colored(HouseLevelColor(f.HouseLevel), f.HouseDays == null ? "Unknown" : f.HouseDays == 0 ? "Today" : $"{f.HouseDays} day{(f.HouseDays == 1 ? "" : "s")} ago");
            Hover(f.LastEntered.HasValue ? $"Last entered {f.LastEntered.Value:g}" : "FC Tracker has no date for this house yet");
        }, f => f.HouseDays ?? int.MaxValue),
        new("demolition", "Can be demolished in", f => Colored(HouseLevelColor(f.HouseLevel),
            f.DemolitionInDays == null ? "Unknown, check in game" : f.DemolitionInDays == 0 ? "Any time now" : $"about {f.DemolitionInDays} day{(f.DemolitionInDays == 1 ? "" : "s")}"),
            f => f.DemolitionInDays ?? int.MaxValue),
    })
        .WithExtras(reader.Extras, ColumnCatalog.Subject.Fc, r => r.FcId.ToString(CultureInfo.InvariantCulture), "x_account");

    private FleetTable<RosterRow> SummaryLowTable => summaryLowTable ??= new FleetTable<RosterRow>("summaryLowSupplies", plugin.Configuration, new List<FleetColumn<RosterRow>>
    {
        new("character", "Character", r => CharacterCell(r.Character, r.World), r => r.Character, Locked: true),
        new("account", "Account", r => Ui.Text(r.Account.Length > 0 ? r.Account : "—"), r => r.Account),
        new("repairKits", "Repair kits", r => RightNumber(r.RepairKits, r.LowRepairKits ? Red : null), r => r.RepairKits ?? 0),
        new("ceruleum", "Ceruleum", r => RightNumber(r.Ceruleum, r.LowCeruleum ? Red : null), r => r.Ceruleum ?? 0),
    })
        .WithExtras(reader.Extras, ColumnCatalog.Subject.Character, r => r.Cid.ToString(CultureInfo.InvariantCulture), "x_world", "x_account", "x_ceruleum", "x_repair_kits");

    private FleetTable<RetainerRow> SummaryIdleTable => summaryIdleTable ??= new FleetTable<RetainerRow>("summaryIdleRetainers", plugin.Configuration, new List<FleetColumn<RetainerRow>>
    {
        new("character", "Character", r => CharacterCell(r.Owner, r.World), r => r.Owner, Locked: true),
        new("account", "Account", r => Ui.Text(r.Account.Length > 0 ? r.Account : "—"), r => r.Account),
        new("retainer", "Retainer", r => Ui.Text(r.Name), r => r.Name),
        new("class", "Class", r => Ui.Text(GameNames.Job(r.Job) is { Length: > 0 } job ? job : "—"), r => GameNames.Job(r.Job)),
    })
        .WithExtras(reader.Extras, ColumnCatalog.Subject.Character, r => r.OwnerCid.ToString(CultureInfo.InvariantCulture), "x_world", "x_account", "x_ceruleum", "x_repair_kits");

    // "Updated 19s ago" for the Summary's reads together (the oldest), each on hover; anything that couldn't be read, in amber.
    private void SummaryReadLine()
    {
        var reads = new (string Name, DateTime? At, string? Error)[]
        {
            ("Subs", reader.Subs.At, reader.Subs.Error), ("Needs Attention", reader.Alerts.At, reader.Alerts.Error),
            ("Retainers", reader.RetainerCounts.At, reader.RetainerCounts.Error), ("Venture income", reader.Ventures.At, reader.Ventures.Error),
            ("Supplies", reader.Summary.At, reader.Summary.Error), ("Parts", reader.Parts.At, reader.Parts.Error),
            ("Salvage", reader.Salvage.At, reader.Salvage.Error), ("Market", reader.Market.At, reader.Market.Error),
            ("Characters", reader.Roster.At, reader.Roster.Error), ("Free Companies", reader.Fcs.At, reader.Fcs.Error),
            ("Retainers without a venture", reader.Retainers.At, reader.Retainers.Error),
        };
        var at = reads.Where(r => r.At.HasValue).Select(r => r.At!.Value).DefaultIfEmpty(DateTime.Now).Min();
        Colored(Dim, reads.Any(r => r.At.HasValue) ? $"Updated {FleetReader.Ago(at, DateTime.Now)}" : "Loading...");
        Hover(string.Join("\n", reads.Select(r => $"{r.Name}: {(r.At.HasValue ? FleetReader.Ago(r.At.Value, DateTime.Now) : "not read yet")}")) +
              "\n\nSubs and what needs attention every 30 seconds; characters, Free Companies and retainers every minute; the rest every 5 minutes.");
        foreach (var (name, _, error) in reads.Where(r => r.Error != null))
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Wrapped($"{name}: {error}");
    }

    private FleetTable<SubRow>? subsTable;
    private FleetTable<SupplyRow>? suppliesTable;

    private FleetTable<SubRow> SubsTable => subsTable ??= new FleetTable<SubRow>("subs", plugin.Configuration, new List<FleetColumn<SubRow>>
    {
        // The character once, on its first sub (while the table isn't sorted by a column).
        new("character", "Character", sub =>
        {
            if (SubsTable.SameAsAbove) return;
            CharacterCell(sub.Character, sub.World);
            if (sub.Account.Length > 0) Hover($"Account: {sub.Account}");
        }, sub => sub.Character, Locked: true),
        new("sub", "Sub", sub => Ui.Text(sub.SubName), sub => sub.SubName, Locked: true),
        // Status: back and waiting first, then the soonest back; in port last either way.
        new("status", "Status", sub =>
        {
            var status = FleetReader.SubStatus(sub.ReturnTime, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            if (status == "Back") { Colored(Green, status); Hover("Back and waiting to be collected"); }
            else if (status == "In port") Colored(Dim, status);
            else Ui.Text(status);
        }, sub => sub.ReturnTime, sub => sub.ReturnTime <= 0),
        // The same columns in the same order as the app's Subs tab (the character first, as the plugin shows it once).
        // A thin bar for how far to the next rank, then the rank with its percent as the app shows it ("68.81"), right after it (both on the left, so stretching the column
        // doesn't pull them apart; the bar's fixed width lines the numbers up).
        new("rank", "Rank", sub =>
        {
            if (sub.NextLevelExp > 0)
            {
                TableCells.Bar((double)sub.CurrentExp / sub.NextLevelExp, 36 * ImGuiHelpers.GlobalScale);
                Hover($"{100.0 * sub.CurrentExp / sub.NextLevelExp:0}% of the way to rank {sub.Rank + 1}");
            }
            else ImGui.Dummy(new Vector2(36 * ImGuiHelpers.GlobalScale, ImGui.GetTextLineHeight()));
            ImGui.SameLine();
            Ui.Text(FleetOrder.RankText(sub.Rank, sub.CurrentExp, sub.NextLevelExp));
            if (sub.NextLevelExp > 0) Hover($"{100.0 * sub.CurrentExp / sub.NextLevelExp:0}% of the way to rank {sub.Rank + 1}");
        }, sub => FleetOrder.RankSortKey(sub.Rank, sub.CurrentExp, sub.NextLevelExp)),
        // Routes stage: when it ranks up and changes build, its route and gil a day (Fight Club's, after repair kits).
        new("nextRank", "Next rank", sub => NextRankCell(RouteOf(sub.Cid, sub.SubName)), sub => RouteOf(sub.Cid, sub.SubName)?.RankUp.NextRankAt ?? double.MaxValue,
            sub => RouteOf(sub.Cid, sub.SubName)?.RankUp.NextRankAt == null),
        new("nextBuild", "Next build", sub => NextBuildCell(RouteOf(sub.Cid, sub.SubName)), sub => RouteOf(sub.Cid, sub.SubName)?.RankUp.NextBuild?.At ?? double.MaxValue,
            sub => RouteOf(sub.Cid, sub.SubName)?.RankUp.NextBuild?.At == null),
        new("build", "Build", sub => BuildCell(sub.Build), sub => sub.Build),
        // How many more voyages the part closest to 0% can go on (current route, after the one it is on now), from the last workshop reading.
        new("repair", "Repair in", sub => RepairCell(RouteOf(sub.Cid, sub.SubName)?.Repair), sub => RouteOf(sub.Cid, sub.SubName)?.Repair?.Voyages ?? int.MaxValue,
            sub => RouteOf(sub.Cid, sub.SubName)?.Repair == null, New: true),
        new("speed", "Speed", sub => { if (RouteOf(sub.Cid, sub.SubName)?.Speed is double v) RightNumber((long)v); else Colored(Dim, "—"); },
            sub => RouteOf(sub.Cid, sub.SubName)?.Speed ?? -1),
        new("range", "Range", sub => { if (RouteOf(sub.Cid, sub.SubName)?.Range is double v) RightNumber((long)v); else Colored(Dim, "—"); },
            sub => RouteOf(sub.Cid, sub.SubName)?.Range ?? -1),
        new("route", "Current route", sub => { if (RouteOf(sub.Cid, sub.SubName) is { } r) RouteCell(r.CurrentRoute, r.CurrentMap); else Colored(Dim, "—"); },
            // By map, then route (as the app), so routes on different maps don't mix.
            sub => RouteOf(sub.Cid, sub.SubName) is { CurrentRoute.Length: > 0 } r ? $"{r.CurrentMap?.Id ?? 0:D6}|{r.CurrentRoute}" : ""),
        new("gilDay", "Current gil/day", sub => GilDayCell(RouteOf(sub.Cid, sub.SubName)?.CurrentGilDay, NoCurrentGil),
            sub => RouteOf(sub.Cid, sub.SubName)?.CurrentGilDay ?? double.MinValue, sub => RouteOf(sub.Cid, sub.SubName)?.CurrentGilDay == null),
        // The best route for its rank, in amber when it isn't on it.
        new("targetRoute", "Target route", sub =>
        {
            var r = RouteOf(sub.Cid, sub.SubName);
            if (r == null || r.TargetRoute.Length == 0) { Colored(Dim, "—"); return; }
            if (r.Suboptimal) { Colored(Amber, r.TargetRoute); Hover("Not on this route now: see Route Optimization."); }
            else Colored(Green, r.TargetRoute);
            FightClubBlockedCell(sub.Cid, sub.SubName);
        }, sub => RouteOf(sub.Cid, sub.SubName)?.TargetRoute ?? ""),
        new("targetGilDay", "Target gil/day", sub => GilDayCell(RouteOf(sub.Cid, sub.SubName)?.TargetGilDay, NoTargetGil),
            sub => RouteOf(sub.Cid, sub.SubName)?.TargetGilDay ?? double.MinValue, sub => RouteOf(sub.Cid, sub.SubName)?.TargetGilDay == null),
        // Fight Club builds (once Craft?): follows Fight Club's builds from rank 85 (ticked) or its Sub Rules; changed here or in the app.
        new("planner", "Voyage Planner", sub => { if (Ui.LinkButton($"Open in Voyage Planner##planner{sub.Cid}{sub.SubName}")) OpenInPlanner(sub.Cid, sub.SubName); Hover("Open this sub's build and route in Sub Calculator → Voyage Planner."); }, New: true),
        new("craft", "Fight Club builds", sub => CraftCell(sub.Cid, sub.SubName), sub => CraftOf(sub.Cid, sub.SubName) ? 1 : 0, New: true),
    }, sub => sub.Account, "subs", runKey: sub => $"{sub.Character}@{sub.World}")
        .WithExtras(reader.Extras, ColumnCatalog.Subject.Character, r => r.Cid.ToString(CultureInfo.InvariantCulture), "x_world");

    private static readonly string[] RepairSlots = { "Hull", "Stern", "Bow", "Bridge" };

    // Repair in, as the app's: red "Repair now" at 0, amber at 1, the part and its reading on hover.
    private void RepairCell(SubRepair? due)
    {
        if (due == null)
        {
            Colored(Dim, "—");
            Hover("No workshop reading of this sub's parts yet (the plugin reads them while a character is in the Free Company's workshop).");
            return;
        }
        var when = DateTimeOffset.FromUnixTimeMilliseconds((long)(due.ReadAt * 1000)).LocalDateTime.ToString("d MMM HH:mm", System.Globalization.CultureInfo.CurrentCulture);
        if (due.Voyages == 0) Colored(Red, "Repair now");
        else if (due.Voyages == 1) Colored(Amber, "1 voyage");
        else Ui.Text($"{due.Voyages} voyages");
        Hover($"{RepairSlots[due.Slot]} at {due.Condition.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture)}% when read on {when}; voyages on the current route after the one it is on now.");
    }

    // "W-S-U-C" with the dashes softer, so the four parts stand out.
    private void BuildCell(string build)
    {
        var parts = build.Split('-');
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0)
            {
                ImGui.SameLine(0, 0);
                Colored(Dim, "-");
                ImGui.SameLine(0, 0);
            }
            Ui.Text(parts[i]);
        }
    }

    private void DrawSubs()
    {
        reader.ReadIfDue();
        SubsTable.DrawControls();
        FilterBox(ref subsFilter, "subs");
        ReadLine(reader.Subs, FleetReader.SubsEvery);
        EditLine();
        ForecastLine();
        var subs = reader.Subs.Data;
        if (subs == null) return;
        if (subs.Count == 0) { Ui.Text("No built submarines found."); return; }
        // How many subs are on a route Fight Club lists, at a rank it lists it for (those with a Current gil/day),
        // ticked or not, as the app's Subs page: all of them, whatever the filter shows. The tick is only for parts.
        Colored(Dim, $"On a Fight Club route: {subs.Count(x => RouteOf(x.Cid, x.SubName)?.CurrentGilDay != null):N0} of {subs.Count:N0} subs");
        Hover("Subs whose current route is one Fight Club lists, at a rank it lists it for (those with a Current gil/day), whether or not Fight Club builds is ticked. The tick only decides the parts: from rank 85 a ticked sub follows Fight Club's best build.");
        // In the app's order: account, the Roster's character order, then slot.
        var shownSubs = subs.Where(x => Matches(subsFilter, x.Character, x.SubName, x.Account, x.Build)).ToList();
        if (shownSubs.Count == 0) { Ui.Text("Nothing matches."); return; }
        SubsTable.Draw(shownSubs);
    }

    // Days left: "never" (none used) counts as the most; not enough history has none and goes last.
    private static double DaysKey(double? days) => days ?? double.MaxValue;

    private FleetTable<SupplyRow> SuppliesTable => suppliesTable ??= new FleetTable<SupplyRow>("supplies", plugin.Configuration, new List<FleetColumn<SupplyRow>>
    {
        new("character", "Character", c =>
        {
            CharacterCell(c.Character, c.World);
            Hover($"Account: {(c.Account.Length > 0 ? c.Account : "none")}{(c.LastSynced.HasValue ? $"\nLast synced {c.LastSynced.Value:g}" : "")}");
        }, c => c.Character, Locked: true),
        // Four columns per supply, as the app's: held (against the low-supply warnings, as the Characters list), used per
        // day, days left and how many to buy (both by days left: amber under 7, red under 3; the date on hover).
        new("ceruleum", "Ceruleum", c =>
        {
            var r = RosterOf(c.Cid);
            RightNumber(c.Ceruleum, r == null ? Dim : SupplyColor(c.Ceruleum, r.CeruleumWarning, r.SubsBuilt > 0 && r.BehindMinutes == null));
            if (r is { LowCeruleum: true }) Hover($"Below the low-ceruleum warning of {r.CeruleumWarning:N0} ({WarningsWhere})");
        }, c => c.Ceruleum),
        new("ceruleumPerDay", "Ceruleum / day", c => PerDayCell(c.CeruleumPerDay), c => c.CeruleumPerDay ?? 0, c => c.CeruleumPerDay == null),
        new("ceruleumDays", "Ceruleum: days left", c => DaysCell(c.CeruleumDaysLeft, c.CeruleumPerDay, c.LastSynced), c => DaysKey(c.CeruleumDaysLeft), c => c.CeruleumPerDay == null),
        new("ceruleumBuy", "Buy ceruleum", c => BuyCell(c.CeruleumRestock, c.CeruleumDaysLeft, c.CeruleumPerDay, c.LastSynced), c => c.CeruleumRestock, c => c.CeruleumRestock <= 0),
        new("kits", "Repair kits", c =>
        {
            var r = RosterOf(c.Cid);
            RightNumber(c.RepairKits, r == null ? Dim : SupplyColor(c.RepairKits, r.RepairKitWarning, r.SubsBuilt > 0 && r.BehindMinutes == null));
            if (r is { LowRepairKits: true }) Hover($"Below the low-repair-kit warning of {r.RepairKitWarning:N0} ({WarningsWhere})");
        }, c => c.RepairKits),
        new("kitsPerDay", "Repair kits / day", c => PerDayCell(c.RepairKitsPerDay), c => c.RepairKitsPerDay ?? 0, c => c.RepairKitsPerDay == null),
        new("kitsDays", "Repair kits: days left", c => DaysCell(c.RepairKitsDaysLeft, c.RepairKitsPerDay, c.LastSynced), c => DaysKey(c.RepairKitsDaysLeft), c => c.RepairKitsPerDay == null),
        new("kitsBuy", "Buy repair kits", c => BuyCell(c.RepairKitsRestock, c.RepairKitsDaysLeft, c.RepairKitsPerDay, c.LastSynced), c => c.RepairKitsRestock, c => c.RepairKitsRestock <= 0),
    }, c => c.Account, "characters")
        .WithExtras(reader.Extras, ColumnCatalog.Subject.Character, r => r.Cid.ToString(CultureInfo.InvariantCulture), "x_world", "x_ceruleum", "x_repair_kits");

    private void DrawSupplies()
    {
        reader.ReadIfDue();
        // One control line, as the app's: Use over the last, Buy enough for, Repair kit price, Group by account, Columns;
        // then when it was read.
        var supplies = reader.Supplies.Data;
        var gap = 16 * ImGuiHelpers.GlobalScale;
        if (supplies != null && supplies.Count > 0) { SupplyDaysEditor(supplies[0].WindowDays, supplies[0].TargetDays); ImGui.SameLine(0, gap); }
        if (reader.Credits.Data is { } priced) { RepairKitPriceEditor(priced.RepairKitCost); ImGui.SameLine(0, gap); }
        SuppliesTable.DrawControls();
        if (EditLineShown) { ImGui.SameLine(); EditLine(); }
        ReadLine(reader.Supplies, FleetReader.SuppliesEvery);
        if (supplies == null) return;
        SuppliesSummary(supplies);
        SuppliesTable.Draw(supplies, fitRows: true);
        if (reader.Credits.Data is { } credits) FcCreditsSection(supplies, credits);
        else if (reader.Credits.Error != null) Colored(Amber, $"Ceruleum from FC Credits couldn't be read: {reader.Credits.Error}");
    }

    // The fleet's use a day, what to buy to last the chosen days, and who runs out first (as the app's cards).
    private void SuppliesSummary(List<SupplyRow> rows)
    {
        if (rows.Count == 0) { Ui.Text("No characters with subs built yet."); return; }
        var target = rows[0].TargetDays;
        var credits = reader.Credits.Data;
        var kits = rows.Sum(r => (long)r.RepairKitsRestock);
        var chest = credits?.Chests.Values.Sum() ?? 0;
        var soonest = rows.SelectMany(r => new[] { (r.Character, What: "ceruleum", Days: r.CeruleumPerDay != null ? r.CeruleumDaysLeft : null),
                                                    (r.Character, What: "repair kits", Days: r.RepairKitsPerDay != null ? r.RepairKitsDaysLeft : null) })
            .Where(x => x.Days != null).OrderBy(x => x.Days).FirstOrDefault();
        var buyNote = new List<(string, Vector4?)>();
        if (credits is { RepairKitCost: > 0 }) buyNote.AddRange(new[] { T("Repair kits ~ "), T($"{Number((long)Math.Round(kits * credits.RepairKitCost))} gil", Palette.Gil), T(". ") });
        buyNote.Add(T($"FC chests hold {Number(chest)} ceruleum."));
        SummaryCards("##suppliesCards",
            ("Fleet use per day", new[] { T($"{PerDay(rows.Sum(r => r.CeruleumPerDay ?? 0))} ceruleum · {PerDay(rows.Sum(r => r.RepairKitsPerDay ?? 0))} repair kits") }, null),
            ($"To last {target} days, buy", new[] { T($"{Number(rows.Sum(r => (long)r.CeruleumRestock))} ceruleum · {Number(kits)} repair kits") }, buyNote.ToArray()),
            ("Runs out first", new[] { T(soonest.Days is double d ? $"{soonest.Character}: {soonest.What} in {FcCredits.DaysText(d).ToLowerInvariant()}" : "Nothing is running out",
                soonest.Days is double dd ? DaysColor(dd) : null) }, null));
        ImGui.Spacing();
        // What the numbers mean, as the app's note.
        var withoutSubs = reader.Roster.Data?.Count(r => r.SubsBuilt == 0) ?? 0;
        Note($"Use per day is every drop in the count over the last {rows[0].WindowDays} days (restocks are ignored), as of each character's last sync. "
            + "Days left: what the character holds now at that rate (hover for the date)."
            + (withoutSubs > 0 ? $" {withoutSubs} character{(withoutSubs == 1 ? "" : "s")} with no subs built {(withoutSubs == 1 ? "is" : "are")} left out." : ""));
        ImGui.Spacing();
    }

    // ---- Ceruleum from FC credits (as the app's Supplies page) ----

    private FleetTable<FcCredits.Total>? creditAccountsTable;
    private FleetTable<FcCredits.FcLine>? creditFcsTable;
    private int tankCostDraft = -1, tankCostShown = -1;
    private string kitPriceDraft = ""; private int kitPriceShown = -1;

    // The price of a repair kit (Magitek repair material), as the app's Supplies page: for the gil of what to buy, Fight
    // Club's gil a day after repairs and the Planner's repairs. Follows a change made elsewhere until it's changed here;
    // saved on leaving the box (or Enter), as the app's. Empty shows the "e.g. 2000" hint, as the app's.
    private void RepairKitPriceEditor(double saved)
    {
        var price = (int)Math.Round(saved);
        if (kitPriceShown != price) { kitPriceShown = price; kitPriceDraft = price > 0 ? price.ToString(CultureInfo.InvariantCulture) : ""; }
        ImGui.AlignTextToFramePadding();
        Ui.Text("Repair kit price");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        ImGui.InputTextWithHint("##repairKitPrice", "e.g. 2000", ref kitPriceDraft, 12, ImGuiInputTextFlags.CharsDecimal);
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            var gil = int.TryParse(kitPriceDraft, NumberStyles.Integer, CultureInfo.InvariantCulture, out var g) ? Math.Max(0, g) : 0;
            if (gil != price && !reader.Editing) reader.Edit("the repair kit price", c => FleetEdits.SaveRepairKitCost(c, gil));
            else kitPriceDraft = price > 0 ? price.ToString(CultureInfo.InvariantCulture) : "";
        }
        Hover("What one Magitek repair material (repair kit) costs you, in gil: for the cost of what to buy, Fight Club's gil a day after repairs and the Voyage Planner's repairs.");
        ImGui.SameLine();
        Ui.Text("gil");
    }
    private readonly Memo<FcCredits.Plan> creditPlan = new();

    private FleetTable<FcCredits.Total> CreditAccountsTable => creditAccountsTable ??= new FleetTable<FcCredits.Total>("fcCreditAccounts", plugin.Configuration, new List<FleetColumn<FcCredits.Total>>
    {
        new("account", "Account", a => Ui.Text(a.Label), a => a.Label, Locked: true),
        new("fcs", "Free Companies", a => RightNumber(a.FcCount), a => a.FcCount),
        new("credits", "Credits", a => RightNumber(a.Credits), a => a.Credits),
        new("tanks", "Tanks they buy", a => RightNumber(a.Tanks), a => a.Tanks),
        new("held", "Ceruleum held", a => RightNumber(a.Held), a => a.Held),
        new("chest", "In FC chests", a => RightNumber(a.Chest), a => a.Chest),
        new("perDay", "Use per day", a => TableCells.Right(PerDay(a.PerDay), a.PerDay == null ? Dim : (Vector4?)null), a => a.PerDay ?? -1),
        new("days", "Tanks last", a => TableCells.Right(FcCredits.DaysText(a.Days), a.Days == null ? Dim : DaysColor(a.Days)), a => a.Days ?? -1),
    });

    private FleetTable<FcCredits.FcLine> CreditFcsTable => creditFcsTable ??= new FleetTable<FcCredits.FcLine>("fcCreditFcs", plugin.Configuration, new List<FleetColumn<FcCredits.FcLine>>
    {
        new("fc", "Free Company", f => CharacterCell(f.Name, GameNames.World(f.HomeWorld)), f => f.Name, Locked: true),
        new("account", "Account", f => Ui.Text(f.Account), f => f.Account),
        new("credits", "Credits", f => RightNumber(f.Credits), f => f.Credits),
        new("tanks", "Tanks they buy", f => RightNumber(f.Tanks), f => f.Tanks),
        new("chest", "In FC chest", f => RightNumber(f.Chest), f => f.Chest),
        new("perDay", "Members' use per day", f => TableCells.Right(PerDay(f.PerDay), f.PerDay == null ? Dim : (Vector4?)null), f => f.PerDay ?? -1),
        new("days", "Tanks last", f => TableCells.Right(FcCredits.DaysText(f.Days), f.Days == null ? Dim : DaysColor(f.Days)), f => f.Days ?? -1),
    })
        .WithExtras(reader.Extras, ColumnCatalog.Subject.Fc, r => r.FcId, "x_account", "x_chest_ceruleum");

    private void FcCreditsSection(List<SupplyRow> rows, CreditsRead credits)
    {
        Heading("Ceruleum from FC Credits");
        var plan = creditPlan.Get(() => FcCredits.Work(credits.Fcs,
            rows.Select(r => new FcCredits.Member(r.FcId, r.Account, r.CeruleumPerDay, r.Ceruleum)).ToList(), credits.Chests, credits.TankCost), rows, credits);

        // The tank's price: follows a change made in the app or on another PC until it's changed here.
        if (tankCostShown != plan.TankCost) { tankCostShown = plan.TankCost; tankCostDraft = plan.TankCost; }
        ImGui.AlignTextToFramePadding();
        Ui.Text("Company credits per ceruleum tank");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        Ui.InputInt("##tankCost", ref tankCostDraft);
        tankCostDraft = Math.Clamp(tankCostDraft, 1, FcCredits.MaxTankCost);
        // Saved on leaving the box (or Enter), as the app's.
        if (ImGui.IsItemDeactivatedAfterEdit() && tankCostDraft != plan.TankCost && !reader.Editing)
        {
            var cost = tankCostDraft;
            reader.Edit("the tank's price", c => FleetEdits.SaveTankCost(c, cost));
        }
        ImGui.SameLine();
        Colored(Dim, "From the OIC Quartermaster at your Grand Company; check the price in game.");

        var f = plan.Fleet;
        SummaryCards("##creditCards",
            ("Fleet: FC credits buy", new[] { T($"{Number(f.Tanks)} tanks") },
                new[] { T($"{Number(f.Credits)} credits across {f.FcCount} Free Compan{(f.FcCount == 1 ? "y" : "ies")}") }),
            ("Fleet: those tanks last", new[] { T(FcCredits.DaysText(f.Days), f.Days == null ? Dim : DaysColor(f.Days)) },
                new[] { T($"at {PerDay(f.PerDay)} ceruleum a day, on top of the {Number(f.Held)} held and {Number(f.Chest)} in FC chests") }));
        ImGui.Spacing();
        if (plan.Fcs.Count == 0) { Ui.Text("No Free Company credits recorded yet (they come from FC Tracker)."); return; }
        if (plan.Accounts.Count > 0)
        {
            CreditAccountsTable.DrawControls();
            CreditAccountsTable.Draw(plan.Accounts, fitRows: true);
        }
        CreditFcsTable.DrawControls();
        CreditFcsTable.Draw(plan.Fcs, fitRows: true);
    }

    private void PerDayCell(double? perDay)
    {
        TableCells.Right(PerDay(perDay), perDay == null ? Dim : (Vector4?)null);
        if (perDay == null) Hover("Not enough history yet (needs a day).");
    }

    private void DaysCell(double? daysLeft, double? perDay, DateTime? asOf)
    {
        // Red under 3 days, amber under 7, green otherwise (and when none are used); dim without enough history. Worded as
        // the app: "6.2 days", "Under a day", "No use", "Not enough history".
        var days = FcCredits.DaysText(perDay == null ? null : daysLeft ?? double.PositiveInfinity);
        TableCells.Right(days, perDay == null ? Dim : DaysColor(daysLeft) ?? Green);
        RunsOutHover(daysLeft, perDay, asOf);
    }

    // How many to buy, coloured by its days left as they are (nothing when none are needed), the date on hover.
    private void BuyCell(int restock, double? daysLeft, double? perDay, DateTime? asOf)
    {
        if (restock <= 0) { Ui.Text(""); return; }
        TableCells.Right(Number(restock), DaysColor(daysLeft) ?? Green);
        RunsOutHover(daysLeft, perDay, asOf);
    }

    // "Runs out about Wed, Dec 9, 14:00": the days left from the character's last sync, as the app's.
    private static void RunsOutHover(double? daysLeft, double? perDay, DateTime? asOf)
    {
        if (perDay is not > 0 || daysLeft is not double d || asOf is not DateTime at) return;
        Hover($"Runs out about {at.AddDays(d).ToLocalTime().ToString("ddd, MMM d, HH:mm", CultureInfo.CurrentCulture)}");
    }
}
