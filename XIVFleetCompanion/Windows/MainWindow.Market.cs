using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace XIVFleetCompanion.Windows;

// 2.x market prices, the Gil & Market page, as the app's Gil & Market tab: the fleet's gil per account, what the
// retainers have up for sale and what has sat unsold for a while (the app's days setting); with Live Market Prices on
// (the app's Settings), the cheapest someone else sells each item for on its world, data center and region, and the
// listings undercut on their own world. Read every 5 minutes (FleetReader.ReadMarketData); Universalis is asked by the
// plugin itself in the background (FleetReader.LivePrices), at most every 30 minutes for an item.
public partial class MainWindow
{
    private string marketFilter = "";
    private FleetTable<MarketAccountRow>? marketAccountsTable;
    private FleetTable<ComparedListing>? unsoldTable;
    private FleetTable<ComparedListing>? unsoldLiveTable;
    private FleetTable<ComparedListing>? undercutTable;

    private static string Age(double days)
    {
        var whole = (int)Math.Floor(days);
        return days < 1 ? "under a day" : $"{whole} day{(whole == 1 ? "" : "s")}";
    }

    // What a vendor pays for one (salvage at its fixed price, as the app).
    private static double ListingVendor(int itemId) => SalvagePrice(itemId) is > 0 and var fixedPrice ? fixedPrice : VendorPrice(itemId);

    private void RivalCell(ComparedListing l, string scope)
    {
        var p = l.In(scope);
        if (p == null) { Colored(Dim, "None"); return; }
        var text = Gil(p.Price) + (p.World != null && scope != "world" ? $" ({p.World})" : "");
        // Amber when someone sells it cheaper there, or when the outlier checks changed it (a lone low listing skipped,
        // recent sales used): the hover says why.
        TableCells.Right(text, p.Price < l.Listing.UnitPrice || p.Adjusted ? Amber : (Vector4?)null);
        var why = string.Join(". ", new[] { p.World != null ? $"On {p.World}" : null, p.Note }.Where(x => x != null));
        if (why.Length > 0) Hover(why);
    }

    private List<FleetColumn<ComparedListing>> ListingColumns(bool rivals, bool cheaperBy) => new List<FleetColumn<ComparedListing>>
    {
        new("item", "Item", x => Ui.Text(ItemName(x.Listing.ItemId, x.Listing.Hq)), x => ItemName(x.Listing.ItemId, x.Listing.Hq), Locked: true),
        new("qty", "Quantity", x => RightNumber(x.Listing.Quantity), x => x.Listing.Quantity),
        new("price", "Price each", x => GilCell(x.Listing.UnitPrice), x => x.Listing.UnitPrice),
        new("vendor", "Vendor price", x =>
        {
            var v = ListingVendor(x.Listing.ItemId);
            if (v > 0) TableCells.Right(Gil(v), Dim); else Colored(Dim, "—");
            Hover("What a vendor pays for one (salvage at the Salvage page's prices)");
        }, x => ListingVendor(x.Listing.ItemId)),
    }
    .Concat(cheaperBy ? new List<FleetColumn<ComparedListing>> { new("cheaperBy", "Cheaper by", x => TableCells.Right(Gil(x.UndercutBy ?? 0), Amber), x => x.UndercutBy ?? 0) } : new())
    .Concat(rivals ? Universalis.Scopes.Select(scope => new FleetColumn<ComparedListing>($"cheapest{scope}", $"Market on {(scope == "world" ? "World" : scope == "dc" ? "DC" : "Region")}",
        x => RivalCell(x, scope), x => x.In(scope)?.Price ?? double.MaxValue, x => x.In(scope) == null)) : Enumerable.Empty<FleetColumn<ComparedListing>>())
    .Concat(new List<FleetColumn<ComparedListing>>
    {
        new("total", "Total", x => GilCell(x.Listing.Value), x => x.Listing.Value),
        // Amber once it's unsold for a while.
        new("age", "Up for", x => { if (x.Listing.Stale) Colored(Amber, Age(x.Listing.AgeDays)); else Ui.Text(Age(x.Listing.AgeDays)); }, x => x.Listing.AgeDays),
        new("retainer", "Retainer", x => Ui.Text(x.Listing.RetainerName ?? "—"), x => x.Listing.RetainerName ?? ""),
        new("character", "Character", x => CharacterCell(x.Listing.OwnerName ?? "—", x.Listing.World ?? ""), x => x.Listing.OwnerName ?? ""),
        new("account", "Account", x => Ui.Text(x.Listing.Account is { Length: > 0 } a ? a : "—"), x => x.Listing.Account ?? "", Hidden: true),
    }).ToList();

    private FleetTable<MarketAccountRow> MarketAccountsTable => marketAccountsTable ??= new FleetTable<MarketAccountRow>("marketAccounts", plugin.Configuration, new List<FleetColumn<MarketAccountRow>>
    {
        new("account", "Account", a => Ui.Text(a.Account), a => a.Account, Locked: true),
        new("characters", "Characters", a => RightNumber(a.Characters), a => a.Characters),
        new("characterGil", "Character gil", a => GilCell(a.CharacterGil), a => a.CharacterGil),
        new("retainers", "Retainers", a => RightNumber(a.Retainers), a => a.Retainers),
        new("retainerGil", "Retainer gil", a => GilCell(a.RetainerGil), a => a.RetainerGil),
        new("total", "Total", a => GilCell(a.Total), a => a.Total),
    });

    private readonly MarketCache marketCache = new();
    // The page's lists for the filter typed, kept until the next read or a change to the filter.
    private (List<ComparedListing> For, string Filter, List<ComparedListing> Undercut, List<ComparedListing> Unsold)? marketRows;

