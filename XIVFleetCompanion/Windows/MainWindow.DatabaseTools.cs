using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using XIVFleetCompanion.Setup;

namespace XIVFleetCompanion.Windows;

// Settings → Database and Setup Help, as the app's: Set up this PC (PostgreSQL, Tailscale, letting
// other PCs connect, the database), a new database, moving the database to this PC, letting other PCs connect, the
// leftovers a move leaves, what another PC needs, and removing everything. Each long job lists its steps as it goes.
public partial class MainWindow
{
    private readonly List<JobStep> toolSteps = new();
    private string toolJob = "";
    private bool toolBusy;
    private string? toolResult;
    private bool toolOk;
    private (bool Postgres, bool Tailscale)? detected;
    private bool detecting;
    private (bool SignedIn, string? Address, string State)? tailscale;

    // Set up this PC.
    private string setupRole = "dbhost";
    private bool setupSameNetwork;
    private string setupMaster = "";
    private string setupDatabase = "fleet";
    private string setupUser = "fleet_app";
    private string setupAppPassword = "";
    private int setupPort = 5432;

    // Move, leftovers, new database.
    private string adminPassword = "";
    private int localPort = 5432;
    private string moveAddress = "";
    private bool moveInstall;
    private (bool Ok, string? Error, List<string> Blocking, List<string> Notes, int ServerVersion)? moveChecked;
    private List<DatabaseAdmin.Leftover>? leftovers;
    private bool postgresRemovable;
    private string newDatabase = "fleet";
    private string newUser = "fleet_app";
    private string newPassword = "";
    private string newRepeat = "";
    private string newAdminUser = "postgres";

    // Remove everything.
    private bool removeBackup = true;
    private string removeBackupFolder = "";
    private bool removeTailscale;
    private string moveRepeat = "";
    private DatabaseAdmin.Leftover? leftoverToRemove;
    private bool removePostgresAsked;
    private int connectChoice;
    private string removeConfirm = "";
    private DatabaseAdmin.RemovalPlan? removalPlan;
    // The plan is worked out on its own (not as a tool job, which would wipe another job's steps and result), once per
    // opening or "Check again"; why it couldn't be, if it couldn't.
    private bool removalPlanning;
    private string? removalPlanError;
    private readonly FileDialogManager toolDialog = new();

    // The saved login (Windows Credential Manager) and this PC's addresses (its network adapters): read at most every 3
    // seconds while Settings is open, not every frame (as the Status page does), and again after each tool job.
    private readonly Every<DatabaseAdmin.Connection?> savedConnectionNow = new(TimeSpan.FromSeconds(3));
    private readonly Every<List<WindowsSetup.Address>> addressesNow = new(TimeSpan.FromSeconds(3));

    private DatabaseAdmin.Connection? SavedConnection() => savedConnectionNow.Get(() =>
        PostgresCredentialStore.Load(plugin.Configuration.UseRemoteConnection) is { } c ? new DatabaseAdmin.Connection(c.Host, c.Port, c.Database, c.Username, c.Password) : null);
    private List<WindowsSetup.Address> Addresses() => addressesNow.Get(WindowsSetup.Addresses);

    private void StartTool(string job, Func<Task<(bool Ok, string? Message)>> work)
    {
        if (toolBusy) return;
        toolBusy = true;
        toolJob = job;
        toolResult = null;
        toolSteps.Clear();
        Task.Run(async () =>
        {
            try
            {
                var (ok, message) = await work();
                toolOk = ok;
                toolResult = message;
            }
            catch (Exception e)
            {
                toolOk = false;
                toolResult = e.Message;
            }
            finally
            {
                toolBusy = false;
                detected = null;
                savedConnectionNow.Forget();
                addressesNow.Forget();
            }
        });
    }

    // The steps of the job running (or last run) under its own section.
    private void ToolProgress(string job)
    {
        if (toolJob != job) return;
        foreach (var s in toolSteps.ToList())
        {
            var (mark, color) = s.State switch
            {
                "done" => ("✓", Green), "failed" => ("✗", Red), "working" => ("…", Palette.Dim), _ => ("·", Palette.Dim),
            };
            Colored(color, mark);
            ImGui.SameLine();
            Ui.Wrapped(s.Detail.Length > 0 ? $"{s.Label}: {s.Detail}" : s.Label);
        }
        if (toolBusy && toolSteps.Count == 0) Colored(Dim, "Working...");
        if (!toolBusy && toolResult != null)
            using (ImRaii.PushColor(ImGuiCol.Text, toolOk ? Green : Amber)) Ui.Wrapped(toolResult);
    }

    private static string Password(string label, ref string value, float width)
    {
        ImGui.SetNextItemWidth(width);
        ImGui.InputText(label, ref value, 100, ImGuiInputTextFlags.Password);
        return value;
    }

    // Whether PostgreSQL and Tailscale are on this PC: looked for once, and again after each tool job.
    private (bool Pg, bool Ts) DetectHere()
    {
        if (detected == null && !detecting)
        {
            detecting = true;
            Task.Run(async () =>
            {
                try
                {
                    detected = await WindowsSetup.Detect();
                    if (WindowsSetup.TailscaleHere)
                        tailscale = WindowsSetup.TailscaleStatus((await PgBackups.Run(WindowsSetup.TailscaleExe, new[] { "status", "--json" })).Stdout);
                }
                finally { detecting = false; }
            });
        }
        return detected ?? (false, false);
    }

