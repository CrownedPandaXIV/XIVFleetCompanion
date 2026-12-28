# Changelog

All notable changes to the plugin are recorded here. Versions follow
[Semantic Versioning](https://semver.org): MAJOR.MINOR.PATCH.

## 2.7.36 - 2026-12-28

### Changed
- **Subs, "On a Fight Club route":** the line above the table counts the subs on a route Fight Club lists, at a rank
  it lists it for (those with a Current gil/day), whether or not Fight Club builds is ticked. It replaces the count
  of ticked subs, so the tick is only for parts again: a sub kept on an older Fight Club route with the tick off still
  counts.

## 2.7.35 - 2026-12-21

### Fixed
- **Database connections closed on unload:** when the plugin updates, reloads or the game closes, the connections it
  kept open for reuse are closed at once, rather than sitting on the database server (counting towards its connection
  limit) until they time out.
- **Background work stops on unload:** Route Finder, Compare Builds and Levelling Plan work still running is
  cancelled, rather than carrying on after the plugin is gone.
- **No folder check on the game's thread:** with shared backups on, the once-a-minute look at whether a backup is
  due (its settings file and the backups folder) runs in the background, so a slow network or synced folder can't
  make the game hitch.

## 2.7.34 - 2026-12-21

### Changed
- **Steadier drawing:** every ImGui group, table, drag and drop, wrap width, colour and style the window opens is
  closed by an ImRaii scope, so an error partway through a page can't leave ImGui's stack unbalanced. Nothing looks
  or works differently.

## 2.7.33 - 2026-12-19

### Fixed
- **Build Finder no longer flickers:** with Sort by "Lowest rank", a table once sorted by a column (Voyage, say) could
  flip between its rank groups and the sorted list every frame. A table keeps its sort when its columns change, so it
  stays sorted (Reset Sorting brings the rank groups back). Route Finder's Item column is kept steady the same way.

## 2.7.32 - 2026-12-19

### Fixed
- **Minus signs show as minus signs:** the game's font has no minus sign, so a loss on the Income page ("-1,234") and
  the salvage less repairs line showed "=". They are hyphens now; the worked-out rank-up times on Subs
  and the repair kit estimate on Supplies use "~" in place of "≈", which the font also lacks.
- **Income, Subs:** Group by account, Columns and Export sit above the cards, as the app's. A character whose subs are
  all on routes Fight Club doesn't list shows "— *" under Expected with the same hover, and the repair kit price in
  the note is in gold.

## 2.7.31 - 2026-12-16

### Fixed
- **Numbers no longer run into the next column:** every right-aligned value in a table keeps about a character's room
  before its column's edge, so a number followed by a column of text ("1 Armoury chest") reads apart. A column fitted
  to its contents (double-click its edge) keeps the room.
- **Inventory, Where Is It?:** Quantity is a column of its own width, fitted to its contents and dragged wider or
  narrower as any other, with the empty space after it, instead of stretching to the window's right edge.

## 2.7.30 - 2026-12-16

### Fixed
- **Inventory, Where Is It?:** every item's rows share the same columns: the items are one table, each item's name and
  count a heading row in it, so a column dragged wider or narrower (or a sort) applies to all of them, and widths
  remembered from earlier versions no longer leave some items' columns narrower than others'. The column titles stay
  at the top while it scrolls; "The first 50 items that match" shows above the table.

## 2.7.29 - 2026-12-15

### Changed
- **Large figures are bigger,** about twice the size of the text around them, as the app's Trends figures: on Trends,
  the trend cards, the Summary's cards and boxes, and the Voyage Planner's boxes.
- **Trends, Now / Change over this span / Gained a day** sit together at the left, as the app's, rather than spread
  across the window.
- **Trends table:** drag its bottom-right corner to make it taller or shorter (remembered), as the app's; it starts
  taller, as the app's does.

### Fixed
- **Labels over fields** (Trends' Value, Show, Time span and View, and the Voyage Planner's): those after the first sat
  a couple of pixels lower than the first, and their fields with them.
- **Trends chart:** the shading stops at 0 instead of running on into the room left below it.

## 2.7.28 - 2026-12-15

### Changed
- **Inventory, Where Is It?:** each item's name is a heading with its count dim after it, as the app's (no longer a bar
  that folds away); quantities sit at the right of their column; Export sits beside Columns on the top row.
- **Inventory, Fleet:** the top row is Filter, Hide equipped gear, Columns and Export, as the app's.

### Fixed
- **Inventory, Where Is It?:** the Where column is wide enough for its title (it showed "WHE...").

## 2.7.27 - 2026-12-15

### Changed
- **Column choices are shared with the app and every PC:** the columns shown in a table, and their order, are kept in
  the database, so hiding, adding or moving one (or Reset columns) shows the same in the app and on the other PCs.
  Until a table's columns are changed after updating, each side keeps its own choice. Needs app 1.13.18.
- **The dotted line under a value with a hover** (Avg ilvl on the Retainers page, and elsewhere) has clear gaps at any
  display scale, as the app's; scaled up, it had run together into a solid line.

## 2.7.26 - 2026-12-15

### Fixed
- **An account's heading scrolled out of a table showed over what's above it** (the chart on the Character Roster),
  as did a note across a row. They now stay inside the table's rows.

## 2.7.25 - 2026-12-15

### Changed
- **Account headings in tables as the app's:** the account's name large in the heading colour, then its count and
  who syncs it dim, under a line, in place of the coloured band. The first column (the drag handle and ×) is no
  longer as wide as that line.
- **The trends button beside a name** is the app's small step line, without the box.

## 2.7.24 - 2026-12-14

### Changed
- **Tables stretch across the window again,** with their scrollbar at the window's right edge: in 2.7.23 they stopped
  after their last column, which left their scrollbar in the middle of the window.
- **Chart cards side by side** (a character's or Free Company's own trends) keep their buttons at their own right
  edge, rather than over the next card.

## 2.7.23 - 2026-12-14

### Changed
- **Laid out as the app's:** page titles are larger; the Salvage total is a heading; chart cards show the figure large
  with its name above, and their buttons (7 d, 30 d, 90 d, Open in Trends, Hide) at the right, in place of the bar
  that folded them away.
- **Tables are only as wide as their columns,** as the app's, rather than the whole window.
- **Voyage Planner:** Rank and the four parts on one row; the five stats in separate boxes with the number large;
  Route, What this build reaches and Possible loot headings the size of Build's, with lines between the parts of the
  page; the market price list is as wide as its text, so it's no longer cut off.

## 2.7.22 - 2026-12-14

### Fixed
- **"Fleet" in the info bar could disappear after the plugin updated,** until the game was restarted: the new copy
  could be handed the old copy's entry just as it was being removed. It now notices and takes the entry again within a
  few seconds.

## 2.7.21 - 2026-12-11

### Changed
- **Matched to the app's look:** section headings and the summary boxes' big figures in larger text (as the app's),
  column titles in capitals and softer colour, the open tab in blue, checkboxes with a visible border, no lines
  between summary boxes, and the Filter boxes with "Filter" greyed inside them.
- **Shopping List choices are shared:** Buy from vendors, Show held items and the price scope are kept in the
  database, so the app and every PC show the same list.
- **Columns fit their contents:** every table measures its columns once again (saved widths are reset this once), so
  Made's "of 2 / all made" and the Market board column are no longer cut off. Double-click a column's edge to fit it.
- The Summary's warnings line keeps its button beside the text when there is room.

## 2.7.20 - 2026-12-11

### Added
- **Settings in tabs, as the app's:** General, Database, Backups, Data and Setup Help, with the same sections in the
  same order. The tab last open is remembered.
  - General: Syncing and Characters (the plugin's own), Look, What do you run?, Live Market Prices, Warnings,
    Updates and Credits (moved here from the Status page).
  - Database: the connection form as the app's (Address and Port, Database and User, the password box says
    "(already set - leave blank to keep)", Test Database Connection, Save, and a Setup Help link), New database on this
    PC (folded away while the connection works), Move the database to this PC (behind "Move the database here..."),
    Leftovers, Connections in Use, Speed Check, and Move your fleet.
  - Setup Help: Set up this PC, then Connect another PC (with Let other PCs connect and whether other PCs can reach
    this one), The plugin, Tailscale (with a connection test) and Found a problem?, and Remove everything (behind
    "Remove everything...", with Cancel).
- **What's new** (Settings → General → Updates): what changed in this version and the few before it.
- **Speed Check** (Settings → Database): "Run speed check" times what each page reads, with Copy results.
  /xivfleet speedtest opens it there.

### Changed
- **Matched to the app across every page (third parity review):** one Refresh in the page's header; link-style
  buttons where the app has links; labels above the fields on Trends and the Voyage Planner; number boxes without
  -/+ buttons, saved when you leave the box (Supplies, Gil & Market, stale days); no separator lines.
  - Character Roster: drag rows by the grip to reorder; the × beside a name removes it, asking "Remove ...?" with
    No and Yes, remove. PCs: the × beside a PC's name.
  - Trends: Now, Change over this span and A day on average as three figures; ▲/▼ on the Summary tiles; a
    character's or Free Company's trends open in a box over the page.
  - Inventory: characters and Free Companies chosen with chips and a search box.
  - Tables: right-click a table for Copy table and Export to CSV (the Export button stays).
  - Voyage Planner, Route Finder, Build Finder: the app's layout (grid of parts, route as chips, two-line steps,
    the What you want box).
  - Parts: Look ahead and Filter on one line above the tabs.
  - Messages: "Settings → Database" where the database isn't set up yet; the backup tools and Remove everything
    worded as the app's.

## 2.7.19 - 2026-12-11

### Changed
- **Backups, Database tools and the fleet file backups matched to the app:** the same order, labels, notes and
  buttons. Backups: "Backups of the shared database", daily checkbox first, Backup folder and Second copy with
  Browse..., Undo changes, Back up now, and Restore with the app's warning. Database tools: New database, Move the
  database here (checks by itself), Let other PCs connect, Leftovers (with a confirm before removing), "Connect
  another PC" (renamed from "What another PC needs"), Found a problem? and Remove everything use the app's wording.
  Fleet file: "Backed up as X.", and an Open the folder button.

## 2.7.18 - 2026-12-11

### Changed
- **Matched to the app across every page (parity review):** where the two said or showed something differently, both
  now use the clearer of the two. In the plugin:
  - Subs pages: Supplies per-day numbers, FC credits as summary cards, Salvage breakdown as a table in the hover,
    Parts tables (Due column with Look ahead only, Look ahead above the tabs, amber counts), Sub Rules as a sortable
    table with "Not saved yet" and an All characters picker with search, Shopping List keeps the last list when an
    update fails.
  - Gil & Market: "Up for at least [N] days" with Save. Income: one note, "—" where nothing is expected, Most valuable
    after the market columns, By Route only when a route matches.
  - Summary: "Loading..." and "Needs Attention". Character Roster: notes above the table, "No rows found.".
  - Inventory: Where Is It? first, sortable, with Columns and the character's world; "Searching...", "Search failed".
  - Trends: change shown as "(+12.5%)" in colour, "Time span" and "View" labels, "Loading...".
  - Settings: Warnings with Save, Undo changes and "Not saved yet", repair kits and ceruleum on one row; the
    colour-blind explanation shown under the box; "Loading..." while reading.
  - Fight Club import: "Columns found in the file" shows "(none)" when empty, "—" for blanks.
  - Credits on the Status page as the app's: "couldn't work without these plugins", one line per plugin.
  - Tables no longer offer Account twice in Columns (the master list's Account stays).
  - Hovers end with a full stop.

## 2.7.17 - 2026-12-11

### Changed
- **More matched to the app (parity audit):**
  - Supplies: "Use over the last [N days]", and no hovers on it or on "Buy enough for".
  - Income: no hover on "Income over the last".
  - Parts, Sub Rules: no note above the table.
  - Shopping List: no hover on Copy as Text.
  - Subs, Repair in: before a workshop reading, the hover says "the plugin reads them while…", as the app's.

## 2.7.16 - 2026-12-10

### Changed
- **Income, live prices as the app's:** at the top of Loot per Voyage and Retainer Ventures, which worlds the live
  prices are from and how they're picked, the prices adjusted for odd listings, and, when some are from an earlier
  check, the date and time and why (or, when none arrived, why and that vendor prices are shown). The short
  "Live prices didn't arrive" and "Working out market prices..." lines are gone, as in the app.

## 2.7.15 - 2026-12-10

### Changed
- **More matched to the app (parity audit):**
  - Trends: the note under the chart reads as the app's.
  - Parts, Sub Rules: the button is "Add Rule".
  - Income: the Route column has no hover, as the app.
  - Compare Builds: the Voyage heading names where market prices are from, and the note under the table no longer
    repeats it.
  - Gil & Market: old live prices "update at the next refresh"; no loading lines while live prices are fetched.
  - Build Finder: no "Your parts haven't been read yet" line.
  - Settings: the Import Fight Club Data button has no hover (the note beside it says the same).

## 2.7.14 - 2026-12-10

### Changed
- **Free Company Inventory matched to the app:** the "Aggregate totals across selected FCs" box, one row per item
  with its total, most held first (the column choices are hidden while it's on).

## 2.7.13 - 2026-12-10

### Changed
- **Settings matched to the app (parity audit):**
  - What do you run?: the app's note, which now says the Sub Calculator pages are left out with retainers only too.
  - Live Market Prices has its heading, the checkbox reads "Use live prices from Universalis", and the app's full
    note shows under it rather than in a hover.
  - The colour-blind option's hover adds that gil, addresses, Free Companies and classes are then in plain text.
  - Headings as the app's: Database Connection, Connections in Use, Look.
  - Warnings: one note under the boxes, as the app's, in place of a hover on each box.
- **More matched to the app:**
  - Character Inventory has the app's "Aggregate totals across selected characters" box: one row per item with its
    total, most held first (the column choices are hidden while it's on).
  - Levelling Plan: "Chance to open a sector" before the box and "%" after it, as the app.
  - PCs: the Remove hover uses the app's wording.
  - Trends icons say "Show trends for ...", and Refresh has the app's hover.

## 2.7.12 - 2026-12-10

### Changed
- **Matched to the app (parity audit):** the Summary's trend charts leave out Ceruleum, Repair kits and Salvage value
  when What do you run? is retainers only, rather than when no subs have been read.

## 2.7.11 - 2026-12-10

### Changed
- **Matched to the app (parity audit):** with What do you run? set to retainers only, a Sub Calculator page (Voyage
  Planner, Route Finder, Build Finder, Compare Builds, Levelling Plan) that's open goes back to the Summary, as the
  other sub pages do.

## 2.7.10 - 2026-12-10

### Changed
- **Matched to the app (parity audit):**
  - **Roster:** Synced by and FC points show by default. When What do you run? is retainers only, Ceruleum, Repair kits and
    Submarines start hidden; when it's subs only, Retainers does. They can still be added in Columns.
  - **PCs:** Venture Log shows by default.
  - A table whose columns you've already chosen keeps your choice; "Reset columns" brings the new defaults.

## 2.7.9 - 2026-12-10

### Changed
- **Matched to the app (parity audit):**
  - **Market:** Undercut Listings no longer has a Total column; in Listings Unsold for a While, Total comes before
    the Market on columns. The Account column shows by default. Up for is no longer amber, and Vendor price and
    "None" are no longer dimmed.
  - **PCs:** the account is its own Account column after PC, not in brackets beside the PC's name.
  - **Retainers:** Owner comes before Retainer.
  - A table whose columns you've already chosen keeps your choice; "Reset columns" brings the new order.
- **Gil in gold everywhere:** every gil amount that wasn't green, amber or red is now gold, as in the app: Market's
  Cheaper by, Vendor price and rival prices, a gain of 0 on Routes, the repair figures in the Planner's Repairs note,
  each account's figure under Salvage brought back, and the gil columns you can add to tables.

## 2.7.8 - 2026-12-09

### Changed
- **Matched to the app (parity audit):**
  - **Voyage Planner:** the cards' notes read as the app's: "sent out again as soon as it's back (N voyages a day)",
    "with the bonus it's sure of; up to N with luck", and "X gil a day at Y a kit; parts last N voyages" (or "Set the
    repair kit price on the Supplies page for the gil; ..."). The market-price note no longer has a hover.
  - **Subs:** with no subs built, "No built submarines found." The Next rank hover says the bonus is used "once the
    plugin (0.7.0+) has recorded a few of its voyages".
  - **Income:** an Expected "—" no longer has a hover; the unmatched-subs hover says "does not list".
  - **Market:** the Undercut Listings and Listings Unsold notes read as the app's; the separate "Live Market Prices is
    off" line is gone (the Listings Unsold note says so instead).
  - **Supplies:** the repair kit price hover reads as the app's.
  - **Character Roster:** the low ceruleum and repair kit hovers no longer give the number, as the app's.
  - **PCs:** "the Roster's Synced by column", and the database-moved note points to the Remove button.

## 2.7.7 - 2026-12-09

### Changed
- **Matched to the app (parity audit):**
  - **Income:** the Subs tab opens with the app's three cards, Fleet real net per day, Against expected and Below
    expected ("Nobody" when no one is), and the app's note under them, which now also says how many characters with no
    subs built are left out. The market columns explain their prices on hover.
  - **Supplies:** Fleet use per day, To last N days, buy, and Runs out first are cards, as in the app.
  - **Market:** Fleet gil and Up for sale are cards, as in the app.
  - **Voyage Planner:** the gil card reads "expected, at vendor prices (salvage at the Salvage page's)".
  - **Subs:** "Back" says "Back and waiting to be collected" on hover.
  - **Shopping List:** "Buy from vendors" with nothing in it says "Nothing on this list is sold by a vendor."; its
    checkbox no longer has a hover.
  - **Trends:** the character tile is "FC points (as FC leader)" and, when empty, says it is recorded only for a
    character that leads its Free Company. "Remove one to add another.", and the × hovers "Remove".
  - **Parts:** with nothing to change, "No needs found - every sub matches its target build." (with Look ahead on, "...,
    with no new build due in that time.").
  - **PCs:** a plugin too old for the app shows "(update)" in red, with "Too old for this app: update the plugin to
    0.14.0 or newer"; an older one says only "Older than X on another PC".
  - **Characters:** the "not synced" and "Synced by" hovers and the Remove hover use the app's wording (the "Synced by"
    hover no longer says "in this game" when another PC syncs the character).
  - **Account bands:** one row reads "1 part", "1 character" or "1 Free Company", not "1 parts".
  - **Free Companies:** the House hover shows just the date it can bid from, and the Last entered hover just the date.

## 2.7.6 - 2026-12-07

### Added
- **Salvage brought back:** under the Salvage page's total, what the subs have brought back since the first voyage that
  brought salvage ("Brought back since Oct 7, 2026: 12,345,000 gil, 650 pieces from 1,200 voyages."), at the fixed
  salvage prices, from every voyage recorded. It doesn't drop when salvage is sold or moved to another character. Hover
  it for each month; with more than one account, a line under it gives each account's figure (a Free Company counts on
  the account its chest is counted on). The Summary shows the gil under Salvage Held, dimmed.
- **More columns to add to the tables, as the app's:** the Columns button now also lists the app's extra columns for
  each table about characters or Free Companies (Subs, Parts, Retainers, Route Optimization, Salvage, Income, Character
  Roster, Supplies, Free Companies, FC credits and the Summary's tables). Character: World, Account, Gil, Ceruleum,
  Repair Kits, Retainers, Retainer Gil (total), Submarines, Subs Built, Sub Slots, Last Synced, House, Free Company, FC
  Leader, FC Points, FC Rank, FC Members and Ceruleum in FC Chest. Free Company: Rank, Founded, Account and the tracked
  members' totals, and the ceruleum in the FC chest. Columns that would repeat one the table has are left out. The list
  is grouped under headings ("This table" for the table's own) and can be searched once it's long. The added columns
  are read only while shown, again every minute; when they can't be read, the table says so beside the Columns button.
  Works on PostgreSQL and the fleet file.

### Changed
- **Supplies laid out as the app's:** what to buy is two columns, **Buy ceruleum** and **Buy repair kits**, each after
  its supply's days left and sortable on its own (was one "To buy" column); empty when none are needed. Days left and
  what to buy show the date it runs out on hover ("Runs out about Wed, Dec 9, 14:00"). The app's note under the summary
  now shows here too (what use per day and days left mean, and how many characters without subs are left out). The FC
  credits table shows each Free Company's world after its name. The Account column offered there is the extra
  columns' one (the table's own hidden copy is gone).
- **Salvage laid out as the app's:** the total, the standard and extravagant count and the note come first, then the
  trend card.
- **Headings in Title Case, as the app's:** Gil per Account, Undercut Listings, Listings Unsold for a While and Retainer
  Ventures.
- **Export file names, as the app's:** the page, then the heading the table is under ("Gil & Market - Gil per Account",
  "Income - Loot per Voyage", "Parts - Craft first"), or the page alone when it has none.
- **Reset Sorting, as the app's** (was "Reset Sort"). Levelling Plan's note under a sorted table ends with a **Back to plan
  order** link, as the app's.
- **"Updated … ago" line:** pages read every minute say "(every minute)" (was "every 1 minutes").
- **Retainer Ventures:** one reward reads "1 reward" (was "1 rewards").
- **Inventory:** Fleet says "Nothing held." (or "Nothing matches.") when there's nothing to list, and an empty Free Company
  chest says why it may be empty (Allagan Tools only knows a chest once it has been opened in the game), as the app's.
- **Retainers:** with none at all, the page says "No retainers found.", as the app's.
- **Trends:** Chart and Table buttons, the chosen one highlighted, as the app's View switch (was one "Show as table" /
  "Show as chart" button).
- **PCs:** the intro line is the app's, on its own line: it also says that "Check what I can see" shows its result here
  and that a PC no longer used can be removed. With none yet: "No PC has reported yet. Each one appears here at its next
  sync.", as the app's.
- **Summary laid out as the app's,** so the two match section for section:
  - Headings in Title Case ("Needs Attention", "Subs Ready for New Parts").
  - **Subs box:** "Parts to craft" moved here from the Subs Ready for New Parts heading; "Salvage Held"; why no route is to
    switch, as on Route Optimization; buttons View Subs, View Route Optimization and View Parts.
  - **Retainers box:** "N out, N back within an hour"; buttons View Retainers, View Income and View Gil & Market.
  - **Supplies box:** the warning settings in one line with "Change in Settings" (was "Warnings are set in Settings");
    the first to run out coloured as on Supplies; button View Supplies.
  - **New tables,** each only when something is in it: **FC Houses Not Entered Recently** (with View Free Companies),
    **Low Repair Kits / Ceruleum** and **Retainers Without a Venture**.
  - With subs turned off, the subs lines are left out of Needs Attention and the warning settings show under it.
  - **Subs Ready for New Parts** can be sorted by its columns and has Columns and Export, as the other tables; characters
    no longer synced are left out of it and of "parts to craft", as in the app.
  - **Characters synced by more than one game:** the app's warning now shows in the plugin too, on the Summary and PCs
    pages: which characters, why, and the two ways to fix it (PostgreSQL; the fleet file keeps no label history).
- **Sidebar counts match the Summary:** characters no longer synced are left out of Parts' "ready" and the Summary's
  count, and with subs turned off the subs back and ready aren't counted. The app's sidebar now has the same counts and
  hovers.
- **"Nothing matches."** when a filter hides every row on Subs, Character Roster, Retainers, Free Companies and Gil &
  Market (was an empty table, or the "nothing there" text). The app now has the same filter boxes.
- **Retainers: hover Avg ilvl for each slot, as the app:** the item worn (with "(HQ)"), its item level and how it does
  against the gear target (OK, Mismatch, Wrong Job, Empty). **Click** it for the same table in a small window, where
  hovering a slot that falls short shows gear suggestions: up to ten pieces for that slot the class can wear, at or under
  the target, crafted only when the target says so (was "the app's Retainers tab shows which slots"). The app's Gear
  target is now one column with Edit, as here.
- **Income:** the tabs are named "Loot per Voyage" and "Retainer Ventures", as the app's headings; the tabs for what
  you don't run (What do you run?) are left out, as in the app; and "Income over the last [30 days]" sits above the tabs,
  as in the app, for all three (it was only on the Subs tab). The app's Income page now has the same three tabs.
- **Parts:** the tabs are in the app's order, **Summary** first, then Detail, Shopping List and Sub Rules; and with Look
  ahead on, the Summary shows **Needed now** and **Coming up** side by side, as the app's (it was one count). On Detail,
  Status reads "Needs Crafting" and a part needed now shows **"now"** in Due (it was blank), as the app's. The app's
  Parts page now has the same tabs, heading, "new" rank and coloured Status. Due reads "in 4d 2h (Thu, Oct 23)" with the
  app's hover, in normal text (it was dimmed).
- **Subs and Parts Detail: Character always shows** (it can't be hidden), so you can see whose subs the parts go to, as in
  the app.
- **PCs page notes, as the app's:** games with no account label; characters no game syncs (the game a character last
  logged in on syncs without it); the database moved here and which games haven't switched over yet; games whose plugin
  is too old; and accounts no game has reported for.
- **Retainers:** the warning for retainers whose items haven't been seen says what it means and what to do, as the app's,
  with **Which retainers** to unfold (it said "hover Avg ilvl for which").
- **Income, Loot per Voyage:** "By Route" in Title Case, as the app's.

## 2.7.5 - 2026-12-07

### Fixed
- **FC points dropped to 0 for an hour at a time** (Trends dipped by a Free Company's whole points, then came back): just
  after AutoRetainer logs a character in, FC Tracker can give 0 for a Free Company whose points it hasn't read yet, and
  that 0 was recorded. It's now skipped: the Free Company keeps its last points, in Trends and on the Free Companies
  list. The dips already in your Trends history are taken out once (an FC points 0 with real points before and after
  it), by the plugin or the app 1.13.7, whichever runs first.

## 2.7.4 - 2026-11-28

### New
- **Subs: how many subs follow Fight Club's builds,** above the table: "Fight Club builds: 212 of 320 subs" (the subs with
  Fight Club builds ticked, of all your built subs), in the app and the plugin alike.
- **Levelling Plan: "A new Free Company" in Sectors explored by,** above your Free Companies: plans a sub for a Free
  Company that has explored nothing yet (only A and B discovered), opening more on the way. For one sub (every sub in a
  Free Company plans from that Free Company's own sectors).

### Fixed
- **Levelling Plan: the part swap lines were cut off after "At rank N:"** (since 2.6.1): the part, what it gives and
  how much sooner show again, across the table.
- **Tables on pages that scroll (Levelling Plan stages, Supplies, Free Companies) ended early when a row wrapped onto
  more lines,** so the text under them was drawn over their last rows. They now end where their rows do.

## 2.7.3 - 2026-11-26

### Changed
- **Supplies: held ceruleum and repair kits follow the low-supply warnings** (Settings → Warnings), as the Characters
  list does: amber under the warning, red under half of it, green otherwise, the warning on hover. Before, they were
  coloured by days left.
- **Supplies: To buy follows days left,** each supply on its own: red under 3 days, amber under 7, green otherwise (it
  was always amber), as the app's.

## 2.7.2 - 2026-11-25

### Changed
- **Levelling Plan: the fewest days.** Part swaps are now judged by how much sooner the whole plan reaches the target,
  both on the route being run and on the best route the new part allows (a part that opens a better route was missed
  before), with no cap on how many. Several parts can change at the same rank.
- **Levelling Plan with a Free Company's sectors: sectors open on the way.** Each voyage through a sector has a chance
  to open each sector it leads to (25% to start with, from Pepper's guide; change it on the page), and the plan counts
  on the expected number of voyages. Stages say what they're expected to open, and when a stage goes out of its way to
  open a better sector.
- **Hovering a sector letter shows its name, map and rank** (Levelling Plan, Route Finder, Compare Builds).
- **Levelling Plan, easier to read:** "Not discovered yet" says when the plan opens a sector itself ("H opens on the way,
  by rank 97") instead of what it would add; a stage that doesn't reach the next rank shows its one rank ("96", not
  "96 → 96"); and the day strip labels only the stages with room, with the days under it where the stages end and
  never crowded (every stage's ranks and days on hover).

## 2.7.1 - 2026-11-25

### New
- **Settings → Connections in use** (shared database): how many of the database's connection slots are taken (when they
  run out, the plugins can't sync), split into the app, the plugins and anything else, and from which PC. A warning
  from 80% of the slots. Connections from another login (pgAdmin signed in as postgres, say) are counted, without their PC.
- **Settings → Sub Calculator Data:** which copy of the Sub Calculator's data is in use (the one this version came
  with, or a newer one downloaded by the daily check), when it was last checked, and Check now.

### Changed
- **A quiet note when live prices fall back:** Income's loot and ventures and the Summary's ventures now say in grey
  when live prices didn't arrive this time (vendor prices shown) or some are from an earlier check; the reason is on
  hover. The other pages with live prices already said so.

## 2.7.0 - 2026-11-24

### New
- **Sub Calculator data, daily:** newer loot and breakpoint data (XIVStats, Pepper's guide) is now checked every day and
  published once it passes the checks. The plugin downloads it once a day, or when the game next opens after a day
  missed, and uses it when it's newer than the copy it came with, so a patch's new data no longer waits for a plugin
  update. Nothing changes when it can't be reached.
- **Subs → Repair in:** how many more voyages each sub can go on its current route before a part needs repairing, from
  the last workshop reading of its parts. "Repair now" in red, 1 voyage in amber; the part and its condition on hover.

### Changed
- **Experience** with a bonus is now in whole points per sector, as the game gives it (Voyage Planner, Route Finder,
  Compare Builds, Levelling Plan).
- **Levelling Plan** works out its stage rows once per plan, not every frame.

## 2.6.1 - 2026-11-23

Fixes to the Sub Calculator, the workshop readings and the market price, from a full check of 2.6.0.

### Faster
- **Voyage Planner** works out market prices only when they change, not every frame: with Live Market Prices on it
  cost up to 12 ms and 10 MB a frame.
- **Route Finder** and **Compare Builds** search only for the routes they show: "Any" on a 30-sector map takes a fraction
  of a second instead of several, with far less memory, and a new choice stops the search still running. With the list
  cut to the best 100, the count reads "The best 100 routes" (the full count shows when every route fits on the list).
- Game data that can't be read is tried again every 5 minutes, not every 2 seconds.

### Numbers
- **Repair kits:** a part can still sail until its condition reaches 0, so it lasts one voyage longer than shown before,
  and a repair is always a full one. Kits a day and "parts last" were up to 45% too high.
- **Levelling Plan:** a stage's Exp a voyage and Exp an hour are now its averages, not its first voyage's.
- **Levelling Plan:** the "not discovered yet" hint looks at every rank of a stage, and says the rank when it's later.
- **Levelling Plan:** when the parts can't fly any route at all, it suggests the one part swap that lets the sub level.
- **Compare Builds:** a build whose parts can't be fitted at its rank says so and gets no voyage numbers or green marks.
- **Market price:** the check against last week's sales no longer overrides three or more listings that agree: that's
  the market dropping, not a lone low listing. Undercuts show again on Gil & Market.
- **Route Finder and Compare Builds** price gil on the market with Live Market Prices on (your sub's data center), as
  the app does.
- Routes that tie exactly (same time and range) always come in the same order.

### Pages
- When a page's working out fails it says so in red, instead of showing the last answer as if it were current (Build
  Finder, Route Finder, Compare, Levelling Plan).
- Levelling Plan: going back to a choice while another is being worked out no longer shows the other's plan; a sub's
  target at or below its rank moves to the next rank up; the "not discovered yet" sentence wraps.
- Build Finder: the Rank column comes back when you sort by a column header; "Ones I own" counts any part (and says so)
  until your parts have been read, instead of showing no builds.
- Compare Builds: "must go to" sectors from another map no longer leave every build with "No route fits".
- Subs and Route Optimization: a "needs …" route stays on one line, so long lists don't lose their last rows.
- The amber part-swap lines stop at the table's edge, with the whole line on hover.
- Each page's sub picker keeps its own search.
- The "needs …" marks follow a character moving to another Free Company.
- Route Finder: "Working out the routes…" as on the other pages; "A must isn't a sector this sub can go to."; wording as
  the app's.
- Gil & Market: the columns read "Market on World/DC/Region"; the Settings hover no longer says the Shopping List uses
  that price.

### Workshop readings
- A reading taken before AutoRetainer knows the character's Free Company waits for a later sync instead of being lost
  for the session.
- Readings are filed under the Free Company whose workshop they were read in (as the game says), not the one
  AutoRetainer last had.
- Part condition isn't read while the game says the parts aren't loaded yet (it could still hold another workshop's).
- Sector readings from two PCs are merged (a sector, once explored, stays explored), so a PC whose clock is ahead can't
  hide another's newer reading.
- Removing a character also removes its part readings, and the sectors and part readings of a Free Company no one is
  left in. The Free Company pickers take each FC's world and accounts from all its characters, as the app does.
- Releases ship the Sub Calculator data the tests ran on, the same as the app's.

## 2.6.0 - 2026-11-23

The Sub Calculator: five new pages for planning sub builds, routes and levelling, under a new Sub Calculator group in
the sidebar.

### New: the Sub Calculator

- **Voyage Planner, as in the app.** Pick a rank, four parts and up to five sectors, or start from one of your subs, and see:
  - the build's surveillance, retrieval, speed, range and favor;
  - the range the route uses against the sub's, the voyage length, experience and ceruleum, with Best order to put the
    sectors in the fastest order the sub's range allows;
  - for each sector, the loot tier, retrieval and double dip the build reaches (amber where XIVStats and Pepper's guide
    disagree, with how much more of a stat it needs);
  - the loot it can bring back, with how often ("about 1 in 15 voyages") and what one is worth, gil per voyage and per
    day, experience per day with the bonus the build is sure of (and the most luck can add), and repair kits a day
    (parts' wear as Submarine Tracker predicts it).
  With Live Market Prices on, the loot is priced on the market, on a world, data center or region you choose (your sub's data center to start). The plugin's figures are checked against the app's. `/xivfleet planner` opens it.
- **Route Finder, as in the app.** Two tabs:
  - **Best routes:** for one of your subs (or any parts and rank), a map, and what to go for (experience, gil or a
    chosen item), every route of up to five sectors that fits the sub's range and the longest voyage you pick, best
    first, with the loot tier at each stop and the range to spare. The map's sectors are tiles coloured by what your Free
    Company has done (explored, explore next, could open by chance, not yet); click one to make it a must, again to leave
    it out. Only sectors your FC has discovered are used, and routes that explore something new can go first. Gil is at vendor prices.
  - **Unlocks:** what your FC is sure to explore next, what could open by chance and from where, and the way to the next
    map, step by step. `/xivfleet routefinder` opens it.
- **Build Finder, as in the app.** Pick up to five sectors and what you want from each (a loot tier, optimal retrieval, a double
  dip, or particular items), and see every build that gets it, at the lowest rank its stats and parts allow:
  - what the goals need, the rank and the route's range, and each build's stats with what it has to spare (hover a "+"
    for what it's measured against), its voyage, and the parts you'd still need to get;
  - amber where only the lower of XIVStats' and Pepper's figures is met, or only builds sure to reach it;
  - sorted by lowest rank (grouped by rank), fastest voyage, fewest parts to get or most range to spare;
  - **Find an item:** every sector on every map that drops it, with the rank it needs, the tier, how often and how many
    at each retrieval; Add puts it in as a goal;
  - **Only these parts:** a filter per slot (Any, Standard only, Modified only, Ones I own, or parts to tick); a slot's
    Any is highlighted while it has a filter. The plugin's builds are checked against the app's. `/xivfleet buildfinder` opens it.
- **Compare Builds, as in the app.** Up to three builds side by side: one of your subs, one typed in, or Add to compare from the
  Build Finder and Voyage Planner. **Same route** compares the builds alone (a build that can't fly it says why);
  **Best route each** gives each build its own best route on a map, for experience or gil. Rows: the five stats, range
  used, voyage, experience and gil a voyage and a day, repair kits, gil after repairs, and what each build reaches at each
  stop; the best in each row is green. Gil at vendor prices. The plugin's figures are checked against the app's. `/xivfleet compare` opens it.
- **Levelling Plan, as in the app.** A sub's way from its rank to a target (its next build's rank to start, else the top rank),
  each voyage on the route best for experience an hour at its rank, experience carrying over as the game gives it:
  - voyages, days and the date it gets there, ceruleum and repair kits, and a strip showing each stage's share;
  - the stages as a table: ranks, time, voyages, route (with the sectors a new rank opens), parts, voyage length and
    experience, and, where a sector your FC hasn't discovered would do at least 1% better, by how much;
  - one sub, or every sub in a Free Company (a row each, with its own target);
  - keep the build, or suggest part swaps on the way (only parts the sub's rank allows; Standard parts only if you like),
    each saying whether you have the part and how much sooner it gets there, as a line before the stage that uses it;
  - **Use every sector:** the plan as if every sector were discovered.
  A plan from rank 1 to 145 takes about a second; changing a choice starts the new plan at once. The working out runs below the game's priority, so the framerate holds. The plugin's plans are checked against the app's. `/xivfleet levelling` opens it.

### Across the Sub Calculator

- **Choosing a sub or a Free Company:** a panel grouped by account label (characters and Free Companies in Character
  Roster order, with their world), with a search.
- **Tables like every other page's:** columns to size, move, sort and choose.
- **Clear buttons** on every search and selection: Clear sub, Clear route, Clear marks, Clear goals, Remove all builds,
  Reset target(s). Each shows only while there's something to clear.
- **"Working out…"** while a page works out its answer, the old answer dimmed until the new one is in.
- **An amber note for a part the rank can't fit yet** on the Voyage Planner and Compare Builds ("Not fittable at rank 10
  yet: Modified Whale (Hull) needs rank 50."); the build is still worked out as typed.
- **The game data behind it:** the loot each sector can give, by tier, and the stat breakpoints, from XIVStats with
  Pepper's FFXIV Ship Guide's beside them, shipped with the plugin and read again at each release. Surveillance, retrieval and
  favor are read from the game's files alongside speed and range.

### Elsewhere

- **Open in Voyage Planner** on each row of the Subs and Route Optimization pages.
- **Fight Club routes your FC can't run yet are marked** on Subs and Route Optimization: "needs R" (hover: where it opens
  from), with the best Fight Club route the FC can run now below it.
- **The next build on the Subs page stops at the game's top rank (145).** The game's rank table also lists experience
  "to the next rank" on the top rank, so the top was taken as 146.
- **Market prices skip odd listings** (Income, Gil & Market and the Voyage Planner): a lone listing far below the others is
  skipped, and a price still far under the last week's sales uses those instead. A price changed this way is amber, with
  a hover saying why; Income lists the items whose prices were changed.
- **The repair kit price is set on the Supplies page**, beside what to buy, instead of in Settings.
- **Sub part condition is recorded.** In the Free Company's workshop, the plugin reads each sub part's condition and saves
  the changes at the next sync, so the Sub Calculator can later work out how much each voyage wears your parts. Nothing
  shows it yet.
- **Explored sub sectors are recorded.** In the workshop, once the game has its sub list (the Voyage Control Panel's
  submarines opened, as AutoRetainer does at each collection), the plugin reads which sectors the FC has unlocked and
  explored and saves them at the next sync (database update 18). The Route Finder and Levelling Plan use them; until
  then every sector is allowed and they say "not read yet".

## 2.5.0 - 2026-11-21

Fixes from a full check of the plugin and the app. This entry grows until 2.5.0 is released.

- **Restoring a shared-database backup works after an update that added fleet views.** Before, any backup made
  before such an update failed to restore with a PostgreSQL message about CASCADE. The fleet views are now set aside
  first and made again straight after, whether the restore worked or not.
- **After a restore or a move, every game writes all of its data again at its next sync.** Before, data that hadn't
  changed since the plugin last wrote it was skipped for up to an hour, so a new, restored or moved database could
  show characters without their subs, retainers or bags until then. This also covers other games on the same PC
  and other PCs.
- **Moving the fleet or restoring a backup waits for a running sync to finish**, however long it takes. Before, it
  went ahead after a minute, while a big fleet's sync could still be writing.
- **Voyage loot is no longer missed when subs are collected out of order.** A sub that came back earlier but was
  collected after another sub's voyage was stored had its loot skipped for good. The plugin now keeps track per sub.
- **A problem reading Submarine Tracker's file only affects the voyage loot.** Before, it also stopped this PC's
  status (the app's PCs page) and venture rewards from saving. It's now listed as a problem on the PCs page.
- **An FC chest is kept for a day when no character seems to be in that Free Company.** AutoRetainer can briefly
  not know a character's Free Company, which used to remove the chest until the next hourly rewrite.
- Setup's administrator step reads its instructions as UTF-8 (a safeguard for Windows user names with accents).
- **Two PCs with characters in one Free Company no longer swap its chest back and forth.** Only the game whose
  character has the FC's subs writes the chest (any game does when nobody has subs there), so an old copy on another
  PC can't put back last month's chest, and the FC's salvage charts stop jumping.
- **Allagan Tools is asked on the game's thread**, as AutoRetainer is, so a sync can't catch it mid-change and report
  "open retainer X at a summoning bell" for no reason. If an Allagan Tools update changes how it answers, the plugin
  keeps the stored items (instead of reading them wrongly) and the PCs page says to update.
- **FC Tracker's file that can't be read is now said** on the PCs page (and logged once). Before, the house's last
  visit silently stopped updating until the 45-day demolition warning came up. An entry that looks blank (FC Tracker
  renamed something) is skipped, so a house isn't wiped from the app.
- **A sync that only partly saved says so:** the main window shows "Synced ... ago, partly" and, on hover, what wasn't
  saved. "Last sync" also updates when every character here is synced by another game.
- **Plainer messages** when the database is still starting up, has too many connections, is out of disk space, or the
  login isn't allowed to write; these are logged once, not every sync. An AutoRetainer update the plugin doesn't
  understand yet says to update XIV Fleet Companion, instead of showing an error.
- **Two games on one PC with the same Account Label (or none) are told so**, and to give each its own label: they
  share one row on the PCs page and overwrite each other's status.
- Which game a character last logged in on is now timed by the database's clock, so a PC whose clock is off can't
  lose (or win) a character wrongly.
- A renamed retainer's venture rewards aren't stored a second time under its new name.
- A retainer list AutoRetainer hasn't loaded yet (retainers with no id) is skipped rather than refused by the shared
  database every sync. A saved database login that can't be read is logged once and Settings says to enter it again.
- Updating or unloading the plugin mid-sync stops the sync and waits a moment for it, and settings are always saved
  on the game's thread.
- **Restoring a shared-database backup pauses the plugins on your other PCs first**, as moving the database does, so
  their syncs can't block it or write over it straight after.
- **Backups use tools new enough for the database:** an older PostgreSQL installed on the PC for something else is
  passed over for the downloaded tools, and when none are new enough it says so plainly.
- **A failed daily backup tries again after 30 minutes, then longer**, instead of every minute (each try started a
  process and wrote to the log). It's also made by the plugin when the app's daily task hasn't made one for two days.
- "Let other PCs connect" fixes a firewall rule left on another port (after setting PostgreSQL up again).
- Database updates have no time limit, but give way after 10 seconds when another PC is using a table, so they can't
  hold every other PC up.
- Moving the fleet from the shared database to this PC brings the shared database up to date first (an older one
  failed with a raw SQL error), and a move the other way can't end half-recorded.
- Moving or backing up works when the Windows user name or the database password has letters outside English: the
  copy goes to a folder the tools can open, and a refused password with such letters is said so.
- Removing a copy a move left behind names the PCs that may still need it to find the new address.
- The move window says to close the app on your other PCs first (a change made there during the move isn't copied).
  A damaged fleet file's advice also says to delete fleet.db-wal and fleet.db-shm.
- **Income is much faster for a big fleet:** on 80 characters with two months of history it took over two minutes;
  now about two seconds (the same answers).
- **The shared database and the fleet file sort the same way:** names and account labels go letter by letter whatever
  language the database PC's PostgreSQL was set up in, and missing names sort last on both.
- Windows of a number of days are exactly that many 24-hour days on both, so they don't shift by an hour after a
  daylight-saving change. The fleet file gets two more indexes (Trends for the whole fleet, the rank-up forecasts).
- A house warning now says "the game can demolish it in 3 more days" instead of "demolished after 3 more".
- **Current gil/day picks the Fight Club row for the sub's own build** (or, failing that, the fastest one its rank
  clears), not whichever row comes first in the spreadsheet, as the app now does.
- **The Shopping List saves its checked ticks back**, as the app does, so ticks for parts already crafted and held
  don't count again later when a new part is needed. A tick saved on two PCs at the same moment isn't lost.
- **Not synced, with no account labels:** characters are grouped by the PC they last logged in on, so closing one
  game no longer marks another game's characters as not synced. A character whose supplies aren't known yet isn't
  counted as low on them.
- Free Companies: an FC short on both rank and days says both ("Rank 2/6, and 25 more days").
- Market prices: the Shadow data centre is known, and Universalis's own list is asked again later if it couldn't be
  read at first.
- Route Optimization: with no sub off its Target route, it says why (no sub at rank 85 yet, or no Fight Club Data
  imported) instead of always "all on target", as the app now does.
- **A chart that can't be read says why**, instead of showing Loading for good and being read again and again (the
  fleet file busy, a dropped connection, no history yet).
- **"Remove everything from this PC" keeps its result on screen** (what was removed, or why it stopped), and the check
  of this PC no longer wipes other tools' results or restarts on its own.
- **A Made number typed on the Shopping List is always saved**, also when the list is worked out again under it.
  Unticking "all made" puts back the count from before, not 0.
- **Saving a change says what went wrong**: "Could not reach the database" only when it couldn't be reached.
- Test Database Connection connects the way syncing does (following a database that moved) and says a problem in
  plain words.
- Fight Club Data: a spreadsheet that can't be read says so, and merged cells are read right when the sheet doesn't
  start at A1 (in the app too).
- The Subs page's forecast line says when it couldn't be read. A passing database error no longer stops this PC's
  check-ins for the PCs page until the game restarts.
- Gil & Market: a fleet file without the loot view still shows the page (without loot prices).
- After the clocks go back, Inventory, Where Is It?, the Shopping List and Trends still refresh as usual.
- The unsold-days box follows a change made in the app or on another PC. Change order no longer flickers a row
  twice. Route Optimization shows a renamed character's new name. The "Choose characters" list is the right height at
  any UI scale. "Copied" on the Check page shows on the button, keeping the check's result. Supplies' "Updated" line
  sits on its own line. Database tools gives the last sync in local time with its offset, not marked UTC. Exported
  files are dated the same way as the app's on any calendar.
- **Less work each frame on big fleets:** Inventory (Characters, Fleet totals, Where Is It?), Retainers, Route
  Optimization, the sidebar and Summary work out their lists once per read, search or setting instead of every frame,
  and the colours are worked out once per look. Database tools reads the saved login and network adapters every few
  seconds, not every frame. Backups reads its settings every few seconds and lists the backup folder away from the
  game (a folder on a PC that's off no longer holds the game up), and looks for the app's backup task once at a time.
  The routes reuse the Parts read instead of reading the same views again.
- **The same names as the app:** Roster Name and Submarines, Venture type, FC name, Character override, the Parts
  Summary tab with Class needed and Still needed, Inventory's Character / FC / Fleet / Where Is It? tabs, and
  "World market / day". The Subs table has the app's columns in the app's order (Speed and Range shown), and sorts
  Current route by map first. "Another PC or account" instead of "another game"; Status's switch is called "Sync this
  game's fleet", as in Settings.
- Choosing a shared database puts the form for its details at the top of Settings, without the shared settings' read
  error above it.
- Loot per voyage: By route can be seen below a long subs table. "Ago" says days after 48 hours. Rank percent rounds
  exactly as the app. Sub Rules' All tick can be unticked (slot 1 stays). Market tables are the right height at any UI
  scale. The speed test's wording is up to date, and gives no frame time if the page wasn't open while it ran.
- **Supplies has the app's "Ceruleum from FC Credits" section** (the tanks each Free Company's credits buy and how
  long they last, per account and per FC, with the tank's price), and the app's summary: the fleet's use a day, what
  to buy to last the chosen days (with the repair kits' gil) and who runs out first. Days are worded as in the app
  ("6.2 days", "Under a day", "No use", "Not enough history").
- **Income has the app's Difference / day column** (real net less expected).
- **High-quality items say "(HQ)".** A high-quality stack is now stored as the game numbers it, so Inventory, Where Is
  It? and the Shopping List tell it apart (in the app too). Worn high-quality gear still counts for item level.
- **Trends' history no longer grows for ever.** Every change is kept; the hourly "still the same" repeats are thinned to
  one a day once they're over 30 days old, a week at a time in the background. No chart or figure changes.
- **A database move that fails after every PC was sent to the new database keeps it** (nothing is lost, and syncing
  carries on); only this PC's own saved details failing is reported.
- Releases are published only after the full tests pass.

## 2.4.8 - 2026-11-20

- **Supplies: the table stays below its controls.** After any change was saved in the plugin, the table moved up
  beside the "Buy enough for … days" controls until the plugin was reloaded.
- **Income: the explanation sits below the "Income over … days" choice** instead of beside it.

## 2.4.7 - 2026-11-20

- **Just this PC: changes made in the plugin now stick to the right character or retainer.** Since 2.2.0, ticking
  Fight Club builds, making a Sub Rule for one character, setting a retainer's gear target and **Change order** on
  the Character Roster saved most character and retainer ids slightly wrong in the fleet file, so the change matched
  no one. The plugin now saves them exactly, and puts back, once, the ones saved wrong where it can tell whose they
  were. The shared database and the app weren't affected.

## 2.4.6 - 2026-11-20

- **Remove on the Character Roster**, as in the app: removes a character and what is stored for it (subs, retainers
  and their market listings, inventory, Free Company details, its place in the order). It asks first. Its Trends
  history and venture rewards are kept but don't show. A game that still syncs the character adds it back at its next
  sync, so untick it in Settings → Characters there first. Works on both the shared database and the fleet file.
- **Gil & Market shows only the listings of characters on the roster**, so listings left from a character removed
  earlier (removing didn't delete them before) don't show.

## 2.4.5 - 2026-11-19

- **Long tables show every row again.** With Group by account on, the rows near the bottom of a long list (the last
  account's subs, for example) could be cut off and couldn't be scrolled to; they showed only when filtered or sorted.
  Every row in the plugin's tables is now the same height, which is what the scrolling relies on, so rows without a
  tickbox are a few pixels taller than before.

## 2.4.4 - 2026-11-19

- **The Subs page's Rank shows how far each sub is to its next rank**, as the app does: 68.81 is rank 68, 81% of the
  way to 69. Sorting by Rank goes by it too, so subs of the same rank are in order (before, they stayed in no
  particular order).
- **A sub almost at its next rank shows 99%, not 100%**, in the plugin and the app (the app showed "68.100").

## 2.4.3 - 2026-11-16

Simpler for new players: one clear way to do each thing, and nothing they don't need.

- **"Everything on this PC" is gone from Set up this PC.** It installed a whole PostgreSQL database for one PC, which
  **Keep it on this PC** does with one file and nothing to install. Set up this PC now says so. A database already set
  up that way keeps working.
- **With Just this PC, Database tools don't offer database setup.** They say there's nothing to set up, and that
  **Move your fleet** switches to a shared database.
- **The "Use a shared database" card** now says to set the database up in Settings → Database tools, not with the app.
- **One database connection in Settings**, instead of a Local / Remote switch between two. The one in use stays (or
  the other, if only that one was saved).
- **Account Label is optional with one account.** Settings mentions it quietly; the Status page warns only once more
  than one setup syncs the fleet.
- **FC Tracker's settings file** is only shown when it's needed (FC Tracker running but not answering directly, and
  its file not found).
- **Fight Club Data has a link to Fight Club's spreadsheet**, and says how to save it for the import.
- **The speed test from 2.0's testing** is out of the sidebar and the Status page (`/xivfleet speedtest` still works).
- Plainer labels: "Sync this game's fleet", "Sync every (minutes)", and Address, Login, Save and "Forget the saved
  connection" for the database connection.
- **Clearer names on the pages**, the same as the app's: the Subs page's **Craft?** is now **Fight Club builds** (ticked:
  from rank 85 the sub follows Fight Club's best build), **Roster** is **Character Roster**, and "setup" is now "game"
  (as in "synced by another game"). Column names are written one way throughout (Next build, Target route, Quantity).
- No more messages about old app versions: the plugin keeps the database up to date itself, and says so. Plainer hover
  text for the backup tools and the fleet file check.
- **Moving your fleet no longer refuses a good move at random.** A time just under half a millisecond could compare as
  different after copying (the move was refused and nothing changed).

## 2.4.2 - 2026-11-13

- **Big tables don't slow the game down when sorted.** A table sorted by a column was sorted again every frame: with
  10,000 rows by name, about 9 ms of the 16.7 ms a frame has at 60 fps. It's now sorted again only when its rows or the
  sort change (or once a second): 0.17 ms a frame for the same table.
- **Database tools check the port first**: Set up this PC, New database, Move the database to this PC, Let other PCs
  connect and Leftovers take a whole number from 1 to 65535, and say so plainly otherwise, before anything starts
  (Set up this PC installs PostgreSQL on it). The same as the app's (1.10.3).

## 2.4.1 - 2026-11-13

- **`/xivfleet routes` and `/xivfleet trends`** are now in the command's help, which is made from the window's pages so
  it can't leave one out again. A word it doesn't know (a typo) opens the window and says in chat which words there
  are, instead of quietly closing the window when it was open.
- **Plainer messages when the fleet file can't be used**: a full disk, a file that can't be written to or opened, and a
  damaged file (with where to restore a backup) now say so in plain words, and are logged once instead of at every
  sync.
- **Live Market Prices say plainly when Universalis doesn't answer** in the 20 seconds allowed ("no answer in 20
  seconds"), the same as the app's (1.10.2).
- Messages about the shared database no longer assume you have the app: they point to your other PCs and to Settings →
  Database tools.
- The plugin's description in Dalamud's list, and the download page, now say what the plugin does on its own since
  2.4.0, and that the app and PostgreSQL are only needed for some setups.

## 2.4.0 - 2026-11-13

Everything the app does, now in the game too: the plugin no longer needs the app for anything.

- **Export any table**, as the app does: every table has an **Export** button (beside Columns) with **Copy table**, to
  paste into a spreadsheet, and **Export to CSV**, which saves the same file the app does (Documents to start with).
  It's the whole table in the order shown, every row (not only those on screen), each cell as it reads.
- **Backups of the shared database** (Settings → Backups of the shared database), the same backups the app makes and
  sharing its settings on a PC with both: **Back up now**, a daily backup (made by a running game when the app's
  scheduled task isn't on this PC), a second copy, how many to keep, **Test** (loads one into a scratch database and
  compares it), **Restore** (backs up first, so it can be undone), **Restore from a file**, and **Get the backup tools**
  for a PC without PostgreSQL (only pg_dump and pg_restore, from PostgreSQL's maker, checksum checked).
- **Database tools** (Settings), as the app's Setup Help and Database tab:
  - **Set up this PC**: installs PostgreSQL and Tailscale (downloaded from their makers, checksum checked), lets other
    PCs connect, and makes the database and its login, with one Windows permission prompt. Then **Sign in to
    Tailscale**.
  - **New database on this PC**, **Let other PCs connect**, and **What another PC needs** (the details to type there).
  - **Move the database to this PC**: checked first, one consistent copy, every table compared, and only then every PC
    and app switched over. Anything that goes wrong before that puts everything back; the old database is never
    deleted.
  - **Leftovers from moving the database**, and **Remove everything from this PC** (only what was set up for the
    fleet; a final backup first if you like).

## 2.3.1 - 2026-11-10

- **Trends: salvage shows "Gained a day".** Salvage value and salvage items climb, then drop back when you sell, so "A
  day on average" counted every sale as a loss and showed next to nothing. For salvage it's now "Gained a day": every
  rise over the span added up, drops from selling left out. Everything else keeps "A day on average". The same as the
  app's.
- The setup question, Move your fleet and the README now say the app (1.10 or later) opens the fleet file on the same
  PC, instead of that it can't.

## 2.3.0 - 2026-11-07

- **Try the move first.** Settings → Move your fleet has a trial run: it copies your whole fleet and checks every row,
  exactly as a move does, then undoes it all and says whether the move would work and how long it took. Nothing
  switches and nothing is kept.
- **Restore a backup in the game** (Just this PC). The Status page lists the backups, each with **Restore**. Games can
  keep running: the fleet is put back in one go and they see it straight away. The backup is checked whole first, and
  your fleet as it was is backed up before, so a restore can be undone the same way.
- **A weekly damage check** (Just this PC): SQLite's own check that the fleet file is whole, once a week and on **Check
  now** on the Status page. If it ever finds damage, it says which backup to go back to, and daily backups pause so the
  good ones are kept.
- Tested with a big made-up fleet (100 characters, 400 subs, 800 retainers, 90 days of history, loot and ventures):
  every page reads in under a third of a second on both a shared database and the fleet file.

## 2.2.0 - 2026-11-07

**Just this PC**: your fleet can now live in one file on your PC instead of a PostgreSQL database, with nothing to
install.

- **A new setup is asked first** where its fleet data should live:
  - **Just this PC**: every game on this PC keeps the fleet in one file, `%APPDATA%\XIV Fleet Companion\fleet.db`.
    Syncing starts straight away. The XIV Fleet Companion app can't open the file, so you see your fleet in the game.
  - **Shared between PCs**: a PostgreSQL database set up with the app (its Database Helper is enough), as before.
  A setup that already has a database connection is never asked and keeps using it.
- **Several games at once.** Games on the same PC share the file and can sync at the same moment; one waits for another
  to finish writing rather than fail. Tested with four separate processes writing at once.
- **Not in a cloud or network folder.** OneDrive, Dropbox, Google Drive and similar copy the file while a game writes
  to it, which can damage it, so the plugin refuses to keep it there and says why.
- **It keeps itself up to date.** The plugin adds what a newer version needs to the file (never removing anything) and
  replaces the fleet views when they change, all or nothing. A file a newer plugin in another game already updated is
  left alone, and the Status page says to update.
- **Moving your fleet, either way** (Settings → **Move your fleet**):
  - from Just this PC to a shared database, when you get a second PC or want the app: set up an empty database with the
    app's Database Helper, enter its details, and move;
  - from a shared database to Just this PC, when this is the only PC you play on (it warns you if another PC synced to
    the database in the last day).

  Syncing waits while every table is copied, and other games on the PC wait to write. Then every row is compared on
  both sides, and only when all of it matches does anything switch. It never copies into a place that already has a
  fleet, and the side it came from is left as it was (a fleet file moved away is backed up before it's ever reused).
  If anything goes wrong, nothing changes.
- **Every game on a PC goes the same way.** The choice is kept beside the fleet file, so when one game chooses or
  moves, the others follow at their next sync. A second game on a PC that's already set up isn't asked.
- **Daily backups.** Once a day while a game runs, the file is copied into a `Backups` folder beside it, and the last 7
  are kept. The Status page shows the newest and has **Back up now**.
- On Just this PC, Settings shows where the file is in place of the database login, and the Status page leaves out the
  database connection test and speed test. Text that pointed at the app says where to find it in the game instead,
  and the PCs page talks about the games on this PC.
- **Without the app, the plugin does its part:** it saves each sub's Next Rank date once an hour (as the app does while
  it's open), so Route Optimization's forecast line works on Just this PC too.
- **The Supplies page's days can be changed in the game**, on their own line under the table's buttons: how many days its use per day is measured over (3, 7, 14 or
  30) and how many days of supplies to buy for (1 to 90), with the same checks as the app's Supplies tab.
- Everything the plugin writes and reads (syncing, every page, the edits made from the game, Trends) works on the file.
  The tests sync and edit the same made-up fleet into a PostgreSQL database and into a file, and every page must read
  the same from both.
- Gil & Market lists accounts by name.

## 2.1.0 - 2026-11-07

- **The plugin keeps the database up to date itself**, as the app does, so after an update nobody needs to open the
  app first. It carries the app's own update files (from app 1.9.0) and does exactly what the app does with them:
  - an empty database gets every table;
  - an older one gets each update it's missing, in order, each all or nothing;
  - the fleet's views are replaced when they changed, never with an older copy's.
- **The app and the plugin take turns.** Only one of them updates at a time; a game that finds another copy updating
  leaves it to that one and looks again a minute later. A database a newer app or plugin already updated is left alone,
  and the Status page says to update this plugin.
- It looks the first time the plugin reads or syncs, then every 10 minutes. The Status page shows the database's version
  and anything that stopped an update (such as a login that may only read), and the plugin's log says what changed.

## 2.0.0 - 2026-11-07

The fleet inside the game: every page of the app in the plugin's own window (Summary, Subs, Route Optimization, Parts,
Supplies, Salvage, Roster, Retainers, Free Companies, Inventory, Income, Gil & Market, Trends, PCs), the app's edits made
from the game, and Fleet in the game's info bar. Needs app 1.8.0, which adds what the plugin reads to the database: open
the app once after updating. Built in stages, each tried as a test build first:

- **Stage 1: speed test.** Main window → **Speed test (2.0)** (or `/xivfleet speedtest`) times reading from the
  database what the in-game Summary, Subs and Supplies windows will need: connecting, characters, subs, retainers,
  ceruleum and repair kits in FC chests, their use over the last 14 days, and the PCs. Three rounds, with the first,
  best and worst time of each, and the longest game frame meanwhile to show it doesn't stutter. It runs in the
  background, only reads, and **Copy results** copies it all to share.
- **Stage 2: the database views.** The speed test also times reading the ready-made views app 1.8.0 adds to the
  database (subs, supplies and the summary), which work things out in the database instead of in the plugin. With an
  older app they show as failed.
- **Stage 3: one main window with tabs.** `/xivfleet` (or the plugin's button in Dalamud) opens one window with
  **Summary**, **Subs**, **Supplies**, **Status** and **Settings** tabs; `/xivfleet subs` (or summary, supplies,
  status, settings) opens it at that tab, and Dalamud's settings button opens the Settings tab. Look only for now.
  - **Summary:** subs back and waiting, out (and when the next is back) and in port; ventures done and retainers
    without one; characters below the low-supply warnings and the first to run out.
  - **Subs:** every built sub with its character, rank, build and a live countdown, grouped by character, with a
    filter.
  - **Supplies:** each character's ceruleum and repair kits, use per day, days left (amber under a week, red under three
    days) and how many to buy, as in the app.
  - **Status** is the old main window (connections, Check what I can see, the speed test); **Settings** the old
    settings window.
  - Click a column's header in Subs or Supplies to sort by it, again to reverse it (Status: soonest back first; rows
    with nothing to sort by, like a sub in port or a character without enough history, go last). Drag a column's edge
    to make it wider; the columns still stretch with the window, and the game remembers the widths.
  - The numbers come from the app's views in the database (app 1.8.0 or later), read in the background while the
    window is open: subs every 30 seconds, supplies and the summary every 5 minutes, or on **Refresh**.
- **Stage 4: what needs attention, and Fleet in the info bar.**
  - The Summary starts with **Needs attention**: subs back and waiting, then Free Company houses not entered for a
    while (red from 30 days), characters low on ceruleum or repair kits, characters no longer synced, and setups where
    AutoRetainer wasn't running. The same rules as the app's Summary. No pop-ups and nothing in chat.
  - **"Fleet" in the game's info bar** (top right, by the clock), always there so the window is one click away;
    "Fleet: 4 back · 1 low · 2 to check" when something needs you. Hover for the list, click to open the Summary. On by
    default; Settings → "Show Fleet in the game's info bar" turns it off. While it's shown it reads the subs and what
    needs attention every 30 seconds (a few milliseconds each), never the heavier supplies.
- **Stage 5: the sidebar, the looks and the new icon.**
  - The tabs make way for a **sidebar**: the submarine at the top, then the pages in three groups that fold
    (Fleet: Summary, Subs, Supplies; Tools: Check what I can see, Speed test; System: Status, Settings), each with an
    icon and, beside it, what needs attention (Subs · 4 back, Supplies · 1 low, Summary · how many things). The
    button at the top folds it down to its icons (hover one for its name and count). At its foot, when this PC last
    synced, or why it isn't syncing.
  - Check what I can see and the speed test are pages of the window now, not windows of their own; the credits are
    on the Status page.
  - **Looks** (Settings → Look): XIV Fleet Companion (the app's colors, the new default), Dalamud (like other
    plugins) or High contrast; and **colour-blind friendly status colors** (blue, yellow and orange-red in place of
    green, amber and red). Only this window changes.
  - The **new submarine icon**, for the plugin's picture and its icon in Dalamud's plugin list.
- **Stage 6: the rest of the tabs, part 1: Roster, Retainers and PCs.** Three more pages, sorted and filtered like
  Subs, read every minute while shown (app 1.8.0's views, from its test.8):
  - **Roster** (Fleet): every character with its Free Company, house, gil, ceruleum and repair kits (red below the
    low-supply warnings), retainers and subs, when it last synced and which setup syncs it; "not synced" beside one
    the plugin no longer syncs. The sidebar says how many aren't synced.
  - **Retainers** (Fleet): every retainer with its owner, class and level, gil, average item level, venture and a
    live countdown (Venture Complete in green, Idle in amber), and its gear target. The sidebar says how many ventures
    are done.
  - **PCs** (System): every setup of the plugin with its version (amber when older than another PC's), last sync,
    characters, which plugins it found and what it couldn't see (hover); then each setup's last "Check what I can
    see". The sidebar counts setups where AutoRetainer wasn't running.
  - Class, venture and item names and item levels come from the game's own files, so they're right on patch day.
  - These pages only show for now: reordering or removing characters, setting retainers' gear targets and removing a
    PC stay in the app.
  - `/xivfleet roster`, `/xivfleet retainers` and `/xivfleet pcs` open them.
- **Stage 6, part 2: Free Companies and Inventory, and the app's table controls everywhere.**
  - **Free Companies** (Fleet): every Free Company with its leader, world, points, members, house (or, without one,
    when it can bid) and how long since a member entered it (amber from the house warning, red from 30 days or with
    no date). The sidebar counts houses not entered for a while.
  - **Inventory** (Fleet), as the app's: **Characters** (what chosen characters and their retainers hold),
    **Free Companies** (chosen FC chests), **Fleet totals** (each item across the fleet, the most first) and
    **Where is it?** (type part of an item's name: every place the fleet holds it, in the Roster's order, by account).
    HQ items say so.
  - **Every table** (Subs, Supplies, Roster, Retainers, Free Companies, PCs, Inventory) works like the app's:
    click a heading to sort, again for the other way, a third time to go back; **Reset Sort** goes back at once;
    **Columns** shows, hides and reorders the columns (remembered; Reset columns undoes it); **Group by account**
    while not sorted. Long tables only draw the rows on screen.
  - **Retainers in the app's order**: by their owner's place in the Roster, then hiring order. The Roster and the Free
    Companies follow the Roster's saved order too.
  - **The Summary's retainer line matches the app's** and updates every 30 seconds instead of every 5 minutes, so a
    retainer caught between two ventures while AutoRetainer sends it out again no longer shows "without a venture" for
    minutes. Retainers of characters no longer synced are left out, as in the app.
  - `/xivfleet fcs` and `/xivfleet inventory` open the new pages.
- **Fleet in the info bar keeps working after an update.** Right after the plugin updated, clicking "Fleet" could do
  nothing until the plugin was turned off and on: the old copy's entry was still on screen. The plugin now asks again
  every few seconds until "Fleet" is its own, and takes it back if it ever isn't (noted in /xllog).
- **Stage 6, part 3: Salvage and Income** (with app 1.8.0's views). Salvage: the salvage each character holds, standard
  and extravagant, with each piece on hover and its value at the fixed salvage prices. Income: each character's real
  net income per day from its subs (salvage that came in, less repair kits used) and the venture rewards per character
  at what a vendor pays (from the game's files), over the Income window set in the app. Read every 5 minutes while
  shown. Fight Club's expected figures and Loot per Voyage come later in 2.x, with routes. `/xivfleet salvage` and
  `/xivfleet income` open them.
  Salvage leads with the Fleet-Wide Salvage Total, each hover ends with its total (pieces and gil), and the Summary
  shows the Fleet-Wide Salvage Total too, as the app's. The Summary also shows the venture income per day (last days of
  the Income window, at what a vendor pays), read with the supplies.
- **Tables that read at a glance**: colours that mean something (green when fine, amber getting low, red well below a
  warning: the Roster's ceruleum and repair kits against the app's warnings, Supplies' days left, Last synced, Income,
  houses, the PCs' plugins), subs as dots out of the slots unlocked, numbers on the right, large gil as "5.86M" (the
  full amount on hover), the world softer after each name, a band for each account with how many it has (and, on the
  Roster, which setup syncs it, so Synced by is hidden by default; Columns brings it back), a little more room per row
  and stronger stripes.
- **Gil in gold, house addresses in blue and Free Company names in lavender** (Roster, Retainers, Free Companies,
  Salvage). The warning colour is now orange rather than gold, so it's never mistaken for gil. With colour blind status
  colours these three stay plain, so the only colours there are the ones that mean something. The app uses the same
  colours.
- **Every column can be resized, the last one too**: columns keep the width they're given (fitted to their contents at
  first) instead of all stretching to fill the window, so the room left over sits after the last column, and a table
  wider than the window scrolls sideways. Column widths saved before this start over once.
- **Livelier Subs and Retainers.** Subs: each character is named once over its subs (while the table isn't sorted by a
  column), a thin bar beside the rank shows how far to the next, and the dashes in builds are softer. Retainers: each
  owner is named once, the class is in its role's colour (tanks blue, healers green, damage red, a base class such as
  Gladiator or Conjurer a lighter shade; gatherers plain) with the level softer, Avg ilvl is green when the gear meets
  the retainer's gear target and amber when it falls short (checked as the app does, from the game's files), and a
  venture's countdown is followed by the time it's done.
- FC points in aqua; ceruleum and repair kits that don't count toward the warnings (no sub built, or not synced) dim
  rather than plain; Income's tables name each character with its world, as everywhere else; and salvage totals (the
  Salvage page and the Summary) in gil's gold.
- **Stage 6 part 4: Parts**, as the app's Parts tab. **Detail**: every part a sub needs for the build it should have at
  its rank (its Sub Rules, or Fight Club's best build after repair kits for a sub ticked Craft? from rank 85), a new
  workshop's first sub and every unlocked empty slot, and where each comes from: a spare in bags, a retainer or the FC
  chest (a shared chest never promises one part twice), the part another sub gives up when upgraded, or crafting.
  **To craft**: how many of each part. The Summary shows the parts to craft and the subs ready for new parts with what
  each needs; the sidebar, the Summary's count and the info bar ("2 need parts") count them too. Worked out in the
  plugin from the app's views, the same way as the app (its tests write made-up fleets and the app's answers, which the
  plugin's tests check against). Sub Rules and Craft? are set in the app; Look ahead comes later in 2.x.
- **New subs to build count as ready for parts too**: a sub not built yet in an open slot is counted and listed with
  the subs ready for new parts ("7 subs are ready for new parts, 1 new sub to build") on the Summary, the Parts page,
  the sidebar and the info bar, with its four parts on the Summary.
- **Stage 7: market prices.** A **Gil & Market** page, as the app's tab: the fleet's gil (characters and retainers)
  and gil per account, what's up for sale, and the listings unsold for a while (the app's days setting), oldest first.
  With **Live Market Prices** on in the app's Settings, the plugin asks Universalis itself (only item numbers and
  world, data center and region names are sent; answers kept 30 minutes): each listing's cheapest rival on its world,
  data center and region, the **undercut listings** (someone sells cheaper on the same world; biggest gap first, and
  a count beside the page in the sidebar), and venture rewards at market prices on the Income page and the Summary.
  With it off, nothing is asked. The Summary shows the listings unsold for a while, as the app's tile. The app's tests
  run its own Universalis code on canned listings, and the plugin's tests check it gets the same answers.
- **Live prices no longer hold up the rest.** The prices are asked of Universalis in the background, apart from the
  database reads, so the Summary, Supplies, Salvage and every other page keep updating while they come in (the Gil &
  Market page says "Getting live prices from Universalis..." meanwhile). Each world, data center and region is asked
  once, only for the items listed or earned on its worlds, up to 4 requests at a time instead of one after another.
- **No more slowdown with live prices on.** The window worked out every listing's rivals and every venture reward at
  market prices again on each frame, which took most of a second and dropped the game to about 1 FPS. It's now worked
  out once per read, in the background, and kept (a test times it: about 2 microseconds a frame after).
- **Stage 8: routes.** As the app's Subs tab, worked out by the plugin itself (from the new fleet_route_* views and the
  game's own sea map data):
  - The Subs page gains **Next Rank** (when it ranks up, "≈" when worked out from game data alone, how on hover),
    **Next Build** (its next build from the Sub Rules or Fight Club, green when it can switch now), **Current Route**
    (with the map's number), **Current Gil/Day** and **Target Gil/Day** in gold, and **Target Route** (green when it's on
    it, amber when it isn't). Speed and Range can be added with Columns.
  - A **Route Optimization** page: subs from rank 85 not on Fight Club's best route for their rank, biggest gain first,
    with a count beside it in the sidebar and a line on the Summary.
  - **Income** gains Fight Club's **Expected / day** and **Of expected** (amber under 90%, red under 75%), and the fleet's
    total against expected.
  - **Look ahead** on the Parts page (3, 7 or 14 days): the parts of each sub's next build due by then, after what's
    needed now, with when each is due.
  The app's tests write made-up fleets and the app's answers, and the plugin's tests check every sub's route, gil a day,
  dates, next build and Look ahead come out the same.
- **Loot per Voyage** on the Income page, as the app's: what each voyage really brought back over the Income window, from
  Submarine Tracker, per sub (with its route, voyages, gil a voyage and a day, and Fight Club's expected) and per route;
  with live prices, at the market on the sub's world, data center and region too (worked out in the background).
- **Next Rank forecasts** on the Subs page: how close the dates the app saved came to the real rank-ups, each recent one
  on hover. Both are checked against the app's answers for the same made-up fleets.
- **Shopping List** on the Parts page, as the app's: the sub parts to craft (Look ahead's too), everything to craft on
  the way in the order to make it, and the raw materials and crystals to gather or buy, less what the fleet holds in bags,
  saddlebags, crystals, retainers and Free Company chests (where, on hover). Buy from vendors, Show items already held in
  full and Copy as Text, as in the app. With Live Market Prices on, each part's cheapest listing against what making it
  costs (each ingredient on hover), each material's cheapest way, and what buying instead costs, from the world, data
  center or region chosen in Prices from (asked of Universalis in the background). The recipes come from the game's own
  files, so it works without the app's game data. Parts ticked off in the app show as made; ticking them off in the game
  comes later in 2.x. Checked against the app's answers for made-up fleets, recipes and listings, every way of asking.
  Each of its tables is only as tall as its rows and the page scrolls as a whole, so every section shows. The Parts
  page now remembers Look ahead, as the app does.
  Market prices look at the 100 cheapest listings of each item (as the app now does), and "only 1,639 of 2,277 for
  sale" says plainly what buying those costs and that the rest can't be bought there right now.
  Craft first's market board prices have the same hover, for the ones still to make, as the app's.
- **A PC that only reads follows a moved database.** When the app moves the database to another PC, the in-game pages
  now follow it the same way syncing does, so a PC with syncing off switches by itself (it only needs the old database
  PC to be on the first time it reads afterwards). While the move is copying, the pages say so and keep what they
  read before.
- **Trends**, as the app's Trends tab: any recorded value (gil, ceruleum, repair kits, retainers, subs, sub slots, FC
  points, salvage value and items) for the whole fleet, or up to 8 characters or Free Companies side by side, over 24
  hours to all time. Hover for the values at any time, drag across to zoom in, or show it as a table. Under the chart,
  each line's value now, its change over the span (and its share), a day on average, and its lowest and highest. Also
  the Summary's trend tiles for the last 30 days, a chart at the top of the Roster, Salvage and Free Companies pages
  (folded away until opened, remembered), and each character's or Free Company's own trends from the chart button
  beside its name. Read in the background with the same chart query as the app, and checked against the app's answers
  for a made-up history.
- **Changing things from the game**, as in the app (and saved for the app too): Craft? on the Subs page; Sub Rules on
  the Parts page (their own tab: rank, slots, each part's class, one character or everyone; add, save, delete with a
  second click to be sure); gear targets on the Retainers page (Edit beside each target); the Roster order (Change
  order: up, down, to the top, then save); how many days counts as unsold on Gil & Market; the Income window; removing
  a PC no longer used (PCs page, with a second click to be sure); and ticking parts off on the Shopping List. Each is
  saved in the background, then everything is read again; "Saved" or why not shows for a few seconds. Checked against
  the app's own edits on the same database (the same rows written, the same refusals). Removing a character stays in
  the app.
- **A tidier Summary:** Subs, Retainers and Supplies side by side, each with its main figure large; the subs ready for
  new parts as a table with one part to a line; one "Updated" line at the top (each read on hover).
- **The class, then the slot, everywhere** ("Shark Hull", "Whale Bridge"), and the Parts tables show Needed before Slot.
- **Gil in gil's gold everywhere:** headings and notes on Income and Gil & Market, the Summary, and the Gil and Salvage
  value trends.
- **New columns show** for someone who chose a table's columns before they were added (Craft? on Subs, Remove on PCs):
  each table now remembers which columns it had, and one added since shows until it's hidden.
- Free Companies name each FC with its world after it, softer, instead of a separate World column (its members are
  all on it); a sub's rank sits right after its bar, both on the left, so stretching the column doesn't pull them apart.
- **Settings shared with the app, from the game.** Settings has a **Shared with the app** section, saved in the
  database so the app and every PC use the same: **What do you run?** (subs, retainers or both; pages and Summary
  boxes for what you don't run are left out, as in the app), **Live Market Prices**, the **repair kit cost** and the
  **Warnings** (low repair kits and ceruleum, the FC house warning, when a character counts as not synced). Each is
  checked the same way as in the app (with app 1.8.0's fleet_settings_view).
- **Import Fight Club Data from the game.** Settings → **Fight Club Data** → **Import Fight Club Data**: choose Fight
  Club's route spreadsheet (.xlsx), check the rows (rows with a problem start unticked, as in the app), add a patch label
  if you like, and import. It replaces the stored routes all at once, and leaves them as they were if anything fails.
  It reads the spreadsheet the same way as the app (merged cells, numbers typed as text, columns moved or missing) and
  works with the one-file SQLite database too. Old .xls files: save them as .xlsx first.
- **A PC that only reads shows on the PCs page.** A PC whose plugin syncs no characters (syncing off, or none ticked)
  now checks in every few minutes while the game runs, so the app's PCs tab and the plugin's PCs page list it ("Only
  reads"), and moving the database checks it can follow (with app 1.8.0).
- **Five new looks, chosen from a dropdown** (Settings → Look, with a strip of each look's colours and a line about it on
  hover): **Princess** (neon and pastel pink on deep plum, pink headings and a glowing selected page), **Deep Sea**
  (navy and teal with glowing cyan), **Sunset Harbor** (dusky purple with rose-gold), **Parchment** (a light look: cream
  with dark brown text and ink blue) and **Evergreen** (forest green with soft teal), beside XIV Fleet Companion,
  Dalamud and High contrast. The app has the same looks. **Colour-blind friendly status colors** work with every look:
  each has its own shades of blue, yellow and orange-red for fine, a look and urgent, measured to stay readable on its
  background and apart with every common kind of colour blindness (Parchment uses a raspberry red for urgent, as dark
  orange and ochre look alike with red-blindness).
- **The sidebar in groups**: Overview (Summary, Trends), Submarines (Subs, Route Optimization, Parts, Supplies, Salvage),
  Characters (Roster, Retainers, Free Companies, Inventory) and Gil (Income, Gil & Market), then Tools and System, each
  group folding away on its own. The app's sidebar has the same groups. With retainers only, Submarines is left out.
- **Searching word by word** in every Filter box and Where is it?: every word typed, in any order ("diadochos healing"
  finds every piece of Diadochos healing gear).
- **Hide equipped gear** on the Inventory page's Characters, Fleet totals and Where is it?: leaves out gear being worn by
  the characters and their retainers. One choice for all three, saved.
- **Free Companies and Inventory read with real Free Company ids.** These ids are too big for the number the plugin
  read them into, so the Free Companies list failed and took every other read down with it ("Could not reach the
  database" everywhere until the next read, and again on every Refresh). They're read in full now, and a read that
  fails for any reason other than the connection now fails alone, saying why, keeping what it read before.
- **Where is it?'s columns line up.** Every item's table now has the same column widths (from the widest text shown),
  instead of each sizing to its own rows.

## 1.0.3 - 2026-11-05

Goes with app 1.7.0, which removes the Discord alerts.

- The settings no longer mention the Discord alerts (the tooltip of "Also sync right after a character logs out"), and
  neither does the download page.

## 1.0.2 - 2026-11-05

Goes with app 1.6.0, which adds the table this uses to the database by itself. With an older app, the plugin syncs
as before.

- **Only the setup a character last logged in on syncs it.** Each setup (PC and account label) notes in the database
  when a character logs in on it. A setup then leaves alone any character that last logged in on another setup, so
  an old copy of that character left in its AutoRetainer can't overwrite the real one any more. Nobody has to tidy
  AutoRetainer for this. A character that hasn't logged in anywhere since the update keeps syncing as before, and
  there's no time limit: after a long break, each character still belongs to the setup it last logged in on.
  Changing a setup's account label takes its characters along. A character unticked in a setup's settings never counts
  as that setup's, and unticking one gives up the claim, so unticking a character on one PC (say, a laptop) never stops
  another PC that syncs it. The plugin's window says how many characters it is leaving to another setup.

- **Test builds.** New versions of the plugin can now be tried before everyone else gets them: players who opt in to
  the plugin's testing builds in Dalamud get them, and everyone else stays on the normal version. Each normal release
  is numbered above the last test build, so testers get it too. The download page says how to opt in.
- **The app's PCs tab says how many characters each setup leaves to another one** (with app 1.6.0).
- **A reminder to set an account label.** While a setup's Account Label is blank, the plugin's window and its
  settings say to give it one (for example, the account's name). Without one, the app can't tell your accounts
  apart, setups on one PC share a row on its PCs tab, and it can't spot two setups syncing the same character.
  App 1.6.0 points out characters and setups without a label too.

## 1.0.1 - 2026-10-19

No database change. Works with any app version.

- **Check what I can see says where the items are.** The line that said "Bags: 153 items" counted every filled slot
  Allagan Tools has for the character, not just the bags: crystals, saddlebags, the armoury chest, what they are
  wearing and so on. It is now "Character: 153 items (bags 17, crystals 18, saddlebags 40, armoury 70, equipped 8)",
  so each number can be matched to what the game shows. Retainers get the same, like "(bags 22, for sale 3)". A count
  that is all in one place has no breakdown.

## 1.0.0 - 2026-10-19

The first stable release. Nothing changed since 0.14.2; works with app 0.36.0 or newer, and with app 1.0.0.

## 0.14.2 - 2026-10-19

No database change. Works with any app version.

- **An easier-to-read description** in Dalamud's plugin list, saying what the plugin needs, what helps, and that it
  works with the XIV Fleet Companion app. The author is now shown as CrownedPandaXIV.
- **"Database" instead of "Postgres"** in the plugin's windows, as in the app and the guides: **Database Connection**,
  **Save Database Credentials** and **Test Database Connection**.
- **A quieter log:** "Allagan Tools is not available" is written once, not at every sync (and again if it goes away
  after coming back), and the FC Tracker line at every sync is now only in the detailed log.

## 0.14.1 - 2026-10-19

No database change. Works with any app version.

- **The main window says when syncing isn't getting through,** under "Last sync", in plain words: for example "Can't
  reach the database. Check the PC with the database is on, and that Tailscale is connected if you use it." It goes
  as soon as a sync gets through again.
- **A quieter log:** a problem like that is written to the log once, not with a long error every sync, and the log
  says when syncing works again.
- Removed the **Read My Character Data** and **Read My Inventory** test buttons from the main window. **Check what I
  can see** shows the same and more.

## 0.14.0 - 2026-10-19

No database change needed. Works with any app version; moving the database needs app 0.35.0 or newer on the PC it
moves to.

- Follows the database when it moves to another PC (the app's Settings → Database → **Move the database to this PC**).
  At its next sync it finds the new address the app left in the old database, connects to it with the same database
  name, username and password, and saves it in its settings. If this PC can't reach the new address, the log says
  so once and nothing is synced until it can; it tries again at every sync.
- While the app is copying the database, the plugin waits instead of syncing, and tries again every minute. If the
  app is closed mid-move, the plugin carries on as usual after 5 minutes.
- Each PC's status now includes the database login the plugin uses, so a move can check every PC will be let in.
- The plugin's database connections are named "XIV Fleet Companion plugin", so the app can tell when a sync is still
  running.

## 0.13.6 - 2026-10-18

No database change. Works with any app version.

- The main window's Connections list now shows FC Tracker and Submarine Tracker too ("running" or "not running
  (optional)"), so all four plugins it works with are in one place.

## 0.13.5 - 2026-10-18

No database change. Works with any app version.

- `/xivfleet check` now says whether Submarine Tracker is running, installed but not running, or not found, alongside
  AutoRetainer, Allagan Tools and FC Tracker. It's optional, so it's never listed as something to fix.

## 0.13.4 - 2026-10-17

No database change. Works with any app version.

- The plugin's description in Dalamud's plugin list now says it needs AutoRetainer and works best with Allagan Tools,
  with the repository addresses for AutoRetainer and FC Tracker, and thanks the people who make them.
- The README lists the repository to add for each plugin it works with, and has a Thanks section: kawaii,
  NightmareXIV and the Puni.sh team (AutoRetainer), Critical_Impact (Allagan Tools), erdelf (FC Tracker) and Infi
  (Submarine Tracker).
- The plugin's windows and messages now write the plugins' names the way their makers do: Allagan Tools, FC Tracker,
  Submarine Tracker.

## 0.13.3 - 2026-10-17

No database change. Works with any app version.

- The main window's status says "running" and "not running", the same words as `/xivfleet check`, instead of
  "OK" and "Not found / not running". "Postgres: Configured" reads "Database: set up".

## 0.13.2 - 2026-10-17

No database change. Works with any app version.

- **FCTracker, read in one go.** With the newest FCTracker, the plugin asks for every character's and Free
  Company's details in two calls, instead of one call per character and Free Company. Older FCTrackers are asked
  one at a time as before, and the oldest are still read from their file.
- `/xivfleet check` shows FCTracker's IPC version when it says, for example "details read directly from it
  (IPC version 1)".

## 0.13.1 - 2026-10-17

No database change. Nothing changes in the plugin itself.

- The changelog in the game's plugin list (`/xlplugins`) is now plain text: no stray `**` marks, and no
  lines broken in the middle of a sentence.

## 0.13.0 - 2026-10-17

No database change. Works with any app version.

- **FCTracker, asked directly.** When FCTracker is running and has its new IPC (added by its developer, erdelf,
  in October 2026), the plugin asks it for each character's Free Company and house details instead of reading
  FCTracker's config file. Nothing to set up. An FCTracker without the IPC, or one that is not running, is read
  from its file as before.
- **Check what I can see** says which was used: "details read directly from it", or "a version without IPC: its
  saved file is read".

## 0.12.1 - 2026-10-17

No database change. Works with any app version; app 0.26.0 or newer sets up and updates the database.

- **No more SQL to run by hand.** When the database is missing a table or column, the plugin's log and its
  "Check what I can see" window now say to open the app once (it makes the change itself), instead of naming a
  SQL file to run.
- **Friendlier instructions:** the README and the download page are rewritten for players first, with the
  developer notes at the end. The download page (XIVFleetCompanion-Releases) now stays in step with this
  repository by itself.

## 0.12.0 - 2026-10-09

No database change. For app 0.23.2.

- **FCTracker and SubmarineTracker: running, not just installed.** The app's PCs tab now shows whether each is
  loaded in that game, for that account (from Dalamud's list of loaded plugins), like AutoRetainer and
  AllaganTools. Before, it only showed whether their files existed, which stays true when they are turned
  off, and on a PC running two accounts one account's files counted for both.
- With subs and SubmarineTracker installed but not running: "SubmarineTracker is not running: new voyages'
  loot is not recorded." Voyages already in its file are still read.
- **Check what I can see** says whether FCTracker is running, installed but not running (its last saved
  details are still used), or not found.
- If Dalamud cannot be asked, the files decide, as before.

## 0.11.1 - 2026-10-07

No database change.

- **A database error no longer cuts a sync short.** If saving this PC's status, voyage loot or venture
  rewards fails, it is logged and the rest of the sync (the history for Trends, the last sync time) still
  saves. Before, the sync stopped there.
- **"Open the Free Company chest" is listed once per FC** on the app's PCs tab, not once for every
  character in it.
- Tidying, with no change in what the plugin does: shared code for finding other plugins' folders, for
  asking again for the sql/008 tables, and for counting items in **Check what I can see**.

## 0.11.0 - 2026-10-07

No database change. For app 0.21.0.

- **AutoRetainer status.** When AutoRetainer is not running, nothing can be synced, but the app's PCs tab
  is now told so (from the second sync attempt in a row, so AutoRetainer still loading as the game starts
  is not reported). The PC keeps its last sync's time and counts.
- **Only what is used is asked for.** For players who run only retainers or only subs:
  - The Free Company chest is only asked for when the FC has subs (it holds their ceruleum, repair kits and
    salvage). A chest that was opened is still read.
  - SubmarineTracker missing is only reported when a synced character has subs.
  - FCTracker is optional (only Free Company house details): not finding it is shown, but no longer listed as
    something to fix, here or in **Check what I can see**.

## 0.10.1 - 2026-10-07

Optional database change: `sql/009_voyage_sector_order.sql` (adds one column; safe to run more than once).
Everything works as before until it has been run. For app 0.20.2.

- **Route order.** Each voyage's sectors are stored with the order they were run in (the order
  SubmarineTracker recorded them), so the app shows routes as they were run instead of by sector number.
  The first sync after sql/009 fills in the order of the voyages already stored.

## 0.10.0 - 2026-10-07

Optional database change: `sql/008_pcs_loot_ventures_listings.sql` (adds four tables; safe to run more
than once). Everything works as before until it has been run. For app 0.20.0.

- **PCs.** Each sync stores this PC's status: plugin version, last sync, which of AutoRetainer,
  AllaganTools, FCTracker, SubmarineTracker and AutoRetainer's venture statistics it found, and what it
  could not see. **Check what I can see** also stores its result. The app shows every PC in one place.
- **Loot per voyage.** The loot SubmarineTracker records for each voyage is copied to the database
  (read only from its file; only new voyages), for exact income per sub and route in the app.
- **Venture rewards.** The rewards AutoRetainer records for each venture are copied to the database
  (only new ones), for the app's venture income.
- **Market listings.** What each retainer has up for sale (from AllaganTools), at what price and since
  when, for the app's listings that have sat unsold.
- Uses the SQLite engine Dalamud already loads (the same package SubmarineTracker uses) to read
  SubmarineTracker's file.

## 0.9.1 - 2026-10-07

Optional database change: `sql/007_retainer_items_seen.sql` (adds one column; safe to run more than
once). Everything works as before until it has been run. For app 0.19.0.

- **When each retainer was last seen.** With sql/007, the plugin records when AllaganTools saw each
  retainer's items, even when it holds nothing, so the app no longer lists an empty retainer as unseen.
- **Supplies across bags and retainers.** Ceruleum tanks and Magitek repair materials held in bags and
  retainers are recorded (`item_qty:10155`, `item_qty:10373`), so the app can tell supplies used on
  voyages from supplies moved to a retainer.
- **First-time items are marked.** `inventory_sources` records how many sources have items stored; it
  goes up when a retainer's items are stored for the first time (a new PC, a new retainer), so the app
  does not count those items as income.

## 0.9.0 - 2026-10-07

No database changes. Works with any app version; app 0.18.0 lists the retainers whose items have not
been seen.

- **A retainer AllaganTools has not seen no longer loses its stored items.** AllaganTools answers with
  nothing at all for a retainer it has never seen on this PC (not opened at a summoning bell since it was
  installed or hired), and the plugin used to store that as an empty retainer, deleting whatever was
  stored for it. Items are now stored per source: the bags and each retainer AllaganTools has seen are
  replaced, and an unseen retainer keeps its last stored items. A dismissed retainer's items still go.
  The same for the bags of a character not yet seen on this PC, and for an FC chest not opened on this
  PC (it used to be cleared).
- **The log says what to open.** For example: "AllaganTools has not seen retainer Newret's items (Aki
  Main@Maduin); open Newret at a summoning bell on this PC." Once per retainer per game session, not every
  sync.
- **Salvage counts** for the salvage and income charts are now worked out from what is stored after the
  upload, so they include an unseen retainer's last stored salvage instead of counting it as zero.
- **Check what I can see** (button in the main window, or `/xivfleet check`): goes through every
  character this plugin syncs and shows what AutoRetainer, AllaganTools (bags, each retainer, the FC
  chest) and FCTracker (the house) have for it, when each was last stored in the database, and what to
  open or log into to fix anything missing. It only reads; nothing is written. **Copy results** copies it
  to share.

## 0.8.1 - 2026-10-05

No database changes.

- **House addresses were one ward and one plot too low.** FCTracker saves the game's own 0-based
  numbers (Ward 7 Plot 28 is saved as 6 and 27) and adds 1 only when it shows them; the plugin copied
  them as saved. It now stores the real address, so the app's Roster, Free Companies tab and house
  warning show it correctly. Each plugin rewrites housing within the hour after updating, which corrects
  the stored addresses.

## 0.8.0 - 2026-10-05

No database changes.

- **Choose which characters are synced.** A Characters section in settings lists every character
  AutoRetainer knows on this client, each with a tick box. Either sync every character except the ones
  unticked (the default, so nothing changes for existing setups and new characters are synced), or only
  the ones ticked (for an account with many characters of which only a few should reach the app; new
  characters are then left out until ticked). Each way keeps its own list. Buttons tick only the
  characters with subs, all, or none. Left-out characters are not read or sent at all, and the sync log
  says how many were left out.
- The choice is in its own small class (CharacterChoice.cs), checked by tests/FleetWriterTests.

## 0.7.0 - 2026-10-04

No database changes.

- **Sub rank and experience history.** Each sub's rank and experience are recorded in the metric history
  (as `sub_rank:N` and `sub_exp:N` for workshop slot N, labelled with the sub's name), only when they
  change plus the hourly reminder, like gil and ceruleum. App 0.17.0 uses them for each sub's rank-up
  date.

## 0.6.0 - 2026-10-03

No database changes.

- **Instant sync after AutoRetainer finishes a character.** AutoRetainer logs a character out once it
  has collected and resent its subs and retainers; the plugin now syncs about 5 seconds after any
  logout instead of waiting up to the sync interval, so the app and the Discord alerts (app 0.11.0) see
  that character's subs straight away. At most one sync every 30 seconds, so quick relogs do not start
  one each; a logout during a sync gets its own sync once that one finishes. The regular interval still
  runs as before. "Also sync right after a character logs out" in settings (on by default) turns it off.
- The sync timing is in its own small class (SyncSchedule.cs), checked by tests/FleetWriterTests.

## 0.5.1 - 2026-10-02

No database changes.

- **The settings form no longer wipes a saved connection.** It now opens filled in with the saved host,
  port, database and username; leaving the password box empty keeps the saved password. Saving with an
  empty host, database or username is refused. "Clear Saved Credentials" needs a second click.
- The main window checks Postgres, AutoRetainer and AllaganTools every few seconds instead of on every
  frame, so an unreadable saved credential no longer writes a warning to the log many times a second.
- AutoRetainer's data is copied on the game's thread at the start of each sync, so a sync no longer
  reads it while AutoRetainer is changing it (which could fail that sync).
- Tidy-ups: the main window no longer shows "Enabled" and "Last sync" twice; the unused "Movable Config
  Window" option and leftover template comments are gone. The windows have new internal IDs, so they
  open once at their default position and size.

## 0.5.0 - 2026-10-02

Run `sql/006_submarine_slot.sql` once (before or after updating; instant, safe to run again). Without
it the plugin keeps working as before, just without slots.

- **Renamed subs are handled.** Each sub is stored with its workshop slot (1-4), taken from its place in
  AutoRetainer's list of the character's subs, so the app (0.8.0) can find a slot's sub whatever it is
  called. Before, a sub renamed from `Submersible-N` was treated by the app's Parts tab as an empty slot.
- **No leftover subs after a rename.** Only subs in AutoRetainer's current list are written; build data
  AutoRetainer still holds under an old name is ignored.
- **The Craft? setting follows a rename.** When a slot's sub gets a new name (and the old name is gone),
  its Craft? setting in the app moves to the new name instead of being lost. Two subs swapping names keep
  their own settings.

## 0.4.2 - 2026-10-02

- Fixed: the main window's **Read My Character Data** test showed the world the character was currently
  on (AutoRetainer's override, for example during data center travel) instead of its home world, which
  is what the sync, the database and the app use. It now shows the home world, and adds "(currently on
  ...)" when the character is visiting another world. Nothing that is synced was affected.

## 0.4.1 - 2026-10-02

- **Fixed: Browse... froze the game.** The FCTracker config path's Browse button opened the Windows file
  picker from inside the game's drawing loop, so the game stopped (no frames, no input, AutoRetainer
  paused) until it was closed, and in fullscreen the picker could open behind the game. It now uses
  Dalamud's own file picker, drawn inside the game, which keeps running.
- **Found / not found** under the path shows whether the file is there (checked when the path changes
  and every few seconds), so a wrong path is visible without waiting for a sync.
- **Use default** puts back the standard path (`pluginConfigs\FCTracker\FCTrackerConfig.json`, the one
  filled in on first load); hover it to see the path.
- The plugin no longer uses Windows Forms.

## 0.4.0 - 2026-10-02

Needs `sql/004_character_current.sql` to have been run (from 0.3.0). Characters are saved only in
`companion_character_current` from now on.

- **The old snapshot history is no longer written.** `companion_character_snapshot` got a full row per
  character on every sync; the current values, the chart history and the change log now hold
  everything it was used for. Saving the old table to a file and removing it is up to you (see the
  README: the app's `backup\save-character-snapshot.ps1`, then `sql/005_remove_character_snapshot.sql`).
- **Retention & Downsampling is gone** from the settings, with its daily clean-up: it only ever
  thinned out that table.
- New `sql/005_remove_character_snapshot.sql`: removes the old table, and refuses (changing nothing)
  while a plugin older than 0.4.0 still writes it or a character has no current row.

## 0.3.1 - 2026-10-02

No database script to run.

- **Dismissed retainers are removed.** When a character's retainers are written, its retainers that are
  no longer in AutoRetainer's list are deleted, so they drop out of the app's Retainers tab and gil
  totals. An empty list is ignored (more likely missing data than every retainer dismissed).
- **Chests of Free Companies you are no longer in are removed.** After each sync, the chest of any Free
  Company that none of your tracked characters (on any account) belongs to is deleted, so it no longer
  counts in the fleet inventory and salvage totals.
- **Old Free Company and house details are removed** from a character that has left its Free Company,
  once FCTracker and AutoRetainer both say it is in none. A Free Company losing its house was already
  handled: the house is cleared as soon as FCTracker sees it gone.

## 0.3.0 - 2026-10-02

Needs `sql/004_character_current.sql` to be run once first (it is safe to run more than once).

- **Current state per character.** Each sync updates one row per character in the new
  `companion_character_current` table (name, world, account, gil, ceruleum, repair kits, retainers,
  submarines, sub slots, Free Company, first seen, last synced), in one statement. The app reads this
  instead of searching the snapshot history for each character's newest row.
- **Identity changes are kept.** A change of name, world, account label or Free Company is logged in
  `companion_character_changes` (by the database, whenever the current row changes).
- **More chart history.** Retainer count, submarine count and sub slots are recorded in the metric
  history when they change, like gil and ceruleum.
- `sql/004` copies the existing history into these: each character's newest snapshot, every past
  change of retainers, submarines and sub slots, and every past name, world, account and Free Company
  change.
- The snapshot table is still written every sync for now, as a safety net. Until `sql/004` has been
  run, the plugin skips the current table with one warning per session and works as before.

## 0.2.0 - 2026-10-02

- **Much less database writing.** Inventories, FC chests, submarines, retainers and housing are
  now written only when they changed since the plugin last wrote them, instead of every sync.
  Everything is still rewritten once an hour (and on the first sync after the plugin loads), so the
  database catches up if it was changed or restored from elsewhere. Character snapshots and the
  chart history are written every sync as before.
- **Fewer round trips.** A sync uses one database connection, and each table is written in one
  statement per character (every character's snapshot in a single statement) instead of one
  statement per item. Before, a sync sent about 15,000 separate inventory inserts.
- The plugin log line now says how many entries were written, skipped as unchanged, or failed.
- "Last sync" in the plugin window only updates when the characters were actually written.
- A password containing `;` or `=` no longer breaks the connection settings.
- New automatic tests run the database writes against a scratch Postgres
  (`tests/FleetWriterTests`).

## 0.1.2 - 2026-10-02

- Inventories are no longer emptied when AllaganTools is not running. Before, a sync while
  AllaganTools was disabled (for example while it waits for an update after a patch) replaced every
  character's stored inventory and FC chest with nothing, so the app's Parts, Salvage and Inventory
  tabs showed empty until it came back. Now the stored contents are kept and the plugin log says
  that inventories were not updated. The same applies to a single character AllaganTools has no
  data for yet.
- Retainer details (name, class, level, gil, venture) come from AutoRetainer and are now written
  even when AllaganTools is not running. Before, they also stopped updating.

## 0.1.1 - 2026-09-29

- Much faster cleanup of old snapshot history. The old cleanup query could run for many minutes
  (or effectively never finish) on a table of millions of rows; the new one does a 4-million-row
  cleanup in about 20 seconds, keeping exactly the same rows. The cleanup also now has a 10-minute
  time limit instead of 30 seconds.
- New recommended index for the daily cleanup: `sql/003_snapshot_timestamp_index.sql`.
- The default retention window is now 2 months (was 6). Existing installs keep whatever they have
  saved; change it in the settings window. Long-term history is kept in the metric history table.

## 0.1.0 - 2026-09-29

First tracked version. Everything the plugin does so far:

- Syncs characters, retainers, submarines, inventory, Free Company chests and housing data
  (from AutoRetainer, AllaganTools and FCTracker) into Postgres on a configurable interval.
- Postgres credentials kept in Windows Credential Manager, with separate local and remote
  entries; an unreadable credential is now logged instead of failing silently.
- Daily retention and downsampling of the character snapshot history.
- Metric history for charts: gil, ceruleum, repair kits, FC points (associated with the FC
  leader) and salvage item quantities, stored only when they change
  (`sql/001_metric_history.sql`, optional backfill in `sql/002_...`).
- The version is shown in the main and settings window titles, in the plugin installer, and in
  the log on load.