    private void DrawMarket()
    {
        reader.ReadIfDue();
        RefreshButton();
        FilterBox(ref marketFilter, "market");
        ReadLine(reader.Market, FleetReader.MarketEvery);
        var m = reader.Market.Data;
        if (m == null) return;
        var live = m.Live is { Error: null };

        var characterGil = m.Accounts.Sum(a => a.CharacterGil);
        var retainerGil = m.Accounts.Sum(a => a.RetainerGil);
        // As the app's cards: Fleet gil, and Up for sale (only for retainers, as there).
        var stale = m.Listings.Where(l => l.Stale).ToList();
        var fleetCard = ("Fleet gil", new[] { GilRun(characterGil + retainerGil) },
            (new[] { GilRun(characterGil, ""), T($" on {m.Accounts.Sum(a => a.Characters)} characters · "), GilRun(retainerGil, ""), T($" on {m.Accounts.Sum(a => a.Retainers)} retainers") }));
        if (reader.Settings.Data?.UsesRetainers ?? true)
            SummaryCards("##marketCards", fleetCard,
                ("Up for sale", new[] { T($"{Number(m.Listings.Count)} listing{(m.Listings.Count == 1 ? "" : "s")} · "), GilRun(m.Listings.Sum(l => l.Value)) },
                    new[] { T($"{Number(stale.Count)} up for {m.Settings.StaleDays}+ days ("), GilRun(stale.Sum(l => l.Value)), T(")") }));
        else SummaryCards("##marketCards", fleetCard);
        ImGui.Separator();

        Heading("Gil per Account");
        MarketAccountsTable.DrawControls();
        using (var child = Dalamud.Interface.Utility.Raii.ImRaii.Child("##marketAccounts", new Vector2(0, Math.Min(200 * ImGuiHelpers.GlobalScale, (m.Accounts.Count + 2) * ImGui.GetFrameHeightWithSpacing())), false))
        {
            if (child.Success) MarketAccountsTable.Draw(m.Accounts);
        }

        var all = marketCache.Compared(m);
        if (marketRows is not { } kept || !ReferenceEquals(kept.For, all) || kept.Filter != marketFilter)
        {
            var compared = all.Where(x => Matches(marketFilter, ItemName(x.Listing.ItemId, x.Listing.Hq), x.Listing.RetainerName, x.Listing.OwnerName, x.Listing.World, x.Listing.Account)).ToList();
            marketRows = kept = (all, marketFilter,
                compared.Where(x => x.Undercut).OrderByDescending(x => (x.UndercutBy ?? 0) * x.Listing.Quantity).ToList(),
                compared.Where(x => x.Listing.Stale).OrderByDescending(x => x.Listing.AgeDays).ToList());
        }
        if (m.Live?.Error is { } error) Colored(Amber, $"Live prices: {error}");
        else if (m.Live?.Stale is { } old) Colored(Amber, $"Some live prices are from {old.Since.ToLocalTime():g}: {old.Problem} They update at the next read.");
        if (m.Settings.LivePrices && reader.AskingUniversalis)
            Colored(Dim, m.Live == null ? "Getting live prices from Universalis..." : "Updating live prices from Universalis...");
        else if (m.Live is { Error: null } && marketCache.Working) Colored(Dim, "Working out the new prices...");
        if (live)
        {
            Heading("Undercut Listings");
            Note("Your listings that someone else sells cheaper on the same world (same item and quality), from Universalis, with the price on the data center and region. " +
                 "A lone listing far below the others isn't counted, and prices are checked against the last week's sales: an amber price says what was skipped. Biggest gap first.");
            var undercut = kept.Undercut;
            if (undercut.Count == 0) Ui.Text(all.Any(x => x.Undercut) ? "Nothing matches." : "None of your listings is undercut on its world.");
            else
            {
                undercutTable ??= new FleetTable<ComparedListing>("marketUndercut", plugin.Configuration, ListingColumns(rivals: true, cheaperBy: true));
                undercutTable.DrawControls();
                using var child = Dalamud.Interface.Utility.Raii.ImRaii.Child("##marketUndercut", new Vector2(0, Math.Min(260 * ImGuiHelpers.GlobalScale, (undercut.Count + 2) * ImGui.GetFrameHeightWithSpacing())), false);
                if (child.Success) undercutTable.Draw(undercut);
            }
        }

        Heading("Listings Unsold for a While");
        Note("Since the plugin first saw each listing (a repriced listing keeps its time). Prices are what you listed them at" +
             (live ? "." : "; whether they are undercut is checked only with Live Market Prices on (Settings)."));
        StaleDaysEditor(m.Settings.StaleDays);
        var unsold = kept.Unsold;
        if (unsold.Count == 0) { Ui.Text(all.Any(x => x.Listing.Stale) ? "Nothing matches." : $"Nothing has been up for {m.Settings.StaleDays} days or more."); return; }
        // With live prices, the cheapest rivals too (a table of its own, so each keeps its own columns).
        var table = live
            ? unsoldLiveTable ??= new FleetTable<ComparedListing>("marketUnsoldLive", plugin.Configuration, ListingColumns(rivals: true, cheaperBy: false))
            : unsoldTable ??= new FleetTable<ComparedListing>("marketUnsold", plugin.Configuration, ListingColumns(rivals: false, cheaperBy: false));
        table.DrawControls();
        table.Draw(unsold);
    }

    // The venture rewards at market prices per day, by scope, for the Income page and the Summary (null without live
    // prices): worked out once per read (MarketCache), not every frame.
    private Dictionary<long, Dictionary<string, double>>? VentureMarketPerDay(List<VentureIncomeRow> rows, int windowDays) =>
        marketCache.VenturesPerDay(reader.Market.Data, rows, windowDays, ListingVendor);
}