    private void ThisPcLine(bool pgHere, bool tsHere)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, Palette.Dim))
            Ui.Wrapped($"This PC: PostgreSQL {(pgHere ? "installed" : "not installed")}, Tailscale {(tsHere ? tailscale is { SignedIn: true } t ? $"signed in ({t.Address})" : "installed, not signed in" : "not installed")}.");
    }

    // Whether the saved connection works right now (it has synced, with no problem since): the New database section then
    // starts folded away, and Move, Connections in Use and Speed Check show, as the app's.
    private bool ConnectionWorks => SavedConnection() != null && plugin.Configuration.LastSyncTimestamp != null && plugin.SyncProblem == null;

    private bool setupFormOpen, newDatabaseOpen, moveOpen, removeOpen;

    // Settings → Setup Help → Set up this PC: the form under the button.
    private void DrawSetupThisPcForm()
    {
        if (!OperatingSystem.IsWindows()) { Colored(Dim, "Only on Windows."); return; }
        var (pgHere, tsHere) = DetectHere();
        var scale = ImGuiHelpers.GlobalScale;
        ThisPcLine(pgHere, tsHere);
        using var disabled = ImRaii.Disabled(toolBusy);
        // One PC needs no database (the fleet file): said here instead of offering a database for one PC.
        using (ImRaii.PushColor(ImGuiCol.Text, Palette.Dim))
            Ui.Wrapped("Playing on one PC? You don't need a database: Move your fleet (Settings → Database) moves it into one file on this PC.");
        foreach (var r in WindowsSetup.Roles)
        {
            if (ImGui.RadioButton($"{r.Label}##role{r.Key}", setupRole == r.Key)) setupRole = r.Key;
            Colored(Dim, $"    {r.Detail}");
        }
        Ui.Checkbox("Every PC is on one home network (no Tailscale needed)", ref setupSameNetwork);
        var plan = WindowsSetup.SetupPlan(setupRole, setupSameNetwork, pgHere, tsHere)!;
        if (plan.CreateDatabase)
        {
            Password(pgHere ? "PostgreSQL's master password (chosen when it was installed)##setupMaster" : "Choose PostgreSQL's master password##setupMaster", ref setupMaster, 220 * scale);
            ImGui.SetNextItemWidth(160 * scale); ImGui.InputText("Database name##setupDb", ref setupDatabase, 63);
            ImGui.SetNextItemWidth(160 * scale); ImGui.InputText("Its login##setupUser", ref setupUser, 63);
            Password("Its password##setupAppPassword", ref setupAppPassword, 220 * scale);
            ImGui.SameLine();
            if (ImGui.SmallButton("Suggest one##setupSuggest")) setupAppPassword = WindowsSetup.SuggestPassword();
            ImGui.SetNextItemWidth(100 * scale); Ui.InputInt("Port##setupPort", ref setupPort, 0);
        }
        Colored(Dim, "Steps: " + string.Join("; ", SetupRuns.SetupSteps(plan).Select(s => s.Label).DefaultIfEmpty("nothing to install here")) +
                     (plan.AskConnection ? ". Then enter the database PC's details in Settings → Database." : "."));
        if (ImGui.Button("Set up this PC##setupRun"))
        {
            var input = new SetupRuns.SetupInput(setupRole, setupSameNetwork, setupMaster, setupDatabase.Trim(), setupUser.Trim(), setupAppPassword, setupPort);
            StartTool("setup", async () =>
            {
                var r = await SetupRuns.RunSetup(input, new SetupRuns.Deps(), toolSteps, () => { }, c => { plugin.UseConnection(c); settings.LoadSavedCredential(); });
                return (r.Ok, r.Ok ? "This PC is set up." + (plan.Tailscale ? " Sign in to Tailscale below on every PC, with the same account." : "") : r.Error);
            });
        }
        if (tsHere && tailscale is not { SignedIn: true })
        {
            ImGui.SameLine();
            if (ImGui.Button("Sign in to Tailscale"))
                StartTool("setup", async () =>
                {
                    var r = await WindowsSetup.TailscaleSignIn(setupRole == "dbhost", url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }));
                    return (r.Ok, r.Ok ? "Finish signing in in your browser." : r.Error);
                });
        }
        ToolProgress("setup");
    }

    // Settings → Database → New database on this PC, as the app's: while the saved connection works, only a button to open it.
    private void DrawNewDatabase()
    {
        if (!OperatingSystem.IsWindows() || plugin.Configuration.FleetStore != FleetStoreChoice.SharedDatabase) return;
        Heading("New database on this PC");
        if (ConnectionWorks && !newDatabaseOpen)
        {
            Note("The connection above works, so you don't need this. It's only for starting a brand-new database on this PC.");
            if (ImGui.Button("Make a new database instead")) newDatabaseOpen = true;
            return;
        }
        using var disabled = ImRaii.Disabled(toolBusy);
        Note("For the PC that has PostgreSQL installed and no fleet database yet. This makes the database and its own login, then connects " +
             "to it instead of anything entered in the database settings. You need PostgreSQL's master password (for its \"postgres\" login), " +
             "chosen when PostgreSQL was installed; it's only used for this and isn't saved.");
        TextField("PostgreSQL login", "newAdminUser", ref newAdminUser, 110);
        ImGui.SameLine(0, 16 * ImGuiHelpers.GlobalScale);
        TextField("PostgreSQL's master password", "newMaster", ref adminPassword, 200, true);
        ImGui.SameLine(0, 16 * ImGuiHelpers.GlobalScale);
        PortField("newPort", ref localPort);
        TextField("Database name", "newDb", ref newDatabase, 120);
        ImGui.SameLine(0, 16 * ImGuiHelpers.GlobalScale);
        TextField("Its login", "newUser", ref newUser, 120);
        TextField("Its password", "newPassword", ref newPassword, 200, true);
        ImGui.SameLine(0, 16 * ImGuiHelpers.GlobalScale);
        TextField("Again", "newRepeat", ref newRepeat, 200, true);
        ImGui.SameLine();
        if (ImGui.Button("Suggest one##newSuggest")) newPassword = newRepeat = WindowsSetup.SuggestPassword();
        Note("Its password is what you'll type on your other PCs, in the app and in the plugin, so pick one you can find again (at least 8 characters).");
        if (ImGui.Button("Create database"))
        {
            if (newPassword != newRepeat) { toolJob = "new"; toolOk = false; toolResult = "The two passwords don't match."; }
            else
            {
                var (db, user, pw, admin, master, port) = (newDatabase.Trim(), newUser.Trim(), newPassword, newAdminUser.Trim(), adminPassword, localPort);
                StartTool("new", async () =>
                {
                    if (DatabaseAdmin.PortProblem(port) is { } badPort) return (false, badPort);
                    await using var conn = await DatabaseAdmin.Open("localhost", port, "postgres", admin, master, 5);
                    if (await DatabaseAdmin.CreateDatabase(conn, db, user, pw) is { } why) return (false, why);
                    plugin.UseConnection(new DatabaseAdmin.Connection("localhost", port, db, user, pw));
                    settings.LoadSavedCredential();
                    adminPassword = newPassword = newRepeat = "";
                    return (true, $"Created \"{db}\". This PC now uses it, and the plugin sets up its tables at the next sync.");
                });
            }
        }
        ToolProgress("new");
    }

    // A labelled box, the label before it (as the app's "Label [box]").
    private static void TextField(string label, string id, ref string value, float width, bool password = false)
    {
        ImGui.AlignTextToFramePadding();
        Ui.Text(label);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(width * ImGuiHelpers.GlobalScale);
        ImGui.InputText($"##{id}", ref value, 100, password ? ImGuiInputTextFlags.Password : ImGuiInputTextFlags.None);
    }

    private static void PortField(string id, ref int port)
    {
        ImGui.AlignTextToFramePadding();
        Ui.Text("Port");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(70 * ImGuiHelpers.GlobalScale);
        Ui.InputInt($"##{id}", ref port, 0);
    }

    // Settings → Database → Move the database to this PC.
    private void DrawMoveDatabase()
    {
        if (!OperatingSystem.IsWindows() || plugin.Configuration.FleetStore != FleetStoreChoice.SharedDatabase || !ConnectionWorks) return;
        var saved = SavedConnection();
        if (saved == null || WindowsSetup.IsThisPc(saved.Host, Addresses())) return;
        Heading("Move the database to this PC");
        // Folded away until asked for, since it's rare (as the app's).
        if (!moveOpen)
        {
            Note("For when the database should live on this PC instead of the one it's on now, for example a new PC replacing it. Your other PCs switch over by themselves.");
            if (ImGui.Button("Move the database here...")) { moveOpen = true; moveChecked = null; }
            return;
        }
        var (pgHere, _) = DetectHere();
        var scale = ImGuiHelpers.GlobalScale;
        using var disabled = ImRaii.Disabled(toolBusy);
        Ui.Wrapped($"This copies the database {saved.Database} from {saved.Host} to this PC. Then every app and plugin switches to this PC by itself, at its next refresh or sync, " +
                   $"with the same username and password. The database on {saved.Host} is left as it is, so if anything goes wrong, nothing is lost.");
        if (moveChecked == null && !toolBusy)
        {
            moveChecked = (false, "Checking the database and your PCs...", new List<string>(), new List<string>(), 0);
            StartTool("move", async () =>
            {
                moveChecked = await DatabaseAdmin.CheckOld(saved, new DatabaseAdmin.MoveDeps { IsThisPc = h => WindowsSetup.IsThisPc(h, Addresses()) });
                return (moveChecked.Value.Ok, moveChecked.Value.Ok ? "Everything's ready to move." : moveChecked.Value.Error);
            });
        }
        var (ts, home) = WindowsSetup.PcAddresses(Addresses());
        var choices = (WindowsSetup.IsTailscaleAddress(saved.Host) || home.Count == 0 ? ts.Concat(home) : home.Concat(ts)).ToList();
        if (moveAddress.Length == 0 && choices.Count > 0) moveAddress = choices[0];
        ImGui.SetNextItemWidth(200 * scale);
        ImGui.AlignTextToFramePadding();
        Ui.Text("Your other PCs reach this one at");
        ImGui.SameLine();
        using (var combo = Ui.Combo("##moveAddress", moveAddress.Length > 0 ? moveAddress : "—"))
            if (combo)
                foreach (var a in choices)
                    if (Ui.Selectable($"{a} ({(WindowsSetup.IsTailscaleAddress(a) ? "Tailscale" : "home network")})", a == moveAddress)) moveAddress = a;
        if (choices.Count == 0) Colored(Amber, "This PC has no Tailscale or home network address. Set up Tailscale first (Setup Help → Set up this PC).");
        // PostgreSQL isn't here: it's downloaded and installed, with a master password chosen now (as the app).
        moveInstall = !pgHere;
        if (moveInstall)
        {
            Note($"PostgreSQL isn't on this PC yet, so {WindowsSetup.Postgres.Name} (about 350 MB) is downloaded and installed. Choose a master password for it. " +
                 "Keep it somewhere safe: it's only needed for jobs like this one, and isn't saved.");
            Password("Master password##moveMaster", ref adminPassword, 220 * scale);
            Password("Again##moveRepeat", ref moveRepeat, 220 * scale);
            ImGui.SameLine();
            if (ImGui.SmallButton("Suggest one##moveSuggest")) adminPassword = moveRepeat = WindowsSetup.SuggestPassword();
        }
        else
        {
            Password("PostgreSQL's master password on this PC##moveMaster", ref adminPassword, 220 * scale);
            ImGui.SetNextItemWidth(100 * scale); Ui.InputInt("Port##movePort", ref localPort, 0);
            Colored(Dim, "Chosen when PostgreSQL was installed here. Only used for this.");
        }
        if (moveChecked is { Ok: false } && !toolBusy && ImGui.Button("Check again##moveRecheck")) moveChecked = null;
        var moveReady = moveChecked is { Ok: true } && moveAddress.Length > 0 && adminPassword.Length > 0 && (!moveInstall || moveRepeat.Length > 0);
        using (ImRaii.Disabled(!moveReady))
        {
        if (ImGui.Button(toolBusy && toolJob == "move" ? "Moving..." : "Move the database here"))
        {
            if (moveInstall && adminPassword != moveRepeat) { toolJob = "move"; toolOk = false; toolResult = "The two master passwords don't match."; }
            else
            {
            var (address, port, master, install) = (moveAddress, localPort, adminPassword, moveInstall);
            StartTool("move", async () =>
            {
                if (DatabaseAdmin.PortProblem(port) is { } badPort) return (false, badPort);
                var deps = new DatabaseAdmin.MoveDeps
                {
                    IsThisPc = h => WindowsSetup.IsThisPc(h, Addresses()),
                    FindTools = () => PgBackups.FindTools(plugin.Backups.Load().Settings.PgBin, SharedBackups.ToolsDir),
                    DownloadPostgres = p => WindowsSetup.DownloadOnce(WindowsSetup.Postgres, WindowsSetup.DownloadFolder, p),
                    RecordInstalled = p => WindowsSetup.RecordInstalled(SharedBackups.Folder, p, false),
                };
                toolSteps.AddRange(DatabaseAdmin.MoveSteps(install));
                var r = await DatabaseAdmin.MoveToThisPc(saved, address, port, "postgres", master, install, deps, toolSteps, () => { },
                    c => { plugin.UseConnection(c); settings.LoadSavedCredential(); });
                if (r.Ok) moveRepeat = "";
                return (r.Ok, r.Ok ? $"Moved. This PC now uses the database here. Your other PCs switch to {r.To} by themselves at their next refresh or sync; the PCs page shows which have. " +
                                     $"Turn on daily backups here (Backups of the shared database), and turn them off on {saved.Host}, since this PC has the data now. " +
                                     $"The old database stays on {saved.Host}, unused. Once every PC has switched, you can remove it there: Settings → Database → Leftovers from moving the database." : r.Error);
            });
            }
        }
        }
        Colored(Dim, toolBusy && toolJob == "move"
            ? "This takes a few minutes, longer for a big database. Keep the game open. The plugins pause while the copy is made and catch up afterwards."
            : "The plugins pause on their own while the copy is made, but close the app on your other PCs first: a change made in it during the move isn't copied.");
        if (moveChecked is { } mc && toolJob == "move" && !toolBusy)
        {
            foreach (var b in mc.Blocking) using (ImRaii.PushColor(ImGuiCol.Text, Amber)) Ui.Wrapped(b);
            foreach (var n in mc.Notes) Colored(Dim, n);
        }
        ToolProgress("move");
    }

    // Settings → Setup Help → Connect another PC → Let other PCs connect (on the database PC): whether other PCs can connect
    // (tried on this PC's own address), and the button that sets it up, with Windows' permission.
    private (string Address, bool? Ok) reachCheck = ("", null);
    private bool reachChecking;

    private void CheckReach(string address, DatabaseAdmin.Connection saved)
    {
        if (reachChecking) return;
        reachChecking = true;
        reachCheck = (address, null);
        Task.Run(async () =>
        {
            try
            {
                await using var c = await DatabaseAdmin.Open(address, saved.Port, saved.Database, saved.User, saved.Password, 5);
                reachCheck = (address, true);
            }
            catch
            {
                reachCheck = (address, false);
            }
            finally { reachChecking = false; }
        });
    }

    private void DrawLetOtherPcsConnect(string address, DatabaseAdmin.Connection saved)
    {
        SubHeading("Let other PCs connect");
        if (reachCheck.Address != address && !reachChecking) CheckReach(address, saved);
        Ui.Text(reachCheck.Ok switch
        {
            null => "Checking whether other PCs can connect...",
            true => $"Other PCs can connect: this PC answers on {reachCheck.Address}.",
            false => $"Other PCs can't connect yet (tried {reachCheck.Address}).",
        });
        Note("This sets PostgreSQL on this PC to let in your Tailscale PCs and this home network (always with the password), opens Windows Firewall " +
             "for it, and restarts PostgreSQL, which takes a few seconds. Windows asks for permission first. Copies of PostgreSQL's two settings files are kept next to them.");
        if (!OperatingSystem.IsWindows())
        {
            using (ImRaii.Disabled()) ImGui.Button("Let other PCs connect");
            ImGui.SameLine();
            Ui.Text("Only on Windows.");
            return;
        }
        var ranges = WindowsSetup.RangesToAllow(Addresses());
        using (ImRaii.Disabled(toolBusy))
        {
            if (ImGui.Button(toolBusy && toolJob == "connect" ? "Working..." : "Let other PCs connect"))
            {
                var port = saved.Port;
                StartTool("connect", async () =>
                {
                    if (DatabaseAdmin.PortProblem(port) is { } badPort) return (false, badPort);
                    var r = await WindowsSetup.RunElevated(new[] { new WindowsSetup.Step("openConnections", Port: port, Ranges: ranges) }, false, _ => { });
                    reachCheck = ("", null);
                    if (r.Results is not { Count: > 0 } results) return (false, r.Error);
                    return (results[0].Ok, results[0].Ok ? $"Done. {(results[0].Changed.Count > 0 ? string.Join(". ", results[0].Changed) + "." : "Everything was already set up.")}" : results[0].Message);
                });
            }
        }
        ToolProgress("connect");
    }

    // A heading inside a section (the app's smaller headings).
    private static void SubHeading(string text)
    {
        ImGui.Spacing();
        Ui.Text(text);
    }

    // Settings → Database → Leftovers from moving the database.
    private void DrawLeftovers()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (pgHere, _) = DetectHere();
        if (!pgHere) return;
        var saved = SavedConnection();
        Heading("Leftovers from moving the database");
        using var disabled = ImRaii.Disabled(toolBusy);
        // As the app's Leftovers from moving the database.
        Note("Moving the database leaves a copy behind: the one on the PC it moved away from, and on the PC it moved to, a database that was already " +
                   "there under the same name (kept as \"..._before_move_...\"). Neither is used. Type PostgreSQL's master password on this PC to look for them. " +
                   "The database in use is never listed.");
        TextField("Master password", "leftMaster", ref adminPassword, 200, true);
        ImGui.SameLine(0, 16 * ImGuiHelpers.GlobalScale);
        PortField("leftPort", ref localPort);
        ImGui.SameLine(0, 16 * ImGuiHelpers.GlobalScale);
        var current = saved != null && WindowsSetup.IsThisPc(saved.Host, Addresses()) ? saved.Database : null;
        Func<string, Task<Npgsql.NpgsqlConnection>> connectTo = name => DatabaseAdmin.Open("localhost", localPort, name, "postgres", adminPassword, 5);
        using (ImRaii.Disabled(adminPassword.Length == 0))
        if (ImGui.Button("Look for leftovers"))
        {
            var (port, master) = (localPort, adminPassword);
            StartTool("leftovers", async () =>
            {
                if (DatabaseAdmin.PortProblem(port) is { } badPort) return (false, badPort);
                await using var admin = await DatabaseAdmin.Open("localhost", port, "postgres", "postgres", master, 5);
                var (found, others) = await DatabaseAdmin.FindLeftovers(admin, connectTo, current);
                leftovers = found;
                postgresRemovable = DatabaseAdmin.PostgresRemovable(others, WindowsSetup.ReadInstalled(SharedBackups.Folder), port, current);
                return (true, found.Count == 0 ? "Nothing left over from a move on this PC." : "");
            });
        }
        foreach (var l in leftovers ?? new List<DatabaseAdmin.Leftover>())
        {
            Ui.Text($"{l.Name} ({Math.Max(1, Math.Round(l.Bytes / 1048576.0)):0} MB): {(l.Kind == "kept" ? "the copy that was here when the database moved here" : $"left here when the database moved to {l.MovedTo}")}");
            ImGui.SameLine();
            if (ImGui.SmallButton($"Remove##left{l.Name}")) leftoverToRemove = l;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Remove this unused copy");
        }
        if (postgresRemovable && leftovers is { Count: 0 })
        {
            Ui.Wrapped("Only leftovers are in PostgreSQL on this PC, and it was installed for XIV Fleet Companion, so PostgreSQL itself can go too. The plugin stays.");
            if (ImGui.Button("Remove PostgreSQL from this PC")) removePostgresAsked = true;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Uninstall PostgreSQL and its databases");
        }
        // Removing asks first, as the app's.
        if (leftoverToRemove != null) ImGui.OpenPopup("removeLeftover");
        using (var popup = ImRaii.Popup("removeLeftover"))
        {
            var open = (bool)popup;
            if (open && leftoverToRemove is { } l)
            {
                Ui.Wrapped($"This deletes the unused copy \"{l.Name}\" from this PC's PostgreSQL. It can't be undone.");
                Ui.Wrapped("The database in use isn't touched.");
                if (l.Kind == "moved-away")
                    Ui.Wrapped("A PC that was off during the move finds the new address through this copy. Remove it only once every PC" +
                               (l.Pcs is { Count: > 0 } pcs ? $" that used it ({string.Join(", ", pcs)})" : "") + " has synced since the move: the PCs page shows when each last did.");
                if (ImGui.Button("Remove##leftoverYes"))
                {
                    var (port, master, name) = (localPort, adminPassword, l.Name);
                    StartTool("leftovers", async () =>
                    {
                        await using var admin = await DatabaseAdmin.Open("localhost", port, "postgres", "postgres", master, 5);
                        var why = await DatabaseAdmin.RemoveLeftover(admin, name, connectTo, current);
                        leftovers = leftovers?.Where(x => x.Name != name).ToList();
                        return (why == null, why ?? $"Removed \"{name}\".");
                    });
                    leftoverToRemove = null;
                    ImGui.CloseCurrentPopup();
                }
                ImGui.SameLine();
                if (ImGui.Button("Cancel##leftoverNo")) { leftoverToRemove = null; ImGui.CloseCurrentPopup(); }
            }
            else if (!open) leftoverToRemove = null;
        }
        if (removePostgresAsked) ImGui.OpenPopup("removeLeftoverPostgres");
        using (var popup = ImRaii.Popup("removeLeftoverPostgres"))
        {
            if (popup)
            {
                Ui.Wrapped("This uninstalls PostgreSQL from this PC, with the leftover copies in it. Windows asks for permission.");
                Ui.Wrapped("The plugin stays, and keeps using the database on your other PC.");
                if (ImGui.Button("Remove##postgresYes"))
                {
                    var port = localPort;
                    StartTool("leftovers", async () =>
                    {
                        var r = await WindowsSetup.RunElevated(new[] { new WindowsSetup.Step("removePostgres", Port: port) }, false, _ => { });
                        if (r.Results is not { Count: > 0 } results) return (false, r.Error);
                        if (results[0].Ok) WindowsSetup.ForgetInstalled(SharedBackups.Folder, true, false);
                        return (results[0].Ok, results[0].Ok ? "PostgreSQL is removed from this PC. The plugin stays, and keeps using the database on your other PC." : results[0].Message);
                    });
                    removePostgresAsked = false;
                    ImGui.CloseCurrentPopup();
                }
                ImGui.SameLine();
                if (ImGui.Button("Cancel##postgresNo")) { removePostgresAsked = false; ImGui.CloseCurrentPopup(); }
            }
            else removePostgresAsked = false;
        }
        ToolProgress("leftovers");
    }

    // Settings → Setup Help → Connect another PC, as the app's.
    private void DrawConnectAnotherPc()
    {
        var saved = SavedConnection();
        if (plugin.Configuration.FleetStore == FleetStoreChoice.ThisPc)
        {
            Ui.Wrapped("Your fleet is in one file on this PC (Just this PC), so there's no database for other PCs to connect to. To share it, use Move your fleet (Settings → Database).");
            return;
        }
        if (saved == null)
        {
            Ui.Wrapped("This PC isn't connected to a database yet. Enter its details in the Database tab first; this page then shows what to type on your other PCs.");
            return;
        }
        var addresses = Addresses();
        var (ts, home) = WindowsSetup.PcAddresses(addresses);
        var local = WindowsSetup.IsThisPc(saved.Host, addresses);
        var choices = local ? ts.Select(a => (a, "Tailscale")).Concat(home.Select(a => (a, "home network"))).ToList() : new List<(string, string)> { (saved.Host, "same as this PC") };
        Ui.Wrapped("On each other PC, type these into the app (Settings → Database) and into the plugin (/xivfleet, then its settings). Every PC uses the same details.");
        if (local && choices.Count == 0)
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Wrapped("The database is on this PC, but this PC has no address other PCs can use yet. Install Tailscale (see the Tailscale page), or connect this PC to your home network, then come back here.");
        if (local && choices.Count > 0)
            Note("The database is on this PC." + (choices.Count > 1 ? " Pick the address that suits the other PC: Tailscale works from anywhere, a home network address only from the same house." : ""));
        if (connectChoice >= choices.Count) connectChoice = 0;
        var address = choices.Count > 0 ? choices[connectChoice].Item1 : "";
        using (var table = ImRaii.Table("##connectDetails", 2, ImGuiTableFlags.SizingFixedFit))
        {
            if (table)
            {
                void Row(string label, System.Action value)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.AlignTextToFramePadding();
                    Ui.Text(label);
                    ImGui.TableNextColumn();
                    value();
                }
                Row("Address", () =>
                {
                    if (choices.Count > 1)
                    {
                        ImGui.SetNextItemWidth(240 * ImGuiHelpers.GlobalScale);
                        using var combo = Ui.Combo("##connectAddress", $"{choices[connectChoice].Item1} ({choices[connectChoice].Item2})");
                        if (combo)
                            for (var i = 0; i < choices.Count; i++)
                                if (Ui.Selectable($"{choices[i].Item1} ({choices[i].Item2})", i == connectChoice)) connectChoice = i;
                    }
                    else Ui.Text(address.Length > 0 ? address : "-");
                });
                Row("Port", () => Ui.Text($"{saved.Port}"));
                Row("Database", () => Ui.Text(saved.Database));
                Row("Username", () => Ui.Text(saved.User));
                Row("Password", () => Ui.Text("the same one you use on this PC (never shown here)"));
            }
        }
        if (ImGui.Button("Copy these details"))
            ImGui.SetClipboardText(string.Join("\n", $"Address: {(address.Length > 0 ? address : "(see Setup Help on the database PC)")}", $"Port: {saved.Port}",
                $"Database: {saved.Database}", $"Username: {saved.User}", "Password: the same one as on the database PC"));
        Note("Not connecting? On the other PC, type these into Settings → Database and click Test Database Connection (it tries them before saving): it says what's wrong.");
        if (local && choices.Count > 0) DrawLetOtherPcsConnect(choices[0].Item1, saved);
    }

    // Settings → Setup Help → Found a problem?, as the app's: where to report it, and what to include.
    private void DrawFoundAProblem()
    {
        var (pgHere, tsHere) = OperatingSystem.IsWindows() ? DetectHere() : (false, false);
        var saved = SavedConnection();
        Ui.Wrapped("If something isn't working, or looks wrong, report it on the app's GitHub page. It's for the app and the plugin alike, and you'll need a free GitHub account.");
        if (ImGui.Button("Report a problem"))
            Process.Start(new ProcessStartInfo("https://github.com/CrownedPandaXIV/XIVFleetCompanion-App/issues/new/choose") { UseShellExecute = true });
        var details = string.Join("\n", new[]
        {
            $"Plugin {Plugin.VersionText} on {Environment.OSVersion}",
            $"Fleet data: {plugin.Configuration.FleetStore}",
            $"Database: {(saved == null ? "none saved" : $"{saved.Host}:{saved.Port}/{saved.Database} as {saved.User}")}",
            $"PostgreSQL here: {pgHere}, Tailscale here: {tsHere}",
            // The time is this PC's own (local), so it's given with its offset from UTC, not labelled UTC.
            $"Last sync: {(plugin.Configuration.LastSyncTimestamp is DateTime last ? LocalWithOffset(last) : "never")}",
            $"Sync problem: {plugin.SyncProblem ?? "none"}", $"Sync warning: {plugin.SyncWarning ?? "none"}",
            $"Database version: {plugin.Keeper.StatusText}",
        });
        SubHeading("What to include");
        Ui.Bullet("What you did, what you expected, and what happened instead.");
        Ui.Bullet("This plugin's details (they never have passwords in them):");
        ImGui.Indent();
        Colored(Dim, details);
        if (ImGui.Button(problemCopied ? "Copied" : "Copy")) { ImGui.SetClipboardText(details); problemCopied = true; }
        ImGui.Unindent();
        Ui.Bullet("The app's version, if you use it: in the app, Settings → Setup Help → Found a problem?.");
        Ui.Bullet("For something about the plugin or the game: type /xivfleet check in the game, click Copy results and paste them in.");
        Ui.Bullet("The plugin's log: type /xllog in the game. It says what the plugin did and any errors.");
    }

    private bool problemCopied;

    // Settings → Setup Help → Remove everything from this PC.
    private void DrawRemoveEverything()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (pgHere, tsHere) = DetectHere();
        var scale = ImGuiHelpers.GlobalScale;
        var saved = SavedConnection();
        var fileOnly = plugin.Configuration.FleetStore == FleetStoreChoice.ThisPc;
        toolDialog.Draw();
        SubHeading("Remove everything from this PC");
        // Folded behind a button, as the app's.
        if (!removeOpen)
        {
            Note("For when you're done with XIV Fleet Companion on this PC. Removing the plugin in the game's plugin list removes only the plugin, and keeps " +
                 "your database, PostgreSQL and Tailscale; this removes the rest too.");
            if (ImGui.Button("Remove everything...")) { removeOpen = true; removalPlan = null; removalPlanError = null; }
            return;
        }
        using var disabled = ImRaii.Disabled(toolBusy);
        if (removalPlan == null && !removalPlanning && removalPlanError == null)
        {
            var c = saved;
            removalPlanning = true;
            Task.Run(async () =>
            {
                try
                {
                    var addresses = Addresses();
                    var installed = WindowsSetup.ReadInstalled(SharedBackups.Folder);
                    var dbHere = c != null && WindowsSetup.IsThisPc(c.Host, addresses);
                    var (pg, tsh) = await WindowsSetup.Detect();
                    removalPlan = DatabaseAdmin.Plan(new DatabaseAdmin.RemovalFacts(installed, c, dbHere, pg, tsh, new List<string>(), null));
                }
                catch (Exception e)
                {
                    removalPlanError = e.Message;
                }
                finally
                {
                    removalPlanning = false;
                }
            });
        }
        if (removalPlanning) Colored(Dim, "Checking this PC...");
        if (removalPlanError != null)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Amber)) Ui.Wrapped($"Couldn't check this PC: {removalPlanError}");
            if (ImGui.SmallButton("Check again##removePlanAgain")) removalPlanError = null;
        }
        // Once everything is removed, only the result shows (the list of what it removes no longer applies).
        var removedAll = toolJob == "remove" && !toolBusy && toolOk && toolResult != null;
        if (removalPlan is { } plan && !removedAll)
        {
            Ui.Text("This removes:");
            foreach (var r in plan.Removes) Ui.Bullet(r);
            if (plan.CanRemoveTailscale) Ui.Checkbox("Also remove Tailscale (it was installed for this; leave it if you use it for anything else)", ref removeTailscale);
            Ui.Text("It leaves:");
            foreach (var k in plan.Keeps) Ui.Bullet(k);
            if (plan.OtherPcsLoseDatabase)
                using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                    Ui.Wrapped("Your other PCs use this database too. After this, they'll have nothing to connect to, and their history is gone with it.");
            if (plan.OfferBackup)
            {
                Ui.Checkbox("Make a final backup first, to", ref removeBackup);
                ImGui.SameLine();
                ImGui.SetNextItemWidth(260 * scale);
                ImGui.InputText("##removeFolder", ref removeBackupFolder, 260);
                ImGui.SameLine();
                if (ImGui.SmallButton("Choose...##removeFolderPick")) toolDialog.OpenFolderDialog("Folder for the final backup", (ok, path) => { if (ok) removeBackupFolder = path; });
            }
            if (plan.NeedsMasterPassword)
            {
                TextField("PostgreSQL's master password", "removeMaster", ref adminPassword, 200, true);
                ImGui.SameLine();
                Colored(Dim, "Chosen when PostgreSQL was installed. Only used for this.");
            }
            ImGui.AlignTextToFramePadding();
            Ui.Text($"Type {DatabaseAdmin.ConfirmWord} to confirm");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(90 * scale);
            ImGui.InputText("##removeConfirm", ref removeConfirm, 10);
            ImGui.SameLine();
            using (ImRaii.Disabled(removeConfirm.Trim() != DatabaseAdmin.ConfirmWord))
            using (ImRaii.PushColor(ImGuiCol.Button, Red with { W = 0.6f }))
            {
                if (ImGui.Button(toolBusy && toolJob == "remove" ? "Removing..." : "Remove everything"))
                {
                    var input = new SetupRuns.RemoveInput(removeBackup, removeBackupFolder, removeTailscale, adminPassword, removeConfirm);
                    StartTool("remove", async () =>
                    {
                        var b = plugin.Backups;
                        var r = await SetupRuns.RemoveEverything(input, plan, new SetupRuns.Deps(), toolSteps, () => { },
                            async folder =>
                            {
                                var (tools, error) = await PgBackups.FindTools(b.Load().Settings.PgBin, SharedBackups.ToolsDir);
                                var login = saved == null ? null : new PgLogin(saved.Host, saved.Port, saved.Database, saved.User, saved.Password);
                                if (tools == null || login == null) return (false, error ?? "No database connection.");
                                var made = await PgBackups.BackupNow(tools, login, PgBackups.Settings.Defaults with { Folder = folder, Keep = int.MaxValue }, DateTime.Now);
                                return (made.Ok, made.Ok ? $"Saved as {made.File}" : made.Message);
                            },
                            async () =>
                            {
                                var q = await PgBackups.Run("schtasks.exe", new[] { "/Query", "/TN", SharedBackups.AppTaskName });
                                if (!q.Ok) return (true, null);
                                var d = await PgBackups.Run("schtasks.exe", new[] { "/Delete", "/TN", SharedBackups.AppTaskName, "/F" });
                                return d.Ok ? (true, null) : (false, $"Windows could not remove the scheduled task: {(d.Stderr + d.Stdout).Trim()}");
                            },
                            () =>
                            {
                                plugin.ForgetConnection();
                                var s = b.Load().Settings;
                                b.Save(s with { Enabled = false });
                            });
                        return (r.Ok, r.Ok ? "Everything is removed. Remove the plugin in the game's plugin list if you're done with it." : r.Error);
                    });
                }
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel##removeCancel")) { removeOpen = false; removeConfirm = ""; adminPassword = ""; }
        }
        ToolProgress("remove");
        // After a run that didn't finish, what's left on this PC can be looked at again.
        if (toolJob == "remove" && !toolBusy && !toolOk && toolResult != null && ImGui.SmallButton("Check this PC again##removeRecheck"))
        {
            removalPlan = null;
            toolResult = null;
        }
    }

    // "2026-11-21 14:05:00 UTC+01:00": a local time as it is, with how far it is from UTC.
    private static string LocalWithOffset(DateTime local)
    {
        var offset = TimeZoneInfo.Local.GetUtcOffset(local);
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        return local.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
            + $" UTC{sign}{Math.Abs(offset.Hours):00}:{Math.Abs(offset.Minutes):00}";
    }
}
