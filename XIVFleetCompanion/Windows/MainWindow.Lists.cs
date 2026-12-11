using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace XIVFleetCompanion.Windows;

// 2.x, the rest of the tabs: the Roster, Retainers, PCs, Free Companies and Inventory pages, from the database's views
// (FleetReader). Each reads every minute while it's shown, in the app's order (the Roster's for characters), and has
// the app's table controls (FleetTable: sorting, Reset Sorting, Columns, Group by account). The Roster order, gear targets
// and removing a PC can be changed here too (MainWindow.Edits.cs); removing a character stays in the app.
public partial class MainWindow
{
    private string rosterFilter = "";
    private string retainersFilter = "";
    private string fcsFilter = "";

    private FleetTable<RosterRow>? rosterTable;
    private FleetTable<(RetainerRow R, string Job, string Venture, double? Ilvl, string? Check, List<FleetReader.GearSlot> Slots)>? retainersTable;
    private FleetTable<PcRow>? pcsTable;
    private FleetTable<FcRow>? fcsTable;

    // Word by word (as the app): every word typed is somewhere in these values, in any order.
    private static bool Matches(string filter, params string?[] values) =>
        FleetOrder.MatchesWords(string.Join("\n", values.Where(v => v != null)), filter);

    private void FilterBox(ref string filter, string id)
    {
        ImGui.SameLine();
        ImGui.SetNextItemWidth(180 * ImGuiHelpers.GlobalScale);
        ImGui.InputText($"Filter##filter{id}", ref filter, 64);
    }

    private static string Number(long? value) => value.HasValue ? value.Value.ToString("N0", CultureInfo.CurrentCulture) : "—";

    // --- The tables' look: names first with the world softer, numbers on the right, and colours that mean something
    // (green when fine, amber getting low, red well below a warning). ---

    private void CharacterCell(string name, string world)
    {
        Ui.Text(name.Length > 0 ? name : "—");
        if (world.Length == 0) return;
        ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
        Colored(Dim, world);
    }

    private static void RightNumber(long? value, Vector4? color = null) => TableCells.Right(Number(value), color);

    // Gil in gold, large amounts as "5.86M" (the full amount on hover).
    private void GilCell(long? gil)
    {
        if (gil is long g && Math.Abs(g) >= 1_000_000)
        {
            TableCells.Right((g / 1_000_000.0).ToString("0.00", CultureInfo.CurrentCulture) + "M", Palette.Gil);
            Hover($"{Number(g)} gil");
        }
        else if (gil == null) Colored(Dim, "—");
        else RightNumber(gil, Palette.Gil);
    }

    // A supply against its warning: red under half of it, amber under it, green at or above it. Dim when it doesn't
    // count (no subs built, or no longer synced), as the app's warnings leave those out.
    private Vector4? SupplyColor(int? have, double warning, bool counted)
    {
        if (!counted || have == null) return Dim;
        if (warning <= 0) return Green;
        if (have.Value < warning / 2) return Red;
        if (have.Value < warning) return Amber;
        return Green;
    }

    private static void Hover(string text)
    {
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(text);
    }

    // ---- Roster ----

