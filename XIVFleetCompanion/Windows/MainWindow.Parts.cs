using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XIVFleetCompanion.Windows;

// 2.x batch 4, the Parts page, as the app's Parts tab: every part a sub needs for the build it should have at its rank
// (its Sub Rules, or Fight Club's best build for a sub with Fight Club builds ticked, from rank 85), a new workshop's first sub and every
// unlocked empty slot; and whether a spare covers it, the part another sub gives up when upgraded, or it needs crafting.
// Worked out here (PartsPlanner) from the database's fleet_parts_* views, read every 5 minutes. Sub Rules (their own tab)
// and Fight Club builds (the Subs page) can be changed here or in the app. Look ahead: also the parts of each sub's next build due within 3, 7 or 14 days (the Subs page's Next
// Build), after what's needed now. The Shopping List tab is in MainWindow.Shopping.cs.
public partial class MainWindow
{
    private string partsFilter = "";
    private static readonly int[] AheadChoices = { 0, 3, 7, 14 };
    // Look ahead, remembered (as the app remembers its own).
    private int partsAheadDays
    {
        get => System.Array.IndexOf(AheadChoices, plugin.Configuration.PartsAheadDays) >= 0 ? plugin.Configuration.PartsAheadDays : 0;
        set
        {
            if (plugin.Configuration.PartsAheadDays == value) return;
            plugin.Configuration.PartsAheadDays = value;
            plugin.Configuration.Save();
        }
    }
    private (PartsRead Parts, RoutesRead? Routes, int Days, List<PartNeed> Needs)? partsAhead;

    // What's needed now, plus (with Look ahead) the builds coming up: worked out again only when a read or the days change.
    private List<PartNeed> PartsWithAhead(PartsRead parts)
    {
        var routes = reader.Routes.Data;
        if (partsAheadDays == 0 || parts.Inputs == null || routes == null) return parts.Needs;
        if (partsAhead is { } kept && ReferenceEquals(kept.Parts, parts) && ReferenceEquals(kept.Routes, routes) && kept.Days == partsAheadDays) return kept.Needs;
        var needs = PartsPlanner.Plan(parts.Inputs, SubRoutes.Upcoming(routes.Subs, NowMs, partsAheadDays));
        partsAhead = (parts, routes, partsAheadDays, needs);
        return needs;
    }
    private FleetTable<PartNeed>? partsTable, partsAheadTable;
    private FleetTable<(string Slot, string Needed, int Count, int Ahead)>? partsCraftTable, partsCraftAheadTable;

    // Where a part comes from, as the app's Status: a spare, another sub's old part, or crafting.
    private static string PartStatus(PartNeed n) =>
        n.RecycledFrom != null ? $"Reuse: {n.SpareLocation}" : n.SpareLocation != null ? $"Spare: {n.SpareLocation}" : "Needs Crafting";

    // The Detail table; with Look ahead on, a Due column last (as the app's).
    private FleetTable<PartNeed> PartsTable(bool ahead)
    {
        if (!ahead && partsTable != null) return partsTable;
        if (ahead && partsAheadTable != null) return partsAheadTable;
        FleetTable<PartNeed>? table = null;
        var columns = new List<FleetColumn<PartNeed>>
        {
            // The character once, on its first part (while the table isn't sorted by a column).
            new("character", "Character", n => { if (!table!.SameAsAbove) CharacterCell(n.Character, n.World); }, n => n.Character, Locked: true),
            new("sub", "Sub", n => Ui.Text(n.SubName), n => n.SubName, Locked: true),
            new("rank", "Rank", n =>
            {
                if (n.Rank > 0) RightNumber(n.Rank);
                else { TableCells.Right("new", Dim); Hover("A sub not built yet: its first build."); }
            }, n => n.Rank),
            // The class, then the slot ("Shark Hull").
            new("needed", "Needed", n => Ui.Text(n.Needed), n => n.Needed),
            new("slot", "Slot", n => Ui.Text(n.Slot), n => System.Array.IndexOf(PartsPlanner.Slots, n.Slot)),
            // Covered (a spare, or another sub's old part) in green, to craft in amber.
            new("status", "Status", n =>
            {
                if (n.ToCraft) Colored(Amber, "Needs Crafting");
                else
                {
                    Colored(Green, PartStatus(n));
                    if (n.RecycledFrom != null) Hover($"When {n.RecycledFrom} gets its new {n.Slot}, its old one can go on {n.SubName}.");
                }
            }, n => PartStatus(n)),
        };
        if (ahead) columns.Add(
            // Look ahead: when a build coming up is due, "in 4d 2h (Thu, Oct 23)", or "now" (as the app's).
            new("due", "Due", n =>
            {
                if (n.DueAt is not double due) { Ui.Text("now"); Hover("Needed for the build it should have at its rank now."); return; }
                var until = TimeUntil(due, NowMs);
                var date = DateTime.UnixEpoch.AddMilliseconds(due).ToLocalTime().ToString("ddd, MMM d", CultureInfo.CurrentCulture);
                Ui.Text(until == "now" ? "now" : $"{until} ({date})");
                Hover($"For its next build at rank {n.Rank} (the Subs page's Next build)" + (until == "now" ? ", which it can switch to already."
                    : $", about {date}. An estimate: see Next rank forecasts on the Subs page for how close these come."));
            }, n => n.DueAt ?? 0));
        table = new FleetTable<PartNeed>(ahead ? "partsAhead" : "parts", plugin.Configuration, columns, n => n.Account, "parts", runKey: n => $"{n.Cid}")
            .WithExtras(reader.Extras, ColumnCatalog.Subject.Character, r => r.Cid.ToString(CultureInfo.InvariantCulture), "x_world");
        if (ahead) partsAheadTable = table; else partsTable = table;
        return table;
    }

