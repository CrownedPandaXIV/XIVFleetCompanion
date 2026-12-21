using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace XIVFleetCompanion.Windows;

// 2.x, the Salvage and Income pages, as the app's tabs: the salvage each character holds (fleet_salvage_view), and the
// real net income from the subs plus the venture rewards over the Income window (fleet_income_view and
// fleet_venture_income_view). Read every 5 minutes while one of them is shown. Expected: the subs' Current gil/day
// (SubRoutes); Loot per Voyage (LootMath) from fleet_voyage_loot_view; items are valued at what a vendor pays, from the
// game's files (salvage at its fixed price), and with live prices at the market too.
public partial class MainWindow
{
    private string salvageFilter = "";
    private string incomeFilter = "";
    private FleetTable<SalvageRow>? salvageTable;
    private FleetTable<IncomeRow>? incomeTable;
    private FleetTable<FleetReader.VentureSummary>? venturesTable;
    private FleetTable<FleetReader.VentureSummary>? venturesLiveTable;
    private Dictionary<long, Dictionary<string, double>>? ventureMarket;

    private static string Gil(double value) => Math.Round(value).ToString("N0", CultureInfo.CurrentCulture);

    private static int SalvagePrice(int itemId) => itemId switch
    {
        22500 => 8000, 22501 => 9000, 22502 => 10000, 22503 => 13000,
        22504 => 27000, 22505 => 28500, 22506 => 30000, 22507 => 34500,
        _ => 0,
    };

    // What a vendor pays for an item (the game's files); 0 when it can't be sold.
    private static double VendorPrice(int itemId) => GameNames.VendorPrice(itemId);