    private FleetTable<RosterRow> RosterTable => rosterTable ??= new FleetTable<RosterRow>("roster", plugin.Configuration, new List<FleetColumn<RosterRow>>
    {
        new("character", "Name", c =>
        {
            CharacterCell(c.Character, c.World);
            Hover($"Account: {(c.Account.Length > 0 ? c.Account : "none")}");
            TrendButton("character", c.Cid.ToString(System.Globalization.CultureInfo.InvariantCulture), c.Character);
            if (c.BehindMinutes is int behind)
            {
                ImGui.SameLine();
                Colored(Amber, "not synced");
                // As the app's (its × is the Remove button here).
                Hover($"Not synced for {Span(behind)} while the rest of its account is. Its data is as it was then. Untick it in the plugin and use Remove to remove it, or tick it again.");
            }
        }, c => c.Character, Locked: true),
        new("world", "World", c => Ui.Text(c.World), c => c.World, Hidden: true),
        new("fc", "FC", c =>
        {
            if (c.FcName == null) Colored(Dim, "—"); else Tinted(Palette.Fc, c.FcName);
            if (c.FcPoints.HasValue) Hover($"{c.FcPoints.Value:N0} FC points");
        }, c => c.FcName ?? "", c => c.FcName == null),
        new("fcPoints", "FC points", c => RightNumber(c.FcPoints, Palette.FcPoints), c => c.FcPoints ?? 0, c => c.FcPoints == null),
        new("house", "House", c => { if (c.House == null) Colored(Dim, "—"); else Tinted(Palette.Address, c.House); }, c => c.House ?? "", c => c.House == null),
        new("gil", "Gil", c => GilCell(c.Gil), c => c.Gil),
        new("ceruleum", "Ceruleum", c =>
        {
            RightNumber(c.Ceruleum, SupplyColor(c.Ceruleum, c.CeruleumWarning, c.SubsBuilt > 0 && c.BehindMinutes == null));
            if (c.LowCeruleum) Hover($"Below the low-ceruleum warning ({WarningsWhere})");
        }, c => c.Ceruleum ?? 0),
        new("repairKits", "Repair kits", c =>
        {
            RightNumber(c.RepairKits, SupplyColor(c.RepairKits, c.RepairKitWarning, c.SubsBuilt > 0 && c.BehindMinutes == null));
            if (c.LowRepairKits) Hover($"Below the low-repair-kit warning ({WarningsWhere})");
        }, c => c.RepairKits ?? 0),
        new("retainers", "Retainers", c => RightNumber(c.Retainers), c => c.Retainers),
        // Subs as dots out of the slots unlocked: green when every slot has one, amber with a slot free.
        new("subs", "Submarines", c =>
        {
            if (c.SubSlots is int slots && slots > 0)
            {
                var total = Math.Max(slots, c.Submarines);
                TableCells.Pips(c.Submarines, total, c.Submarines >= total ? Green : Amber, Dim);
                Hover($"{c.Submarines} of {slots} sub slot{(slots == 1 ? "" : "s")} {(c.Submarines == 1 ? "has a sub" : "have subs")}");
            }
            else RightNumber(c.Submarines);
        }, c => c.Submarines),
        // Green while synced; red when the plugin no longer syncs it (as the app's not-synced warning).
        new("lastSynced", "Last synced", c =>
        {
            var text = c.LastSynced.HasValue ? FleetReader.Ago(c.LastSynced.Value, DateTime.Now) : "—";
            if (!c.LastSynced.HasValue) Colored(Dim, text); else Colored(c.BehindMinutes == null ? Green : Red, text);
            if (c.LastSynced.HasValue) Hover(c.LastSynced.Value.ToString("g", CultureInfo.CurrentCulture));
        }, c => c.LastSynced ?? DateTime.MinValue),
        new("syncedBy", "Synced by", c =>
        {
            Ui.Text(FleetReader.SyncedBy(c.LoginPc, c.LoginLabel));
            Hover(c.LoginPc != null && c.LoggedInAt.HasValue
                ? $"Last played {c.LoggedInAt.Value:g} on the PC or account that syncs it. Only that one syncs the character; others that have it leave it alone."
                : "No login recorded yet: every game that has the character syncs it.");
        }, c => FleetReader.SyncedBy(c.LoginPc, c.LoginLabel)),
        new("remove", "Remove", RemoveCharacterCell, New: true),
    }, c => c.Account, "characters", rows =>
    {
        // "Synced by" is usually the same for a whole account: said once, in its band (the column is still there).
        var by = rows.Select(c => FleetReader.SyncedBy(c.LoginPc, c.LoginLabel)).Distinct().ToList();
        return by.Count == 1 && by[0] != "—" ? $"synced by {by[0]}" : null;
    })
        .WithExtras(reader.Extras, ColumnCatalog.Subject.Character, r => r.Cid.ToString(CultureInfo.InvariantCulture), "x_world", "x_gil", "x_ceruleum", "x_repair_kits", "x_retainers", "x_submarines", "x_last_synced", "x_house", "x_fc_name", "x_fc_points");

    private void DrawRoster()
    {
        reader.ReadIfDue(withLists: true);
        RefreshButton();
        ImGui.SameLine();
        // As the app's: columns for what isn't run (What do you run?) start hidden; they can still be added in Columns.
        var subsOn = reader.Settings.Data?.UsesSubs ?? true;
        var retainersOn = reader.Settings.Data?.UsesRetainers ?? true;
        RosterTable.HiddenToBegin = k => (!subsOn && k is "ceruleum" or "repairKits" or "subs") || (!retainersOn && k == "retainers");
        RosterTable.DrawControls();
        FilterBox(ref rosterFilter, "roster");
        ReadLine(reader.Roster, FleetReader.ListsEvery);
        TrendCardSection("Gil, whole fleet", "gil");
        EditLine();
        if (rosterOrderDraft != null)
        {
            DrawRosterOrder();
            return;
        }
        var roster = reader.Roster.Data;
        if (roster == null) return;
        if (ImGui.Button("Change order##roster")) rosterOrderDraft = FleetOrder.Roster(roster, c => c.SortIndex, c => c.Character).ToList();
        Hover("Move characters up or down in the Character Roster order (used everywhere" + (WithApp ? ", in the game and the app)." : ")."));
        if (roster.Count == 0) { Ui.Text("No rows found."); return; }
        var shownRoster = roster.Where(c => Matches(rosterFilter, c.Character, c.World, c.Account, c.FcName)).ToList();
        if (shownRoster.Count == 0) { Ui.Text("Nothing matches."); return; }
        // The notes above the table, as the app's.
        NoLabelNote(characters: roster.Count(c => c.Account.Length == 0));
        SkipsNote(reader.PcNotesRead.Data);
        RosterTable.Draw(shownRoster);
    }

