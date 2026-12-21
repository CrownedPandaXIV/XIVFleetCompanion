using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace XIVFleetCompanion.Windows;

// 2.x Shopping List stage, the Parts page's Shopping List tab, as the app's (Parts tab → Shopping List): the sub parts
// to craft (those no spare or old part covers, with Look ahead's too), everything to craft on the way, and the raw
// materials and crystals to gather or buy, less what the fleet holds; with Live Market Prices on, what buying instead
// costs. Worked out in the background (ShoppingMath) from the Parts page's needs, the game's own recipes and what the
// database says is held, whenever one of them or a choice here changes. Ticking parts off as they're made is done in
// the app for now; the ticks show here.
public partial class MainWindow
{
    private ShoppingResult? shoppingList;
    // Why the list couldn't be worked out again (the last one stays on screen, as the app's).
    private string? shoppingError;
    private object? shoppingKey;
    private volatile bool shoppingWorking;
    private FleetTable<ShopRow>? shopPartsTable, shopPartsPricedTable, shopBuyTable;
    // Craft first, Gather or buy and Crystals, with and without the market columns, by their saved names.
    private readonly Dictionary<string, FleetTable<ShopRow>> shopItemTables = new();

    // Universalis for the Shopping List: the places it knows, and one place's listings (kept for 30 minutes, shared with
    // the Gil & Market page's).
    private sealed class ShoppingUniversalis : IShoppingMarket
    {
        private readonly Universalis universalis;
        public ShoppingUniversalis(Universalis universalis) => this.universalis = universalis;
        public Dictionary<string, (string Name, string Dc, string Region)> Places() => universalis.PlacesAsync().GetAwaiter().GetResult();
        public (Dictionary<int, List<MarketListing>> Listings, (string Problem, DateTime Since)? Stale) ListingsIn(string scope, List<int> ids) =>
            universalis.ListingsInAsync(scope, ids).GetAwaiter().GetResult();
    }

    // The choices just made here, shown until the database has them (or 15 seconds have passed, so a change made on
    // another PC or in the app meanwhile wins).
    private ShoppingChoices? shoppingChoicesHere;
    private DateTime shoppingChoicesAt;

    // Buy from vendors, Show items already held in full and Prices from: shared by every PC and the app (in the
    // database); before anyone chose, this PC's own earlier choice.
    private ShoppingChoices ShoppingChoicesNow(ShoppingRead shop)
    {
        if (shoppingChoicesHere != null && (Equals(shop.Choices, shoppingChoicesHere) || DateTime.UtcNow - shoppingChoicesAt > TimeSpan.FromSeconds(15)))
            shoppingChoicesHere = null;
        var config = plugin.Configuration;
        return shoppingChoicesHere ?? shop.Choices ?? new ShoppingChoices(config.ShoppingBuyFromVendors, config.ShoppingShowHeld, config.ShoppingPriceScope);
    }

    private void ChooseShopping(ShoppingChoices choices)
    {
        shoppingChoicesHere = choices;
        shoppingChoicesAt = DateTime.UtcNow;
        reader.Edit("Shopping List choices", async conn => { await FleetEdits.SaveShoppingChoices(conn, choices); return null; });
    }

    // Works the list out again in the background when the parts, the routes (Look ahead), what's held or a choice changed.
    private void UpdateShopping(PartsRead parts, ShoppingRead shop)
    {
        var routes = reader.Routes.Data;
        var choices = ShoppingChoicesNow(shop);
        var key = (parts, routes, shop, partsAheadDays, choices.BuyFromVendors, choices.PriceScope);
        if (shoppingWorking || Equals(shoppingKey, key)) return;
        shoppingWorking = true;
        var days = partsAheadDays;
        var buy = choices.BuyFromVendors;
        var scope = choices.PriceScope;
        var now = NowMs;
        var universalis = reader.UniversalisClient;
        Task.Run(() =>
        {
            try
            {
                var game = GameNames.ShopGame();
                if (game == null)
                {
                    shoppingList = new ShoppingResult { Error = "The crafting data couldn't be read from the game's files." };
                    return;
                }
                var longest = ShoppingMath.LongestAhead(days, shop.Progress);
                var needs = longest == 0 || parts.Inputs == null || routes == null
                    ? parts.Needs
                    : PartsPlanner.Plan(parts.Inputs, SubRoutes.Upcoming(routes.Subs, now, longest));
                shoppingError = null;
                shoppingList = ShoppingMath.Make(needs, now, days, shop.Progress, game, shop.Held, buy,
                    shop.LivePrices ? new ShoppingUniversalis(universalis) : null, shop.Worlds, shop.Exclude, scope);
                // The ticks checked against the list are saved back, as the app does, so old ticks don't count later.
                if (shoppingList.ProgressToSave is { } checkedTicks)
                {
                    var from = shop.Progress;
                    reader.SaveQuietly(c => FleetEdits.SaveCheckedShoppingProgress(c, from, checkedTicks));
                }
            }
            catch (Exception ex)
            {
                // A list worked out before stays on screen, as the app's.
                if (shoppingList is { Error: null }) shoppingError = ex.Message;
                else shoppingList = new ShoppingResult { Error = $"Failed to load the shopping list: {ex.Message}" };
            }
            finally
            {
                shoppingKey = key;
                shoppingWorking = false;
            }
        });
    }

