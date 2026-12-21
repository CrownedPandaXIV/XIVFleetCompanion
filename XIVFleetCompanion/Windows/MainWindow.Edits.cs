using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Data.Common;
using System.Numerics;
using System.Threading.Tasks;

namespace XIVFleetCompanion.Windows;

// 2.x "ticking things off" stage: the edits the app makes, from the game (FleetEdits, saved in the background by
// FleetReader.Edit, then everything read again): Fight Club builds on the Subs page, Sub Rules on the Parts page, gear targets on
// the Retainers page, the Roster order, Gil & Market's unsold days, the Income window, removing a PC, and ticking parts
// off on the Shopping List. The app sees each change at its next refresh, and the plugin sees the app's.
public partial class MainWindow
{
    private static string Inv(long n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>"Saving..." while an edit is saved, then for a few seconds whether it was (green) or why not (amber).</summary>
    // Whether EditLine shows anything now: put it on the same line as something only then, or what comes after it lands
    // there instead (Supplies' table beside its controls).
    private bool EditLineShown => reader.Editing || reader.LastEdit is { } last && DateTime.Now - last.At <= TimeSpan.FromSeconds(8);

    private void EditLine()
    {
        if (reader.Editing)
        {
            Colored(Dim, "Saving...");
            return;
        }
        if (reader.LastEdit is not { } last || DateTime.Now - last.At > TimeSpan.FromSeconds(8)) return;
        if (last.Error == null) Colored(Green, $"Saved: {last.What}.");
        else
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Wrapped($"Couldn't save {last.What}: {last.Error}");
    }

    // ---- Fight Club builds (Subs page; once called Craft?) ----

    // Ticked or not as last saved here (until the next read shows it), else as read.
    private readonly Dictionary<string, (bool On, DateTime At)> craftPending = new();

    private bool CraftOf(long cid, string subName)
    {
        var key = $"{cid}|{subName}";
        if (craftPending.TryGetValue(key, out var p) && !(reader.Parts.At > p.At)) return p.On;
        return reader.Parts.Data?.Inputs?.Subs.FirstOrDefault(s => s.Cid == cid && s.SubName == subName)?.CraftEnabled ?? false;
    }

    private void CraftCell(long cid, string subName)
    {
        if (cid == 0 || reader.Parts.Data?.Inputs == null) { Colored(Dim, "—"); return; }
        var on = CraftOf(cid, subName);
        if (Ui.Checkbox($"##craft{cid}|{subName}", ref on))
        {
            craftPending[$"{cid}|{subName}"] = (on, DateTime.Now);
            reader.Edit($"Fight Club builds for {subName}", async c => { await FleetEdits.SetCraft(c, Inv(cid), subName, on); return null; });
        }
        Hover("Ticked: from rank 85 this sub follows Fight Club's best build after repair kits (Parts, Route Optimization). Unticked: its Sub Rules.");
    }

    // ---- Sub Rules (Parts page) ----

    private sealed class RuleDraft
    {
        public long? Id;
        public int Rank;
        public string? Cid;
        public string Filter = "";
        public string Hull = "", Stern = "", Bow = "", Bridge = "";
        public bool ConfirmDelete;
        // The rule as read when this draft began: an unchanged draft follows the database (a change made in the app).
        public PartsRule? Read;
        public bool Changed => Read == null || Rank != Read.Rank || Cid != Read.CidOverride || Filter != (Read.SubFilter ?? "") || Hull != (Read.Hull ?? "")
            || Stern != (Read.Stern ?? "") || Bow != (Read.Bow ?? "") || Bridge != (Read.Bridge ?? "");
    }

    private readonly Dictionary<long, RuleDraft> ruleDrafts = new();
    private readonly List<RuleDraft> newRules = new();
    private static readonly string[] PartLetters = { "", "S", "U", "W", "C", "Y", "S+", "U+", "W+", "C+", "Y+" };

    // "Sub1,Sub3" -> slots 1 and 3 ("", "All": every slot; an old "Sub2Only": slot 2), as the app's parseSubFilterToSlots.
    private static (bool All, List<int> Slots) FilterSlots(string? filter)
    {
        var f = (filter ?? "").Trim();
        if (f.Length == 0 || f.Equals("all", StringComparison.OrdinalIgnoreCase)) return (true, new List<int>());
        var legacy = System.Text.RegularExpressions.Regex.Match(f, "^Sub(\\d)Only$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (legacy.Success) return (false, new List<int> { legacy.Groups[1].Value[0] - '0' });
        if (f.Contains(',') || System.Text.RegularExpressions.Regex.IsMatch(f, "^Sub\\d$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return (false, f.Split(',').Select(s => System.Text.RegularExpressions.Regex.Match(s.Trim(), "^Sub(\\d)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                .Where(m => m.Success).Select(m => m.Groups[1].Value[0] - '0').ToList());
        return (true, new List<int>());
    }

    private static string SlotsFilter(bool all, IEnumerable<int> slots) =>
        all || !slots.Any() ? "" : string.Join(",", slots.OrderBy(n => n).Select(n => $"Sub{n}"));

    private RuleDraft DraftOf(PartsRule r)
    {
        if (ruleDrafts.TryGetValue(r.Id, out var d) && (d.Changed || d.ConfirmDelete)) return d;
        return ruleDrafts[r.Id] = new RuleDraft
        {
            Id = r.Id, Rank = r.Rank, Cid = r.CidOverride, Filter = r.SubFilter ?? "", Hull = r.Hull ?? "", Stern = r.Stern ?? "", Bow = r.Bow ?? "",
            Bridge = r.Bridge ?? "", Read = r,
        };
    }

    private List<PartsCharacter> subRuleCharacters = new();
    private string subRuleSearch = "";
    private FleetTable<RuleDraft>? subRulesTable;

    private string RuleWho(string? cid) =>
        cid == null ? "" : subRuleCharacters.FirstOrDefault(c => Inv(c.Cid) == cid) is { } ch ? $"{ch.Name} ({ch.World})" : cid;

    // The Sub Rules table, as the app's: sortable headings (by the rules as saved; new rows stay at the bottom), the
    // Columns button, and each row's own boxes, then Save and Delete (Cancel on a row not saved yet).
    private FleetTable<RuleDraft> SubRulesTable => subRulesTable ??= new FleetTable<RuleDraft>("subRules", plugin.Configuration, new List<FleetColumn<RuleDraft>>
    {
        new("rank", "Rank", d =>
        {
            ImGui.SetNextItemWidth(70 * ImGuiHelpers.GlobalScale);
            Ui.InputInt("##rank", ref d.Rank, 0);
        }, d => d.Read?.Rank ?? 0, d => d.Id == null, Locked: true),
        new("appliesTo", "Applies to", d =>
        {
            var (all, slots) = FilterSlots(d.Filter);
            // Unticking All leaves slot 1 ticked (a rule applies to at least one slot), as the app.
            if (Ui.Checkbox("All##slots", ref all)) d.Filter = all ? "" : SlotsFilter(false, new[] { 1 });
            for (var s = 1; s <= 4; s++)
            {
                ImGui.SameLine();
                var on = !all && slots.Contains(s);
                if (Ui.Checkbox($"{s}##slot{s}", ref on))
                    d.Filter = SlotsFilter(false, on ? (all ? new List<int>() : slots).Append(s) : slots.Where(x => x != s));
            }
        }, d => d.Read?.SubFilter is { Length: > 0 } f ? f : "All", d => d.Id == null),
        PartColumn("hull", "Hull", d => d.Hull, (d, v) => d.Hull = v, r => r.Hull),
        PartColumn("stern", "Stern", d => d.Stern, (d, v) => d.Stern = v, r => r.Stern),
        PartColumn("bow", "Bow", d => d.Bow, (d, v) => d.Bow = v, r => r.Bow),
        PartColumn("bridge", "Bridge", d => d.Bridge, (d, v) => d.Bridge = v, r => r.Bridge),
        new("characterOverride", "Character override", d =>
        {
            ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
            using var combo = Ui.Combo("##character", d.Cid == null ? "All characters" : RuleWho(d.Cid));
            if (!combo) return;
            // A search box over the list, as the app's.
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##characterSearch", "Search characters", ref subRuleSearch, 64);
            if (Ui.Selectable("All characters", d.Cid == null)) d.Cid = null;
            foreach (var c in subRuleCharacters.Where(c => Matches(subRuleSearch, c.Name, c.World)))
                if (Ui.Selectable($"{c.Name} ({c.World})##{c.Cid}", d.Cid == Inv(c.Cid))) d.Cid = Inv(c.Cid);
        }, d => RuleWho(d.Read?.CidOverride), d => d.Id == null || d.Read?.CidOverride == null),
        new("buttons", "", SubRuleButtons, Locked: true),
    });

    private FleetColumn<RuleDraft> PartColumn(string key, string label, Func<RuleDraft, string> get, Action<RuleDraft, string> set, Func<PartsRule, string?> saved) =>
        new(key, label, d =>
        {
            ImGui.SetNextItemWidth(60 * ImGuiHelpers.GlobalScale);
            using var combo = Ui.Combo($"##{key}", get(d).Length > 0 ? get(d) : "—");
            if (combo)
                foreach (var letter in PartLetters)
                    if (Ui.Selectable(letter.Length > 0 ? letter : "—", get(d) == letter)) set(d, letter);
        }, d => d.Read == null ? "" : saved(d.Read) ?? "", d => d.Id == null);

    private void SubRuleButtons(RuleDraft d)
    {
        using (ImRaii.Disabled(reader.Editing))
        {
            if (ImGui.SmallButton("Save"))
            {
                var rule = new FleetEdits.Rule(d.Id, d.Rank, d.Cid, d.Filter, d.Hull, d.Stern, d.Bow, d.Bridge);
                var draft = d;
                reader.Edit($"the rank {d.Rank} rule", async c =>
                {
                    if (rule.Id == null) await FleetEdits.AddRule(c, rule); else await FleetEdits.UpdateRule(c, rule);
                    return null;
                }, error =>
                {
                    if (error != null) return;
                    // Saved: shown as read from now on.
                    if (draft.Id is long saved) ruleDrafts.Remove(saved); else newRules.Remove(draft);
                });
            }
        }
        ImGui.SameLine();
        if (d.Id == null)
        {
            if (ImGui.SmallButton("Cancel")) newRules.Remove(d);
        }
        else if (!d.ConfirmDelete)
        {
            if (ImGui.SmallButton("Delete")) d.ConfirmDelete = true;
        }
        else
        {
            using (ImRaii.PushColor(ImGuiCol.Button, Red with { W = 0.6f }))
            {
                if (ImGui.SmallButton("Delete it"))
                {
                    var ruleId = d.Id.Value;
                    reader.Edit($"deleting the rank {d.Rank} rule", async c => { await FleetEdits.DeleteRule(c, ruleId); return null; },
                        error => { if (error == null) ruleDrafts.Remove(ruleId); });
                }
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Keep")) d.ConfirmDelete = false;
        }
        // A saved rule changed here: as the app's.
        if (d.Id != null && d.Changed)
        {
            ImGui.SameLine();
            Colored(Amber, "Not saved yet");
        }
    }

    private void DrawSubRules(PartsRead parts)
    {
        if (parts.Inputs == null)
        {
            Ui.Wrapped("The Sub Rules can't be shown until the database is up to date: the plugin updates it at its next sync.");
            return;
        }
        EditLine();
        subRuleCharacters = parts.Inputs.Characters.OrderBy(c => c.SortIndex ?? int.MaxValue).ThenBy(c => c.Name, StringComparer.Ordinal).ToList();
        var rules = parts.Inputs.Rules.OrderBy(r => r.Rank).ThenBy(r => r.Id).Select(DraftOf).Concat(newRules).ToList();
        if (ImGui.Button("Add Rule##subRules")) newRules.Add(new RuleDraft());
        ImGui.SameLine();
        SubRulesTable.DrawControls();
        SubRulesTable.Draw(rules, fitRows: true);
    }

    // ---- Gear targets (Retainers page) ----

    private (string Mode, int Value, bool OnlyCrafted) targetDraft;
    // The retainer whose gear target was just saved: its box closes then (it stays open if the save failed, as the app's).
    private long? targetSaved;

    /// <summary>The gear target cell: the target, and Edit (a small window with the mode, value and crafted-only, Save and Clear).</summary>
    private void TargetCell(RetainerRow r)
    {
        if (r.TargetMode == null) Colored(Dim, "—");
        else Ui.Text($"{(r.TargetMode == "level" ? "Level" : "ilvl")} {r.TargetValue}{(r.OnlyCrafted ? ", crafted only" : "")}");
        ImGui.SameLine();
        var popupId = $"target##{r.RetainerId}";
        if (ImGui.SmallButton($"Edit##target{r.RetainerId}"))
        {
            targetDraft = (r.TargetMode ?? "", r.TargetValue ?? 0, r.OnlyCrafted);
            ImGui.OpenPopup(popupId);
        }
        using var popup = ImRaii.Popup(popupId);
        if (!popup) return;
        if (targetSaved == r.RetainerId)
        {
            targetSaved = null;
            ImGui.CloseCurrentPopup();
            return;
        }
        Ui.Text($"Gear target for {r.Name}");
        ImGui.SetNextItemWidth(110 * ImGuiHelpers.GlobalScale);
        using (var combo = Ui.Combo("Target mode##targetMode", targetDraft.Mode == "level" ? "Level" : targetDraft.Mode == "ilvl" ? "ilvl" : "—"))
        {
            if (combo)
                foreach (var (mode, label) in new[] { ("", "—"), ("level", "Level"), ("ilvl", "ilvl") })
                    if (Ui.Selectable(label, targetDraft.Mode == mode)) targetDraft.Mode = mode;
        }
        using (ImRaii.Disabled(targetDraft.Mode.Length == 0))
        {
            ImGui.SetNextItemWidth(110 * ImGuiHelpers.GlobalScale);
            Ui.InputInt("Target value##targetValue", ref targetDraft.Value, 0);
        }
        Ui.Checkbox("Only crafted gear counts##targetCrafted", ref targetDraft.OnlyCrafted);
        using (ImRaii.Disabled(reader.Editing))
        {
            if (ImGui.Button("Save##target"))
            {
                var (mode, value, crafted) = targetDraft;
                var id = Inv(r.RetainerId);
                var rid = r.RetainerId;
                reader.Edit($"{r.Name}'s gear target", c => FleetEdits.SaveTarget(c, id, mode.Length > 0 ? mode : null, mode.Length > 0 || value != 0 ? value : null, crafted),
                    error => { if (error == null) targetSaved = rid; });
            }
            ImGui.SameLine();
            if (ImGui.Button("Clear##target"))
            {
                var id = Inv(r.RetainerId);
                var rid = r.RetainerId;
                reader.Edit($"clearing {r.Name}'s gear target", c => FleetEdits.DeleteTarget(c, id),
                    error => { if (error == null) targetSaved = rid; });
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel##target")) ImGui.CloseCurrentPopup();

    }


    // ---- Gil & Market's unsold days, the Income window ----

    private int staleDaysDraft;
    private int staleDaysShown = -1;

    private void StaleDaysEditor(int current)
    {
        // Follows a change made in the app or on another PC (as SupplyDaysEditor), so Save doesn't put the old one back.
        if (staleDaysShown != current) { staleDaysShown = current; staleDaysDraft = current; }
        // "Up for at least [N] days", as the app's.
        ImGui.AlignTextToFramePadding();
        Ui.Text("Up for at least");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90 * ImGuiHelpers.GlobalScale);
        Ui.InputInt("days##staleDays", ref staleDaysDraft);
        staleDaysDraft = Math.Clamp(staleDaysDraft, 1, FleetEdits.MaxStaleDays);
        // Saved on leaving the box (or Enter), as the app's.
        if (ImGui.IsItemDeactivatedAfterEdit() && staleDaysDraft != current && !reader.Editing)
        {
            var days = staleDaysDraft;
            reader.Edit("the unsold days", c => FleetEdits.SaveStaleDays(c, days));
        }
        ImGui.SameLine();
        EditLine();
    }

    private void IncomeWindowEditor(int current)
    {
        // The words before the choice, as the app's "Income over the last [30 days]".
        ImGui.AlignTextToFramePadding();
        Ui.Text("Income over the last");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        using (var combo = Ui.Combo("##incomeWindow", $"{current} days"))
        {
            if (combo)
                foreach (var d in FleetEdits.WindowChoices)
                    if (Ui.Selectable($"{d} days", d == current) && d != current)
                        reader.Edit("the Income window", c => FleetEdits.SaveIncomeWindow(c, d));
        }
        if (!EditLineShown) return;
        ImGui.SameLine();
        EditLine();
    }

    // ---- Supplies: the days use is measured over and how many days to buy for (as the app's Supplies tab) ----

    private int restockDraft = -1;
    private int restockShown = -1;

    // On its own line, each label before what it sets: "Use over the last [14 days] · Buy enough for [14] days [Save]".
    private void SupplyDaysEditor(int window, int target)
    {
        ImGui.AlignTextToFramePadding();
        Ui.Text("Use over the last");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        using (var combo = Ui.Combo("##supplyWindow", $"{window} days"))
        {
            if (combo)
                foreach (var d in FleetEdits.WindowChoices)
                    if (Ui.Selectable($"{d} days", d == window) && d != window)
                        reader.Edit("the Supplies days", c => FleetEdits.SaveSupplyDays(c, d, target));
        }
        ImGui.SameLine();
        Ui.Text("Buy enough for");
        // The box follows what was read until it's changed here.
        if (restockShown != target) { restockShown = target; restockDraft = target; }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90 * ImGuiHelpers.GlobalScale);
        Ui.InputInt("##restockDays", ref restockDraft);
        restockDraft = Math.Clamp(restockDraft, 1, FleetEdits.MaxRestockDays);
        // Saved on leaving the box (or Enter), as the app's.
        if (ImGui.IsItemDeactivatedAfterEdit() && restockDraft != target && !reader.Editing)
        {
            var days = restockDraft;
            reader.Edit("the Supplies days", c => FleetEdits.SaveSupplyDays(c, window, days));
        }
        ImGui.SameLine();
        Ui.Text("days");
    }

    // ---- Removing a character or a PC: a small × that asks first in a box, as the app's ----

    private sealed record RemoveAsk(string What, string[] Lines, Func<DbConnection, Task<string?>> Remove);
    private RemoveAsk? removeAsk;
    private bool removeAskOpen;
    private bool removeBusy;

    /// <summary>The small × (hover: what it does); clicking it opens "Remove what?" with the lines, No and Yes, remove.</summary>
    private void RemoveX(string id, string hover, string what, string[] lines, Func<DbConnection, Task<string?>> remove)
    {
        using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero))
        {
            if (Ui.SmallButton($"×##{id}")) { removeAsk = new RemoveAsk(what, lines, remove); removeAskOpen = true; }
        }
        Hover(hover);
    }

    private void DrawRemoveConfirm()
    {
        const string popupId = "###removeConfirm";
        if (removeAsk is not { } ask) return;
        if (removeAskOpen) { ImGui.OpenPopup(popupId); removeAskOpen = false; }
        var open = true;
        ImGui.SetNextWindowSize(new Vector2(460 * ImGuiHelpers.GlobalScale, 0));
        using var modal = ImRaii.PopupModal($"Remove {ask.What}?{popupId}", ref open, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize);
        if (!modal)
        {
            if (!removeBusy) removeAsk = null;
            return;
        }
        foreach (var line in ask.Lines)
        {
            Ui.Wrapped(line);
            ImGui.Spacing();
        }
        ImGui.Spacing();
        using (ImRaii.Disabled(removeBusy))
        {
            if (ImGui.Button("No##removeNo") || (!removeBusy && ImGui.IsKeyPressed(ImGuiKey.Escape)))
            {
                removeAsk = null;
                ImGui.CloseCurrentPopup();
                return;
            }
            ImGui.SameLine();
            using (ImRaii.PushColor(ImGuiCol.Button, Red with { W = 0.6f }))
            {
                if (ImGui.Button(removeBusy ? "Removing...##removeYes" : "Yes, remove##removeYes"))
                {
                    removeBusy = true;
                    reader.Edit($"removing {ask.What}", ask.Remove, _ => { removeBusy = false; removeAsk = null; });
                }
            }
        }
        if (removeAsk == null) ImGui.CloseCurrentPopup();
    }

    // The PCs page's ×, as the app's.
    private void RemovePcCell(PcRow p)
    {
        var what = p.Account.Length > 0 ? $"{p.Pc} ({p.Account})" : p.Pc;
        var (pc, account) = (p.Pc, p.Account);
        RemoveX($"pc{p.Pc}|{p.Account}", "Remove this PC from the list (a PC no longer used, or renamed)", what,
            new[] { "This removes the PC's row and its last \"Check what I can see\" result. Characters and their data stay.",
                    "If the plugin still runs there, the PC comes back at its next sync." },
            async c => (await FleetEdits.RemovePc(c, pc, account)).Error);
    }

    // The Character Roster's row tools, as the app's: the drag handle (drag a row onto another in the same list to move
    // it there; off while sorted by a column or filtered) and the × that asks first.
    private long? rosterDragging;

    private void RosterRowTools(RosterRow c)
    {
        var dragOff = RosterTable.Sorted || rosterFilter.Trim().Length > 0;
        using (ImRaii.PushColor(ImGuiCol.Text, Dim))
        using (ImRaii.PushFont(Dalamud.Interface.UiBuilder.IconFont))
        {
            var grip = Dalamud.Interface.FontAwesomeIcon.GripVertical.ToIconString();
            ImGui.Selectable($"{grip}##drag{c.Cid}", rosterDragging == c.Cid, ImGuiSelectableFlags.None, ImGui.CalcTextSize(grip));
        }
        var dragged = false;
        if (!dragOff)
        {
            using var source = ImRaii.DragDropSource();
            if (source)
            {
                dragged = true;
                rosterDragging = c.Cid;
                ImGui.SetDragDropPayload("rosterRow", ReadOnlySpan<byte>.Empty, ImGuiCond.None);
                Ui.Text(c.Character);
            }
        }
        if (!dragged && ImGui.IsItemHovered()) ImGui.SetTooltip(dragOff ? (RosterTable.Sorted ? "Reset Sorting to drag characters into a new order" : "Clear the filter to drag characters into a new order") : "Drag to reorder");
        if (!dragOff && rosterDragging is long from && from != c.Cid)
        {
            using var target = ImRaii.DragDropTarget();
            if (target.Success && !ImGui.AcceptDragDropPayload("rosterRow").IsNull) MoveRosterRow(from, c.Cid);
        }
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) rosterDragging = null;
        ImGui.SameLine(0, 4 * ImGuiHelpers.GlobalScale);
        var cid = c.Cid.ToString(CultureInfo.InvariantCulture);
        RemoveX($"char{c.Cid}", $"Remove {c.Character} from the " + (WithApp ? "app and the game" : "fleet"), $"{c.Character} ({c.World})",
            new[] { "This removes the character and what is stored for it: subs, retainers (and their market listings), inventory and Free Company details. Its chart history and venture rewards are kept but don't show.",
                    "If the plugin still syncs it, it comes back at the next sync (with its chart history), so untick it in the plugin's Characters list first." },
            conn => FleetEdits.RemoveCharacter(conn, cid));
    }

    // Moves a character to where another is, within the same account when grouped (as the app's lists), and saves the
    // whole Roster order.
    private void MoveRosterRow(long from, long to)
    {
        if (reader.Roster.Data is not { } roster) return;
        var order = FleetOrder.Roster(roster, c => c.SortIndex, c => c.Character).ToList();
        var a = order.FindIndex(c => c.Cid == from);
        var b = order.FindIndex(c => c.Cid == to);
        if (a < 0 || b < 0) return;
        if (RosterTable.GroupByAccount && order[a].Account != order[b].Account) return;
        var moved = order[a];
        order.RemoveAt(a);
        order.Insert(b, moved);
        var cids = order.Select(c => Inv(c.Cid)).ToList();
        reader.Edit("the Character Roster order", async conn => { await FleetEdits.SaveOrder(conn, cids); return null; });
        rosterDragging = null;
    }

    // ---- Ticking parts off (Shopping List) ----

    private readonly Dictionary<int, (long Made, DateTime At)> madePending = new();
    private readonly Dictionary<int, int> madeTyping = new();
    // The count before "all made" was ticked, so unticking it puts that back rather than 0 (until the next read).
    private readonly Dictionary<int, long> madeBeforeAll = new();

    private long MadeOf(ShopRow p) =>
        madePending.TryGetValue(p.ItemId, out var m) && !(reader.Shopping.At > m.At) ? m.Made : p.Made;

    private void MadeCell(ShopRow p)
    {
        // What's being typed stays until the box is left (then saved).
        var made = madeTyping.TryGetValue(p.ItemId, out var typing) ? typing : (int)MadeOf(p);
        ImGui.SetNextItemWidth(60 * ImGuiHelpers.GlobalScale);
        if (Ui.InputInt($"##made{p.ItemId}", ref made, 0)) madeTyping[p.ItemId] = made;
        // Saved when the box is left, and also when it stopped being the box being typed in without being left (the
        // list was worked out again or re-sorted under it): what was typed is never just shown and not saved.
        if (ImGui.IsItemDeactivatedAfterEdit() || (madeTyping.ContainsKey(p.ItemId) && !ImGui.IsItemActive()))
        {
            madeTyping.Remove(p.ItemId);
            SaveMade(p, made);
        }
        ImGui.SameLine();
        Ui.Text($"of {Number(p.Crafts)}");
        ImGui.SameLine();
        var all = MadeOf(p) >= p.Crafts;
        if (Ui.Checkbox($"all made##allMade{p.ItemId}", ref all))
        {
            if (all) madeBeforeAll[p.ItemId] = MadeOf(p);
            var before = madeBeforeAll.TryGetValue(p.ItemId, out var b) && b < p.Crafts ? b : 0;
            if (!all) madeBeforeAll.Remove(p.ItemId);
            SaveMade(p, all ? (int)p.Crafts : (int)before);
        }
    }

    private void SaveMade(ShopRow p, int made)
    {
        made = (int)Math.Clamp(made, 0, p.Crafts);
        madePending[p.ItemId] = (made, DateTime.Now);
        var (item, crafts, ahead) = (p.ItemId, p.Crafts, partsAheadDays);
        reader.Edit($"{p.Name} made", c => FleetEdits.SaveShoppingProgress(c, item, made, crafts, ahead));
    }
}
