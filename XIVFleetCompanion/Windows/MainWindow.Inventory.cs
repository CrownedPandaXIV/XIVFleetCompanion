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
    private readonly HashSet<long> inventoryCharacters = new();
    private readonly HashSet<decimal> inventoryFcs = new();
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

    // A "Choose ... (N)" button with a list to tick, in the given order.
    private static void ChooseList<T, TKey>(string label, string id, IReadOnlyList<T> options, Func<T, TKey> key, Func<T, string> name, HashSet<TKey> chosen) where TKey : notnull
    {
        if (ImGui.Button($"{label} ({chosen.Count})##{id}")) ImGui.OpenPopup($"choose##{id}");
        using var popup = ImRaii.Popup($"choose##{id}");
        if (!popup) return;
        if (ImGui.Button("All")) foreach (var o in options) chosen.Add(key(o));
        ImGui.SameLine();
        if (ImGui.Button("None")) chosen.Clear();
        // At most 400 (scaled) tall; the rows' own height is already scaled.
        using var list = ImRaii.Child($"##chooseList{id}", new System.Numerics.Vector2(320 * ImGuiHelpers.GlobalScale, Math.Min(400 * ImGuiHelpers.GlobalScale, options.Count * ImGui.GetFrameHeightWithSpacing() + 8)), false);
        if (!list) return;
        foreach (var o in options)
        {
            var on = chosen.Contains(key(o));
            if (Ui.Checkbox($"{name(o)}##{key(o)}", ref on))
            {
                if (on) chosen.Add(key(o)); else chosen.Remove(key(o));
            }
        }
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
        // In the Roster's order.
        ChooseList("Choose characters", "invChars", roster, c => c.Cid, c => $"{c.Character} ({c.World})", inventoryCharacters);
        if (!inventoryAggregate)
        {
            ImGui.SameLine();
            CharacterInventoryTable.DrawControls();
        }
        FilterBox(ref inventoryFilter, "inventory");
        ImGui.SameLine();
        Ui.Checkbox("Aggregate totals across selected characters##invAggregate", ref inventoryAggregate);
        HideEquippedBox();
        if (inventoryCharacters.Count == 0)
        {
            Ui.Wrapped("Choose one or more characters to see what they and their retainers hold.");
            return;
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
        ChooseList("Choose Free Companies", "invFcs", fcs, f => f.FcId, f => f.Name.Length > 0 ? f.Name : $"FC {f.FcId}", inventoryFcs);
        if (!fcInventoryAggregate)
        {
            ImGui.SameLine();
            FcInventoryTable.DrawControls();
        }
        FilterBox(ref inventoryFilter, "inventory");
        ImGui.SameLine();
        Ui.Checkbox("Aggregate totals across selected FCs##invFcAggregate", ref fcInventoryAggregate);
        if (inventoryFcs.Count == 0)
        {
            Ui.Wrapped("Choose one or more Free Companies to see what their chests hold.");
            return;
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
        FleetTotalsTable.DrawControls();
        FilterBox(ref inventoryFilter, "inventory");
        HideEquippedBox();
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
        TableExportUi.Button("whereIsIt", "Where is it", () =>
        {
            var heads = new Dictionary<string, string> { ["who"] = "Character / FC", ["where"] = "Where", ["qty"] = "Quantity" };
            var rows = new List<List<string>> { new[] { "Item" }.Concat(shown.Select(k => heads[k])).ToList() };
            foreach (var item in items)
                foreach (var p in item.Places)
                    rows.Add(new[] { item.Name }.Concat(shown.Select(k => k == "who" ? $"{WhoText(p)}{(p.World.Length > 0 ? $" ({p.World})" : "")}" : k == "where" ? p.Where
                        : p.Quantity.ToString("N0", CultureInfo.CurrentCulture))).ToList());
            return rows;
        });
        if (items.Count == 0) Ui.Text("Only equipped gear matches.");
        foreach (var item in items)
        {
            // "Cobalt Ingot   1,234 in 5 places", as the app's.
            if (!ImGui.CollapsingHeader($"{item.Name}   {item.Total:N0} in {item.Places.Count} place{(item.Places.Count == 1 ? "" : "s")}##where{item.ItemId}", ImGuiTreeNodeFlags.DefaultOpen)) continue;
            var groups = whereByAccount ? FleetOrder.ByAccount(item.Places, p => p.Account) : new List<(string, List<ItemPlace>)> { ("", item.Places) };
            using var table = Ui.Table($"##whereTable{item.ItemId}|{string.Join(",", shown)}", shown.Count, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Sortable | ImGuiTableFlags.SortTristate);
            if (!table) continue;
            // The same widths in every item's table (from the widest text in all of them), so the columns line up.
            foreach (var k in shown)
            {
                var flags = whereSort is { } ws && ws.Key == k ? (ws.Ascending ? ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortAscending : ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortDescending) : ImGuiTableColumnFlags.None;
                if (k == "who") Ui.SetupColumn("Character / FC", ImGuiTableColumnFlags.WidthFixed | flags, widths[0]);
                else if (k == "where") Ui.SetupColumn("Where", ImGuiTableColumnFlags.WidthFixed | flags, widths[2]);
                else Ui.SetupColumn("Quantity", ImGuiTableColumnFlags.WidthStretch | flags);
            }
            Ui.HeadersRow();
            var specs = ImGui.TableGetSortSpecs();
            if (specs.SpecsDirty)
            {
                whereSort = specs.SpecsCount > 0 && specs.Specs.ColumnIndex < shown.Count && specs.Specs.SortDirection != ImGuiSortDirection.None
                    ? (shown[specs.Specs.ColumnIndex], specs.Specs.SortDirection != ImGuiSortDirection.Descending) : null;
                specs.SpecsDirty = false;
            }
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
                        else Ui.Text(p.Quantity.ToString("N0", CultureInfo.CurrentCulture));
                    }
                }
            }
        }
        if (more) Colored(Dim, $"The first {WhereIsItLimit} items that match; type more of the name to narrow it down.");
    }

    private static string WhoText(ItemPlace p) => p.Kind == "fc" ? $"{p.Who} (FC)" : p.Who;

    // Widths for Where is it?'s columns, worked out once per read (and again if the font size changes).
    private object? whereWidthsFor;
    private float whereWidthsFont;
    private float[] whereWidths = new float[3];

    private float[] WhereWidths(object data, List<ItemPlaces> items)
    {
        var font = ImGui.GetFontSize();
        if (ReferenceEquals(whereWidthsFor, data) && whereWidthsFont == font) return whereWidths;
        float Width(string text) => ImGui.CalcTextSize(text).X;
        var w = new[] { Width("Character / FC"), Width("World"), Width("Where") };
        foreach (var p in items.SelectMany(i => i.Places))
        {
            w[0] = Math.Max(w[0], Math.Max(Width($"{WhoText(p)} {p.World}"), Width(p.Account.Length > 0 ? p.Account : "Ungrouped")));
            w[1] = Math.Max(w[1], Width(p.World));
            w[2] = Math.Max(w[2], Width(p.Where));
        }
        // A little room between the text and the next column.
        var pad = ImGui.GetStyle().CellPadding.X * 2 + ImGui.GetStyle().ItemSpacing.X;
        whereWidths = w.Select(x => x + pad).ToArray();
        whereWidthsFor = data;
        whereWidthsFont = font;
        return whereWidths;
    }
}