    // A note in the softer colour, wrapped to the window.
    private void Note(string text)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, Dim))
            Ui.Wrapped(text);
    }

    // A note made of coloured runs (null: the softer colour), wrapped word by word to the window.
    private void WrappedRuns(IEnumerable<(string Text, Vector4? Color)> runs)
    {
        var right = ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX();
        var first = true;
        foreach (var (text, color) in runs)
            foreach (var word in Regex.Split(text, @"(?<= )"))
            {
                if (word.Length == 0) continue;
                if (!first)
                {
                    ImGui.SameLine(0, 0);
                    if (ImGui.GetCursorPosX() + ImGui.CalcTextSize(word.TrimEnd()).X > right) ImGui.NewLine();
                }
                Colored(color ?? Dim, word);
                first = false;
            }
    }

    // ---- Cells ----

    private static string HeldText(List<HeldPlace> places) =>
        string.Join("\n", places.GroupBy(p => p.Who).Select(g => $"{g.Key}: {string.Join(", ", g.Select(p => $"{p.Where} ({Number(p.Qty)})"))}"));

    // Where it's held: one character (or Free Company) in full; more as "3 places", each on hover.
    private void HeldCell(ShopRow r)
    {
        if (r.Places.Count == 0) return;
        var who = r.Places.Select(p => p.Who).Distinct().Count();
        if (who == 1) Ui.Text(HeldText(r.Places));
        else
        {
            Colored(Dim, $"{who} places");
            Hover(HeldText(r.Places));
        }
    }

    private void ShopGil(double? gil)
    {
        if (gil is double g) GilCell((long)SubRoutes.Round(g));
    }

    // The cheapest listing in gold, with its world when prices are from a data center or region; "none listed" when
    // nobody sells it there; "only 3 of 5 for sale" when fewer are up than needed. Hover: what buying all those costs.
    private void MarketCell(ShopRow r, string? kind)
    {
        if (r.Market is not { } m)
        {
            Colored(Dim, "none listed");
            Hover("Nobody is selling it there right now.");
            return;
        }
        Tinted(Palette.Gil, $"{Number((long)SubRoutes.Round(m.Price))} gil");
        var buying = r.Buying;
        var title = buying == null ? null
            : buying.Got < buying.Wanted
                ? $"Only {Number(buying.Got)} of the {Number(buying.Wanted)} needed are for sale there: {Number((long)SubRoutes.Round(buying.Gil))} gil for those, from the cheapest listing up. "
                  + $"The other {Number(buying.Wanted - buying.Got)} can't be bought there right now."
                : $"Buying {(buying.Wanted == 1 ? "it" : $"all {Number(buying.Wanted)}")} from the cheapest listing up: {Number((long)SubRoutes.Round(buying.Gil))} gil.";
        if (title != null) Hover(title);
        if (kind != "world" && m.World != null)
        {
            ImGui.SameLine(0, ImGui.CalcTextSize(" ").X);
            Colored(Dim, $"({m.World})");
        }
        if (buying != null && buying.Got < buying.Wanted)
        {
            ImGui.SameLine(0, ImGui.CalcTextSize(" ").X);
            Colored(Amber, $"· only {Number(buying.Got)} of {Number(buying.Wanted)} for sale");
            if (title != null) Hover(title);
        }
    }

    private static readonly Dictionary<string, string> SourceLabels = new() { ["vendor"] = "Vendor", ["market"] = "Market board", ["make"] = "Make" };

    private const string MakeCostTitle = "One part made from its materials, each at its cheapest: a vendor, the market board, or making it. What you already hold is not taken off.";

    // The To make hover: each ingredient and where it comes from, one level deeper for ones that are made.
    private static string MakeTitle(List<ShopBreakdown>? breakdown, string? kind)
    {
        if (breakdown == null) return MakeCostTitle;
        static string Amount(double n) => n.ToString("#,0.##", System.Globalization.CultureInfo.CurrentCulture);
        static string GilText(double n) => $"{Number((long)SubRoutes.Round(n))} gil";
        string Where(ShopBreakdown x) => x.How == "vendor" ? "from the vendor"
            : x.How == "market" ? $"from the market board{(kind != "world" && x.World != null ? $" ({x.World})" : "")}" : "made";
        var lines = breakdown.Select(x =>
        {
            var head = $"{x.Name} ×{Amount(x.Amount)}";
            if (x.Each is not double each) return $"{head}: no price (not sold by a vendor or listed there)";
            if (x.How == "make" && x.Parts != null)
                return $"{head}: {GilText(each)} each (make: {string.Join(", ", x.Parts.Select(p => p.Each is double e ? $"{p.Name} ×{Amount(p.Amount)} at {GilText(e)} {Where(p)}" : $"{p.Name} ×{Amount(p.Amount)} with no price"))})";
            return $"{head}: {GilText(each)} each {Where(x)}";
        });
        return $"{MakeCostTitle}\n\n{string.Join("\n", lines)}";
    }

    // ---- Tables ----

    private FleetTable<ShopRow> ShopPartsTable(bool priced)
    {
        if (priced && shopPartsPricedTable != null) return shopPartsPricedTable;
        if (!priced && shopPartsTable != null) return shopPartsTable;
        var columns = new List<FleetColumn<ShopRow>>
        {
            new("part", "Part", p => Ui.Text(p.Name), p => p.Name, Locked: true),
            new("craft", "Craft", p => RightNumber(p.Crafts, p.Made >= p.Crafts ? Dim : Amber), p => p.Crafts),
            new("crafter", "Crafter", p => Ui.Text(p.Job ?? "?"), p => p.Job ?? ""),
        };
        if (priced)
        {
            columns.Add(new("market", "Market board", p => MarketCell(p, shoppingList?.Market.Kind), p => p.Market?.Price ?? double.MaxValue));
            columns.Add(new("makeCost", "To make", p =>
            {
                if (p.MakeCost is double cost)
                {
                    ShopGil(cost);
                    Hover(MakeTitle(p.MakeBreakdown, shoppingList?.Market.Kind));
                }
                else
                {
                    Colored(Dim, "—");
                    Hover("Some of its materials have no price: not sold by a vendor or listed there.");
                }
            }, p => p.MakeCost ?? double.MaxValue));
            columns.Add(new("cheaper", "Cheaper", p =>
            {
                if (p.Cheaper != null) Colored(Green, p.Cheaper == "buy" ? "Buy" : "Make");
            }, p => p.Cheaper ?? ""));
        }
        columns.Add(new("made", "Made", MadeCell, p => MadeOf(p)));
        var table = new FleetTable<ShopRow>(priced ? "shoppingPartsPriced" : "shoppingParts", plugin.Configuration, columns);
        if (priced) shopPartsPricedTable = table; else shopPartsTable = table;
        return table;
    }

    private FleetTable<ShopRow> ShopBuyTable => shopBuyTable ??= new FleetTable<ShopRow>("shoppingBuy", plugin.Configuration, new List<FleetColumn<ShopRow>>
    {
        new("item", "Item", r => Ui.Text(r.Name), r => r.Name, Locked: true),
        new("need", "Need", r => RightNumber(r.Need), r => r.Need),
        new("have", "Have", r => RightNumber(r.Have, r.Have > 0 ? null : Dim), r => r.Have),
        new("buy", "Buy", r => RightNumber(r.Short, r.Short > 0 ? Amber : Dim), r => r.Short),
        new("price", "Price", r => ShopGil(r.VendorPrice), r => r.VendorPrice ?? 0),
        new("cost", "Cost", r => ShopGil(r.Cost), r => r.Cost),
        new("held", "Held in", HeldCell),
    });

    // Craft first ("craft": Make and Crafter) or Gather or buy and Crystals (Short); market columns with prices on.
    private FleetTable<ShopRow> ShopItemTable(string kind, bool priced)
    {
        var key = (kind == "craft" ? "shoppingCraft" : kind == "gather" ? "shoppingGather" : "shoppingCrystals") + (priced ? "Priced" : "");
        if (shopItemTables.TryGetValue(key, out var kept)) return kept;
        var craft = kind == "craft";
        var columns = new List<FleetColumn<ShopRow>>
        {
            new("item", "Item", r => Ui.Text(r.Name), r => r.Name, Locked: true),
            new("need", "Need", r => RightNumber(r.Need), r => r.Need),
            new("have", "Have", r => RightNumber(r.Have, r.Have > 0 ? null : Dim), r => r.Have),
            new("missing", craft ? "Make" : "Short", r =>
            {
                RightNumber(r.Short, r.Short > 0 ? Amber : Dim);
                if (craft && r.Yield > 1 && r.Crafts > 0)
                {
                    ImGui.SameLine(0, ImGui.CalcTextSize(" ").X);
                    Colored(Dim, $"({Number(r.Crafts)} crafts of {r.Yield})");
                }
            }, r => r.Short),
        };
        if (craft) columns.Add(new("crafter", "Crafter", r => Ui.Text(r.Job ?? "?"), r => r.Job ?? ""));
        columns.Add(new("vendor", "Vendor", r => ShopGil(r.VendorPrice), r => r.VendorPrice ?? 0));
        if (priced)
        {
            columns.Add(new("market", "Market board", r => MarketCell(r, shoppingList?.Market.Kind), r => r.Market?.Price ?? double.MaxValue));
            columns.Add(new("cheapest", "Cheapest", r =>
            {
                if (r.Cheapest != null) Ui.Text(SourceLabels[r.Cheapest]);
                else
                {
                    Colored(Dim, "—");
                    Hover("Not sold by a vendor or listed there, and no price to make it from.");
                }
            }, r => r.Cheapest ?? ""));
        }
        columns.Add(new("held", "Held in", HeldCell));
        return shopItemTables[key] = new FleetTable<ShopRow>(key, plugin.Configuration, columns);
    }

    // One section: its heading, rows still short (all of them with "Show items already held in full"), and how many more are held in full.
    private void ShopSection(string title, string? note, List<ShopRow> rows, FleetTable<ShopRow> table, string? total = null, string empty = "Nothing.")
    {
        var showHeld = reader.Shopping.Data is { } shop && ShoppingChoicesNow(shop).ShowHeld;
        var visible = showHeld ? rows : rows.Where(r => r.Short > 0).ToList();
        Heading(title);
        if (total != null)
        {
            ImGui.SameLine(0, ImGui.CalcTextSize("  ").X);
            Tinted(Palette.Gil, total);
        }
        // Columns on the heading's line, even when the section is empty, as the app's.
        ImGui.SameLine(0, ImGui.CalcTextSize("  ").X);
        table.DrawControls();
        if (note != null) Note(note);
        if (visible.Count == 0) Ui.Text(rows.Count > 0 ? "Everything here is already held." : empty);
        else table.Draw(visible, fitRows: true);
        if (rows.Count > visible.Count) Colored(Dim, $"{rows.Count - visible.Count} more already held in full.");
    }

    // "Prices from": a world, data center or region (each world with its data center).
    private void PriceScopeCombo(ShoppingMarketInfo market, ShoppingChoices choices)
    {
        ImGui.SameLine(0, ImGui.CalcTextSize("    ").X);
        Ui.Text("Prices from");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(200 * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale);
        using (var combo = Ui.Combo("##shoppingScope", market.Label ?? "—"))
        {
            if (combo)
                foreach (var (kind, label) in new[] { ("world", "World"), ("dc", "Data center"), ("region", "Region") })
                {
                    var these = (market.Choices ?? new()).Where(c => c.Kind == kind).ToList();
                    if (these.Count == 0) continue;
                    Ui.Disabled(label);
                    foreach (var c in these)
                        if (Ui.Selectable($"  {c.Label}##{c.Value}", c.Value == market.Scope))
                            ChooseShopping(choices with { PriceScope = c.Value });
                }
        }
        Hover("Where the market board prices come from: one world, a data center, or a whole region. For a data center or region, each price says which world it is on.");
    }

    // Where the prices are from, what buying instead costs, and anything that went wrong.
    private void ShoppingMarketNote(ShoppingResult list)
    {
        var market = list.Market;
        if (market.Error != null)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Wrapped($"Market board prices are not shown: {market.Error}");
            return;
        }
        static string Missing(int none, int few)
        {
            var bits = new List<string>();
            if (none > 0) bits.Add($"{none} not listed");
            if (few > 0) bits.Add($"{few} with too few for sale");
            return bits.Count > 0 ? $" ({string.Join(", ", bits)})" : "";
        }
        Note($"Market board prices from {market.Label}: the cheapest listing of each, leaving out your own retainers'. Totals go up the listings from the cheapest, as buying them would.");
        if (list.Totals is { } t)
        {
            GilLine("Buying the parts not made yet:", t.Parts, Missing(t.PartsUnlisted, t.PartsTooFew));
            GilLine("Buying every material still short:", t.Materials, Missing(t.MaterialsUnlisted, t.MaterialsTooFew));
        }
        if (market.Stale is { } stale)
            Note($"Universalis did not answer ({stale.Problem}), so some prices are from {stale.Since.ToLocalTime():t}.");
    }

    private bool shoppingCopied;
    private DateTime shoppingCopiedAt;

    private void DrawShopping(PartsRead parts)
    {
        reader.ReadShoppingIfDue();
        if (reader.Shopping.Error != null && reader.Shopping.Data == null)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Wrapped(reader.Shopping.Error);
            return;
        }
        if (reader.Shopping.Data is not { } shop)
        {
            Ui.Text("Working out the shopping list...");
            return;
        }
        UpdateShopping(parts, shop);
        var list = shoppingList;
        if (list == null)
        {
            Ui.Text("Working out the shopping list...");
            return;
        }
        if (list.Error != null)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Wrapped(list.Error);
            return;
        }
        if (list.Empty)
        {
            Ui.Wrapped("Nothing needs crafting: every part needed is covered by a spare or another sub's old part"
                + (partsAheadDays > 0 ? ", with no new build due in that time." : "."));
            return;
        }

        var choices = ShoppingChoicesNow(shop);
        var buy = choices.BuyFromVendors;
        if (Ui.Checkbox("Buy from vendors where they sell it", ref buy))
            ChooseShopping(choices with { BuyFromVendors = buy });
        ImGui.SameLine(0, ImGui.CalcTextSize("    ").X);
        var showHeld = choices.ShowHeld;
        if (Ui.Checkbox("Show items already held in full", ref showHeld))
            ChooseShopping(choices with { ShowHeld = showHeld });
        if (list.Market.Enabled && list.Market.Choices is { Count: > 0 }) PriceScopeCombo(list.Market, choices);
        ImGui.SameLine(0, ImGui.CalcTextSize("    ").X);
        if (shoppingCopied && DateTime.UtcNow - shoppingCopiedAt > TimeSpan.FromSeconds(2)) shoppingCopied = false;
        if (ImGui.Button(shoppingCopied ? "Copied##shoppingCopy" : "Copy as Text##shoppingCopy"))
        {
            ImGui.SetClipboardText(ShoppingMath.Text(list));
            shoppingCopied = true;
            shoppingCopiedAt = DateTime.UtcNow;
        }
        if (shoppingWorking)
        {
            ImGui.SameLine(0, ImGui.CalcTextSize("    ").X);
            Colored(Dim, list.Market.Enabled ? "Updating (asking Universalis)..." : "Updating...");
        }
        if (shoppingError != null)
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Wrapped($"Could not update the shopping list: {shoppingError}. Showing the last one.");
        if (list.Market.Enabled) ShoppingMarketNote(list);
        Note("Held counts every character's bags, saddlebags and crystals, their retainers, and the Free Company chests, as of each character's last sync.");
        var noRecipe = list.Parts.Where(p => p.NoRecipe).ToList();
        if (noRecipe.Count > 0)
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Wrapped($"No recipe found for {string.Join(", ", noRecipe.Select(p => p.Name))}.");

        var priced = list.Priced;
        ImGui.Spacing();
        Heading("Sub parts to craft");
        var partsTable = ShopPartsTable(priced);
        ImGui.SameLine(0, ImGui.CalcTextSize("  ").X);
        partsTable.DrawControls();
        EditLine();
        Note("Tick parts off as you craft them" + (WithApp ? " (here or in the app); every PC sees it." : "; every game on this PC sees it.") + " Once the plugin sees a crafted part in bags, " +
                     "a retainer or the FC chest, it leaves the list by itself. The materials below are for every part on the list, made or not.");
        partsTable.Draw(list.Parts, fitRows: true);
        if (list.BuyFromVendors)
            ShopSection("Buy from vendors", "Sold by NPC vendors for gil, so these are not crafted and their materials are not needed.", list.Buy, ShopBuyTable,
                $"{Number((long)SubRoutes.Round(list.BuyCost))} gil", "Nothing on this list is sold by a vendor.");
        ShopSection("Craft first", "In-between items, in the order to make them.", list.Craft, ShopItemTable("craft", priced));
        ShopSection("Gather or buy", null, list.Gather, ShopItemTable("gather", priced));
        ShopSection("Crystals", null, list.Crystals, ShopItemTable("crystals", priced));
    }
}
