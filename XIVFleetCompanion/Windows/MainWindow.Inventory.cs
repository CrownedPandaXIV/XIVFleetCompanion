using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XIVFleetCompanion.Windows;

// 2.x, the Inventory page, as the app's Inventory tab: Characters (what chosen characters and their retainers hold),
// Free Companies (chosen FC chests, tabs 1 to 5), Fleet totals (each item across the fleet) and Where is it? (find an
// item by name, with every place it sits). Read on demand (FleetReader's inventory reads), not on a timer, except
// every minute while a sub-page is shown; item names come from the game's own files.
public partial class MainWindow
{
    // In the order chosen (the chips' order), as the app's.
    private readonly List<long> inventoryCharacters = new();
    private readonly List<decimal> inventoryFcs = new();
    private readonly Dictionary<string, string> pickerQuery = new();
    private readonly HashSet<string> pickerOpen = new();
    private string inventoryFilter = "";
    // The lists these tabs show, worked out again only when what was read, the search or Hide equipped gear changes
    // (not every frame: "All" characters can be tens of thousands of stacks).
    private readonly Memo<List<HoldingRow>> characterHoldingsShown = new(), fcHoldingsShown = new();
    private readonly Memo<List<ItemTotalRow>> fleetTotalsShown = new();
    private readonly Memo<List<(int Id, string Name)>> whereMatches = new();
    private readonly Memo<(List<ItemPlaces> All, List<ItemPlaces> Items, float[] Widths)> whereShown = new();
    private readonly Memo<List<ItemTotalRow>> characterAggregateShown = new(), fcAggregateShown = new();
    // "Aggregate totals across selected characters": one row per item (HQ apart), as the app.
    private bool inventoryAggregate, fcInventoryAggregate;
    private string whereIsItSearch = "";
    private bool whereByAccount = true;
    private FleetTable<HoldingRow>? characterInventoryTable;
    private FleetTable<HoldingRow>? fcInventoryTable;
    private FleetTable<ItemTotalRow>? fleetTotalsTable;

    private static string ItemName(int itemId, bool hq)
    {
        var name = GameNames.Item(itemId);
        if (name.Length == 0) name = $"Item {itemId}";
        return hq ? $"{name} (HQ)" : name;
    }

    private FleetTable<HoldingRow> CharacterInventoryTable => characterInventoryTable ??= new FleetTable<HoldingRow>("inventoryCharacters", plugin.Configuration,
        new List<FleetColumn<HoldingRow>>
        {
            new("character", "Character", h => CharacterCell(h.Who, h.World), h => h.Who),
            new("location", "Location", h => Ui.Text(FleetOrder.CharacterLocation(h)), h => FleetOrder.CharacterLocation(h)),
            new("item", "Item", h => Ui.Text(ItemName(h.ItemId, h.Hq)), h => ItemName(h.ItemId, h.Hq), Locked: true),
            new("quantity", "Quantity", h => RightNumber(h.Quantity), h => h.Quantity),
        });

    private FleetTable<HoldingRow> FcInventoryTable => fcInventoryTable ??= new FleetTable<HoldingRow>("inventoryFcs", plugin.Configuration,
        new List<FleetColumn<HoldingRow>>
        {
            new("fc", "FC", h => Ui.Text(h.Who), h => h.Who),
            new("tab", "Tab", h => Ui.Text($"Tab {h.Container - 20000 + 1}"), h => h.Container),
            new("item", "Item", h => Ui.Text(ItemName(h.ItemId, h.Hq)), h => ItemName(h.ItemId, h.Hq), Locked: true),
            new("quantity", "Quantity", h => RightNumber(h.Quantity), h => h.Quantity),
        });