    // The pieces making up a row's standard (22500 to 22503) or extravagant (22504 to 22507) salvage, on hover.
    // The pieces behind a salvage count, as the app's hover table: piece, quantity, price, subtotal and the total.
    private static void SalvageBreakdown(SalvageRow s, bool standard)
    {
        var ids = Enumerable.Range(0, 8).Where(i => (standard ? i < 4 : i >= 4) && s.Pieces[i] > 0).ToList();
        if (ids.Count == 0 || !ImGui.IsItemHovered()) return;
        using var tip = ImRaii.Tooltip();
        using var table = ImRaii.Table($"##salvage{s.Cid}{standard}", 4, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.PadOuterX);
        if (!table) return;
        foreach (var h in new[] { "Piece", "Qty", "Price", "Subtotal" }) Ui.SetupColumn(h);
        Ui.HeadersRow();
        long pieces = 0;
        double gil = 0;
        foreach (var i in ids)
        {
            var price = SalvagePrice(22500 + i);
            var subtotal = s.Pieces[i] * (double)price;
            pieces += s.Pieces[i];
            gil += subtotal;
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); Ui.Text(ItemName(22500 + i, false));
            ImGui.TableNextColumn(); RightNumber(s.Pieces[i]);
            ImGui.TableNextColumn(); TableCells.Right(Gil(price));
            ImGui.TableNextColumn(); TableCells.Right(Gil(subtotal));
        }
        ImGui.TableNextRow();
        ImGui.TableNextColumn(); Ui.Text("Total");
        ImGui.TableNextColumn(); RightNumber(pieces);
        ImGui.TableNextColumn();
        ImGui.TableNextColumn(); TableCells.Right(Gil(gil));
    }

    private FleetTable<SalvageRow> SalvageTable => salvageTable ??= new FleetTable<SalvageRow>("salvage", plugin.Configuration, new List<FleetColumn<SalvageRow>>
    {
        new("character", "Character", s =>
        {
            CharacterCell(s.Character, s.World);
            TrendButton("character", s.Cid.ToString(System.Globalization.CultureInfo.InvariantCulture), s.Character);
        }, s => s.Character, Locked: true),
        new("standard", "Standard Salvage", s => { RightNumber(s.Standard); SalvageBreakdown(s, true); }, s => s.Standard),
        new("extravagant", "Extravagant Salvage", s => { RightNumber(s.Extravagant); SalvageBreakdown(s, false); }, s => s.Extravagant),
        new("gil", "Value", s => GilCell(s.Gil), s => s.Gil),
    }, s => s.Account, "characters")
        .WithExtras(reader.Extras, ColumnCatalog.Subject.Character, r => r.Cid.ToString(CultureInfo.InvariantCulture), "x_world");

    private void DrawSalvage()
    {
        reader.ReadIfDue(withMoney: true);
        SalvageTable.DrawControls();
        FilterBox(ref salvageFilter, "salvage");
        ReadLine(reader.Salvage, FleetReader.MoneyEvery);
        var salvage = reader.Salvage.Data;
        if (salvage == null) return;
        var rows = salvage.Where(s => Matches(salvageFilter, s.Character, s.World, s.Account)).ToList();
        // The fleet's total first, as the app's Summary tile (the characters shown, when a filter is typed).
        ImGui.Spacing();
        // A heading, as the app's: in the larger font, the gil in gold.
        using (Plugin.HeadingFont?.Push())
            Runs(T("Fleet-Wide Salvage Total: ", headingColor), GilRun(rows.Sum(s => s.Gil)), T(rows.Count < salvage.Count ? " (the characters shown)" : "", Dim));
        BroughtBackLines(full: true);
        Ui.Text($"{Number(rows.Sum(s => s.Standard))} standard, {Number(rows.Sum(s => s.Extravagant))} extravagant");
        Colored(Dim, "Salvage in bags, retainers and saddlebags, and in the FC chest (counted on one member), at the fixed salvage prices.");
        TrendCardSection("Salvage value, whole fleet (gil)", "salvage_value");
        if (rows.Count == 0) { Ui.Text(salvage.Count == 0 ? "No salvage held." : "Nothing matches."); return; }
        SalvageTable.Draw(rows);
    }

    // Salvage brought back (SalvageBroughtBack), as the app's: dimmed where the app's is in a smaller font, each month on
    // hover. full: the Salvage page's, with the pieces and voyages and a figure per account; else the Summary's.
    private void BroughtBackLines(bool full)
    {
        if (reader.BroughtBack.Data?.Value is not { } back) return;
        using (ImRaii.Group())
        {
            if (full)
                Runs(T($"Brought back since {back.SinceText}: ", Dim), GilRun(back.Gil),
                    T($", {Number(back.Pieces)} piece{(back.Pieces == 1 ? "" : "s")} from {Number(back.Voyages)} voyage{(back.Voyages == 1 ? "" : "s")}.", Dim));
            else
                Runs(T($"Brought back since {back.SinceText}: ", Dim), GilRun(back.Gil));
        }
        Hover(back.MonthsText);
        // Each account's figure, the gil in gold (the line AccountsLine gives, in pieces).
        if (full && back.AccountsLine != null)
            Runs(back.Accounts.SelectMany((a, i) => new[] { T($"{(i > 0 ? " · " : "")}{a.Label ?? "Ungrouped"}: ", Dim), GilRun(a.Gil) }).ToArray());
    }

    private FleetTable<IncomeRow> IncomeTable => incomeTable ??= new FleetTable<IncomeRow>("income", plugin.Configuration, new List<FleetColumn<IncomeRow>>
    {
        new("character", "Character", c => CharacterCell(c.Character, c.World), c => c.Character, Locked: true),
        new("subs", "Subs", c => RightNumber(c.Subs), c => c.Subs),
        new("salvage", "Salvage / day", c =>
        {
            if (!c.Enough) { Colored(Dim, "Not enough history"); return; }
            TableCells.Right(Gil(c.SalvagePerDay), Green);
            var hover = $"{Number(c.Pieces)} salvage pieces came in over {c.SpanDays:0.0} days";
            if (c.FromChest > 0) hover += $"; {Number(c.FromChest)} taken out of the FC chest are not counted";
            if (c.FirstStored > 0) hover += $"; {Number(c.FirstStored)} seen for the first time (a retainer first opened on a PC) are not counted";
            Hover(hover);
        }, c => c.Enough ? c.SalvagePerDay : 0, c => !c.Enough),
        new("repairs", "Repairs / day", c =>
        {
            if (!c.Enough) return;
            TableCells.Right(c.KitPerDay > 0 ? $"-{Gil(c.KitPerDay)}" : "0", c.KitPerDay > 0 ? Amber : (Vector4?)null);
            Hover($"{Number(c.KitsUsed)} repair kits used over {c.SpanDays:0.0} days");
        }, c => c.Enough ? c.KitPerDay : 0, c => !c.Enough),
        new("real", "Real net / day", c => { if (c.Enough) TableCells.Right(Gil(c.PerDay), c.PerDay > 0 ? Green : Red); }, c => c.Enough ? c.PerDay : 0, c => !c.Enough),
        // Routes stage: what Fight Club says its subs' routes should make (their Current gil/day added up), and how much of
        // that came in: amber under 90%, red under 75%, as the app.
        new("expected", "Expected / day", c =>
        {
            var e = ExpectedOf(c.Cid);
            // "— *" when every sub is on a route Fight Club doesn't list, as the app's.
            if (e?.Expected is not double x) TableCells.Right(e is { Unmatched: > 0 } ? "— *" : "—", Dim);
            else TableCells.Right(Gil(x) + (e.Value.Unmatched > 0 ? " *" : ""), Palette.Gil);
            if (e is { Unmatched: > 0 })
                Hover($"{e.Value.Unmatched} of {c.Subs} sub{(c.Subs == 1 ? " is" : "s are")} on a route Fight Club does not list, so {(e.Value.Unmatched == 1 ? "it is" : "they are")} left out of expected.");
        }, c => ExpectedOf(c.Cid)?.Expected ?? double.MinValue, c => ExpectedOf(c.Cid)?.Expected == null),
        // Real net less expected, signed, coloured as Of expected (as the app's Difference / day).
        new("difference", "Difference / day", c =>
        {
            if (Difference(c) is not double d) { if (c.Enough) TableCells.Right("—", Dim); return; }
            var text = $"{(d > 0 ? "+" : d < 0 ? "-" : "")}{Gil(Math.Abs(d))}";
            if (Share(c) is double sh && sh < 0.75) TableCells.Right(text, Red); else if (Share(c) is double sh2 && sh2 < 0.9) TableCells.Right(text, Amber); else TableCells.Right(text);
        }, c => Difference(c) ?? double.MinValue, c => Difference(c) == null),
        new("share", "Of expected", c =>
        {
            // "—" with enough history but nothing expected (as the app's).
            if (Share(c) is not double sh) { if (c.Enough) TableCells.Right("—", Dim); return; }
            var text = $"{SubRoutes.Round(sh * 100):0}%";
            if (sh < 0.75) TableCells.Right(text, Red); else if (sh < 0.9) TableCells.Right(text, Amber); else TableCells.Right(text);
        }, c => Share(c) ?? double.MinValue, c => Share(c) == null),
    }, c => c.Account, "characters")
        .WithExtras(reader.Extras, ColumnCatalog.Subject.Character, r => r.Cid.ToString(CultureInfo.InvariantCulture), "x_world");

    // Real net a day less expected (null without enough history or nothing expected).
    private double? Difference(IncomeRow c) => c.Enough && ExpectedOf(c.Cid)?.Expected is double e ? c.PerDay - e : null;

    // Real net a day against expected (null without enough history or nothing expected).
    private double? Share(IncomeRow c) => c.Enough && ExpectedOf(c.Cid)?.Expected is double e && e > 0 ? c.PerDay / e : null;

    private FleetTable<FleetReader.VentureSummary> VenturesTable => venturesTable ??= new FleetTable<FleetReader.VentureSummary>("ventureIncome", plugin.Configuration, VentureColumns(false), v => v.Account, "characters")
        .WithExtras(reader.Extras, ColumnCatalog.Subject.Character, r => r.Cid.ToString(CultureInfo.InvariantCulture), "x_world");
    private FleetTable<FleetReader.VentureSummary> VenturesLiveTable => venturesLiveTable ??= new FleetTable<FleetReader.VentureSummary>("ventureIncomeLive", plugin.Configuration, VentureColumns(true), v => v.Account, "characters")
        .WithExtras(reader.Extras, ColumnCatalog.Subject.Character, r => r.Cid.ToString(CultureInfo.InvariantCulture), "x_world");

    // With live prices, the rewards a day at the market price on the character's world, data center and region too.
    private List<FleetColumn<FleetReader.VentureSummary>> VentureColumns(bool live) => new List<FleetColumn<FleetReader.VentureSummary>>
        {
            new("character", "Character", v => CharacterCell(v.Character, v.World), v => v.Character, Locked: true),
            new("retainers", "Retainers", v => RightNumber(v.Retainers), v => v.Retainers),
            new("rewards", "Rewards", v => RightNumber(v.Rewards), v => v.Rewards),
            new("perDay", "Vendor value / day", v => TableCells.Right(Gil(v.PerDay), Green), v => v.PerDay),
        }.Concat(live ? Universalis.Scopes.Select(s => new FleetColumn<FleetReader.VentureSummary>($"market{s}", $"{(s == "world" ? "World" : s == "dc" ? "DC" : "Region")} market / day",
            v => { if (VentureMarketOf(v.Cid, s) is double g) TableCells.Right(Gil(g), Green); else Colored(Dim, "—"); MarketCellHover(s); },
            v => VentureMarketOf(v.Cid, s) ?? 0)) : Enumerable.Empty<FleetColumn<FleetReader.VentureSummary>>())
        // Most valuable last, after the market columns (as the app's).
        .Append(new("top", "Most valuable", v => Ui.Text(string.Join(", ", v.Top.Select(t => $"{ItemName(t.ItemId, false)} ×{Number(t.Quantity)}"))))).ToList();

    private double? VentureMarketOf(long cid, string scope) =>
        ventureMarket != null && ventureMarket.TryGetValue(cid, out var byScope) && byScope.TryGetValue(scope, out var gil) ? gil : null;

    private void DrawIncome()
    {
        reader.ReadIfDue(withMoney: true);
        // "Income over the last [N days]" (the window for all three tabs) and Filter on one line, then when it was read, as the app's.
        var income = reader.Income.Data;
        if (income != null) IncomeWindowEditor(income.WindowDays);
        FilterBox(ref incomeFilter, "income", sameLine: income != null);
        ReadLine(reader.Income, FleetReader.MoneyEvery);
        if (income == null) return;
        // What do you run? (Settings): the tabs for what isn't run are left out, as in the app.
        var subsOn = reader.Settings.Data?.UsesSubs ?? true;
        var retainersOn = reader.Settings.Data?.UsesRetainers ?? true;
        using var tabs = ImRaii.TabBar("##incomeTabs");
        if (!tabs) return;
        if (subsOn)
        {
            using (var tab = ImRaii.TabItem("Subs"))
            {
                if (tab) DrawSubIncome(income);
            }
            using (var tab = ImRaii.TabItem("Loot per Voyage"))
            {
                if (tab) DrawLoot(income);
            }
        }
        if (retainersOn)
        {
            using var tab = ImRaii.TabItem("Retainer Ventures");
            if (tab) DrawVentureIncome(income);
        }
    }

    // As the app's incomeSigned: "+1,234", "-1,234" (a hyphen: the game's font has no minus sign) or "0".
    private static string Signed(double value)
    {
        var n = (long)Math.Round(value);
        return $"{(n > 0 ? "+" : n < 0 ? "-" : "")}{Number(Math.Abs(n))}";
    }

    private void DrawSubIncome(IncomeRead income)
    {
        var counted = income.Characters.Where(c => c.Enough).ToList();
        var notEnough = income.Characters.Count - counted.Count;
        TableExportUi.Heading = ""; // the app's is a card, not a heading, so its table is named "Income"
        // As the app's three cards: Fleet real net per day, Against expected and Below expected.
        var compared = counted.Where(c => Share(c) != null).ToList();
        var real = compared.Sum(c => c.PerDay);
        var expected = compared.Sum(c => ExpectedOf(c.Cid)!.Value.Expected!.Value);
        var below = compared.Count(c => Share(c) < 0.9);
        // Group by account, Columns and Export above the cards, as the app's.
        IncomeTable.DrawControls();
        SummaryCards("##incomeCards",
            ("Fleet real net per day", new[] { GilRun(counted.Sum(c => c.PerDay)) },
                new[] { GilRun(counted.Sum(c => c.SalvagePerDay), ""), T(" salvage - "), GilRun(counted.Sum(c => c.KitPerDay), ""), T(" repairs") }),
            ("Against expected", compared.Count == 0 ? new[] { T("—") } : new[] { T($"{SubRoutes.Round(real / expected * 100):0}% of "), GilRun(expected), T(" a day") },
                compared.Count == 0 ? new[] { T("0 characters compared") }
                    : new[] { T($"{compared.Count} character{(compared.Count == 1 ? "" : "s")} compared: "), T($"{Signed(real - expected)} gil", Palette.Gil), T(" a day") }),
            ("Below expected", new[] { T(below == 0 ? "Nobody" : $"{below} character{(below == 1 ? "" : "s")}") },
                new[] { T("Amber under 90% of expected, red under 75%.") }));
        // What the numbers mean, as the app's note.
        var withoutSubs = reader.Roster.Data?.Count(r => r.SubsBuilt == 0) ?? 0;
        // One dim note, the repair kit price in gold, as the app's.
        var before = $"Salvage: every piece that came into a character's bags or retainers over the last {income.WindowDays} days, at its vendor price (selling or moving it is not counted). ";
        var after = "Expected: the subs' Current gil/day from the Subs page, for the routes they are on now." +
                   (notEnough > 0 ? $" {notEnough} character{(notEnough == 1 ? " has" : "s have")} less than a day of salvage history." : "") +
                   (withoutSubs > 0 ? $" {withoutSubs} character{(withoutSubs == 1 ? "" : "s")} with no subs built {(withoutSubs == 1 ? "is" : "are")} left out." : "");
        WrappedRuns(income.KitCost > 0
            ? new (string, Vector4?)[] { (before + "Repairs: repair kits used at ", null), ($"{Gil(income.KitCost)} gil", Palette.Gil), (" each. " + after, null) }
            : new (string, Vector4?)[] { (before + "Repairs: repair kits used (set the repair kit price on the Supplies page to count them). " + after, null) });
        var rows = income.Characters.Where(c => Matches(incomeFilter, c.Character, c.World, c.Account)).ToList();
        if (rows.Count == 0) { Ui.Text(income.Characters.Count == 0 ? "No characters with subs built yet." : "Nothing matches."); return; }
        IncomeTable.Draw(rows);
    }

    // Loot per Voyage, worked out in the background once per read (of the loot, the routes or the characters).
    private LootRead? lootRead;
    private (object? Rows, object? Routes, object? Parts) lootFor;
    private volatile bool lootWorking;
    private Dictionary<int, string> lootLetters = new();
    private FleetTable<LootSub>? lootSubsTable;
    private FleetTable<LootSub>? lootSubsLiveTable;
    private FleetTable<LootRoute>? lootRoutesTable;
    private FleetTable<LootRoute>? lootRoutesLiveTable;
    private Dictionary<string, LootMarket>? lootMarket;

    private LootRead? LootSummary(IncomeRead income)
    {
        var rows = reader.Loot.Data;
        if (rows == null) return null;
        var routes = reader.Routes.Data;
        var parts = reader.Parts.Data;
        if ((!ReferenceEquals(rows, lootFor.Rows) || !ReferenceEquals(routes, lootFor.Routes) || !ReferenceEquals(parts, lootFor.Parts)) && !lootWorking)
        {
            lootFor = (rows, routes, parts);
            lootWorking = true;
            // Asked here, on the game's thread: the vendor prices and the sectors' letters come from the game's files.
            var prices = rows.SelectMany(r => new[] { r.PrimaryItem, r.AdditionalItem }).OfType<int>().Distinct().ToDictionary(id => id, id => ListingVendor(id));
            lootLetters = GameNames.SubGame()?.Sectors.Where(x => x.Location.Length > 0).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().Location) ?? new();
            var letters = lootLetters;
            var characters = parts?.Inputs?.Characters ?? new List<PartsCharacter>();
            var subs = routes?.Subs ?? new List<SubRoute>();
            var days = rows.Count > 0 ? rows[0].WindowDays : income.WindowDays;
            System.Threading.Tasks.Task.Run(() =>
            {
                try { lootRead = LootMath.Summary(rows, days, id => prices.GetValueOrDefault(id), letters, characters, subs); }
                catch (Exception ex) { Plugin.Log.Warning(ex, "Could not work out Loot per Voyage"); }
                finally { lootWorking = false; }
            });
        }
        return lootRead;
    }

    private (double Gil, int Voyages, double PerVoyage, double PerDay)? LootSubMarket(LootSub s, string scope) =>
        lootMarket != null && lootMarket.TryGetValue(scope, out var m) && m.Subs.TryGetValue(s.Key, out var v) ? v : null;
    private (double Gil, int Voyages, double PerVoyage)? LootRouteMarket(LootRoute r, string scope) =>
        lootMarket != null && lootMarket.TryGetValue(scope, out var m) && m.Routes.TryGetValue(r.Route, out var v) ? v : null;
    // A market cell's hover, as the app's.
    private static void MarketCellHover(string scope) =>
        Hover($"At the market price on the {(scope == "world" ? "character's world" : scope == "dc" ? "data center" : "region")} (Universalis: the cheapest listing, a lone low one skipped, checked against recent sales); items not on the market board at what a vendor pays.");
    private static string ScopeLabel(string scope) => scope == "world" ? "World" : scope == "dc" ? "DC" : "Region";

    private List<FleetColumn<LootSub>> LootSubColumns(bool live) => new List<FleetColumn<LootSub>>
        {
            new("character", "Character", s => { if (s.Character != null) CharacterCell(s.Character, s.World ?? ""); else Colored(Dim, "—"); }, s => s.Character ?? "", Locked: true),
            new("sub", "Sub", s => Ui.Text(s.SubName ?? "—"), s => s.SubName ?? ""),
            new("route", "Route", s => Ui.Text(s.Route), s => s.Route),
            new("voyages", "Voyages", s => RightNumber(s.Voyages), s => s.Voyages),
            new("perVoyage", "Vendor gil / voyage", s => GilCell((long)SubRoutes.Round(s.PerVoyage)), s => s.PerVoyage),
            new("perDay", "Vendor value / day", s => TableCells.Right(Gil(s.PerDay), Green), s => s.PerDay),
            new("expected", "Expected / day", s => GilDayCell(s.ExpectedPerDay, null),
                s => s.ExpectedPerDay ?? double.MinValue, s => s.ExpectedPerDay == null),
        }.Concat(live ? Universalis.Scopes.Select(scope => new FleetColumn<LootSub>($"market{scope}", $"{ScopeLabel(scope)} market / day",
            s => { if (LootSubMarket(s, scope) is { } m) TableCells.Right(Gil(m.PerDay), Green); else Colored(Dim, "—"); MarketCellHover(scope); },
            s => LootSubMarket(s, scope)?.PerDay ?? double.MinValue)) : Enumerable.Empty<FleetColumn<LootSub>>()).ToList();

    private List<FleetColumn<LootRoute>> LootRouteColumns(bool live) => new List<FleetColumn<LootRoute>>
        {
            new("route", "Route", r => Ui.Text(r.Route), r => r.Route, Locked: true),
            new("subs", "Subs", r => RightNumber(r.Subs), r => r.Subs),
            new("voyages", "Voyages", r => RightNumber(r.Voyages), r => r.Voyages),
            new("perVoyage", "Vendor gil / voyage", r => GilCell((long)SubRoutes.Round(r.PerVoyage)), r => r.PerVoyage),
        }.Concat(live ? Universalis.Scopes.Select(scope => new FleetColumn<LootRoute>($"market{scope}", $"{ScopeLabel(scope)} market / voyage",
            r => { if (LootRouteMarket(r, scope) is { } m) GilCell((long)SubRoutes.Round(m.PerVoyage)); else Colored(Dim, "—"); MarketCellHover(scope); },
            r => LootRouteMarket(r, scope)?.PerVoyage ?? double.MinValue)) : Enumerable.Empty<FleetColumn<LootRoute>>()).ToList();

    // The item prices the outlier checks changed (a lone low listing skipped, or recent sales used), in amber, each on hover.
    private void AdjustedPricesNote()
    {
        var adjusted = marketCache.Adjusted(reader.Market.Data);
        if (adjusted.Count == 0) return;
        var items = adjusted.Select(a => ItemName(a.ItemId, false)).Distinct().ToList();
        Colored(Amber, $"{items.Count} item price{(items.Count == 1 ? " was" : "s were")} adjusted for odd listings: {string.Join(", ", items.Take(5))}{(items.Count > 5 ? $" and {items.Count - 5} more" : "")} (hover for why).");
        Hover(string.Join("\n", adjusted.Select(a => $"{ItemName(a.ItemId, false)} ({a.World}, {(a.Scope == "world" ? "world" : a.Scope == "dc" ? "data center" : "region")}): {a.Note}")));
    }

    // At the top of both Income tabs, as the app's: where the live prices came from (or why there are none), the
    // prices the outlier checks changed, and when some are from an earlier check.
    private void IncomeMarketNote()
    {
        if (reader.Market.Data is not { Settings.LivePrices: true, Live: { } live }) return;
        if (live.Error is { } error) { Colored(Amber, $"Live prices: {error} Vendor prices are shown."); return; }
        var places = string.Join("; ", live.Markets.Values.Select(m => string.Join(" / ", new[] { m.Names.World, m.Names.Dc, m.Names.Region }.Where(x => !string.IsNullOrEmpty(x)))));
        Note($"Live prices from Universalis on {(places.Length > 0 ? places : "your worlds")}: the cheapest listing, skipping a lone listing far below the " +
             "others and checked against the last week's sales. Items not sold on the market board count at what a vendor pays.");
        AdjustedPricesNote();
        if (live.Stale is { } old) Colored(Amber, $"Some live prices are from {old.Since.ToLocalTime():g}: {old.Problem} They update at the next refresh.");
    }

    private void DrawLoot(IncomeRead income)
    {
        if (reader.Loot.Error is { } error) { Colored(Amber, $"Loot per Voyage: {error}"); return; }
        var loot = LootSummary(income);
        if (loot == null) { Ui.Text("Working out..."); return; }
        lootMarket = marketCache.LootMarketFor(reader.Market.Data, loot, lootLetters, id => ListingVendor(id));
        var live = lootMarket != null;
        IncomeMarketNote();
        HeadingRuns(T("Loot per Voyage: "), GilRun(loot.PerDay), T(" a day"));
        Colored(Dim, $"What each voyage really brought back over the last {loot.WindowDays} days, from Submarine Tracker (items at what a vendor pays; salvage at the " +
                     "Salvage page's prices). Market prices: the cheapest listing, skipping a lone listing far below the others and checked against the last week's sales.");
        Runs(T($"{Number(loot.VoyageCount)} voyage{(loot.VoyageCount == 1 ? "" : "s")}, ", Dim), GilRun(loot.Gil), T($", {Number(loot.Salvage)} pieces of salvage.", Dim));
        if (live)
        {
            Runs(new[] { T("At market prices: ", Dim) }.Concat(Universalis.Scopes.SelectMany((sc, i) => new[] { T(i > 0 ? ", " : "", Dim), GilRun(lootMarket![sc].PerDay, ""), T($" a day ({ScopeLabel(sc)})", Dim) }))
                .Append(T(", from Universalis.", Dim)).ToArray());
        }
        if (loot.Subs.Count == 0)
        {
            Ui.Text("No voyages recorded in this time. Submarine Tracker records a voyage when its loot is collected on a PC running it.");
            return;
        }
        var subTable = live ? lootSubsLiveTable ??= new FleetTable<LootSub>("lootSubsLive", plugin.Configuration, LootSubColumns(true), s => s.Account ?? "", "subs")
                            : lootSubsTable ??= new FleetTable<LootSub>("lootSubs", plugin.Configuration, LootSubColumns(false), s => s.Account ?? "", "subs");
        subTable.DrawControls();
        var subs = loot.Subs.Where(s => Matches(incomeFilter, s.Character, s.World, s.Account, s.SubName, s.Route)).ToList();
        if (subs.Count == 0) Ui.Text("Nothing matches.");
        // Both tables as tall as their rows, the page scrolling (else the first takes all the height and By route can't be seen).
        else subTable.Draw(FleetOrder.Roster(subs, s => s.SortIndex ?? int.MaxValue, s => s.Character ?? ""), fitRows: true);
        // Left out when no route matches (as the app's).
        var routesShown = loot.Routes.Where(r => Matches(incomeFilter, r.Route)).ToList();
        if (routesShown.Count == 0) return;
        Heading("By Route");
        Colored(Dim, "Each route's voyages, best gil a voyage first.");
        var routeTable = live ? lootRoutesLiveTable ??= new FleetTable<LootRoute>("lootRoutesLive", plugin.Configuration, LootRouteColumns(true))
                              : lootRoutesTable ??= new FleetTable<LootRoute>("lootRoutes", plugin.Configuration, LootRouteColumns(false));
        routeTable.DrawControls();
        routeTable.Draw(routesShown, fitRows: true);
    }

    private void DrawVentureIncome(IncomeRead income)
    {
        var ventures = FleetOrder.Roster(marketCache.VentureSummaries(income.Ventures, income.WindowDays, VendorPrice), v => v.SortIndex, v => v.Character);
        IncomeMarketNote();
        HeadingRuns(T("Retainer Ventures: "), GilRun(ventures.Sum(v => v.PerDay)), T(" a day"));
        Colored(Dim, $"Venture rewards AutoRetainer recorded over the last {income.WindowDays} days, at what a vendor pays (items are often worth more on the market board).");
        var rewards = ventures.Sum(v => (long)v.Rewards);
        Runs(T($"{Number(rewards)} reward{(rewards == 1 ? "" : "s")}, ", Dim), GilRun(ventures.Sum(v => v.Gil)), T(".", Dim));
        ventureMarket = VentureMarketPerDay(income.Ventures, income.WindowDays);
        if (ventureMarket != null)
            Runs(new[] { T("At market prices: ", Dim) }.Concat(Universalis.Scopes.SelectMany((s, i) => new[] { T(i > 0 ? ", " : "", Dim), GilRun(ventureMarket.Values.Sum(v => v[s]), ""),
                T($" ({(s == "world" ? "World" : s == "dc" ? "DC" : "Region")})", Dim) })).Append(T(" a day, from Universalis.", Dim)).ToArray());
        var table = ventureMarket != null ? VenturesLiveTable : VenturesTable;
        table.DrawControls();
        var rows = ventures.Where(v => Matches(incomeFilter, v.Character, v.World, v.Account)).ToList();
        if (rows.Count == 0) { Ui.Text(ventures.Count == 0 ? "No venture rewards recorded in this time (AutoRetainer: \"Record statistics\")." : "Nothing matches."); return; }
        table.Draw(rows);
    }
}