    private FleetTable<(string Slot, string Needed, int Count, int Ahead)> PartsCraftTable => partsCraftTable ??= new FleetTable<(string Slot, string Needed, int Count, int Ahead)>("partsCraft",
        plugin.Configuration, new List<FleetColumn<(string Slot, string Needed, int Count, int Ahead)>>
        {
            new("needed", "Class needed", x => Ui.Text(x.Needed), x => x.Needed, Locked: true),
            new("slot", "Slot", x => Ui.Text(x.Slot), x => System.Array.IndexOf(PartsPlanner.Slots, x.Slot)),
            new("count", "Still needed", x => RightNumber(x.Count, x.Count > 0 ? Amber : Dim), x => x.Count),
        });
    // With Look ahead on: what is needed now and what builds coming up need, side by side (as the app's).
    private FleetTable<(string Slot, string Needed, int Count, int Ahead)> PartsCraftAheadTable => partsCraftAheadTable ??= new FleetTable<(string Slot, string Needed, int Count, int Ahead)>("partsCraftAhead",
        plugin.Configuration, new List<FleetColumn<(string Slot, string Needed, int Count, int Ahead)>>
        {
            new("needed", "Class needed", x => Ui.Text(x.Needed), x => x.Needed, Locked: true),
            new("slot", "Slot", x => Ui.Text(x.Slot), x => System.Array.IndexOf(PartsPlanner.Slots, x.Slot)),
            new("count", "Needed now", x => RightNumber(x.Count, x.Count > 0 ? Amber : Dim), x => x.Count),
            new("ahead", "Coming up", x => RightNumber(x.Ahead, x.Ahead > 0 ? Amber : Dim), x => x.Ahead),
        });

    private void DrawParts()
    {
        reader.ReadIfDue();
        ReadLine(reader.Parts, FleetReader.PartsEvery);
        var parts = reader.Parts.Data;
        if (parts == null) return;
        var now = parts.Needs;
        var needs = PartsWithAhead(parts);
        var toCraft = needs.Count(n => n.ToCraft);
        var comingUp = needs.Count(n => n.Ahead);
        var ready = PartsPlanner.SubsReady(now);
        Heading(needs.Count == 0 ? "Every sub has the build it should have." :
            $"{needs.Count} part{(needs.Count == 1 ? "" : "s")} needed, {toCraft} to craft" + (comingUp > 0 ? $" ({comingUp} for builds coming up)" : ""));
        if (ready.Count > 0) Colored(Green, PartsPlanner.ReadyText(ready));
        Colored(Dim, "From each sub's Sub Rules, or Fight Club's best build from rank 85 for a sub with Fight Club builds ticked (both set below and on the Subs page" + (WithApp ? ", or in the app" : "") + "). Spares in bags, " +
                     "retainers and the FC chest are used first, then the parts other subs give up when upgraded.");

        // Look ahead and Filter on one line above the tabs, as the app's.
        ImGui.AlignTextToFramePadding();
        Ui.Text("Look ahead");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(120 * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale);
        using (var combo = Ui.Combo("##partsAhead", partsAheadDays == 0 ? "Now only" : $"{partsAheadDays} days"))
        {
            if (combo)
                foreach (var d in AheadChoices)
                    if (Ui.Selectable(d == 0 ? "Now only" : $"{d} days", d == partsAheadDays)) partsAheadDays = d;
        }
        Hover("Also list the parts of each sub's next build (the Subs page's Next build) when it is due within this many days, "
            + "so they can be bought or crafted ahead of time. Spares go to what is needed now first. Applies to Summary, Detail and the Shopping List.");
        FilterBox(ref partsFilter, "parts");
        if (partsAheadDays > 0 && reader.Routes.Data == null) Colored(Dim, reader.Routes.Error is { } routesError ? $"Look ahead needs the routes: {routesError}" : "Reading the routes...");
        using var tabs = ImRaii.TabBar("##partsTabs");
        if (!tabs) return;
        using (var tab = ImRaii.TabItem("Summary"))
        {
            if (tab)
            {
                var craft = PartsPlanner.ToCraft(needs.Where(n => Matches(partsFilter, n.Character, n.World, n.Account, n.SubName, n.Slot, n.Needed)));
                if (craft.Count == 0) Ui.Text("Nothing needs crafting: every part needed is covered by a spare or another sub's old part.");
                else
                {
                    var table = partsAheadDays > 0 ? PartsCraftAheadTable : PartsCraftTable;
                    table.DrawControls();
                    table.Draw(craft);
                }
            }
        }
        using (var tab = ImRaii.TabItem("Detail"))
        {
            if (tab)
            {
                var detail = PartsTable(partsAheadDays > 0);
                detail.DrawControls();
                var rows = needs.Where(n => Matches(partsFilter, n.Character, n.World, n.Account, n.SubName, n.Slot, n.Needed, PartStatus(n))).ToList();
                if (rows.Count == 0) Ui.Text(needs.Count == 0 ? (partsAheadDays > 0 ? "No needs found - every sub matches its target build, with no new build due in that time." : "No needs found - every sub matches its target build.") : "Nothing matches.");
                else detail.Draw(FleetOrder.Roster(rows, n => n.SortIndex ?? int.MaxValue, n => n.Character));
            }
        }
        // Everything to craft, gather or buy for those parts (Look ahead's too), less what the fleet holds.
        using (var tab = ImRaii.TabItem("Shopping List"))
        {
            if (tab) DrawShopping(parts);
        }
        // The builds each sub should have from a rank (changed here or in the app).
        using (var tab = ImRaii.TabItem("Sub Rules"))
        {
            if (tab) DrawSubRules(parts);
        }
    }
}