    private FleetTable<ItemTotalRow> FleetTotalsTable => fleetTotalsTable ??= new FleetTable<ItemTotalRow>("inventoryTotals", plugin.Configuration,
        new List<FleetColumn<ItemTotalRow>>
        {
            new("item", "Item", t => Ui.Text(ItemName(t.ItemId, t.Hq)), t => ItemName(t.ItemId, t.Hq), Locked: true),
            new("total", "Total quantity", t => RightNumber(t.Total), t => t.Total),
        });

    private void DrawInventory()
    {
        reader.ReadIfDue(withLists: true); // the characters and FCs to choose from
        using var tabs = ImRaii.TabBar("##inventoryTabs");
        if (!tabs) return;
        // Where Is It? first, as the app's.
        using (var tab = ImRaii.TabItem("Where Is It?"))
        {
            if (tab) DrawWhereIsIt();
        }
        using (var tab = ImRaii.TabItem("Character"))
        {
            if (tab) DrawCharacterInventory();
        }
        using (var tab = ImRaii.TabItem("FC"))
        {
            if (tab) DrawFcInventory();
        }
        using (var tab = ImRaii.TabItem("Fleet"))
        {
            if (tab) DrawFleetTotals();
        }
    }

    // As the app's pickers: what's chosen as chips (× to take one off), then a search box; typing (or clicking in it) lists
    // what matches, and a click adds it.
    private void ChipPicker<TKey>(string id, string hint, float width, IReadOnlyList<(TKey Key, string Label, string Search)> options, List<TKey> chosen)
        where TKey : notnull
    {
        var scale = ImGuiHelpers.GlobalScale;
        TKey? remove = default;
        var removing = false;
        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        var first = true;
        foreach (var key in chosen)
        {
            var label = options.FirstOrDefault(o => o.Key.Equals(key)).Label ?? key.ToString() ?? "";
            var chipWidth = ImGui.CalcTextSize(label).X + ImGui.CalcTextSize("×").X + ImGui.GetStyle().FramePadding.X * 4 + 6 * scale;
            if (!first)
            {
                ImGui.SameLine(0, 6 * scale);
                if (ImGui.GetCursorPosX() + chipWidth > right) ImGui.NewLine();
            }
            first = false;
            var frame = ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg];
            using (ImRaii.PushColor(ImGuiCol.Button, frame).Push(ImGuiCol.ButtonHovered, frame).Push(ImGuiCol.ButtonActive, frame))
                Ui.SmallButton($"{label}##chip{id}{key}");
            ImGui.SameLine(0, 0);
            using (ImRaii.PushColor(ImGuiCol.Button, frame))
            {
                if (Ui.SmallButton($"×##chipX{id}{key}")) { remove = key; removing = true; }
            }
            Hover("Remove");
        }
        if (removing) chosen.Remove(remove!);
        var query = pickerQuery.GetValueOrDefault(id, "");
        ImGui.SetNextItemWidth(width * scale);
        if (ImGui.InputTextWithHint($"##pick{id}", hint, ref query, 64)) pickerOpen.Add(id);
        var active = ImGui.IsItemActive();
        if (active) pickerOpen.Add(id);
        pickerQuery[id] = query;
        if (!pickerOpen.Contains(id)) return;
        var matches = options.Where(o => !chosen.Contains(o.Key) && FleetOrder.MatchesWords(o.Search, query)).ToList();
        if (matches.Count == 0) { if (!active) pickerOpen.Remove(id); return; }
        var rowHeight = ImGui.GetTextLineHeightWithSpacing();
        var listHovered = false;
        using (var list = ImRaii.Child($"##pickList{id}", new System.Numerics.Vector2(width * scale, Math.Min(220 * scale, matches.Count * rowHeight + 8)), true))
        {
            if (list)
                foreach (var m in matches)
                    if (Ui.Selectable($"{m.Label}##pickItem{id}{m.Key}", false))
                    {
                        chosen.Add(m.Key);
                        pickerQuery[id] = "";
                        pickerOpen.Remove(id);
                    }
        }
        listHovered = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem | ImGuiHoveredFlags.ChildWindows);
        if (!active && !listHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) pickerOpen.Remove(id);
    }

    // "Hide equipped gear": one choice for Characters, Fleet totals and Where is it?, saved.
    private void HideEquippedBox()
    {
        ImGui.SameLine();
        var hide = plugin.Configuration.HideEquippedGear;
        if (Ui.Checkbox("Hide equipped gear##hideEquipped", ref hide))
        {
            plugin.Configuration.HideEquippedGear = hide;
            plugin.Configuration.Save();
        }
        Hover("Leave out gear being worn by the characters and their retainers.");
    }

    private static string Ids<TKey>(IEnumerable<TKey> ids) => string.Join(",", ids.OrderBy(x => x));

    private void DrawCharacterInventory()
    {
        var roster = reader.Roster.Data ?? new List<RosterRow>();
        // In the Roster's order, as the app's picker.
        ChipPicker("invChars", "Search characters to add...", 260, FleetOrder.Roster(roster, c => c.SortIndex, c => c.Character)
            .Select(c => (c.Cid, $"{c.Character} ({c.World})", $"{c.Character} ({c.World})")).ToList(), inventoryCharacters);
        if (inventoryCharacters.Count == 0)
        {
            // When the list to choose from was read, then what to do, as the app's.
            ReadLine(reader.Roster, FleetReader.ListsEvery);
            Ui.Wrapped("Choose one or more characters to see what they and their retainers hold.");
            return;
        }
        // The rest only once something is chosen, on a line under the picker, as the app's.
        FilterBox(ref inventoryFilter, "inventory", sameLine: false);
        ImGui.SameLine(0, 16 * ImGuiHelpers.GlobalScale);
        Ui.Checkbox("Aggregate totals across selected characters##invAggregate", ref inventoryAggregate);
        HideEquippedBox();
        if (!inventoryAggregate)
        {
            ImGui.SameLine(0, 16 * ImGuiHelpers.GlobalScale);
            CharacterInventoryTable.DrawControls();
        }
        var ids = inventoryCharacters.ToArray();
        var key = "characters:" + Ids(ids);
        reader.ReadHoldingsIfDue(key, "kind <> 'fc' AND container <> 2000", "owner_cid", ids.Cast<object>().ToList());
        DrawHoldings(key, "bags", CharacterInventoryTable, characterHoldingsShown, rows => rows
            .Where(h => !(plugin.Configuration.HideEquippedGear && h.Equipped))
            .OrderBy(h => h.SortIndex).ThenBy(h => h.Who).ThenBy(h => h.Kind == "retainer" ? 1 : 0).ThenBy(h => h.HireOrder)
            .ThenBy(h => FleetOrder.CharacterLocation(h)).ThenBy(h => ItemName(h.ItemId, h.Hq)).ToList(),
            aggregate: inventoryAggregate ? characterAggregateShown : null);
    }

    // The aggregate view: always Item and Quantity, most held first, then by name (as the app).
    private static void DrawAggregate(List<ItemTotalRow> totals)
    {
        using var table = Ui.Table("##invAggregate", 2, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollY);
        if (!table) return;
        Ui.SetupColumn("Item");
        Ui.SetupColumn("Quantity");
        Ui.HeadersRow();
        foreach (var t in totals)
        {
            Ui.NextRow();
            Ui.NextColumn(); Ui.Text(ItemName(t.ItemId, t.Hq));
            Ui.NextColumn(); RightNumber(t.Total);
        }
    }

    private void DrawFcInventory()
    {
        var fcs = reader.Fcs.Data ?? new List<FcRow>();
        var roster = reader.Roster.Data ?? new List<RosterRow>();
        // "FC name (Member, Member — World)", as the app's: Free Company names aren't unique.
        ChipPicker("invFcs", "Search FCs by name, member, or world...", 320, fcs.Select(f =>
        {
            var world = GameNames.World(f.HomeWorld);
            var members = roster.Where(c => c.FcName == f.Name && c.World == world).Select(c => c.Character).Distinct().OrderBy(n => n, StringComparer.CurrentCulture).ToList();
            var name = f.Name.Length > 0 ? f.Name : $"FC {f.FcId}";
            var label = members.Count > 0 ? $"{name} ({string.Join(", ", members)} — {world})" : $"{name} ({world})";
            return (f.FcId, label, $"{name} {string.Join(" ", members)} {world}");
        }).ToList(), inventoryFcs);
        if (inventoryFcs.Count == 0)
        {
            ReadLine(reader.Fcs, FleetReader.ListsEvery);
            Ui.Wrapped("Choose one or more Free Companies to see what their chests hold.");
            return;
        }
        FilterBox(ref inventoryFilter, "inventory", sameLine: false);
        ImGui.SameLine(0, 16 * ImGuiHelpers.GlobalScale);
        Ui.Checkbox("Aggregate totals across selected FCs##invFcAggregate", ref fcInventoryAggregate);
        if (!fcInventoryAggregate)
        {
            ImGui.SameLine(0, 16 * ImGuiHelpers.GlobalScale);
            FcInventoryTable.DrawControls();
        }
        var ids = inventoryFcs.ToArray();
        var key = "fcs:" + Ids(ids);
        reader.ReadHoldingsIfDue(key, "kind = 'fc' AND container BETWEEN 20000 AND 20004", "fc_id", ids.Cast<object>().ToList());
        DrawHoldings(key, "chests", FcInventoryTable, fcHoldingsShown, rows => rows.OrderBy(h => h.Who).ThenBy(h => h.Container).ThenBy(h => ItemName(h.ItemId, h.Hq)).ToList(),
            " The chest may be empty, or Allagan Tools hasn't seen it yet: it only knows a Free Company chest once it has been opened in the game.",
            fcInventoryAggregate ? fcAggregateShown : null);
    }

    // What the Inventory page read for key, or why not yet.
    // emptyNote: said after "Nothing held." (the FC chests: why one may be empty, as the app).
    // what: "bags" or "chests", for the error ("Couldn't load these bags: ...", as the app's).
    private void DrawHoldings(string key, string what, FleetTable<HoldingRow> table, Memo<List<HoldingRow>> shown, Func<IEnumerable<HoldingRow>, List<HoldingRow>> order, string emptyNote = "",
        Memo<List<ItemTotalRow>>? aggregate = null)
    {
        if (reader.HoldingsKey != key || reader.Holdings.Data == null)
        {
            if (reader.HoldingsKey == key && reader.Holdings.Error != null) Colored(Amber, $"Couldn't load these {what}: {reader.Holdings.Error}");
            else Ui.Text("Loading...");
            return;
        }
        ReadLine(reader.Holdings, FleetReader.ListsEvery);
        var data = reader.Holdings.Data;
        var list = shown.Get(() => order(data.Where(h => Matches(inventoryFilter, ItemName(h.ItemId, h.Hq), h.Who, h.Place))),
            data, inventoryFilter, plugin.Configuration.HideEquippedGear);
        if (list.Count == 0) { Ui.Wrapped(inventoryFilter.Length > 0 ? "Nothing matches." : "Nothing held." + emptyNote); return; }
        if (aggregate != null)
        {
            DrawAggregate(aggregate.Get(() => list.GroupBy(h => (h.ItemId, h.Hq))
                .Select(g => new ItemTotalRow(g.Key.ItemId, g.Key.Hq, g.Sum(h => h.Quantity)))
                .OrderByDescending(t => t.Total).ThenBy(t => ItemName(t.ItemId, t.Hq), StringComparer.CurrentCulture).ToList(), list));
            return;
        }
        table.Draw(list);
    }

    private void DrawFleetTotals()
    {
        reader.ReadItemTotalsIfDue();
        // Filter, Hide equipped gear, then Columns and Export, as the app's.
        FilterBox(ref inventoryFilter, "inventory", sameLine: false);
        HideEquippedBox();
        ImGui.SameLine(0, 16 * ImGuiHelpers.GlobalScale);
        FleetTotalsTable.DrawControls();
        ReadLine(reader.ItemTotals, FleetReader.ListsEvery);
        var read = reader.ItemTotals.Data;
        if (read == null) return;
        var hide = plugin.Configuration.HideEquippedGear;
        var totalsShown = fleetTotalsShown.Get(() =>
        {
            var totals = read;
            // Hiding equipped gear counts only what isn't being worn; an item that is only worn drops out.
            if (hide) totals = totals.Select(t => t with { Total = t.Total - t.Equipped, Equipped = 0 }).Where(t => t.Total > 0).ToList();
            // The most held first, as the app.
            return totals.Where(t => Matches(inventoryFilter, ItemName(t.ItemId, t.Hq)))
                .OrderByDescending(t => t.Total).ThenBy(t => ItemName(t.ItemId, t.Hq)).ToList();
        }, read, inventoryFilter, hide);
        if (totalsShown.Count == 0) { Ui.Text(inventoryFilter.Length > 0 ? "Nothing matches." : "Nothing held."); return; }
        FleetTotalsTable.Draw(totalsShown);
    }

    private const int WhereIsItLimit = 50;

    // Where Is It?'s columns, as the app's (only for the Columns list: the rows are drawn below, one table per item).
    private FleetTable<ItemPlace>? whereColumns;
    private FleetTable<ItemPlace> WhereColumns => whereColumns ??= new FleetTable<ItemPlace>("whereIsIt", plugin.Configuration, new List<FleetColumn<ItemPlace>>
    {
        new("who", "Character / FC", _ => { }, Locked: true),
        new("where", "Where", _ => { }),
        new("qty", "Quantity", _ => { }),
    });
    // The column every item's table is sorted by (a heading clicked in any of them), as the app's one sort for all.
    private (string Key, bool Ascending)? whereSort;
    // The items Where Is It? showed last, for its Export button (drawn above them).
    private List<ItemPlaces> whereExport = new();

    private void DrawWhereIsIt()
    {
        reader.ReadHeldItemsIfDue();
        ImGui.SetNextItemWidth(280 * ImGuiHelpers.GlobalScale);
        ImGui.InputTextWithHint("##whereIsIt", "Item name, e.g. Cobalt Ingot", ref whereIsItSearch, 64);
        ImGui.SameLine();
        Ui.Checkbox("Group by account##whereIsIt", ref whereByAccount);
        HideEquippedBox();
        ImGui.SameLine();
        WhereColumns.ColumnsButton();
        // Export beside Columns, as the app's; it exports the items shown last.
        ImGui.SameLine();
        TableExportUi.Button("whereIsIt", "Where is it", () =>
        {
            var shownNow = WhereColumns.Shown().Select(c => c.Key).ToList();
            var heads = new Dictionary<string, string> { ["who"] = "Character / FC", ["where"] = "Where", ["qty"] = "Quantity" };
            var rows = new List<List<string>> { new[] { "Item" }.Concat(shownNow.Select(k => heads[k])).ToList() };
            foreach (var item in whereExport)
                foreach (var p in item.Places)
                    rows.Add(new[] { item.Name }.Concat(shownNow.Select(k => k == "who" ? $"{WhoText(p)}{(p.World.Length > 0 ? $" ({p.World})" : "")}" : k == "where" ? p.Where
                        : p.Quantity.ToString("N0", CultureInfo.CurrentCulture))).ToList());
            return rows;
        });
        whereExport = new List<ItemPlaces>();
        var held = reader.HeldItems.Data;
        var term = whereIsItSearch.Trim();
        if (term.Length >= 2 && held == null && reader.HeldItems.Error == null)
        {
            ImGui.SameLine();
            Colored(Dim, "Searching...");
        }
        if (reader.HeldItems.Error != null) Colored(Amber, $"Search failed: {reader.HeldItems.Error}");
        if (term.Length < 2)
        {
            Ui.Wrapped("Type at least two letters of an item's name to see every place the fleet holds it: bags, saddlebags, " +
                              "armoury, retainers (and what they have for sale) and the Free Company chests. HQ copies count with the normal ones.");
            return;
        }
        if (held == null) return;

        // Which held items match, by their names in the game's files.
        var matches = whereMatches.Get(() => held.Select(id => (Id: id, Name: GameNames.Item(id)))
            .Where(x => FleetOrder.MatchesWords(x.Name, term))
            .OrderBy(x => x.Name, StringComparer.CurrentCulture).ToList(), held, term);
        if (matches.Count == 0) { Ui.Text("Nothing the fleet holds matches."); return; }
        var more = matches.Count > WhereIsItLimit;
        var ids = matches.Take(WhereIsItLimit).Select(x => x.Id).OrderBy(x => x).ToArray();
        var key = "where:" + string.Join(",", ids);
        reader.ReadHoldingsIfDue(key, "NOT money", "item_id", ids.Cast<object>().ToList());
        if (reader.HoldingsKey != key || reader.Holdings.Data == null)
        {
            if (reader.HoldingsKey == key && reader.Holdings.Error != null) Colored(Amber, $"Search failed: {reader.Holdings.Error}");
            else Colored(Dim, "Searching...");
            return;
        }

        using var child = ImRaii.Child("##whereResults", System.Numerics.Vector2.Zero, false);
        if (!child.Success) return;
        var stacks = reader.Holdings.Data;
        var (all, items, widths) = whereShown.Get(() =>
        {
            var all = FleetOrder.WhereIsIt(stacks, id => ItemName(id, false)).ToList();
            // Hiding equipped gear leaves out the places where it's being worn, and the items held only as worn gear. The
            // widths come from everything, so the columns don't move when it's ticked.
            var items = plugin.Configuration.HideEquippedGear
                ? FleetOrder.WhereIsIt(stacks.Where(h => !h.Equipped), id => ItemName(id, false)).ToList()
                : all;
            return (all, items, WhereWidths(stacks, all));
        }, stacks, plugin.Configuration.HideEquippedGear, ImGui.GetFontSize());
        var shown = WhereColumns.Shown().Select(c => c.Key).ToList();
        whereExport = items;
        if (items.Count == 0) { Ui.Text("Only equipped gear matches."); return; }
        // Above the table (which fills the space left and scrolls), so it stays in view.
        if (more) Colored(Dim, $"The first {WhereIsItLimit} items that match; type more of the name to narrow it down.");
        // One table for every item, each item a heading row in it, so every row shares the same columns (their widths
        // and a sort), with the column titles kept at the top while it scrolls.
        var tableRight = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        using var table = Ui.Table($"##whereTable|{string.Join(",", shown)}", shown.Count, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Sortable | ImGuiTableFlags.SortTristate | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollY);
        if (!table) return;
        Ui.ScrollFreeze(0, 1);
        // Widths from the widest text in all the items.
        foreach (var k in shown)
        {
            var flags = whereSort is { } ws && ws.Key == k ? (ws.Ascending ? ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortAscending : ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortDescending) : ImGuiTableColumnFlags.None;
            if (k == "who") Ui.SetupColumn("Character / FC", ImGuiTableColumnFlags.WidthFixed | flags, widths[0]);
            else if (k == "where") Ui.SetupColumn("Where", ImGuiTableColumnFlags.WidthFixed | flags, widths[2]);
            else Ui.SetupColumn("Quantity", ImGuiTableColumnFlags.WidthFixed | flags, widths[3]);
        }
        Ui.HeadersRow();
        var specs = ImGui.TableGetSortSpecs();
        if (specs.SpecsDirty)
        {
            whereSort = specs.SpecsCount > 0 && specs.Specs.ColumnIndex < shown.Count && specs.Specs.SortDirection != ImGuiSortDirection.None
                ? (shown[specs.Specs.ColumnIndex], specs.Specs.SortDirection != ImGuiSortDirection.Descending) : null;
            specs.SpecsDirty = false;
        }
        var headingHeight = ImGui.GetFrameHeight() + 2 * ImGui.GetStyle().CellPadding.Y;
        foreach (var item in items)
        {
            // "Cobalt Ingot  1,234 in 5 places": the name as a heading and the count dim after it, as the app's.
            Ui.NextRow(headingHeight);
            Ui.SetColumnIndex(0);
            Ui.SetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(ImGuiCol.WindowBg));
            FleetTable<ItemPlace>.DrawHeading(item.Name, $"  {item.Total:N0} in {item.Places.Count} place{(item.Places.Count == 1 ? "" : "s")}", tableRight);
            var groups = whereByAccount ? FleetOrder.ByAccount(item.Places, p => p.Account) : new List<(string, List<ItemPlace>)> { ("", item.Places) };
            foreach (var (label, unsorted) in groups)
            {
                if (whereByAccount)
                {
                    Ui.NextRow();
                    Ui.SetColumnIndex(0);
                    Ui.SetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(ImGuiCol.TableHeaderBg));
                    Ui.Text(label);
                }
                IEnumerable<ItemPlace> places = unsorted;
                if (whereSort is { } sort)
                {
                    Func<ItemPlace, IComparable> by = sort.Key == "who" ? p => p.Who : sort.Key == "where" ? p => p.Where : p => p.Quantity;
                    places = sort.Ascending ? places.OrderBy(by) : places.OrderByDescending(by);
                }
                foreach (var p in places)
                {
                    Ui.NextRow();
                    foreach (var k in shown)
                    {
                        Ui.NextColumn();
                        if (k == "who") CharacterCell(WhoText(p), p.World);
                        else if (k == "where") Ui.Text(p.Where);
                        else TableCells.Right(p.Quantity.ToString("N0", CultureInfo.CurrentCulture));
                    }
                }
            }
        }
    }

    private static string WhoText(ItemPlace p) => p.Kind == "fc" ? $"{p.Who} (FC)" : p.Who;

    // Widths for Where is it?'s columns, worked out once per read (and again if the font size changes).
    private object? whereWidthsFor;
    private float whereWidthsFont;
    private float[] whereWidths = new float[4];

    private float[] WhereWidths(object data, List<ItemPlaces> items)
    {
        var font = ImGui.GetFontSize();
        if (ReferenceEquals(whereWidthsFor, data) && whereWidthsFont == font) return whereWidths;
        float Width(string text) => ImGui.CalcTextSize(text).X;
        // The titles as drawn (in capitals), so a short column's title isn't cut off.
        var w = new[] { Width("CHARACTER / FC"), Width("WORLD"), Width("WHERE"), Width("QUANTITY") };
        foreach (var p in items.SelectMany(i => i.Places))
        {
            w[0] = Math.Max(w[0], Math.Max(Width($"{WhoText(p)} {p.World}"), Width(p.Account.Length > 0 ? p.Account : "Ungrouped")));
            w[1] = Math.Max(w[1], Width(p.World));
            w[2] = Math.Max(w[2], Width(p.Where));
            w[3] = Math.Max(w[3], Width(p.Quantity.ToString("N0", CultureInfo.CurrentCulture)) + TableCells.RightGap);
        }
        // A little room between the text and the next column.
        var pad = ImGui.GetStyle().CellPadding.X * 2 + ImGui.GetStyle().ItemSpacing.X;
        whereWidths = w.Select(x => x + pad).ToArray();
        whereWidthsFor = data;
        whereWidthsFont = font;
        return whereWidths;
    }
}