    // ---- Retainers ----

    private readonly Memo<List<(RetainerRow R, string Job, string Venture, double? Ilvl, string? Check, List<FleetReader.GearSlot> Slots)>> retainerRowsShown = new();
    private FleetTable<(RetainerRow R, string Job, string Venture, double? Ilvl, string? Check, List<FleetReader.GearSlot> Slots)> RetainersTable => retainersTable ??=
        new FleetTable<(RetainerRow R, string Job, string Venture, double? Ilvl, string? Check, List<FleetReader.GearSlot> Slots)>("retainers", plugin.Configuration, new List<FleetColumn<(RetainerRow R, string Job, string Venture, double? Ilvl, string? Check, List<FleetReader.GearSlot> Slots)>>
    {
        // The owner once, on their first retainer (while the table isn't sorted by a column).
        new("owner", "Owner", x =>
        {
            if (RetainersTable.SameAsAbove) return;
            CharacterCell(x.R.Owner, x.R.World);
            if (x.R.Account.Length > 0) Hover($"Account: {x.R.Account}");
        }, x => x.R.Owner),
        new("retainer", "Retainer", x => Ui.Text(x.R.Name), x => x.R.Name, Locked: true),
        // The class in its role's colour, the level softer.
        new("job", "Class/Level", x =>
        {
            if (x.Job.Length == 0) { Colored(Dim, "—"); return; }
            Tinted(RoleColor(x.Job), x.Job);
            ImGui.SameLine(0, ImGui.CalcTextSize(" ").X);
            Colored(Dim, x.R.Level.HasValue ? x.R.Level.Value.ToString(CultureInfo.InvariantCulture) : "?");
        }, x => x.Job, x => x.Job.Length == 0),
        new("gil", "Gil", x => GilCell(x.R.Gil), x => x.R.Gil ?? 0, x => x.R.Gil == null),
        new("ilvl", "Avg ilvl", x =>
        {
            // Green when the gear meets the retainer's gear target, amber when it falls short, plain with no target.
            var meets = x.Check == "meets" ? Green : x.Check == "short" ? Amber : (Vector4?)null;
            if (x.Ilvl.HasValue) TableCells.Right(x.Ilvl.Value.ToString("0.0", CultureInfo.CurrentCulture), meets); else Colored(Dim, "—");
            if (!x.R.ItemsSeen) Hover("Allagan Tools hasn't seen this retainer's items yet: open it at a summoning bell on a PC running the plugin.");
            else GearHover(x.R, x.Job, x.Slots);
        }, x => x.Ilvl ?? 0, x => x.Ilvl == null),
        new("venture", "Venture type", x => Ui.Text(x.Venture.Length > 0 ? x.Venture : "—"), x => x.Venture, x => x.Venture.Length == 0),
        // Status: done first, then the soonest done; idle last either way.
        new("status", "Status", x =>
        {
            var status = FleetReader.VentureStatus(x.R.HasVenture, x.R.VentureEndsAt, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            if (status == "Venture Complete") Colored(Green, status);
            else if (status == "Idle") Colored(x.R.Job > 0 ? Amber : Dim, status);
            else
            {
                // The countdown, then when it's done, softer.
                Ui.Text(status);
                ImGui.SameLine();
                Colored(Dim, FleetReader.FinishClock(x.R.VentureEndsAt, DateTime.Now));
            }
        }, x => x.R.VentureEndsAt, x => !x.R.HasVenture || x.R.VentureEndsAt <= 0),
        new("target", "Gear target", x => TargetCell(x.R), x => $"{x.R.TargetMode} {x.R.TargetValue:D4}", x => x.R.TargetMode == null),
    }, x => x.R.Account, "retainers", runKey: x => $"{x.R.Owner}@{x.R.World}")
        .WithExtras(reader.Extras, ColumnCatalog.Subject.Character, r => r.R.OwnerCid.ToString(CultureInfo.InvariantCulture), "x_world");

    // A class's colour by its role (tanks blue, healers green, damage red, a base class lighter); null for gatherers,
    // crafters, or with colour blind status colours.
    private Vector4? RoleColor(string abbreviation)
    {
        if (Palette.Roles is not { } roles) return null;
        var (role, isBase) = FleetReader.JobRole(abbreviation);
        return role switch
        {
            "tank" => isBase ? roles.TankBase : roles.Tank,
            "healer" => isBase ? roles.HealerBase : roles.Healer,
            "dps" => isBase ? roles.DpsBase : roles.Dps,
            _ => null,
        };
    }

    private void DrawRetainers()
    {
        reader.ReadIfDue(withLists: true);
        RefreshButton();
        ImGui.SameLine();
        RetainersTable.DrawControls();
        FilterBox(ref retainersFilter, "retainers");
        ReadLine(reader.Retainers, FleetReader.ListsEvery);
        EditLine();
        var read = reader.Retainers.Data;
        if (read == null) return;
        var unseen = read.Retainers.Count(r => !r.ItemsSeen);
        if (unseen > 0)
        {
            // As the app's: what it means and what to do, and which retainers (folded).
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Wrapped($"{unseen} retainer{(unseen == 1 ? "'s" : "s'")} items {(unseen == 1 ? "hasn't" : "haven't")} been seen yet, so Where Is It?, the Shopping " +
                           $"List and salvage counts leave them out. Open {(unseen == 1 ? "it" : "each")} at a summoning bell on a PC running the plugin.");
            if (ImGui.TreeNode($"Which retainer{(unseen == 1 ? "" : "s")}##unseenRetainers"))
            {
                foreach (var r in read.Retainers.Where(r => !r.ItemsSeen))
                    Ui.Text($"{r.Name} ({(r.Owner.Length > 0 ? r.Owner : "unknown character")}{(r.World.Length > 0 ? $" @ {r.World}" : "")})");
                Colored(Dim, "Check what I can see (/xivfleet check) shows what each PC can see.");
                ImGui.TreePop();
            }
        }
        // In the Roster's order (each owner's place in it), then hiring order, as the app.
        // Worked out again only when a new read comes or the search changes (800 retainers' gear is a lot to look up every frame).
        var rows = retainerRowsShown.Get(() => read.Retainers
            .Select(r =>
            {
                var job = GameNames.Job(r.Job);
                var items = read.Gear.TryGetValue(r.RetainerId, out var worn) ? worn : null;
                var pieces = (items ?? new List<WornItem>()).Select(i => GameNames.Gear(i.ItemId, job)).OfType<FleetReader.GearPiece>().ToList();
                var shown = (items ?? new List<WornItem>()).Select(i => GameNames.Worn(i, job)).ToList();
                return (R: r, Job: job, Venture: GameNames.Venture(r.VentureId),
                    Ilvl: items != null ? FleetReader.AverageItemLevel(items.Select(i => i.ItemId), GameNames.ItemLevel) : null,
                    Check: FleetReader.GearCheck(job, r.TargetMode, r.TargetValue, pieces),
                    Slots: FleetReader.GearSlots(job, r.TargetMode, r.TargetValue, shown));
            })
            .Where(x => Matches(retainersFilter, x.R.Owner, x.R.Name, x.R.Account, x.Job, x.Venture))
            .ToList(), read, retainersFilter);
        if (read.Retainers.Count == 0) { Ui.Text("No retainers found."); return; }
        if (rows.Count == 0 && read.Retainers.Count > 0) { Ui.Text("Nothing matches."); return; }
        RetainersTable.Draw(rows);
    }

    // The Avg ilvl hover, as the app's: each slot with its item, item level and how it does against the gear target.
    // The app's second hover (gear suggestions on a slot that falls short) can't be reached inside a tooltip, so a click
    // opens the same table in a popup, where hovering a slot's status shows them.
    private void GearHover(RetainerRow r, string job, List<FleetReader.GearSlot> slots)
    {
        if (slots.Count == 0) return;
        var popupId = $"gear##{r.RetainerId}";
        var suggest = slots.Any(x => FleetReader.CanSuggest(x, r.TargetMode, r.TargetValue));
        if (ImGui.IsItemHovered())
        {
            using var tip = ImRaii.Tooltip();
            GearSlotTable(r, job, slots, popup: false);
            if (suggest) Colored(Dim, "Click for gear suggestions.");
        }
        if (ImGui.IsItemClicked()) ImGui.OpenPopup(popupId);
        using var popup = ImRaii.Popup(popupId);
        if (!popup) return;
        Ui.Text($"{r.Name}'s gear");
        GearSlotTable(r, job, slots, popup: true);
        if (suggest) Colored(Dim, "Hover a slot's status for gear suggestions.");
    }

    private readonly Dictionary<(string, string?, int?, bool, string), List<FleetReader.GearItem>> gearSuggestions = new();

    private void GearSlotTable(RetainerRow r, string job, List<FleetReader.GearSlot> slots, bool popup)
    {
        using var table = ImRaii.Table($"##gearSlots{r.RetainerId}{(popup ? "p" : "t")}", 4, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.PadOuterX);
        if (!table) return;
        foreach (var h in new[] { "Slot", "Item", "ilvl", "Status" }) ImGui.TableSetupColumn(h);
        ImGui.TableHeadersRow();
        foreach (var slot in slots)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); Ui.Text(slot.Label);
            ImGui.TableNextColumn(); Ui.Text(slot.ItemName ?? "Empty");
            ImGui.TableNextColumn(); Ui.Text(slot.LevelItem?.ToString(CultureInfo.CurrentCulture) ?? "—");
            ImGui.TableNextColumn();
            var color = slot.Status == "OK" ? Green : slot.Status is "Mismatch" or "Wrong Job" or "Empty" ? Red : Dim;
            Colored(color, slot.Status ?? "—");
            if (!popup || !FleetReader.CanSuggest(slot, r.TargetMode, r.TargetValue) || !ImGui.IsItemHovered()) continue;
            var key = (job, r.TargetMode, r.TargetValue, r.OnlyCrafted, slot.Label);
            if (!gearSuggestions.TryGetValue(key, out var found))
                gearSuggestions[key] = found = FleetReader.GearSuggestions(GameNames.GearItems(job), r.TargetMode, r.TargetValue, r.OnlyCrafted, slot.Label);
            using var tip = ImRaii.Tooltip();
            if (found.Count == 0) { Colored(Dim, "No eligible gear found."); continue; }
            using var list = ImRaii.Table("##gearSuggest", 3, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.PadOuterX);
            if (!list) continue;
            foreach (var h in new[] { "Item", "Level", "ilvl" }) ImGui.TableSetupColumn(h);
            ImGui.TableHeadersRow();
            foreach (var g in found)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); Ui.Text(g.Name);
                ImGui.TableNextColumn(); Ui.Text(g.LevelEquip.ToString(CultureInfo.CurrentCulture));
                ImGui.TableNextColumn(); Ui.Text(g.LevelItem.ToString(CultureInfo.CurrentCulture));
            }
        }
    }

    // ---- PCs ----

    private static string YesNo(bool? b) => b == true ? "Yes" : b == false ? "No" : "—";

    // Yes in green; No in the given colour (amber when it's needed, dim when it's optional); unknown dim.
    private void YesNoCell(bool? b, Vector4 no)
    {
        if (b == true) Colored(Green, "Yes"); else if (b == false) Colored(no, "No"); else Colored(Dim, "—");
    }

    private FleetTable<PcRow> PcsTable => pcsTable ??= new FleetTable<PcRow>("pcs", plugin.Configuration, new List<FleetColumn<PcRow>>
    {
        new("pc", "PC", p => Ui.Text(p.Pc), p => p.Pc, Locked: true),
        new("account", "Account", p => Ui.Text(p.Account.Length > 0 ? p.Account : "—"), p => p.Account),
        new("plugin", "Plugin", p =>
        {
            var newest = reader.Pcs.Data?.Select(x => x.PluginVersion).Aggregate("0", (v, x) => FleetReader.CompareVersions(x, v) > 0 ? x! : v) ?? "0";
            var old = FleetReader.CompareVersions(p.PluginVersion, newest) < 0;
            // As the app: too old for the app (red, "(update)"), or older than another PC's (amber).
            var tooOld = WithApp && FleetReader.CompareVersions(p.PluginVersion, PcNotes.MinPluginVersion) < 0;
            var text = (p.PluginVersion ?? "—") + (tooOld ? " (update)" : "");
            if (tooOld) Colored(Red, text); else if (old) Colored(Amber, text); else Ui.Text(text);
            if (tooOld) Hover($"Too old for this app: update the plugin to {PcNotes.MinPluginVersion} or newer");
            else if (old) Hover($"Older than {newest} {(WithApp ? "on another PC" : "in another game on this PC")}");
        }, p => string.Join(".", (p.PluginVersion ?? "").Split('.').Select(n => n.PadLeft(5, '0'))), p => p.PluginVersion == null),
        new("lastSync", "Last sync", p =>
            {
                // A PC whose plugin only reads (it syncs no characters) checks in too.
                if (p.LastSync == null && p.LastRead is { } read) Colored(Dim, $"Only reads (seen {FleetReader.Ago(read, DateTime.Now)})");
                else Ui.Text(p.LastSync.HasValue ? FleetReader.Ago(p.LastSync.Value, DateTime.Now) : "never");
                if (p.LastRead is { } seen) Hover($"Its plugin last read {(WithApp ? "the database" : "the fleet file")} {FleetReader.Ago(seen, DateTime.Now)}.");
            },
            p => p.LastSync ?? DateTime.MinValue, p => p.LastSync == null),
        new("characters", "Characters", p =>
        {
            Ui.Text(FleetReader.PcCharacters(p.Characters, p.LeftOut, p.Elsewhere));
            if (p.Elsewhere > 0) Hover($"{p.Elsewhere} of the characters its AutoRetainer knows last played on another PC or account, so that one syncs them (the Roster's Synced by column says which).");
        }, p => p.Characters ?? 0, p => p.Characters == null),
        new("autoretainer", "AutoRetainer", p =>
        {
            YesNoCell(p.AutoRetainer, Amber);
            Hover("AutoRetainer running (needed: nothing syncs without it).");
        }, p => YesNo(p.AutoRetainer)),
        new("allagan", "Allagan Tools", p =>
        {
            YesNoCell(p.AllaganTools, Amber);
            Hover("Allagan Tools running (bags, retainers' items, FC chests and listings).");
        }, p => YesNo(p.AllaganTools)),
        new("fctracker", "FC Tracker", p => { YesNoCell(p.FcTracker, Dim); Hover("FC Tracker running in that game (optional: Free Company house details)."); },
            p => YesNo(p.FcTracker)),
        new("subtracker", "Submarine Tracker", p => { YesNoCell(p.SubmarineTracker, Dim); Hover("Submarine Tracker running in that game (loot per voyage; only needed with subs)."); },
            p => YesNo(p.SubmarineTracker)),
        new("ventures", "Venture Log", p => { YesNoCell(p.VentureLog, Dim); Hover("AutoRetainer's venture statistics files found: what each retainer's ventures brought back, for venture income (only with retainers)."); },
            p => YesNo(p.VentureLog)),
        new("problems", "Could not see", p =>
        {
            if (p.Problems.Count == 0) { Colored(Green, "Nothing"); return; }
            Colored(Amber, $"{p.Problems.Count} thing{(p.Problems.Count == 1 ? "" : "s")}");
            Hover(string.Join("\n", p.Problems));
        }, p => p.Problems.Count),
        new("remove", "Remove", RemovePcCell, New: true),
    });

    // A span as the app's formatSpan: minutes under an hour, hours under two days, then days.
    private static string Span(int minutes) => minutes < 60 ? $"{Math.Max(0, minutes)} min" : minutes / 60 < 48 ? $"{minutes / 60} h" : $"{minutes / 60 / 24} days";

    private void DrawPcs()
    {
        reader.ReadIfDue(withLists: true);
        RefreshButton();
        ImGui.SameLine();
        PcsTable.DrawControls();
        Note((WithApp ? "Each PC running the plugin, per account label, as of its last sync." : "Each game on this PC that syncs, per account label, as of its last sync.")
            + " \"Check what I can see\" (/xivfleet check) on a PC also shows its result here. A PC no longer used can be removed with the Remove button beside it.");
        ReadLine(reader.Pcs, FleetReader.ListsEvery);
        EditLine();
        SharedSyncWarning();
        var pcs = reader.Pcs.Data;
        if (pcs == null) return;
        PcsNotes(pcs, reader.PcNotesRead.Data);
        if (pcs.Count == 0)
        {
            Ui.Wrapped("No PC has reported yet. Each one appears here at its next sync.");
            UnreportedNote(reader.PcNotesRead.Data);
            return;
        }
        var checks = pcs.Where(p => p.CheckText != null).ToList();
        // The table above, each setup's last "Check what I can see" below (folded), sharing the page.
        var below = checks.Count * ImGui.GetFrameHeightWithSpacing();
        using (var top = ImRaii.Child("##pcsTable", new Vector2(0, Math.Max(120 * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().Y - below)), false))
        {
            if (top.Success) PcsTable.Draw(pcs);
        }
        var now = DateTime.Now;
        foreach (var p in checks)
        {
            var who = p.Account.Length > 0 ? $"{p.Pc} ({p.Account})" : p.Pc;
            var toFix = p.CheckToFix > 0 ? $"{p.CheckToFix} thing{(p.CheckToFix == 1 ? "" : "s")} to fix" : "nothing to fix";
            var when = p.CheckAt.HasValue ? FleetReader.Ago(p.CheckAt.Value, now) : "";
            if (ImGui.CollapsingHeader($"Check what I can see: {who}, {when}, {toFix}##check{p.Pc}|{p.Account}"))
            {
                foreach (var line in p.CheckText!.Split('\n'))
                    Ui.Wrapped(line.TrimEnd('\r'));
            }
        }
        UnreportedNote(reader.PcNotesRead.Data);
    }

    private void AmberWrapped(string text)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, Amber))
            Ui.Wrapped(text);
    }

    // Games (the PCs page) or characters (the Character Roster) with no account label, as the app's note.
    private void NoLabelNote(int games = 0, int characters = 0)
    {
        if (games == 0 && characters == 0) return;
        var what = games > 0 ? $"{games} game{(games == 1 ? " has" : "s have")} no account label" : $"{characters} character{(characters == 1 ? " has" : "s have")} no account label";
        var which = games > 0 ? (games == 1 ? "it syncs" : "they sync") : (characters == 1 ? "it is on" : "they are on");
        AmberWrapped($"{what}, so Fleet Companion can't tell which account {which} or spot two games syncing the same character. In each game's Fleet Companion " +
                     "plugin settings, fill in Account Label, for example with the account's name.");
    }

    // Characters no game syncs, as the app's note (the PCs page and the Character Roster).
    private void SkipsNote(PcNotes.Notes? notes)
    {
        if (notes is not { Skips.Count: > 0 } n) return;
        var one = n.Skips.Count == 1;
        AmberWrapped($"{(one ? "1 character isn't" : $"{n.Skips.Count} characters aren't")} synced by any game: " +
                     string.Join("; ", n.Skips.Select(c => $"{c.Name} ({c.World}, last logged in on {(c.Label.Length > 0 ? c.Label : "(no label)")} on {c.Pc})")) +
                     $". Only the game a character last logged in on syncs it, and {(one ? "that game is" : "those games are")} syncing without " +
                     $"{(one ? "it" : "them")}, usually because its AutoRetainer no longer has {(one ? "it" : "them")}. Log in as {(one ? "it" : "each")} " +
                     $"once on the game that should sync {(one ? "it" : "them")}.");
    }

    // The notes above the PCs table, as the app's: games with no account label, characters no game syncs, the database
    // moved here (and which games haven't switched over), and games whose plugin is too old.
    private void PcsNotes(List<PcRow> pcs, PcNotes.Notes? notes)
    {
        var now = DateTime.Now;
        NoLabelNote(games: pcs.Count(p => p.Account.Length == 0));
        SkipsNote(notes);
        if (notes?.Moved is { } moved)
        {
            if (moved.Waiting.Count > 0)
                AmberWrapped($"The database moved here from {moved.From} {FleetReader.Ago(moved.At, now)}. Still to switch over: {string.Join(", ", moved.Waiting)}. " +
                             $"Each switches by itself at its next sync, while {moved.From} is still on. A PC that's no longer used can be removed with the Remove button beside it.");
            else if (now - moved.At < TimeSpan.FromDays(14))
                Colored(Dim, $"The database moved here from {moved.From} {FleetReader.Ago(moved.At, now)}, and every PC has switched over. The old copy on " +
                             $"{moved.From} isn't used any more; you can remove it there (the app's Settings → Database → Leftovers from moving the database).");
        }
        var tooOld = pcs.Where(p => FleetReader.CompareVersions(p.PluginVersion, PcNotes.MinPluginVersion) < 0).ToList();
        if (tooOld.Count > 0)
            AmberWrapped($"Update the plugin on {string.Join(", ", tooOld.Select(p => p.Account.Length > 0 ? $"{p.Pc} ({p.Account})" : p.Pc))}. " +
                         $"Fleet Companion needs plugin {PcNotes.MinPluginVersion} or newer; some columns stay empty until then. In the game: type /xlplugins, " +
                         "open Installed Plugins, and update XIV Fleet Companion.");
    }

    // Accounts whose characters sync but no game has reported for, at the foot (as the app's).
    private void UnreportedNote(PcNotes.Notes? notes)
    {
        if (notes is not { Unreported.Count: > 0 } n) return;
        var now = DateTime.Now;
        AmberWrapped("No PC has reported for: " + string.Join(", ", n.Unreported.Select(a =>
            $"{(a.Account.Length > 0 ? a.Account : "no account label")} ({a.Characters} character{(a.Characters == 1 ? "" : "s")}, last synced {(a.LastSynced is DateTime at ? FleetReader.Ago(at, now) : "never")})")) +
            $". {(n.Unreported.Count == 1 ? "Its PC runs" : "Their PCs run")} a plugin older than 0.10.0.");
    }

    // Characters synced by more than one game (SharedSync), as the app's warning on its Summary and PCs pages: which,
    // why, and the two ways to fix it.
    private void SharedSyncWarning()
    {
        var shared = reader.SharedSync.Data;
        if (shared == null || shared.Count == 0) return;
        string Line(SharedSync.Character c)
        {
            var row = long.TryParse(c.Cid, out var cid) ? RosterOf(cid) : null;
            var name = row != null && row.Character.Length > 0 ? row.Character : $"Character {c.Cid}";
            var world = row != null && row.World.Length > 0 ? $" ({row.World})" : "";
            return $"{name}{world}: {string.Join(" and ", c.Labels.Select(l => l.Length > 0 ? l : "(no label)"))}";
        }
        var one = shared.Count == 1;
        ImGui.Spacing();
        Colored(Amber, one ? $"{Line(shared[0])}." : $"{shared.Count} characters are synced by more than one game.");
        Ui.Wrapped($"{(one ? "This character is synced by more than one game. " : "")}Each game overwrites the other's subs and account label for {(one ? "it" : "them")}, " +
                   $"usually because one game's AutoRetainer still has an old copy of {(one ? "it" : "them")}. To fix it:");
        Ui.Wrapped($"1. Log in as {(one ? "the character" : "each character")} once on the game that plays it. From then on, only the game a character last " +
                   "logged in on syncs it, so the old copy is left alone.");
        Ui.Wrapped($"2. If you'd rather not wait, tidy AutoRetainer on the game that doesn't play {(one ? "the character" : "a character")}: in AutoRetainer's " +
                   "settings, open Advanced → Character Synchronization and click Prune deleted characters (AutoRetainer asks for the JustBackup plugin " +
                   "first, so it can keep a backup).");
        if (!one && ImGui.TreeNode("Which characters##sharedSync"))
        {
            foreach (var c in shared) Ui.Wrapped(Line(c));
            ImGui.TreePop();
        }
        Colored(Dim, $"This goes away once {(one ? "its label has" : "their labels have")} stopped switching for {XIVFleetCompanion.SharedSync.WindowDays} days.");
        ImGui.Spacing();
    }

    // ---- Free Companies ----

    private FleetTable<FcRow> FcsTable => fcsTable ??= new FleetTable<FcRow>("fcs", plugin.Configuration, new List<FleetColumn<FcRow>>
    {
        // The FC's name, then its world softer (its members and leader are all on it).
        new("name", "FC name", f =>
        {
            if (f.Name.Length > 0) Tinted(Palette.Fc, f.Name); else Colored(Dim, "—");
            if (GameNames.World(f.HomeWorld) is { Length: > 0 } world)
            {
                ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
                Colored(Dim, world);
            }
            TrendButton("fc", f.FcId.ToString(System.Globalization.CultureInfo.InvariantCulture), f.Name.Length > 0 ? f.Name : "Free Company");
        }, f => f.Name, Locked: true),
        new("leader", "Leader", f => Ui.Text(f.Leader ?? "—"), f => f.Leader ?? "", f => f.Leader == null),
        new("points", "FC points", f => RightNumber(f.Points, Palette.FcPoints), f => f.Points ?? 0, f => f.Points == null),
        new("members", "Members", f => RightNumber(f.Members), f => f.Members ?? 0, f => f.Members == null),
        new("house", "House", f =>
        {
            if (f.HasHouse) { if (f.House != null) Tinted(Palette.Address, f.House); else Colored(Dim, "—"); return; }
            var text = f.Eligibility ?? "—";
            if (text == "Eligible") Colored(Green, text); else if (f.Eligibility == null) Colored(Dim, text); else Ui.Text(text);
            if (f.EligibleAt.HasValue) Hover($"{f.EligibleAt.Value:g}");
        }, f => f.HasHouse ? 1 : 0),
        // Unknown dates sort as the oldest, since they are the ones to check.
        new("lastEntered", "Last entered", f =>
        {
            if (!f.HasHouse) { Colored(Dim, "—"); return; }
            var text = f.HouseDays == null ? "Unknown" : f.HouseDays == 0 ? "Today" : $"{f.HouseDays} day{(f.HouseDays == 1 ? "" : "s")} ago";
            var color = f.HouseLevel switch { "danger" or "unknown" => (Vector4?)Red, "warn" => Amber, _ => Green };
            if (color is Vector4 c) Colored(c, text); else Ui.Text(text);
            Hover(f.LastEntered.HasValue
                ? $"Last entered {f.LastEntered.Value:g}"
                : "FC Tracker has no date for this house yet");
        }, f => f.HasHouse ? f.HouseDays ?? 9999 : -1, f => !f.HasHouse),
    }, f => f.Account, "Free Companies")
        .WithExtras(reader.Extras, ColumnCatalog.Subject.Fc, r => r.FcId.ToString(CultureInfo.InvariantCulture));

    private void DrawFcs()
    {
        reader.ReadIfDue(withLists: true);
        RefreshButton();
        ImGui.SameLine();
        FcsTable.DrawControls();
        FilterBox(ref fcsFilter, "fcs");
        ReadLine(reader.Fcs, FleetReader.ListsEvery);
        TrendCardSection("FC points, all Free Companies (total)", "fc_points");
        var fcs = reader.Fcs.Data;
        if (fcs == null) return;
        if (fcs.Count == 0)
        {
            Ui.Wrapped("No Free Companies yet. They appear once FC Tracker has seen them on a PC running the plugin.");
            return;
        }
        var shownFcs = fcs.Where(f => Matches(fcsFilter, f.Name, f.Leader, f.Account, f.House, GameNames.World(f.HomeWorld))).ToList();
        if (shownFcs.Count == 0) { Ui.Text("Nothing matches."); return; }
        FcsTable.Draw(shownFcs);
    }
}
