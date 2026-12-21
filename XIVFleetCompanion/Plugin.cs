using Dalamud.Interface.ManagedFontAtlas;
using AutoRetainerAPI;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using ECommons;
using ECommons.EzEventManager;
using Npgsql;
using System;
using System.Data.Common;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using XIVFleetCompanion.Windows;

namespace XIVFleetCompanion;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;

    /// <summary>2.0: the fleet from the database's views, shared by the main window and the info bar line.</summary>
    public FleetReader Fleet { get; }
    // Keeps the database's tables and views up to date (DatabaseUpkeep).
    public DatabaseKeeper Keeper { get; }

    /// <summary>Settings → Backups for a shared database (the app's backups, made from the game too).</summary>
    public SharedBackups Backups { get; }
    // "Fleet" in the game's info bar (top right): what needs attention; click opens the Summary.
    private IDtrBarEntry? infoBar;
    private DateTime infoBarCheckedAt = DateTime.MinValue;
    private string infoBarText = "";
    private string infoBarTooltip = "";
    private const string InfoBarTitle = "XIV Fleet Companion";
    // When the "Fleet" entry was last asked for or checked, and whether asking has failed since it last worked.
    private DateTime infoBarAttachedAt = DateTime.MinValue;
    private bool infoBarFailed;

    private const string CommandName = "/xivfleet";

    // The plugin's version (from the project file), shown in window titles and the log.
    internal static string VersionText => PluginInterface.Manifest.AssemblyVersion?.ToString(3) ?? "unknown";

    public Configuration Configuration { get; init; }
    public AutoRetainerApi? AutoRetainer { get; private set; }
    public AllaganToolsConnector? AllaganTools { get; private set; }
    public FCTrackerIpc? FCTracker { get; private set; }

    /// <summary>At the last sync: FC Tracker loaded in this game (null: not known yet), and whether it answered directly.
    /// Settings shows FC Tracker's file only when it's needed: loaded, not answering directly, and its file not found.</summary>
    public bool? FcTrackerLoaded { get; private set; }
    public bool FcTrackerAnsweredDirectly { get; private set; }
    private readonly SyncSchedule schedule = new();
    private volatile bool syncInProgress = false;

    // What was last written per character / FC, so unchanged data is not written again every
    // sync. Forgotten once an hour, so everything is rewritten at least hourly.
    private readonly ChangeTracker changes = new(TimeSpan.FromHours(1), DateTime.UtcNow);
    // Sub part condition, read in the FC workshop and written at the next sync (PartCondition).
    private readonly PartCondition.Log partConditions = new();
    private DateTime partConditionsReadAt = DateTime.MinValue;
    private string? partConditionsSeen;
    // The sub sectors each FC has unlocked and explored, read in the workshop and written at the next sync (SubSectors).
    private readonly SubSectors.Log subSectors = new();
    private string? subSectorsSeen;
    private bool warnedNoCurrentTable = false;

    // Characters seen logging in on this setup (cid -> when, UTC), not yet recorded in the database; and the
    // character logged in now (0: none). See FleetWriter.RecordLoginsAsync.
    private readonly Dictionary<ulong, DateTime> pendingLogins = new();
    private ulong loggedInCid = 0;
    private string lastElsewhereNames = "";

    private DateTime historyThinnedAt = DateTime.MinValue;
    // Whether FcPointsCleanup has run (or found it had run) on the database this session.
    private bool fcPointsCleaned;

    // How many characters the last sync left to another setup, because they last logged in there.
    public int SyncedElsewhere { get; private set; } = 0;

    public readonly WindowSystem WindowSystem = new("XIVFleetCompanion");
    private MainWindow MainWindow { get; init; }
    // Tools pages of the main window (2.x: no longer windows of their own).
    public CheckWindow CheckPage { get; init; }
    public SpeedTestWindow SpeedTestPage { get; init; }

    private readonly SubDataUpdate subData;
    /// <summary>The Sub Calculator's daily data check, for Settings (its status and Check now).</summary>
    public SubDataUpdate SubData => subData;

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        // Another game on this PC already chose (or moved): this one follows, without asking.
        FollowPcChoice(now: true);
        // A setup from before "Just this PC" (2.2) already uses a shared database: it is never asked.
        if (Configuration.FleetStore == FleetStoreChoice.NotChosen &&
            (PostgresCredentialStore.Load(false) != null || PostgresCredentialStore.Load(true) != null || Configuration.LastSyncTimestamp != null))
        {
            Configuration.FleetStore = FleetStoreChoice.SharedDatabase;
            Configuration.Save();
        }
        // One connection on screen (ConnectionSlot): the one in use stays, or the other if only it is saved.
        if (ConnectionSlot.ToUse(Configuration.UseRemoteConnection, PostgresCredentialStore.Load(false) != null, PostgresCredentialStore.Load(true) != null)
            is var slot && slot != Configuration.UseRemoteConnection)
        {
            Configuration.UseRemoteConnection = slot;
            Configuration.Save();
        }

        if (string.IsNullOrWhiteSpace(Configuration.FCTrackerConfigPath))
        {
            var guessedPath = DefaultFcTrackerConfigPath();
            if (guessedPath != null)
            {
                Configuration.FCTrackerConfigPath = guessedPath;
                Configuration.Save();
            }
        }

        ECommonsMain.Init(PluginInterface, this);
        AutoRetainer = new AutoRetainerApi();
        AllaganTools = new AllaganToolsConnector(PluginInterface);
        FCTracker = new FCTrackerIpc(PluginInterface);

        // Before the windows, so their first plans already use the newer Sub Calculator data when one was downloaded.
        subData = new SubDataUpdate(PluginInterface.ConfigDirectory.FullName, text => Log.Information($"Fleet Companion: {text}"));

        Framework.Update += OnFrameworkUpdate;
        ClientState.Logout += OnLogout;

        var submarineImagePath = Path.Combine(PluginInterface.AssemblyLocation.Directory?.FullName!, "submarine.png");

        // Brings the database up to date with the app's own update files (DatabaseUpkeep), before reads and syncs.
        Keeper = new DatabaseKeeper(DatabaseUpkeep.Files.Embedded, $"plugin {VersionText}", text => Log.Information($"Fleet Companion: {text}"));
        Backups = new SharedBackups(
            () => PostgresCredentialStore.Load(Configuration.UseRemoteConnection) is { } c ? new PgLogin(c.Host, c.Port, c.Database, c.Username, c.Password) : null,
            () => Configuration.FleetStore == FleetStoreChoice.SharedDatabase,
            text => Log.Information($"Fleet Companion: {text}"),
            // After a restore (whether it worked or not): the views were set aside, and what was written is gone.
            () => { Keeper.CheckSoon(); changes.ForgetAll(); });
        // Reads follow the database when the app moves it to another PC, as syncs do, so a PC that only reads switches too.
        Fleet = new FleetReader(FleetLocation, GameNames.SubGame, OpenFleetAsync,
            () => (Environment.MachineName, Configuration.AccountLabel ?? "", VersionText), Keeper);
        MainWindow = new MainWindow(this, submarineImagePath);
        CheckPage = new CheckWindow(this);
        SpeedTestPage = new SpeedTestWindow(this);

        WindowSystem.AddWindow(MainWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = CommandWords.Help
        });

        AttachInfoBar();

        // The app's larger text: headings (as its page headings) and the summary boxes' big figures.
        HeadingFont = PluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => tk.AddDalamudDefaultFont(Dalamud.Interface.UiBuilder.DefaultFontSizePx * 1.45f, null)));
        FigureFont = PluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => tk.AddDalamudDefaultFont(Dalamud.Interface.UiBuilder.DefaultFontSizePx * 2f, null)));
        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;
        // The settings and main window buttons in the plugin installer.
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;

        Log.Information($"{PluginInterface.Manifest.Name} loaded — version {VersionText}.");
    }

    /// <summary>Headings' larger text, as the app's (null until the plugin has started).</summary>
    internal static Dalamud.Interface.ManagedFontAtlas.IFontHandle? HeadingFont { get; private set; }
    /// <summary>The summary boxes' big figures, as the app's.</summary>
    internal static Dalamud.Interface.ManagedFontAtlas.IFontHandle? FigureFont { get; private set; }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        HeadingFont?.Dispose();
        FigureFont?.Dispose();
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        
        WindowSystem.RemoveAllWindows();

        MainWindow.Dispose();
        CheckPage.Dispose();
        SpeedTestPage.Dispose();

        CommandManager.RemoveHandler(CommandName);

        Framework.Update -= OnFrameworkUpdate;
        ClientState.Logout -= OnLogout;
        infoBar?.Remove();

        // A sync, move or restore still running (Dalamud updating the plugin mid-sync): a sync stops before its next
        // character, and both get a few seconds to finish, so this copy isn't still writing while the new one starts.
        // A move or restore that doesn't finish in time rolls back by itself (each is one transaction).
        stopping = true;
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while ((syncInProgress || moving) && waited.Elapsed < TimeSpan.FromSeconds(5)) System.Threading.Thread.Sleep(50);

        // The database connections kept open for reuse are closed now, so a reloaded copy doesn't leave them on the
        // server (each counts towards its connection limit) until they time out.
        try { Npgsql.NpgsqlConnection.ClearAllPools(); } catch (Exception e) { Log.Warning($"Fleet Companion: closing database connections: {e.Message}"); }

        AutoRetainer?.Dispose();
        ECommonsMain.Dispose();
    }

    private void OnCommand(string command, string args)
    {
        var word = args.Trim();
        if (word.Length == 0)
        {
            MainWindow.Toggle();
            return;
        }
        switch (CommandWords.Match(word))
        {
            case CommandWords.Check: OpenCheck(); break;
            case CommandWords.SpeedTest: OpenSpeedTest(); break;
            case { } page: MainWindow.OpenAt(Enum.Parse<MainWindow.Tab>(page, ignoreCase: true)); break;
            default:
                // A word it doesn't know (a typo): open the window where it was, and say which words there are.
                MainWindow.IsOpen = true;
                MainWindow.BringToFront();
                ChatGui.PrintError(CommandWords.Unknown(word));
                break;
        }
    }

    public void OpenCheck()
    {
        MainWindow.OpenAt(MainWindow.Tab.Check);
        CheckPage.Run();
    }

    public void OpenSpeedTest()
    {
        MainWindow.OpenSettingsPage(MainWindow.SettingsPage.Database);
        SpeedTestPage.Run();
    }

    // Dalamud's settings button opens the main window at its Settings tab (2.0: one window for everything).
    public void ToggleConfigUi() => MainWindow.OpenAt(MainWindow.Tab.Settings);
    public void ToggleMainUi() => MainWindow.Toggle();

    // AutoRetainer logs a character out once it has finished with it: sync that news soon instead of
    // waiting for the next interval (see SyncSchedule).
    private void OnLogout(int type, int code)
    {
        if (Configuration.Enabled && Configuration.SyncAfterLogout)
            schedule.RequestSoon(DateTime.UtcNow);
    }

    // Once a second: the info bar line's text and tooltip, from what was last read; reads again in the background
    // when due (subs and what needs attention every 30 seconds), only while the line is shown.
    // Takes the "Fleet" entry in the game's info bar. Right after the plugin updates, the old copy's entry may not be
    // cleared yet, and the game refuses the title: the old entry then stays on screen, still pointing at the old copy,
    // so clicking it does nothing. UpdateInfoBar keeps asking until it works.
    private void AttachInfoBar()
    {
        infoBarAttachedAt = DateTime.UtcNow;
        try
        {
            var entry = DtrBar.Get(InfoBarTitle);
            entry.Text = "Fleet";
            entry.OnClick = _ => MainWindow.OpenAt(MainWindow.Tab.Summary);
            entry.Shown = Configuration.ShowInInfoBar;
            infoBar = entry;
            // Send the text and tooltip again on the next update.
            infoBarText = "";
            infoBarTooltip = "";
            if (infoBarFailed) Log.Information("Fleet Companion: the info bar's Fleet entry works again.");
            infoBarFailed = false;
        }
        catch (Exception ex)
        {
            infoBar = null;
            if (!infoBarFailed) Log.Warning($"Fleet Companion: could not take the info bar's Fleet entry yet (trying again every few seconds) — {ex.Message}");
            infoBarFailed = true;
        }
    }

    // Every few seconds: when the "Fleet" entry couldn't be taken, ask again; when it's no longer the game's live
    // entry (removed, or another copy's), take it again.
    private void KeepInfoBar(DateTime now)
    {
        if (now - infoBarAttachedAt < TimeSpan.FromSeconds(3)) return;
        if (infoBar == null)
        {
            if (Configuration.ShowInInfoBar) AttachInfoBar();
            return;
        }
        infoBarAttachedAt = now;
        string? why;
        try { why = InfoBarEntry.NotLive(infoBar, DtrBar.Entries.Cast<object>()); }
        catch { return; }
        if (why != null)
        {
            // Taken again: while the old entry is still on its way out the game refuses the title, and the next try
            // comes a few seconds later (AttachInfoBar).
            Log.Information($"Fleet Companion: the info bar's Fleet entry was no longer this copy's ({why}); taking it again.");
            infoBar = null;
            AttachInfoBar();
        }
    }

    private void UpdateInfoBar()
    {
        var now = DateTime.UtcNow;
        KeepInfoBar(now);
        if (infoBar == null) return;
        if (now - infoBarCheckedAt < TimeSpan.FromSeconds(1)) return;
        infoBarCheckedAt = now;
        infoBar.Shown = Configuration.ShowInInfoBar;
        if (!infoBar.Shown) return;
        Fleet.ReadIfDue(withSupplies: false);

        var back = FleetReader.SubsBack(Fleet.Subs.Data, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var alerts = Fleet.Alerts.Data;
        var readySubs = Fleet.Parts.Data is { } parts ? PartsPlanner.SubsReady(parts.Needs) : new List<(PartNeed Sub, List<PartNeed> Parts)>();
        var text = FleetReader.InfoBarText(back, alerts, readySubs.Count);
        var lines = new List<string>();
        if (back > 0) lines.Add($"{back} sub{(back == 1 ? " is" : "s are")} back and waiting");
        if (readySubs.Count > 0) lines.Add(PartsPlanner.ReadyText(readySubs));
        if (alerts != null)
        {
            foreach (var alert in alerts.Take(8)) lines.Add($"{alert.Subject}: {alert.Detail}");
            if (alerts.Count > 8) lines.Add($"...and {alerts.Count - 8} more");
        }
        var error = Fleet.Alerts.Error ?? Fleet.Subs.Error;
        if (error != null) lines.Add(error);
        if (lines.Count == 0) lines.Add(Fleet.Subs.Data == null ? "Reading the fleet..." : "Nothing needs you right now.");
        lines.Add("Click to open the Summary.");
        var tooltip = string.Join("\n", lines);
        // Only when changed, not every second.
        if (text != infoBarText) { infoBar.Text = text; infoBarText = text; }
        if (tooltip != infoBarTooltip) { infoBar.Tooltip = tooltip; infoBarTooltip = tooltip; }
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        NoteLogin();
        UpdateInfoBar();
        Backups.Tick(DateTime.Now);
        subData.Tick(DateTime.UtcNow);
        ReadPartConditions();
        // No new sync starts while the fleet is being moved or restored (WaitForSyncAsync).
        if (!Configuration.Enabled || moving) return;

        var now = DateTime.UtcNow;
        var reason = schedule.ShouldStart(now, TimeSpan.FromMinutes(Configuration.SyncIntervalMinutes), syncInProgress);
        if (reason != null)
        {
            schedule.Started(now);
            syncInProgress = true;
            if (reason == "after logout") Log.Information("Fleet Companion: syncing after a character logged out.");

            Task.Run(async () =>
            {
                try
                {
                    await RunSyncAsync();
                }
                catch (Exception ex)
                {
                    NotSynced(SyncFailure.Describe(ex), SyncFailure.IsExpected(ex) ? null : ex);
                }
                finally
                {
                    syncInProgress = false;
                }
            });
        }
    }

    // Every couple of seconds while in the FC workshop (the only place the game has it): each sub part's condition. Only
    // changes are kept, until the next sync writes them.
    private void ReadPartConditions()
    {
        var now = DateTime.UtcNow;
        if (!Configuration.Enabled || now - partConditionsReadAt < TimeSpan.FromSeconds(2)) return;
        partConditionsReadAt = now;
        try
        {
            var look = PartConditionReader.Read(ClientState.IsLoggedIn ? PlayerState.ContentId : 0, Db.Unix(now));
            // Once per workshop visit (and again if what it sees changes): what was read, or why nothing was.
            if (look.Readings == null) partConditionsSeen = null;
            else if (look.Seen != partConditionsSeen)
            {
                partConditionsSeen = look.Seen;
                // Every login at the house sees no sub list yet: only worth a debug line.
                if (look.Readings.Count == 0) Log.Debug($"Fleet Companion: sub part condition, {look.Seen}.");
                else Log.Information($"Fleet Companion: sub part condition, {look.Seen}.");
            }
            if (look.Readings != null && partConditions.Offer(look.Readings) > 0)
                Log.Debug($"Fleet Companion: {partConditions.Count} sub part condition reading(s) waiting for the next sync.");
            lock (warned) warned.Remove("part-condition");
        }
        catch (Exception ex)
        {
            WarnOnce("part-condition", $"Fleet Companion: could not read sub part condition in the workshop — {ex.Message}");
        }
        ReadSubSectors(now);
    }

    // With the part condition, in the FC workshop: which sectors the FC has unlocked and explored. A reading is kept when it
    // makes sense and differs from the character's last, until the next sync writes it.
    private void ReadSubSectors(DateTime now)
    {
        try
        {
            var game = GameNames.SubGame();
            if (game == null) return;
            var look = SubSectorReader.Read(ClientState.IsLoggedIn ? PlayerState.ContentId : 0, Db.Unix(now),
                game.Sectors.Where(x => !x.Starting).Select(x => x.Id));
            if (look.Seen == "not in a workshop") subSectorsSeen = null;
            else if (look.Seen != subSectorsSeen)
            {
                subSectorsSeen = look.Seen;
                if (look.Reading == null) Log.Debug($"Fleet Companion: sub sectors, {look.Seen}.");
                else Log.Information($"Fleet Companion: sub sectors, {look.Seen}.");
            }
            if (look.Reading != null && subSectors.Offer(look.Reading))
                Log.Debug("Fleet Companion: the FC's sub sectors are waiting for the next sync.");
            lock (warned) warned.Remove("sub-sectors");
        }
        catch (Exception ex)
        {
            WarnOnce("sub-sectors", $"Fleet Companion: could not read the FC's sub sectors in the workshop — {ex.Message}");
        }
    }

    // Notes each character that logs in on this setup (also the one already logged in when the plugin starts),
    // recorded in the database at the next sync.
    private void NoteLogin()
    {
        var cid = ClientState.IsLoggedIn ? PlayerState.ContentId : 0;
        if (cid == loggedInCid) return;
        loggedInCid = cid;
        if (cid == 0) return;
        lock (pendingLogins) pendingLogins[cid] = DateTime.UtcNow;
    }

    // Records this setup's logins (only of characters it syncs) and gives up the characters unticked here, then keeps
    // only the characters that last logged in here or that no setup has recorded a login for yet; the rest are left to
    // the setup they last logged in on. Before the database has the table (app 1.6.0), or if reading it fails, every
    // character is kept, as before.
    private async Task<List<CharacterRead>> KeepOwnCharactersAsync(DbConnection conn, List<CharacterRead> characters, List<ulong> leftOutCids)
    {
        var pcName = Environment.MachineName;
        var label = Configuration.AccountLabel ?? "";
        try
        {
            // The account label was changed: this setup's logins move to the new one, so its characters keep syncing.
            var recordedAs = Configuration.LoginsRecordedAs;
            if (recordedAs != label)
            {
                if (recordedAs != null)
                {
                    var moved = await FleetWriter.RenameLoginSetupAsync(conn, pcName, recordedAs, label);
                    if (moved > 0) Log.Information($"Fleet Companion: the account label changed, so {moved} character(s) that last logged in here keep syncing from here.");
                }
                Configuration.LoginsRecordedAs = label;
                SaveConfiguration();
            }

            // A character unticked here never claims to be this setup's, and one unticked since gives up its claim, so a
            // setup that does sync it takes over (for example Account 1 on a laptop and a desktop, ticked on only one).
            List<KeyValuePair<ulong, DateTime>> logins;
            lock (pendingLogins) logins = pendingLogins.ToList();
            if (await FleetWriter.RecordLoginsAsync(conn, pcName, label, CharacterChoice.LoginsToRecord(logins, Configuration.ShouldSync)))
            {
                lock (pendingLogins)
                    foreach (var login in logins)
                        if (pendingLogins.TryGetValue(login.Key, out var at) && at == login.Value)
                            pendingLogins.Remove(login.Key);
            }

            var released = await FleetWriter.ReleaseLoginsAsync(conn, pcName, label, leftOutCids);
            if (released > 0) Log.Information($"Fleet Companion: {released} character(s) unticked here are no longer this game's to sync.");

            var owners = await FleetWriter.ReadLoginOwnersAsync(conn, characters.Select(c => c.Snapshot.Cid).ToList());
            var elsewhere = characters.Where(c => FleetWriter.OwnedElsewhere(owners, c.Snapshot.Cid, pcName, label)).ToList();
            SyncedElsewhere = elsewhere.Count;
            var names = string.Join(", ", elsewhere.Select(c => $"{c.Snapshot.Name}@{c.Snapshot.World}").OrderBy(n => n, StringComparer.Ordinal));
            if (names != lastElsewhereNames && elsewhere.Count > 0)
                Log.Information($"Fleet Companion: left to another game, because they last logged in there: {names}.");
            lastElsewhereNames = names;
            return elsewhere.Count == 0 ? characters : characters.Except(elsewhere).ToList();
        }
        catch (DbException ex) when (Db.IsQueryError(ex))
        {
            Log.Warning($"Fleet Companion: could not check where characters last logged in, so all of them are synced — {ex.Message}");
            SyncedElsewhere = 0;
            return characters;
        }
    }

    // Item ids whose quantities are recorded as history for the salvage charts
    // (same items the app's Salvage view prices).
    private static readonly uint[] SalvageItemIds = { 22500, 22501, 22502, 22503, 22504, 22505, 22506, 22507 };

    // Ceruleum tanks and Magitek repair materials across bags and retainers, so the app can tell supplies
    // used on voyages (the total goes down) from supplies moved to a retainer (it does not).
    private static readonly uint[] SupplyItemIds = { 10155, 10373 };
    private bool warnedNoItemsSeenColumn = false;

    private static void AddMetric(
        Dictionary<(string Type, ulong Id, string Metric), (decimal Value, string? Label)> metrics,
        string subjectType, ulong subjectId, string metric, decimal value, string? label = null)
        => metrics[(subjectType, subjectId, metric)] = (value, label);

    // Where FCTracker keeps its config in this XIVLauncher install: next to this plugin's own config
    // folder, under pluginConfigs\FCTracker. Null if that folder cannot be worked out.
    internal static string? DefaultFcTrackerConfigPath()
    {
        var folder = OtherPluginFolder("FCTracker");
        return folder == null ? null : Path.Combine(folder, "FCTrackerConfig.json");
    }

    // What one character's sync needs from AutoRetainer, copied on the game's thread.
    private sealed class CharacterRead
    {
        public FleetWriter.CharacterSnapshot Snapshot = new();
        public List<FleetWriter.RetainerRecord> Retainers = new();
        public List<FleetWriter.SubmarineRecord> Subs = new();
    }

    // AutoRetainer changes its data on the game's thread, so it is copied there (this runs through
    // Framework.RunOnFrameworkThread); the rest of the sync then works on the copy in the background.
    // Null when AutoRetainer is not ready. Registered is how many characters AutoRetainer lists;
    // Left out is how many of those are not chosen for syncing in settings (they are not read at all).
    private (List<CharacterRead> Characters, int Registered, int LeftOut, List<ulong> LeftOutCids)? ReadAutoRetainer()
    {
        if (AutoRetainer == null || !AutoRetainer.Ready) return null;

        var cids = AutoRetainer.GetRegisteredCharacters();
        var characters = new List<CharacterRead>();
        var leftOut = 0;
        var leftOutCids = new List<ulong>();
        foreach (var cid in cids)
        {
            if (!Configuration.ShouldSync(cid))
            {
                leftOut++;
                leftOutCids.Add(cid);
                continue;
            }

            var data = AutoRetainer.GetOfflineCharacterData(cid);
            if (data == null || data.CID == 0) continue;

            var read = new CharacterRead
            {
                Snapshot = new FleetWriter.CharacterSnapshot
                {
                    Cid = data.CID,
                    Name = data.Name,
                    World = data.World,
                    RetainerCount = data.RetainerData.Count,
                    SubmarineCount = data.OfflineSubmarineData.Count,
                    Gil = data.Gil,
                    Ceruleum = data.Ceruleum,
                    RepairKits = data.RepairKits,
                    AccountLabel = Configuration.AccountLabel,
                    FcId = data.FCID,
                    NumSubSlots = data.NumSubSlots,
                },
                Retainers = data.RetainerData.Select((retainer, index) => new FleetWriter.RetainerRecord
                {
                    RetainerId = retainer.RetainerID,
                    Name = retainer.Name,
                    Job = retainer.Job,
                    Gil = retainer.Gil,
                    HasVenture = retainer.HasVenture,
                    VentureId = retainer.VentureID,
                    VentureBeginsAt = retainer.VentureBeginsAt,
                    VentureEndsAt = retainer.VentureEndsAt,
                    Level = retainer.Level,
                    HireOrderIndex = index,
                }).ToList(),
            };

            // AdditionalSubmarineData holds build/rank (keyed by sub name); OfflineSubmarineData is
            // the character's list of subs in workshop order, with voyage return times. A sub is
            // written when it is in the list and has build data (one with no build yet has nothing
            // to write); its slot is its place in the list. Build data under a name that is no longer
            // in the list (a renamed sub) is left out, so it does not linger as an extra sub.
            var registeredSubs = data.OfflineSubmarineData.Select(v => v.Name).ToList();
            foreach (var (subName, slot) in FleetWriter.PlanSubmarines(registeredSubs, data.AdditionalSubmarineData.Keys))
            {
                var vesselData = data.AdditionalSubmarineData[subName];
                var voyage = data.OfflineSubmarineData.Find(v => v.Name == subName);

                read.Subs.Add(new FleetWriter.SubmarineRecord
                {
                    SubName = subName,
                    Level = vesselData.Level,
                    Part1 = vesselData.Part1,
                    Part2 = vesselData.Part2,
                    Part3 = vesselData.Part3,
                    Part4 = vesselData.Part4,
                    Points = (byte[]?)vesselData.Points?.Clone() ?? Array.Empty<byte>(),
                    ReturnTime = voyage != null ? voyage.ReturnTime : (long?)null,
                    CurrentExp = vesselData.CurrentExp,
                    NextLevelExp = vesselData.NextLevelExp,
                    Slot = slot,
                });
            }

            characters.Add(read);
        }
        return (characters, cids.Count, leftOut, leftOutCids);
    }

    // Names the database a sync writes to, for the change tracker: where it is, and a mark that changes when it's
    // restored, by this game or any other (the shared database's tables are made again by a restore, so their id
    // changes; the fleet file notes when it was restored). Unchanged data is then written again after a restore.
    private static async Task<string> DatabaseIdentityAsync(DbConnection conn)
    {
        string mark;
        try
        {
            await using var cmd = Db.Command(conn, Db.IsFile(conn)
                ? "SELECT value FROM companion_file_info WHERE key = 'restored_at'"
                : "SELECT to_regclass('companion_character_current')::oid::text");
            mark = Convert.ToString(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) ?? "";
        }
        catch (DbException)
        {
            mark = "";
        }
        return $"{conn.DataSource}|{conn.Database}|{mark}";
    }

    private async Task RunSyncAsync()
    {
        if (moving || stopping) return;
        (List<CharacterRead> Characters, int Registered, int LeftOut, List<ulong> LeftOutCids)? fromAutoRetainer;
        try
        {
            fromAutoRetainer = await Framework.RunOnFrameworkThread(() => ReadAutoRetainer());
        }
        catch (Exception ex) when (ex is MissingMethodException or MissingFieldException or TypeLoadException or InvalidCastException
                                       or NullReferenceException or KeyNotFoundException or Dalamud.Plugin.Ipc.Exceptions.IpcError)
        {
            // AutoRetainer updated ahead of this plugin and answers differently: said once, plainly, with the details logged.
            WarnOnce("autoretainer-shape", $"Fleet Companion: AutoRetainer's answer couldn't be read — {ex}");
            NotSynced("AutoRetainer answered in a way this version doesn't understand (it was probably updated). Update XIV Fleet Companion: Dalamud does it when the game starts. It tries again at the next sync.");
            return;
        }
        lock (warned) warned.Remove("autoretainer-shape");
        if (fromAutoRetainer == null)
        {
            await ReportAutoRetainerNotRunningAsync();
            return;
        }
        autoRetainerMissedSyncs = 0;
        var (characters, registeredCount, leftOutCount, leftOutCids) = fromAutoRetainer.Value;
        // Whether FCTracker and SubmarineTracker are loaded in this game, for the app's PCs tab. A running
        // FCTracker with IPC is asked for its Free Company and house details directly; otherwise its file is read.
        var charactersWithoutFc = new HashSet<ulong>();
        var syncedCids = characters.Select(c => c.Snapshot.Cid).ToList();
        var (fcTrackerRunning, subTrackerRunning, liveHousing, allaganToolsReady) = await Framework.RunOnFrameworkThread(() =>
        {
            var fcRunning = IsPluginLoaded("FCTracker");
            var live = fcRunning == false ? null : FCTracker?.ReadHousing(syncedCids, charactersWithoutFc);
            return (fcRunning, IsPluginLoaded("SubmarineTracker"), live, AllaganTools != null && AllaganTools.IsReady());
        });

        FcTrackerLoaded = fcTrackerRunning;
        FcTrackerAnsweredDirectly = liveHousing != null;
        var fcTrackerProblems = new List<string>();
        var fcTrackerHousing = liveHousing ?? FCTrackerConnector.ReadHousingData(Configuration.FCTrackerConfigPath, charactersWithoutFc, fcTrackerProblems);
        if (fcTrackerProblems.Count > 0)
            WarnOnce("fctracker-file", $"Fleet Companion: FC Tracker's file ({Configuration.FCTrackerConfigPath}): {fcTrackerProblems[0]}. Free Company and house details keep what's stored.");
        else lock (warned) warned.Remove("fctracker-file");
        Log.Debug(liveHousing != null
            ? $"Fleet Companion: FC Tracker answered directly (IPC) with {fcTrackerHousing.Count} housing entries."
            : $"Fleet Companion: FC Tracker path='{Configuration.FCTrackerConfigPath}' parsed {fcTrackerHousing.Count} housing entries.");

        // Asked once per sync (above, on the game's thread). When AllaganTools is not running, inventories and FC
        // chests keep their last stored contents (see below).
        if (!allaganToolsReady)
            WarnOnce("allagantools", "Fleet Companion: Allagan Tools is not available; inventories and FC chests are not updated until it is.");
        else
            lock (warned) warned.Remove("allagantools");

        // One connection for the whole sync. A sync that cannot connect is reported by the
        // caller and simply tried again next time.
        await using var openConnection = await OpenDatabaseAsync();
        if (openConnection == null) return;
        DbConnection conn = openConnection;
        SyncingAgain();
        await Keeper.RunIfDueAsync(conn, Db.IsFile(conn) ? FileDatabase.DefaultPath : null);

        // Characters that last logged in on another setup are that setup's to sync.
        characters = await KeepOwnCharactersAsync(conn, characters, leftOutCids);

        changes.BeginSync(DateTime.UtcNow, await DatabaseIdentityAsync(conn));
        AskAgainForDetailsTables();
        var written = 0;
        var unchanged = 0;
        var failed = 0;

        // Writes only when the data differs from what this plugin last wrote for the same key.
        // A database error (for example a constraint) is logged and that entry is retried next
        // sync; a lost connection ends the sync.
        async Task WriteIfChanged(string key, string fingerprint, Func<Task> write, string what)
        {
            if (changes.IsUnchanged(key, fingerprint))
            {
                unchanged++;
                return;
            }
            try
            {
                await write();
                changes.Remember(key, fingerprint);
                written++;
            }
            catch (DbException ex) when (Db.IsQueryError(ex))
            {
                changes.Forget(key);
                failed++;
                Log.Warning($"Fleet Companion: failed to write {what} — {ex.Message}");
            }
        }

        // What this PC could not see this sync, in plain sentences, for the app's PCs panel.
        var problems = new List<string>();
        var chestsReported = new HashSet<ulong>();
        var fcsWithSubs = characters.Where(c => c.Snapshot.SubmarineCount > 0 && c.Snapshot.FcId != 0).Select(c => c.Snapshot.FcId).ToHashSet();
        // An FC chest is written by the game whose character has the FC's subs (the one that refills it), or by any game
        // with a character in the FC when nobody has subs there. Otherwise two PCs with characters in one FC would each
        // put back their own Allagan Tools copy, one maybe weeks old, every hour, and its charts would jump up and down.
        HashSet<ulong> fleetFcsWithSubs;
        try { fleetFcsWithSubs = await FleetWriter.ReadFcsWithSubsAsync(conn); }
        catch (DbException ex) when (Db.IsQueryError(ex)) { fleetFcsWithSubs = new(); }
        bool WritesChest(ulong fc) => fcsWithSubs.Contains(fc) || !fleetFcsWithSubs.Contains(fc);
        if (!allaganToolsReady) problems.Add("Allagan Tools is not running: bags, retainers' items and FC chests are not updated.");
        if (fcTrackerProblems.Count > 0)
            problems.Add($"FC Tracker's file couldn't be read ({fcTrackerProblems[0]}): Free Company and house details, such as the house's last visit, aren't updated. Updating XIV Fleet Companion or FC Tracker may fix it.");

        var snapshots = new List<FleetWriter.CharacterSnapshot>();
        var metrics = new Dictionary<(string Type, ulong Id, string Metric), (decimal Value, string? Label)>();

        // An Allagan Tools answer this version can't read (its connection changed in an update): that character's
        // items, listings and FC chest keep what's stored, and the PCs page says why, once.
        string? allaganToolsProblem = null;

        foreach (var read in characters)
        {
            if (stopping) return;
            var character = read.Snapshot;
            var cid = character.Cid;
            var who = $"{character.Name}@{character.World}";

            // What Allagan Tools has for this character, its retainers and its FC, asked on the game's thread, where
            // Allagan Tools changes them (one character at a time, so a big fleet doesn't hold up a frame).
            var answers = new Dictionary<ulong, AllaganToolsConnector.Answer>();
            if (allaganToolsReady)
            {
                var ids = new List<ulong> { cid };
                ids.AddRange(read.Retainers.Select(r => r.RetainerId).Where(id => id != 0));
                if (character.FcId != 0) ids.Add(character.FcId);
                answers = await Framework.RunOnFrameworkThread(() => ids.Distinct().ToDictionary(id => id, id => AllaganTools!.Read(id)));
            }
            var unreadable = answers.Values.FirstOrDefault(a => a.Problem != null)?.Problem;
            if (unreadable != null) allaganToolsProblem ??= unreadable;
            // The items Allagan Tools has for one source (empty slots left out), or null when it has never seen it: it
            // then answers with nothing at all, not even empty slots.
            List<FleetWriter.InventoryItem>? SeenItems(ulong sourceId)
                => answers.TryGetValue(sourceId, out var a) && a.Problem == null && a.Items.Count > 0
                    ? a.Items.Where(i => i.Quantity > 0).Select(ToInventoryItem).ToList() : null;

            snapshots.Add(character);

            AddMetric(metrics, "character", cid, "gil", character.Gil);
            AddMetric(metrics, "character", cid, "ceruleum", character.Ceruleum);
            AddMetric(metrics, "character", cid, "repair_kits", character.RepairKits);
            AddMetric(metrics, "character", cid, "retainer_count", character.RetainerCount);
            AddMetric(metrics, "character", cid, "submarine_count", character.SubmarineCount);
            AddMetric(metrics, "character", cid, "num_sub_slots", character.NumSubSlots);

            // Retainer details come from AutoRetainer, so they are written whether or not
            // AllaganTools is available.
            var retainers = read.Retainers;
            if (retainers.Count > 0)
                await WriteIfChanged($"retainers:{cid}", FleetWriter.Fingerprint(retainers),
                    () => FleetWriter.WriteRetainersAsync(conn, cid, retainers), $"retainers for {who}");

            // Items come from AllaganTools per source: the character's own bags and each retainer.
            // AllaganTools answers with nothing at all (not even empty slots) for a source it has
            // never seen, such as a retainer never opened at a bell on this PC; that source keeps its
            // last stored items instead of being cleared, and the log says which retainer to open.
            if (allaganToolsReady && unreadable == null)
            {
                var sources = new List<FleetWriter.InventorySource>
                {
                    new() { Id = cid, Name = who, SeenItems = SeenItems(cid) },
                };
                foreach (var retainer in retainers)
                    sources.Add(new() { Id = retainer.RetainerId, Name = retainer.Name, SeenItems = SeenItems(retainer.RetainerId) });

                var plan = FleetWriter.PlanInventory(cid, sources, retainerListKnown: retainers.Count > 0);
                if (!plan.BagsSeen)
                    problems.Add($"Allagan Tools has not seen {who}'s bags: log in as {character.Name} once.");
                foreach (var unseen in plan.Unseen)
                    problems.Add($"Open retainer {unseen.Name} ({who}) at a summoning bell.");
                if (!plan.BagsSeen)
                    WarnOnce($"bags:{cid}", $"Fleet Companion: Allagan Tools has not seen {who}'s bags on this PC (log in as {who} once with Allagan Tools running); their last stored items are kept.");
                foreach (var unseen in plan.Unseen)
                    WarnOnce($"retainer:{unseen.Id}", $"Fleet Companion: Allagan Tools has not seen retainer {unseen.Name}'s items ({who}); open {unseen.Name} at a summoning bell on this PC. Its last stored items are kept.");

                if (plan.Read.Count > 0)
                {
                    await WriteIfChanged($"inventory:{cid}", FleetWriter.Fingerprint(plan),
                        () => FleetWriter.WriteInventoryAsync(conn, cid, plan), $"inventory for {who}");

                    // When AllaganTools saw each retainer (database version 7), so the app can tell an empty retainer
                    // from one never opened at a bell.
                    var seenRetainers = plan.Read.Where(id => id != cid).ToList();
                    try
                    {
                        if (!warnedNoItemsSeenColumn && !await FleetWriter.MarkRetainersSeenAsync(conn, seenRetainers))
                        {
                            warnedNoItemsSeenColumn = true;
                            Log.Information("Fleet Companion: the database is missing a column the app adds. Open the XIV Fleet Companion app (0.26.0 or newer) once so it can update the database; until then, empty retainers can't be told from unseen ones.");
                        }
                    }
                    catch (DbException ex) when (Db.IsQueryError(ex))
                    {
                        Log.Warning($"Fleet Companion: could not record when {who}'s retainers were seen — {ex.Message}");
                    }

                    // Salvage and supply quantities for the charts, income and supplies, from what is now
                    // stored (fresh items, plus the last stored items of any retainer not seen), so a
                    // retainer AllaganTools missed is never recorded as a drop to zero. inventory_sources
                    // goes up when a source's items are stored for the first time, which the app does not
                    // count as income.
                    try
                    {
                        var totals = await FleetWriter.ReadItemTotalsAsync(conn, cid, SalvageItemIds.Concat(SupplyItemIds).ToArray());
                        foreach (var itemId in SalvageItemIds.Concat(SupplyItemIds))
                            AddMetric(metrics, "character", cid, $"item_qty:{itemId}", totals[itemId]);
                        AddMetric(metrics, "character", cid, "inventory_sources", await FleetWriter.ReadStoredSourceCountAsync(conn, cid));
                    }
                    catch (DbException ex) when (Db.IsQueryError(ex))
                    {
                        Log.Warning($"Fleet Companion: could not read stored salvage counts for {who} — {ex.Message}");
                    }
                }

                // The retainers' market listings (database version 8), for each retainer AllaganTools saw.
                var seenSources = sources.Where(src => src.Id != cid && src.SeenItems != null).ToList();
                if (seenSources.Count > 0 && detailsTablesReady)
                {
                    var listings = seenSources.SelectMany(src => src.SeenItems!
                        .Where(i => i.SortedContainer == RetainerMarketContainer)
                        .Select(i => new DetailsWriter.Listing
                        {
                            RetainerId = src.Id, Slot = i.SortedSlotIndex, ItemId = i.ItemId, Quantity = i.Quantity,
                            Hq = i.Hq, UnitPrice = i.MarketPrice,
                        })).ToList();
                    var seenIds = seenSources.Select(src => src.Id).ToList();
                    await WriteIfChanged($"listings:{cid}", string.Join(",", seenIds.OrderBy(id => id)) + "#" + DetailsWriter.Fingerprint(listings), async () =>
                    {
                        if (!await DetailsWriter.WriteListingsAsync(conn, cid, seenIds, listings)) DetailsTablesMissing();
                    }, $"market listings for {who}");
                }

                // FC chest data comes from the FC's own id. A chest AllaganTools has never seen (not
                // opened on this PC) answers with nothing and is left as stored; a seen chest is
                // written even with zero items, so a chest that was emptied is cleared. Keyed by FC,
                // so characters sharing an FC do not write the same chest twice.
                if (character.FcId != 0 && WritesChest(character.FcId))
                {
                    var chestSeen = SeenItems(character.FcId);
                    // Only asked for when the FC has subs: it holds their ceruleum, repair kits and salvage.
                    if (chestSeen == null)
                    {
                        // Said once per FC, not once per character in it.
                        if (fcsWithSubs.Contains(character.FcId) && chestsReported.Add(character.FcId))
                        {
                            problems.Add($"Open the Free Company chest of {who}'s FC.");
                            WarnOnce($"chest:{character.FcId}", $"Fleet Companion: Allagan Tools has not seen the Free Company chest of {who}'s FC; open the chest on this PC. Its last stored items are kept.");
                        }
                    }
                    else
                    {
                        var chest = chestSeen.Where(i => i.SortedContainer >= 20000 && i.SortedContainer <= 20004).ToList();
                        foreach (var salvageId in SalvageItemIds)
                            AddMetric(metrics, "fc", character.FcId, $"item_qty:{salvageId}",
                                chest.Where(i => i.ItemId == salvageId).Sum(i => (long)i.Quantity));
                        await WriteIfChanged($"fcchest:{character.FcId}", FleetWriter.Fingerprint(chest),
                            () => FleetWriter.WriteFcInventoryAsync(conn, character.FcId, chest), $"FC chest inventory for {who}");
                    }
                }
            }

            var subRecords = read.Subs;

            // Each sub's rank and experience, by workshop slot, so the app can see how fast it ranks up.
            foreach (var sub in subRecords.Where(s => s.Slot != null))
            {
                AddMetric(metrics, "character", cid, $"sub_rank:{sub.Slot}", sub.Level, sub.SubName);
                AddMetric(metrics, "character", cid, $"sub_exp:{sub.Slot}", sub.CurrentExp, sub.SubName);
            }
            await WriteIfChanged($"subs:{cid}", FleetWriter.Fingerprint(subRecords),
                () => FleetWriter.WriteSubmarinesAsync(conn, cid, subRecords), $"submarines for {who}");

            if (fcTrackerHousing.TryGetValue(cid, out var housing))
            {
                // FC Tracker gives 0 points for an FC it hasn't read the points of yet (just after AutoRetainer logs a
                // character in): no history is recorded from it, so the FC keeps its last points instead of dipping to 0
                // for an hour (the stored details keep them too, FleetWriter.WriteHousingAsync).
                if (housing.FcId != 0 && housing.FcPoints != 0)
                {
                    // FC points belong to the FC (labelled with the leader's name) and, when
                    // this character IS the leader, also to this character (labelled with the
                    // FC's name). The leader is matched by name within the same FC.
                    AddMetric(metrics, "fc", housing.FcId, "fc_points", housing.FcPoints,
                        string.IsNullOrWhiteSpace(housing.FcMaster) ? null : housing.FcMaster);

                    if (character.FcId == housing.FcId
                        && string.Equals(character.Name, housing.FcMaster, StringComparison.OrdinalIgnoreCase))
                    {
                        AddMetric(metrics, "character", cid, "fc_points", housing.FcPoints,
                            string.IsNullOrWhiteSpace(housing.FcName) ? null : housing.FcName);
                    }
                }

                await WriteIfChanged($"housing:{cid}", FleetWriter.Fingerprint(housing),
                    () => FleetWriter.WriteHousingAsync(conn, cid, housing), $"housing for {who}");
            }
            else if (character.FcId == 0 && charactersWithoutFc.Contains(cid))
            {
                // FCTracker and AutoRetainer both say this character is in no Free Company (it
                // left): its old FC and house details go.
                await WriteIfChanged($"housing:{cid}", "no free company",
                    () => FleetWriter.RemoveHousingAsync(conn, new[] { cid }), $"old Free Company details for {who}");
            }
        }

        if (allaganToolsProblem != null)
        {
            problems.Add("Allagan Tools didn't answer the way this version expects, so bags, retainers' items and FC chests keep their last stored contents. Update XIV Fleet Companion (and Allagan Tools).");
            WarnOnce("allagantools-shape", $"Fleet Companion: Allagan Tools' answer couldn't be read ({allaganToolsProblem}); bags, retainers and FC chests keep their stored items.");
        }
        else lock (warned) warned.Remove("allagantools-shape");

        // Every character's current row, in one statement. The table comes from
        // database version 4; until the database has it, characters are not saved (one
        // warning per plugin session).
        var synced = 0;
        string? charactersNotSaved = null;
        try
        {
            synced = await FleetWriter.WriteCurrentCharactersAsync(conn, snapshots);

            // With every character's Free Company now current, chests of FCs none of them is in go.
            var removedSlots = await FleetWriter.RemoveOrphanFcChestsAsync(conn);
            if (removedSlots > 0)
                Log.Information($"Fleet Companion: removed {removedSlots} chest slots of Free Companies no tracked character is in.");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            charactersNotSaved = "the database isn't set up yet: open the XIV Fleet Companion app connected to it once";
            if (!warnedNoCurrentTable)
                Log.Warning("Fleet Companion: the database isn't set up yet. Open the XIV Fleet Companion app (0.26.0 or newer) and connect it to this database once; it sets everything up. Characters are not saved until then.");
            warnedNoCurrentTable = true;
        }
        catch (DbException ex) when (Db.IsQueryError(ex))
        {
            charactersNotSaved = $"the characters ({ex.Message})";
            Log.Warning($"Fleet Companion: failed to write current character rows — {ex.Message}");
        }

        // A database error here (other than the database not having version 8 yet) is logged, and the rest of the sync
        // (the history for Trends, the last sync time) still saves.
        if (detailsTablesReady)
        {
            try
            {
                await WriteDetailsAsync(conn, characters, leftOutCount, allaganToolsReady,
                    fcTrackerRunning ?? (fcTrackerHousing.Count > 0 || File.Exists(Configuration.FCTrackerConfigPath)), subTrackerRunning, problems);
            }
            catch (DbException ex) when (Db.IsQueryError(ex))
            {
                Log.Warning($"Fleet Companion: failed to write this PC's status, voyage loot or venture rewards — {ex.Message}");
            }
        }

        var metricPoints = metrics.Select(kv => new MetricWriter.MetricPoint
        {
            SubjectType = kv.Key.Type,
            SubjectId = kv.Key.Id,
            Metric = kv.Key.Metric,
            Value = kv.Value.Value,
            Label = kv.Value.Label
        }).ToList();

        var metricResult = await MetricWriter.WriteMetricsAsync(conn, metricPoints);
        if (!metricResult.StartsWith("Success"))
            Log.Warning($"Fleet Companion: failed to write metric history — {metricResult}");

        // Trends' old hourly repeats, a week of history at a time, at most once an hour (HistoryThinning). Never stops a sync.
        // With it, once per database: FC points recorded as 0 by mistake before 2.7.5 (FcPointsCleanup).
        if (DateTime.UtcNow - historyThinnedAt >= TimeSpan.FromHours(1))
        {
            historyThinnedAt = DateTime.UtcNow;
            if (!fcPointsCleaned)
            {
                try
                {
                    var zeros = await FcPointsCleanup.RunOnceAsync(conn, Db.Now());
                    fcPointsCleaned = true;
                    if (zeros > 0) Log.Information($"Fleet Companion: took {zeros} FC points recorded as 0 by mistake out of Trends.");
                }
                catch (Exception ex)
                {
                    Log.Warning($"Fleet Companion: taking the false FC points zeros out of Trends didn't finish ({ex.Message}); tried again later.");
                }
            }
            try
            {
                var removed = await HistoryThinning.StepAsync(conn, Db.Now());
                if (removed > 0) Log.Information($"Fleet Companion: removed {removed} old unchanged Trends values (every change is kept).");
            }
            catch (Exception ex)
            {
                Log.Warning($"Fleet Companion: tidying Trends' old history didn't finish ({ex.Message}); tried again later.");
            }
        }

        // What didn't save this time, for the main window (the log has each error): it's tried again next sync.
        var notSaved = new List<string>();
        if (charactersNotSaved != null) notSaved.Add(charactersNotSaved);
        if (failed > 0) notSaved.Add($"{failed} of the characters' retainers, bags, subs or other details");
        if (!metricResult.StartsWith("Success")) notSaved.Add("the history for Trends");
        SyncWarning = notSaved.Count == 0 ? null
            : $"Some of this sync couldn't be saved: {string.Join("; ", notSaved)}. It's tried again at the next sync (the Dalamud log, /xllog, has the details).";

        // Another game on this PC with the same Account Label would share this one's setup (MainWindow says so).
        SameLabelAsAnotherGame = GamesOnThisPc.NoteAndCheck(Path.Combine(Path.GetDirectoryName(FileDatabase.DefaultPath)!, GamesOnThisPc.FileName),
            PluginInterface.ConfigDirectory.FullName, Configuration.AccountLabel, DateTime.UtcNow);

        // "Last sync" means the characters were written, or there were none here to write (every one synced by another
        // game, which this sync still recorded).
        if (charactersNotSaved == null)
        {
            Configuration.LastSyncTimestamp = DateTime.Now;
            SaveConfiguration();
        }

        var leftOutText = leftOutCount > 0 ? $" ({leftOutCount} left out in settings)" : "";
        if (SyncedElsewhere > 0) leftOutText += $" ({SyncedElsewhere} synced by another game)";
        Log.Information($"Fleet Companion: synced {synced}/{registeredCount - leftOutCount - SyncedElsewhere} characters{leftOutText}; {written} changed entries written, {unchanged} unchanged skipped, {failed} failed.");
    }

    // A warning about something only the player can fix (open a retainer at a bell) is logged once per
    // plugin session, not every sync.
    private readonly HashSet<string> warned = new();
    private void WarnOnce(string key, string message)
    {
        lock (warned)
        {
            if (!warned.Add(key)) return;
        }
        Log.Warning(message);
    }

    // A high-quality stack is stored as the game numbers it, its item id + 1,000,000 (Allagan Tools gives the plain id and
    // an HQ flag), so every page can say "(HQ)": the views, Where Is It? and the Shopping List already read it that way.
    internal static FleetWriter.InventoryItem ToInventoryItem(AllaganToolsConnector.ParsedItem item) => new()
    {
        RetainerId = item.RetainerId,
        SortedContainer = item.SortedContainer,
        SortedSlotIndex = item.SortedSlotIndex,
        ItemId = FleetWriter.StoredItemId(item.ItemId, item.Hq),
        Quantity = item.Quantity,
        GearSetIds = item.GearSetIds,
        MarketPrice = item.MarketPrice,
        Hq = item.Hq,
    };

    // AllaganTools' container for the items a retainer has up for sale.
    private const uint RetainerMarketContainer = 12002;

    // The database version 8 tables (PCs, voyage loot, venture rewards, market listings). Until the database has them, they
    // are skipped after one log line; asked again every 30 minutes in case the app has added them since.
    private bool detailsTablesReady = true;
    private DateTime detailsTablesAskAgainAt = DateTime.MinValue;

    private bool loggedDetailsTablesMissing = false;

    // After 30 minutes, the database version 8 tables are tried again.
    private void AskAgainForDetailsTables()
    {
        if (!detailsTablesReady && DateTime.UtcNow >= detailsTablesAskAgainAt) detailsTablesReady = true;
    }

    private void DetailsTablesMissing()
    {
        if (!loggedDetailsTablesMissing)
            Log.Information("Fleet Companion: the database is missing tables the app adds. Open the XIV Fleet Companion app (0.26.0 or newer) once so it can update the database; until then, PCs, loot per voyage, venture income and market listings aren't saved.");
        loggedDetailsTablesMissing = true;
        detailsTablesReady = false;
        detailsTablesAskAgainAt = DateTime.UtcNow.AddMinutes(30);
    }

    // Whether another plugin is loaded in this game, from Dalamud's list of installed plugins, matched by its
    // internal or shown name (spaces and case ignored). Null when Dalamud could not be asked. Called on the
    // game's thread.
    internal static bool? IsPluginLoaded(string name)
    {
        static bool Same(string? a, string b) => string.Equals((a ?? "").Replace(" ", ""), b, StringComparison.OrdinalIgnoreCase);
        try
        {
            return PluginInterface.InstalledPlugins.Any(p => p.IsLoaded && (Same(p.InternalName, name) || Same(p.Name, name)));
        }
        catch (Exception ex)
        {
            Log.Debug($"Fleet Companion: could not list the loaded plugins — {ex.Message}");
            return null;
        }
    }

    // The other plugins' config folders sit next to this plugin's own.
    // SubmarineTracker's saved loot file on this PC (null when its folder can't be worked out).
    internal static string? SubmarineTrackerFile()
    {
        var folder = OtherPluginFolder("SubmarineTracker");
        return folder == null ? null : Path.Combine(folder, SubmarineTrackerReader.FileName);
    }

    private static string? OtherPluginFolder(string name)
    {
        var root = Directory.GetParent(PluginInterface.ConfigDirectory.FullName)?.FullName;
        return root == null ? null : Path.Combine(root, name);
    }

    // The database connection for a sync, or null when there's nothing to sync to: no saved connection, the
    // database is being moved to another PC (tried again in a minute), or it moved somewhere this PC can't
    // reach yet (tried again at the next sync). A move to an address this PC can reach is followed by
    // PostgresWriter.OpenConnectionAsync itself.
    private async Task<DbConnection?> OpenDatabaseAsync()
    {
        try
        {
            var conn = await OpenFleetAsync();
            if (conn == null) NotSynced(Configuration.FleetStore == FleetStoreChoice.NotChosen ? SyncFailure.NotChosen : SyncFailure.NoCredential);
            return conn;
        }
        catch (FileDatabase.RefusedException ex)
        {
            NotSynced(ex.Message);
            return null;
        }
        catch (DatabaseMove.WaitException ex)
        {
            NotSynced(ex.Message, logAsWarning: false);
            // The schedule is only touched on the game's thread.
            await Framework.RunOnFrameworkThread(() => schedule.RetryAfter(DateTime.UtcNow, TimeSpan.FromMinutes(1)));
            return null;
        }
        catch (DatabaseMove.UnreachableException ex)
        {
            NotSynced(ex.Message);
            return null;
        }
    }

    // ---- Which way this PC goes (store.json beside the fleet file, shared by every game on it) ----

    private DateTime choiceCheckedAt = DateTime.MinValue;

    /// <summary>
    /// Follows what another game on this PC chose or moved to (FleetMove's store.json), looked at every 15 seconds at
    /// most. A setup from before any game wrote it keeps its own choice.
    /// </summary>
    public void FollowPcChoice(bool now = false)
    {
        if (!now && DateTime.UtcNow - choiceCheckedAt < TimeSpan.FromSeconds(15)) return;
        choiceCheckedAt = DateTime.UtcNow;
        var choice = FleetMove.ReadChoice(FleetMove.ChoicePath(FileDatabase.DefaultPath));
        if (choice == null || moving) return;
        if (choice.Store == Configuration.FleetStore && (choice.Store != FleetStoreChoice.SharedDatabase || choice.UseRemote == Configuration.UseRemoteConnection))
            return;
        var was = Configuration.FleetStore;
        Configuration.FleetStore = choice.Store;
        if (choice.Store == FleetStoreChoice.SharedDatabase) Configuration.UseRemoteConnection = choice.UseRemote;
        SaveConfiguration();
        if (was != FleetStoreChoice.NotChosen)
            Log.Information($"Fleet Companion: another game on this PC ({choice.ChangedBy}) moved the fleet {(choice.Store == FleetStoreChoice.ThisPc ? "to this PC's fleet file" : "to the shared database")}; this game follows.");
    }

    /// <summary>Saves this game's choice for every game on this PC (they follow it at their next read or sync).</summary>
    public static void SaveChoiceForPc(Configuration configuration)
    {
        if (configuration.FleetStore == FleetStoreChoice.NotChosen) return;
        try
        {
            FleetMove.WriteChoice(FleetMove.ChoicePath(FileDatabase.DefaultPath),
                new FleetMove.PcChoice(configuration.FleetStore, configuration.UseRemoteConnection, $"plugin {VersionText} ({configuration.AccountLabel})", DateTime.UtcNow));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Fleet Companion: couldn't note where the fleet lives for the other games on this PC: {ex.Message}");
        }
    }

    // ---- Moving the fleet (FleetMove) ----

    private volatile bool moving;

    // Set when the plugin is being unloaded: a sync stops at its next step (Dispose).
    private volatile bool stopping;
    public bool Moving => moving;
    /// <summary>What the move is doing, or how it ended (null: none yet); MoveFailed when it didn't move.</summary>
    public string? MoveStatus { get; private set; }
    public bool MoveFailed { get; private set; }

    /// <summary>
    /// Moves the fleet: from the fleet file into the shared database (its saved connection), or from the shared database
    /// into this PC's fleet file. Syncing waits meanwhile; on success this game, then every game on the PC, uses the new
    /// place. On any problem nothing changes.
    /// </summary>
    public void MoveFleet(bool toShared, bool trial = false)
    {
        if (moving) return;
        moving = true;
        MoveFailed = false;
        MoveWasTrial = trial;
        MoveStatus = "Waiting for the sync that's running to finish...";
        Task.Run(async () =>
        {
            string? trialFolder = null;
            try
            {
                await WaitForSyncAsync(s => MoveStatus = s);
                var files = FileDatabase.Files.Embedded();
                var by = $"plugin {VersionText}";
                await using var pg = await PostgresWriter.OpenConnectionAsync(Configuration.UseRemoteConnection)
                                     ?? throw new FleetMove.RefusedException("Enter the shared database's details above and save them first.");
                FleetMove.Result result;
                if (toShared)
                {
                    await using var file = await FileDatabase.OpenAsync(FileDatabase.DefaultPath);
                    var target = new Npgsql.NpgsqlConnectionStringBuilder(pg.ConnectionString);
                    result = await FleetMove.FileToSharedAsync(file, pg, files, DatabaseUpkeep.Files.Embedded(), by,
                        $"the shared database {target.Database} at {target.Host}:{target.Port}, {DateTime.Now:g}", s => MoveStatus = s, trial);
                }
                else if (trial)
                {
                    // A trial copies into a scratch file, after the same check the move makes on this PC's fleet file.
                    if (File.Exists(FileDatabase.DefaultPath))
                    {
                        await using var existing = await FileDatabase.OpenAsync(FileDatabase.DefaultPath);
                        if (await FleetMove.WhyNotIntoFile(existing, FileDatabase.DefaultPath) is { } why) throw new FleetMove.RefusedException(why);
                    }
                    trialFolder = Path.Combine(Path.GetTempPath(), $"xiv-fleet-trial-{Guid.NewGuid():N}");
                    var scratch = Path.Combine(trialFolder, FileDatabase.FileName);
                    await using var file = await FileDatabase.OpenAsync(scratch, Array.Empty<string>());
                    result = await FleetMove.SharedToFileAsync(pg, file, scratch, files, by, s => MoveStatus = s, trial: true, pgFiles: DatabaseUpkeep.Files.Embedded());
                }
                else
                {
                    await using var file = await FileDatabase.OpenAsync(FileDatabase.DefaultPath);
                    result = await FleetMove.SharedToFileAsync(pg, file, FileDatabase.DefaultPath, files, by, s => MoveStatus = s, pgFiles: DatabaseUpkeep.Files.Embedded());
                }
                if (trial)
                {
                    MoveStatus = result.Text;
                    Log.Information($"Fleet Companion: {MoveStatus}");
                    return;
                }
                Configuration.FleetStore = toShared ? FleetStoreChoice.SharedDatabase : FleetStoreChoice.ThisPc;
                changes.ForgetAll();
                Configuration.Enabled = true;
                SaveConfiguration();
                SaveChoiceForPc(Configuration);
                MoveStatus = $"{result.Text} Your fleet is now {(toShared ? "in the shared database" : "on this PC")}; the other games on this PC follow at their next sync.";
                Log.Information($"Fleet Companion: {MoveStatus}");
                Fleet.ReadIfDue(everything: true);
            }
            catch (Exception ex)
            {
                MoveFailed = true;
                var what = trial ? "The trial run found a problem, so the move wouldn't work yet" : "The move didn't work, so nothing changed";
                MoveStatus = ex is FleetMove.RefusedException or FileDatabase.RefusedException
                    ? (trial ? $"{what}: {ex.Message}" : ex.Message)
                    : $"{what}: {SyncFailure.Describe(ex)}";
                Log.Warning($"Fleet Companion: {(trial ? "trial " : "")}move {(toShared ? "to the shared database" : "to this PC")}: {ex.Message}");
            }
            finally
            {
                if (trialFolder != null)
                {
                    System.Data.SQLite.SQLiteConnection.ClearAllPools();
                    try { Directory.Delete(trialFolder, true); } catch (IOException) { }
                }
                moving = false;
            }
        });
    }

    // ---- The fleet file's Check now and Restore (Status page) ----

    /// <summary>What Check now or a restore did (null: nothing yet); FileActionFailed when it didn't work.</summary>
    public string? FileActionStatus { get; private set; }
    public bool FileActionFailed { get; private set; }

    /// <summary>Checks the fleet file for damage now, as the weekly check does.</summary>
    public void CheckFileNow() => RunFileAction("Checking the fleet file...", async conn => (await Keeper.CheckFileAsync(conn)).Text);

    /// <summary>Puts a backup back (FileDatabase.RestoreAsync), while the other games keep running; syncing waits meanwhile.</summary>
    public void RestoreBackup(string backupPath) => RunFileAction("Restoring...", async conn =>
    {
        var text = await FileDatabase.RestoreAsync(conn, FileDatabase.DefaultPath, backupPath, FileDatabase.Files.Embedded(), DateTime.Now,
            damaged: Keeper.Health is { Ok: false });
        Keeper.NoteHealth(await FileDatabase.LastHealthAsync(conn));
        changes.ForgetAll();
        Log.Information($"Fleet Companion: {text}");
        Fleet.ReadIfDue(everything: true);
        return text;
    });

    // Called once `moving` is set: waits for a sync that's already running to finish, however long it takes (a big
    // fleet's hourly rewrite over a slow connection can take minutes), so nothing is copied or restored while it's
    // still writing. No new sync starts meanwhile (OnFrameworkUpdate, RunSyncAsync).
    private async Task WaitForSyncAsync(Action<string> status)
    {
        var started = DateTime.UtcNow;
        while (syncInProgress)
        {
            if (DateTime.UtcNow - started > TimeSpan.FromSeconds(30))
                status("Still waiting for the sync that's running to finish (a big fleet can take a few minutes)...");
            await Task.Delay(500);
        }
    }

    private void RunFileAction(string doing, Func<DbConnection, Task<string>> action)
    {
        if (moving) return;
        moving = true;
        FileActionFailed = false;
        FileActionStatus = doing;
        Task.Run(async () =>
        {
            try
            {
                await WaitForSyncAsync(s => FileActionStatus = s);
                await using var conn = await FileDatabase.OpenAsync(FileDatabase.DefaultPath);
                FileActionStatus = await action(conn);
                FileActionFailed = Keeper.Health is { Ok: false };
            }
            catch (Exception ex)
            {
                FileActionFailed = true;
                FileActionStatus = ex is FileDatabase.RefusedException ? ex.Message
                    : $"That didn't work, so nothing changed: {SyncFailure.Describe(ex)} If the file is too damaged to restore this way, close every game, delete {FileDatabase.FileName}-wal and {FileDatabase.FileName}-shm next to it (if they're there), and copy the backup over {FileDatabase.FileName}.";
                Log.Warning($"Fleet Companion: {ex.Message}");
            }
            finally
            {
                moving = false;
            }
        });
    }

    /// <summary>Whether the last move was a trial run.</summary>
    public bool MoveWasTrial { get; private set; }

    /// <summary>True when the fleet is kept in the one file on this PC (Just this PC).</summary>
    public bool OnThisPc => Configuration.FleetStore == FleetStoreChoice.ThisPc;

    /// <summary>Uses a database this PC just made or moved to (Set up this PC, New database, Move the database to this
    /// PC): saved as this PC's connection (local or remote by where it is), and the fleet on the shared database.</summary>
    public void UseConnection(Setup.DatabaseAdmin.Connection c)
    {
        var remote = !XIVFleetCompanion.Setup.WindowsSetup.IsThisPc(c.Host, XIVFleetCompanion.Setup.WindowsSetup.Addresses());
        PostgresCredentialStore.Save(remote, c.Host, c.Port, c.Database, c.User, c.Password);
        Configuration.UseRemoteConnection = remote;
        Configuration.FleetStore = FleetStoreChoice.SharedDatabase;
        SaveConfiguration();
        SaveChoiceForPc(Configuration);
    }

    /// <summary>Forgets this PC's saved database connections (Remove everything).</summary>
    public void ForgetConnection()
    {
        PostgresCredentialStore.Delete(false);
        PostgresCredentialStore.Delete(true);
        SaveConfiguration();
    }

    /// <summary>
    /// Where the fleet is, or null when nothing is set up: the fleet file (Just this PC), else the shared database's
    /// connection (no saved connection: null).
    /// </summary>
    public string? FleetLocation()
    {
        FollowPcChoice();
        return FleetLocationNow();
    }

    private string? FleetLocationNow() => Configuration.FleetStore switch
    {
        FleetStoreChoice.ThisPc => FileDatabase.DefaultPath,
        FleetStoreChoice.SharedDatabase => PostgresWriter.BuildConnectionString(Configuration.UseRemoteConnection).connectionString,
        _ => null,
    };

    /// <summary>
    /// The fleet's database, open, or null when nothing is set up: the fleet file (made when it isn't there yet), else the
    /// shared database (following it when the app moved it to another PC).
    /// </summary>
    public async Task<DbConnection?> OpenFleetAsync()
    {
        FollowPcChoice();
        if (Configuration.FleetStore == FleetStoreChoice.ThisPc) return await FileDatabase.OpenAsync(FileDatabase.DefaultPath);
        if (Configuration.FleetStore == FleetStoreChoice.SharedDatabase) return await PostgresWriter.OpenConnectionAsync(Configuration.UseRemoteConnection);
        return null;
    }

    /// <summary>Why the last sync didn't get through (shown in the main window), or null when it did.</summary>
    public string? SyncProblem { get; private set; }

    // Saves the settings on the game's thread, where the settings pages change them: saved from a sync or a move in the
    // background, Dalamud's copy of them could catch a list half-changed ("collection was modified").
    private void SaveConfiguration()
    {
        if (Framework.IsInFrameworkUpdateThread) Configuration.Save();
        else _ = Framework.RunOnFrameworkThread(Configuration.Save);
    }

    /// <summary>At the last sync: another game on this PC syncs with the same Account Label (blank included).</summary>
    public bool SameLabelAsAnotherGame { get; private set; }

    /// <summary>The last sync got through but some of it couldn't be saved (in plain words), or null.</summary>
    public string? SyncWarning { get; private set; }
    public DateTime SyncProblemAt { get; private set; }

    // The problem last written to the log, so one that repeats every sync is logged once, until syncing works again.
    private string? loggedProblem;

    // A sync didn't get through. bug: an unexpected error, logged in full every time.
    private void NotSynced(string why, Exception? bug = null, bool logAsWarning = true)
    {
        SyncProblem = why;
        SyncProblemAt = DateTime.Now;
        if (bug != null)
        {
            Log.Error($"Fleet Companion sync failed: {bug}");
            return;
        }
        if (why == loggedProblem) return;
        loggedProblem = why;
        if (logAsWarning) Log.Warning($"Fleet Companion: {why}");
        else Log.Information($"Fleet Companion: {why}");
    }

    // The database answered: whatever stopped syncing before is over.
    private void SyncingAgain()
    {
        SyncProblem = null;
        if (loggedProblem == null) return;
        loggedProblem = null;
        Log.Information("Fleet Companion: syncing works again.");
    }

    // Syncs in a row that found AutoRetainer not running.
    private int autoRetainerMissedSyncs = 0;

    // Nothing can be synced without AutoRetainer, but the app's PCs tab is told this PC's AutoRetainer is
    // not running (database version 8). Only from the second sync in a row, so AutoRetainer still loading as the game
    // starts is not reported.
    private async Task ReportAutoRetainerNotRunningAsync()
    {
        if (++autoRetainerMissedSyncs < 2) return;
        NotSynced("AutoRetainer is not running, so nothing can be synced until it is.");
        AskAgainForDetailsTables();
        if (!detailsTablesReady) return;
        await using var conn = await OpenDatabaseAsync();
        if (conn == null) return;
        if (!await DetailsWriter.WriteAutoRetainerNotRunningAsync(conn, Environment.MachineName, Configuration.AccountLabel ?? "", VersionText))
            DetailsTablesMissing();
    }

    // AutoRetainer's statistics files already read, by when they last changed, so unchanged ones are not
    // read again.
    private readonly Dictionary<string, DateTime> ventureFilesRead = new();

    // This PC's status, voyage loot from SubmarineTracker and venture rewards from AutoRetainer (database version 8).
    // fcTrackerFound: FCTracker is loaded in this game (or, when that cannot be told, its file was found);
    // subTrackerRunning: SubmarineTracker is loaded (null: cannot be told, its file decides).
    private async Task WriteDetailsAsync(DbConnection conn, List<CharacterRead> characters, int leftOut,
        bool allaganToolsReady, bool fcTrackerFound, bool? subTrackerRunning, List<string> problems)
    {
        var cids = characters.Select(c => c.Snapshot.Cid).ToList();
        var fcIds = characters.Select(c => c.Snapshot.FcId).Where(f => f != 0).Distinct().ToList();

        // Voyage loot, newer than what is stored.
        var stPath = SubmarineTrackerFile();
        var stFound = stPath != null && File.Exists(stPath);
        var stRunning = subTrackerRunning ?? stFound;
        if (stFound && fcIds.Count > 0)
        {
            var newest = await DetailsWriter.ReadNewestVoyagesAsync(conn, fcIds);
            if (newest == null) { DetailsTablesMissing(); return; }
            // Any problem with Submarine Tracker's own file (it's SQLite too, so not told apart from the fleet's by
            // its kind) leaves out only the loot: this PC's status and the venture rewards are still saved.
            List<DetailsWriter.LootRow>? loot = null;
            try
            {
                loot = SubmarineTrackerReader.ReadLoot(stPath!, newest, fcIds);
                lock (warned) warned.Remove("submarinetracker");
            }
            catch (Exception ex)
            {
                WarnOnce("submarinetracker", $"Fleet Companion: could not read Submarine Tracker's loot ({stPath}) — {ex.Message}");
                problems.Add("Submarine Tracker's file couldn't be read, so new voyages' loot is not recorded. Updating Submarine Tracker or restarting the game may fix it.");
            }
            if (loot != null)
            {
                if (!await DetailsWriter.WriteVoyageLootAsync(conn, loot)) { DetailsTablesMissing(); return; }
                if (loot.Count > 0) Log.Information($"Fleet Companion: stored {loot.Count} voyage sectors from SubmarineTracker.");
            }
        }
        // Sub part condition read in the workshop since the last sync, for the characters synced here.
        var partReadings = partConditions.Take();
        if (partReadings.Count > 0)
        {
            var fcOf = characters.GroupBy(c => c.Snapshot.Cid).ToDictionary(g => g.Key, g => g.First().Snapshot.FcId);
            var partRows = PartCondition.ToWrite(partReadings, fcOf);
            bool partsWritten;
            try { partsWritten = await DetailsWriter.WritePartConditionAsync(conn, partRows); }
            catch { partConditions.PutBack(partReadings); throw; }
            // A database without update 17 yet keeps them waiting; the app adds it when it next connects.
            if (!partsWritten) partConditions.PutBack(partReadings);
            else
            {
                if (partRows.Count > 0) Log.Information($"Fleet Companion: stored {partRows.Count} sub part condition reading(s).");
                // Those whose character or Free Company isn't known yet wait for a later sync.
                partConditions.PutBack(PartCondition.Waiting(partReadings, fcOf));
            }
        }
        // The sectors each FC has unlocked and explored, read in the workshop since the last sync.
        var sectorReadings = subSectors.Take();
        if (sectorReadings.Count > 0)
        {
            var fcOf = characters.GroupBy(c => c.Snapshot.Cid).ToDictionary(g => g.Key, g => g.First().Snapshot.FcId);
            var sectorRows = SubSectors.ToWrite(sectorReadings, fcOf);
            bool sectorsWritten;
            try { sectorsWritten = await DetailsWriter.WriteSubSectorsAsync(conn, sectorRows); }
            catch { subSectors.PutBack(sectorReadings); throw; }
            // A database without update 18 yet keeps them waiting; the app or this plugin adds it when it next connects.
            if (!sectorsWritten) subSectors.PutBack(sectorReadings);
            else
            {
                if (sectorRows.Count > 0) Log.Information($"Fleet Companion: stored the sub sectors of {sectorRows.Count} Free Company(ies).");
                // Those whose character or Free Company isn't known yet wait for a later sync.
                subSectors.PutBack(SubSectors.Waiting(sectorReadings, fcOf));
            }
        }

        // Voyages already in its file are still read while it is not running; new ones are not recorded.
        if (!stRunning && characters.Any(c => c.Snapshot.SubmarineCount > 0))
            problems.Add(stFound
                ? "Submarine Tracker is not running: new voyages' loot is not recorded."
                : "Submarine Tracker was not found: loot per voyage is not recorded.");

        // Venture rewards, from the statistics files of the characters synced here.
        var arFolder = OtherPluginFolder("AutoRetainer");
        var statFiles = arFolder != null && Directory.Exists(arFolder)
            ? Directory.GetFiles(arFolder, VentureStatsReader.Pattern) : Array.Empty<string>();
        var wanted = new HashSet<ulong>(cids);
        var changedFiles = new List<(string Path, ulong Cid, string Retainer, DateTime Changed)>();
        foreach (var path in statFiles)
        {
            if (VentureStatsReader.ParseFileName(Path.GetFileName(path)) is not { } parsed || !wanted.Contains(parsed.Cid)) continue;
            var changed = File.GetLastWriteTimeUtc(path);
            if (ventureFilesRead.TryGetValue(path, out var read) && read == changed) continue;
            changedFiles.Add((path, parsed.Cid, parsed.Retainer, changed));
        }
        if (changedFiles.Count > 0)
        {
            var newest = await DetailsWriter.ReadNewestVenturesAsync(conn, cids);
            if (newest == null) { DetailsTablesMissing(); return; }
            foreach (var file in changedFiles)
            {
                try
                {
                    var rows = VentureStatsReader.ReadFile(file.Path, file.Cid, file.Retainer,
                        name => newest.TryGetValue((file.Cid, name), out var s) ? s : 0);
                    if (!await DetailsWriter.WriteVenturesAsync(conn, rows)) { DetailsTablesMissing(); return; }
                    ventureFilesRead[file.Path] = file.Changed;
                }
                catch (Exception ex) when (!Db.IsQueryError(ex))
                {
                    WarnOnce($"ventures:{file.Path}", $"Fleet Companion: could not read AutoRetainer's venture statistics ({file.Path}) — {ex.Message}");
                }
            }
        }

        // FCTracker is optional (only Free Company house details): its column on the app's PCs tab says
        // whether it was found, without listing it as a problem.
        var status = new DetailsWriter.PcStatus
        {
            PcName = Environment.MachineName,
            AccountLabel = Configuration.AccountLabel ?? "",
            PluginVersion = VersionText,
            AutoRetainerReady = true,
            AllaganToolsReady = allaganToolsReady,
            FcTrackerFound = fcTrackerFound,
            SubmarineTrackerFound = stRunning,
            VentureStatsFound = statFiles.Length > 0,
            CharactersSynced = characters.Count,
            CharactersLeftOut = leftOut,
            Problems = problems,
        };
        if (!await DetailsWriter.WritePcStatusAsync(conn, status)) { DetailsTablesMissing(); return; }
        await DetailsWriter.WriteCharactersElsewhereAsync(conn, status.PcName, status.AccountLabel, SyncedElsewhere);
    }
}
