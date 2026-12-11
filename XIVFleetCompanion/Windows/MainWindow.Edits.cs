using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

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
                reader.Edit($"{r.Name}'s gear target", c => FleetEdits.SaveTarget(c, id, mode.Length > 0 ? mode : null, mode.Length > 0 || value != 0 ? value : null, crafted));
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Clear##target"))
            {
                var id = Inv(r.RetainerId);
                reader.Edit($"clearing {r.Name}'s gear target", c => FleetEdits.DeleteTarget(c, id));
                ImGui.CloseCurrentPopup();
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel##target")) ImGui.CloseCurrentPopup();
    }

    // ---- The Roster order (Roster page) ----

    private List<RosterRow>? rosterOrderDraft;

    /// <summary>Change order: the characters in Roster order, each moved up, down, or to the top, then saved in one go.</summary>
    private void DrawRosterOrder()
    {
        var draft = rosterOrderDraft!;
        Colored(Dim, "Move characters up or down, then save. The order is the Character Roster's everywhere" + (WithApp ? ", in the game and the app." : "."));
        using (ImRaii.Disabled(reader.Editing))
        {
            if (ImGui.Button("Save order##rosterOrder"))
            {
                var cids = draft.Select(c => Inv(c.Cid)).ToList();
                reader.Edit("the Character Roster order", async c => { await FleetEdits.SaveOrder(c, cids); return null; }, error => { if (error == null) rosterOrderDraft = null; });
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel##rosterOrder")) rosterOrderDraft = null;
        using var table = Ui.Table("##rosterOrder", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.ScrollY,
            new Vector2(0, Math.Max(160 * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().Y)));
        if (!table) return;
        Ui.ScrollFreeze(0, 1);
        Ui.SetupColumn("#");
        Ui.SetupColumn("Character");
        Ui.SetupColumn("Move");
        Ui.HeadersRow();
        // A move is applied after the list is drawn, so no row is drawn twice (or skipped) in the frame it's clicked.
        Action? move = null;
        for (var i = 0; i < draft.Count; i++)
        {
            var c = draft[i];
            var at = i;
            using var id = ImRaii.PushId($"order{c.Cid}");
            Ui.NextRow();
            Ui.NextColumn();
            RightNumber(i + 1, Dim);
            Ui.NextColumn();
            CharacterCell(c.Character, c.World);
            if (c.Account.Length > 0)
            {
                ImGui.SameLine();
                Colored(Dim, $"· {c.Account}");
            }
            Ui.NextColumn();
            using (ImRaii.Disabled(i == 0))
            {
                if (ImGui.SmallButton("Up")) move = () => (draft[at - 1], draft[at]) = (draft[at], draft[at - 1]);
                ImGui.SameLine();
                if (ImGui.SmallButton("To top")) move = () => { draft.RemoveAt(at); draft.Insert(0, c); };
            }
            ImGui.SameLine();
            using (ImRaii.Disabled(i == draft.Count - 1))
            {
                if (ImGui.SmallButton("Down")) move = () => (draft[at + 1], draft[at]) = (draft[at], draft[at + 1]);
            }
        }
        move?.Invoke();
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
        Ui.InputInt("days##staleDays", ref staleDaysDraft, 1);
        staleDaysDraft = Math.Clamp(staleDaysDraft, 1, FleetEdits.MaxStaleDays);
        ImGui.SameLine();
        using (ImRaii.Disabled(reader.Editing || staleDaysDraft == current))
        {
            if (ImGui.Button("Save##staleDays"))
            {
                var days = staleDaysDraft;
                reader.Edit("the unsold days", c => FleetEdits.SaveStaleDays(c, days));
            }
        }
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
        Colored(Dim, "·");
        ImGui.SameLine();
        Ui.Text("Buy enough for");
        // The box follows what was read until it's changed here.
        if (restockShown != target) { restockShown = target; restockDraft = target; }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90 * ImGuiHelpers.GlobalScale);
        Ui.InputInt("##restockDays", ref restockDraft, 1);
        restockDraft = Math.Clamp(restockDraft, 1, FleetEdits.MaxRestockDays);
        ImGui.SameLine();
        Ui.Text("days");
        if (restockDraft != target)
        {
            ImGui.SameLine();
            using (ImRaii.Disabled(reader.Editing))
            {
                if (ImGui.Button("Save##restockDays"))
                {
                    var days = restockDraft;
                    reader.Edit("the Supplies days", c => FleetEdits.SaveSupplyDays(c, window, days));
                }
            }
        }
        if (EditLineShown)
        {
            ImGui.SameLine();
            EditLine();
        }
    }

    // ---- Removing a PC (PCs page) ----

    private string? pcToRemove;

    private void RemovePcCell(PcRow p)
    {
        var key = $"{p.Pc}|{p.Account}";
        if (pcToRemove != key)
        {
            if (ImGui.SmallButton($"Remove##pc{key}")) pcToRemove = key;
            Hover("Remove this PC from the list (a PC no longer used, or renamed)\nThis removes the PC's row and its last \"Check what I can see\" result. Characters and their data stay.\n" +
                  "If the plugin still runs there, the PC comes back at its next sync.");
            return;
        }
        using (ImRaii.PushColor(ImGuiCol.Button, Red with { W = 0.6f }))
        {
            if (ImGui.SmallButton($"Remove it##pcSure{key}"))
            {
                var (pc, account) = (p.Pc, p.Account);
                reader.Edit($"removing {pc}", async c => (await FleetEdits.RemovePc(c, pc, account)).Error);
                pcToRemove = null;
            }
        }
        ImGui.SameLine();
        if (ImGui.SmallButton($"Keep##pcKeep{key}")) pcToRemove = null;
    }

    private long? characterToRemove;

    // The Character Roster's Remove, as the app's: asks first, naming the character and what goes.
    private void RemoveCharacterCell(RosterRow c)
    {
        if (characterToRemove != c.Cid)
        {
            if (ImGui.SmallButton($"Remove##char{c.Cid}")) characterToRemove = c.Cid;
            Hover("This removes the character and what is stored for it: subs, retainers (and their market listings), inventory and Free Company details. " +
                  "Its chart history and venture rewards are kept but don't show.\nIf the plugin still syncs it, it comes back at the next sync (with its chart history), so untick it in the plugin's Characters list first.");
            return;
        }
        using (ImRaii.PushColor(ImGuiCol.Button, Red with { W = 0.6f }))
        {
            if (ImGui.SmallButton($"Remove {c.Character}##charSure{c.Cid}"))
            {
                var (cid, name) = (c.Cid.ToString(CultureInfo.InvariantCulture), c.Character);
                reader.Edit($"removing {name}", async conn => await FleetEdits.RemoveCharacter(conn, cid));
                characterToRemove = null;
            }
        }
        Hover("Can't be undone. If a game still syncs this character, it comes back at the next sync.");
        ImGui.SameLine();
        if (ImGui.SmallButton($"Keep##charKeep{c.Cid}")) characterToRemove = null;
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
