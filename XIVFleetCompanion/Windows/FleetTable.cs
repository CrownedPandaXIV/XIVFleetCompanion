using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace XIVFleetCompanion.Windows;

/// <summary>
/// One column of an in-game table: its key (saved in the settings), heading, how a row's cell is drawn, and what to
/// sort by (none: not sortable). Missing: rows with nothing to sort by, which go last either way. Locked: always shown.
/// Hidden: not shown until added with the Columns button.
/// </summary>
/// <param name="New">Added after tables began remembering which columns they had (2.x tidy-up): shown to someone who
/// chose their columns before then, as any column added since their choice is.</param>
public sealed record FleetColumn<T>(string Key, string Label, Action<T> Draw, Func<T, IComparable>? SortKey = null,
    Func<T, bool>? Missing = null, bool Locked = false, bool Hidden = false, bool New = false);

/// <summary>
/// 2.x's tables, as the app's: click a heading to sort by it (again: the other way; a third time: back to the table's
/// own order), Reset Sorting to go back at once, the Columns button to choose and order the columns (saved), and, where a
/// table has accounts, Group by account while it isn't sorted by a column. Rows come in the table's own order (the
/// Roster's for characters). Long tables only draw the rows on screen.
/// </summary>
public sealed class FleetTable<T>
{
    // Each column keeps the width it is given (fitted to its contents at first), rather than all of them stretching to
    // fill the window: so the last column's right edge can be dragged too, the room left over sits after it, and a
    // table wider than the window scrolls sideways.
    private const ImGuiTableFlags Flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.ScrollX
        | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.Resizable | ImGuiTableFlags.Sortable | ImGuiTableFlags.SortTristate;

    private readonly string id;
    private readonly Configuration config;
    private readonly List<FleetColumn<T>> columns;
    // The master list's extra columns (WithExtras): where their values come from, and each one's group.
    private ColumnExtras? extras;
    private ColumnCatalog.Subject subject;
    private readonly Dictionary<string, string> extraGroups = new();
    private string search = "";
    private readonly Func<T, string?>? account;
    private readonly string countNoun;
    // One of them, as the app's bands ("1 part", "1 Free Company").
    private static string Singular(string noun) => noun.EndsWith("ies") ? noun[..^3] + "y" : noun.EndsWith('s') ? noun[..^1] : noun;
    private readonly Func<IReadOnlyList<T>, string?>? groupNote;
    private readonly Func<T, string>? runKey;
    private bool resetSort;
    private bool sorted;
    // The sort last drawn (column key and direction) and the table it was drawn in. A table of its own is drawn for
    // each choice of columns, and ImGui keeps each one's sort apart, so a switch of table carries the sort over:
    // otherwise a page that leaves a column out while unsorted (the Build Finder's Rank) could flip between a table
    // with an old sort and one without, every frame.
    private string? drawnTable;
    private string? drawnSortKey;
    private bool drawnAscending = true;
    private List<Line> lastLines = new();
    // The rows sorted by a clicked column, sorted again only when they or the sort change (SortCache).
    private readonly SortCache<T> sortCache = new();

    /// <summary>What the table is, after the page's name, in an export's file name ("Characters").</summary>
    // The heading the table was last drawn under (its export's name after the page's, as the app's).
    private string drawnUnder = "";

    /// <param name="id">The table's name in the settings (its columns and grouping are saved under it).</param>
    /// <param name="account">A row's account label, for Group by account (null: the table doesn't group).</param>
    /// <param name="countNoun">What a row is ("characters"), for each account's band: "Account 2 · 40 characters".</param>
    /// <param name="groupNote">Anything else the band says about the account's rows (null: nothing).</param>
    /// <param name="runKey">Which rows belong together (a character's subs): while the table isn't sorted by a column, a
    /// row with the same key as the one above has <see cref="SameAsAbove"/> set, so a column can leave out what it repeats.</param>
    public FleetTable(string id, Configuration config, IReadOnlyList<FleetColumn<T>> columns, Func<T, string?>? account = null,
        string countNoun = "", Func<IReadOnlyList<T>, string?>? groupNote = null, Func<T, string>? runKey = null)
    {
        this.runKey = runKey;
        this.id = id;
        this.config = config;
        this.columns = columns.ToList();
        this.account = account;
        this.countNoun = countNoun;
        this.groupNote = groupNote;
    }

    /// <summary>
    /// Offers the master list's extra columns (ColumnCatalog) for the table's subject, as the app's tables do: hidden until
    /// added with the Columns button. idOf: the character's or Free Company's id for a row; exclude: the master-list
    /// columns that would repeat one of the table's own.
    /// </summary>
    public FleetTable<T> WithExtras(ColumnExtras source, ColumnCatalog.Subject subjectOf, Func<T, string?> idOf, params string[] exclude)
    {
        extras = source;
        subject = subjectOf;
        foreach (var e in ColumnCatalog.For(subjectOf).Where(e => !exclude.Contains(e.Key)))
        {
            extraGroups[e.Key] = e.Group;
            object? Value(T row) => source.Get(subjectOf, idOf(row), e.Key).Value;
            IComparable Sort(T row) => Value(row) switch
            {
                double d => d,
                DateTime t => t,
                string text => text,
                _ => e.Type switch { ColumnCatalog.Kind.Number => 0d, ColumnCatalog.Kind.Date => DateTime.MinValue, _ => "" },
            };
            columns.Add(new FleetColumn<T>(e.Key, e.Label, row =>
            {
                var (value, loaded) = source.Get(subjectOf, idOf(row), e.Key);
                // Gil in gold, as everywhere (the master list's gil columns end in "gil").
                if (loaded && value is double gil && e.Key.EndsWith("gil", StringComparison.Ordinal) && TableCells.Gil != null) TableCells.Gil((long)Math.Round(gil));
                else Ui.Text(loaded ? ColumnCatalog.Format(value) : "…");
            }, Sort, row => Value(row) == null, Hidden: true));
        }
        return this;
    }

    /// <summary>A narrow first cell on each row, before the columns and not one of them (the Roster's drag handle and ×,
    /// as the app's row tools): not in Columns, never sorted, not exported. Null: none.</summary>
    public Action<T>? RowTools { get; set; }

    /// <summary>Whether a column sorts the table (as of the last frame drawn).</summary>
    public bool Sorted => sorted;

    /// <summary>Bands in the table's own order (the Build Finder's "Rank 144 · 312 builds"): while it isn't sorted by a
    /// column, a heading wherever a row's band differs from the row above. Null: none.</summary>
    public Func<T, string>? Band { get; set; }

    /// <summary>Lines across the whole table before a row, in the table's own order (the Levelling Plan's part swaps before
    /// the stage that uses them), in a colour on a soft patch of it; left out while a column sorts it. Null: none.</summary>
    public Func<T, IReadOnlyList<string>>? Before { get; set; }

    /// <summary>The colour of the <see cref="Before"/> lines.</summary>
    public Vector4 BeforeColor { get; set; } = new(1f, 0.75f, 0.3f, 1f);

    /// <summary>Columns left out for now, by key (the Build Finder's Rank while its rows are banded by rank); they stay
    /// chosen in the Columns list. Null: none.</summary>
    public Func<string, bool>? LeaveOut { get; set; }

    /// <summary>Columns hidden to begin with for now, by key, as well as the ones marked Hidden (the Roster's sub or
    /// retainer columns for what isn't run, as the app's). Null: none.</summary>
    public Func<string, bool>? HiddenToBegin { get; set; }

    private bool StartsHidden(FleetColumn<T> c) => c.Hidden || (HiddenToBegin?.Invoke(c.Key) ?? false);

    private List<FleetColumn<T>> Drawn() => LeaveOut == null ? Shown() : Shown().Where(c => !LeaveOut(c.Key)).ToList();

    /// <summary>While a row is drawn: whether it belongs with the row above (the same run key, the table not sorted).</summary>
    public bool SameAsAbove { get; private set; }

    public bool GroupByAccount
    {
        get => account != null && (!config.TableGroupByAccount.TryGetValue(id, out var on) || on);
        set { config.TableGroupByAccount[id] = value; config.Save(); }
    }

    /// <summary>The columns shown, in order: the saved choice, or the table's own (locked ones always).</summary>
    public List<FleetColumn<T>> Shown()
    {
        var list = new List<FleetColumn<T>>();
        // The choice shared with the app and the other PCs (by column label), else the one saved here.
        List<string>? keys = null;
        HashSet<string>? known = null;
        var (shared, choice) = SharedColumns.Get(SharedName);
        if (shared)
        {
            if (choice != null)
            {
                keys = choice.Shown.Select(l => columns.FirstOrDefault(c => SharedId(c) == l)?.Key).OfType<string>().ToList();
                known = new HashSet<string>(columns.Where(c => choice.Known.Contains(SharedId(c))).Select(c => c.Key));
            }
        }
        else if (config.TableColumns.TryGetValue(id, out var mine))
        {
            keys = mine;
            known = config.TableColumnsKnown.TryGetValue(id, out var k2) ? new HashSet<string>(k2) : null;
        }
        if (keys != null)
        {
            list.AddRange(keys.Select(k => columns.FirstOrDefault(c => c.Key == k)).OfType<FleetColumn<T>>().Distinct());
            // A column added since the columns were chosen shows (where it sits by default), unless it's one that's
            // hidden to begin with; one hidden on purpose stays hidden.
            for (var i = 0; i < columns.Count; i++)
            {
                var c = columns[i];
                if (StartsHidden(c) || list.Contains(c) || (known != null ? known.Contains(c.Key) : !c.New)) continue;
                var before = columns.Take(i).LastOrDefault(list.Contains);
                list.Insert(before == null ? 0 : list.IndexOf(before) + 1, c);
            }
        }
        else
            list.AddRange(columns.Where(c => !StartsHidden(c)));
        foreach (var locked in columns.Where(c => c.Locked && !list.Contains(c)).Reverse()) list.Insert(0, locked);
        return list;
    }

    private void Save(List<FleetColumn<T>> shown)
    {
        config.TableColumns[id] = shown.Select(c => c.Key).ToList();
        config.TableColumnsKnown[id] = columns.Select(c => c.Key).ToList();
        config.Save();
        // For the app and the other PCs too: by label, with the table's own columns as the ones it knows.
        SharedColumns.Choose(SharedName, shown.Select(SharedId).ToList(), columns.Select(SharedId).ToList(),
            columns.Where(c => !extraGroups.ContainsKey(c.Key)).Select(SharedId).ToList());
    }

    // How a column is named in the shared choice: a table's own column by its label (the app's keys differ, its labels
    // match), an added one from the master list by its key (the same in the app; its label can be one of the table's
    // own, as the character's Gil on the Retainers).
    private string SharedId(FleetColumn<T> c) => extraGroups.ContainsKey(c.Key) ? c.Key : c.Label;

    // The name this table's columns are shared under (the app's table name).
    private string SharedName => ColumnChoices.SharedName(id);
    // Whether the columns have been chosen (here, in the app or on another PC), so Reset columns has something to undo.
    private bool HasChoice => SharedColumns.Get(SharedName) is (true, not null) || config.TableColumns.ContainsKey(id);

    /// <summary>The table's buttons, on the current line: Group by account (while not sorted) or Reset Sorting (while
    /// sorted), then Columns.</summary>
    /// <summary>Back to the table's own order, as Reset Sorting.</summary>
    public void ResetSort() => resetSort = true;

    public void DrawControls()
    {
        if (sorted)
        {
            if (ImGui.Button($"Reset Sorting##{id}")) resetSort = true;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Back to the table's own order (the Character Roster's for characters).");
            ImGui.SameLine();
        }
        else if (account != null)
        {
            var group = GroupByAccount;
            if (Ui.Checkbox($"Group by account##{id}", ref group)) GroupByAccount = group;
            ImGui.SameLine();
        }
        var popupOpen = ColumnsButton();
        if (!popupOpen && ExtrasFailed() != null)
        {
            ImGui.SameLine();
            using (ImRaii.PushColor(ImGuiCol.Text, Danger)) Ui.Text("Some added columns could not load");
        }
        ImGui.SameLine();
        TableExportUi.Button(id, drawnUnder, Export);
    }

    /// <summary>Only the Columns button and its list (for a page that draws the rows itself, as Where Is It?'s tables).
    /// Returns whether the list is open.</summary>
    public bool ColumnsButton()
    {
        if (ImGui.Button($"Columns##{id}")) ImGui.OpenPopup($"columns##{id}");
        var popupOpen = ImGui.IsPopupOpen($"columns##{id}");
        DrawColumnsPopup();
        return popupOpen;
    }

    /// <summary>The table as text, as shown: its headings, then every row in the order shown (an account's band as
    /// its own row), each cell as it reads.</summary>
    public List<List<string>> Export()
    {
        var shown = Drawn();
        var result = new List<List<string>> { shown.Select(c => TableCapture.Visible(c.Label)).ToList() };
        for (var i = 0; i < lastLines.Count; i++)
        {
            var line = lastLines[i];
            if (line.Heading != null)
            {
                result.Add(new[] { line.Heading }.Concat(Enumerable.Repeat("", shown.Count - 1)).ToList());
                continue;
            }
            SameAsAbove = runKey != null && !sorted && i > 0 && lastLines[i - 1].Heading == null && runKey(lastLines[i - 1].Row) == runKey(line.Row);
            result.Add(shown.Select(c => TableCapture.Cell(() => c.Draw(line.Row))).ToList());
        }
        SameAsAbove = false;
        return result;
    }

    private void DrawColumnsPopup()
    {
        using var popup = ImRaii.Popup($"columns##{id}");
        if (!popup) return;
        var shown = Shown();
        List<FleetColumn<T>>? changed = null;
        Ui.Disabled("Shown");
        for (var i = 0; i < shown.Count; i++)
        {
            var c = shown[i];
            using var rowId = ImRaii.PushId(c.Key);
            ImGui.AlignTextToFramePadding();
            Ui.Text(Name(c.Label));
            ImGui.SameLine(180 * ImGuiHelpers.GlobalScale);
            using (ImRaii.Disabled(i == 0))
            {
                if (ImGuiComponents.IconButton("##up", FontAwesomeIcon.ArrowUp)) changed = Swap(shown, i, i - 1);
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Move earlier");
            ImGui.SameLine();
            using (ImRaii.Disabled(i == shown.Count - 1))
            {
                if (ImGuiComponents.IconButton("##down", FontAwesomeIcon.ArrowDown)) changed = Swap(shown, i, i + 1);
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Move later");
            ImGui.SameLine();
            using (ImRaii.Disabled(c.Locked))
            {
                if (ImGuiComponents.IconButton("##remove", FontAwesomeIcon.Times)) changed = shown.Where(x => x != c).ToList();
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(c.Locked ? "This column always shows" : "Hide this column");
        }
        ImGui.Spacing();
        Ui.Disabled("Add a column");
        var hidden = columns.Where(c => !shown.Contains(c)).ToList();
        // A long list (the master list's extra columns) can be searched, as the app's.
        if (hidden.Count > 8)
        {
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            ImGui.InputTextWithHint($"##search{id}", "Search columns", ref search, 100);
        }
        else search = "";
        var matching = hidden.Where(c => FleetOrder.MatchesWords($"{Name(c.Label)} {GroupOf(c) ?? ""}", search)).ToList();
        if (hidden.Count == 0) Ui.Text("Every column is shown.");
        else if (matching.Count == 0) Ui.Text("Nothing matches.");
        // Under group headings when the table offers extra columns ("This table" for its own), as the app's.
        string? heading = null;
        foreach (var c in matching.GroupBy(c => GroupOf(c) ?? "This table").SelectMany(g => g))
        {
            if (extras != null && (GroupOf(c) ?? "This table") is var g && g != heading)
            {
                Ui.Disabled(g);
                heading = g;
            }
            if (Ui.Selectable($"+ {Name(c.Label)}##add{c.Key}", false, ImGuiSelectableFlags.DontClosePopups)) changed = shown.Append(c).ToList();
        }
        if (ExtrasFailed() is { } failed)
        {
            // Wrapped at a set width (the popup fits its contents, so it has no width of its own to wrap at).
            using (ImRaii.TextWrapPos(ImGui.GetCursorPosX() + 360 * ImGuiHelpers.GlobalScale))
            using (ImRaii.PushColor(ImGuiCol.Text, Danger))
                Ui.Text($"Could not load the added columns: {failed}");
        }
        ImGui.Spacing();
        using (ImRaii.Disabled(!HasChoice))
        {
            if (ImGui.Button("Reset columns"))
            {
                config.TableColumns.Remove(id);
                config.Save();
                SharedColumns.Choose(SharedName, null, columns.Select(SharedId).ToList(), new List<string>());
            }
        }
        if (changed != null) Save(changed);
    }

    private Vector4 Danger => Theme.Status(config.Theme, config.ColourBlindStatus).Danger;

    private string? GroupOf(FleetColumn<T> c) => extraGroups.TryGetValue(c.Key, out var g) ? g : null;

    // Why the extra columns shown couldn't be read (null: they could, or none are shown).
    private string? ExtrasFailed() =>
        extras != null && Shown().Any(c => extraGroups.ContainsKey(c.Key)) ? extras.Error(subject) : null;

    // A heading as the Columns list shows it: "A day##kits" (two headings alike, told apart) reads "A day (kits)".
    private static string Name(string label)
    {
        var i = label.IndexOf("##", StringComparison.Ordinal);
        return i < 0 ? label : $"{label[..i]} ({label[(i + 2)..]})";
    }

    private static List<FleetColumn<T>> Swap(List<FleetColumn<T>> shown, int a, int b)
    {
        var list = shown.ToList();
        (list[a], list[b]) = (list[b], list[a]);
        return list;
    }

    // One line of the table: a row, or an account's heading.
    private readonly record struct Line(T Row, string? Heading, Vector4? Note = null);

    // An account's heading over its row: the name (before the first " · ") in the heading font and colour, the rest dim
    // on the same baseline, a line across the top of the row; cut at the table's right edge (all of it on hover).
    private static void DrawHeading(string heading, float tableRight)
    {
        var split = heading.IndexOf(" · ", StringComparison.Ordinal);
        DrawHeading(split < 0 ? heading : heading[..split], split < 0 ? "" : heading[split..], tableRight);
    }

    /// <summary>A heading row's text, in a row as tall as a frame plus the cell padding: name in the heading font and
    /// colour, rest dim after it on its baseline, a line across the top; drawn over the row, so no column widens to it.</summary>
    internal static void DrawHeading(string name, string rest, float tableRight)
    {
        var heading = name + rest;
        var style = ImGui.GetStyle();
        var at = ImGui.GetCursorScreenPos();
        var right = Math.Min(tableRight, ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X);
        var rowTop = at.Y - style.CellPadding.Y;
        var rowBottom = rowTop + ImGui.GetFrameHeight() + 2 * style.CellPadding.Y;
        var draw = ImGui.GetWindowDrawList();
        var left = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMin().X - ImGui.GetScrollX();
        // Across the row (past the first cell's edge), but never above or below the rows in view: under the column
        // headers when scrolled, it would be drawn over what's above the table.
        var (clipTop, clipBottom) = (Math.Max(rowTop, draw.GetClipRectMin().Y), Math.Min(rowBottom, draw.GetClipRectMax().Y));
        if (clipBottom <= clipTop) { ImGui.Dummy(new Vector2(1, ImGui.GetTextLineHeight())); return; }
        draw.PushClipRect(new Vector2(Math.Max(left, at.X - style.CellPadding.X), clipTop), new Vector2(right, clipBottom), false);
        draw.AddLine(new Vector2(at.X - style.CellPadding.X, rowTop), new Vector2(right, rowTop), ImGui.GetColorU32(ImGuiCol.Border), 1f);
        var restSize = ImGui.CalcTextSize(rest);
        float nameWidth, nameHeight;
        using (Plugin.HeadingFont?.Push())
        {
            var nameSize = ImGui.CalcTextSize(name);
            nameWidth = nameSize.X;
            nameHeight = nameSize.Y;
            // Centred in the row.
            var nameTop = rowTop + Math.Max(0, (rowBottom - rowTop - nameHeight) / 2);
            draw.AddText(new Vector2(at.X, nameTop), ImGui.GetColorU32(MainWindow.HeadingColorOrText), name);
            at.Y = nameTop;
        }
        if (rest.Length > 0)
            draw.AddText(new Vector2(at.X + nameWidth, at.Y + nameHeight - restSize.Y - 1), ImGui.GetColorU32(Ui.SoftColor), rest);
        draw.PopClipRect();
        if (at.X + nameWidth + restSize.X > right && ImGui.IsMouseHoveringRect(new Vector2(at.X, clipTop), new Vector2(right, clipBottom)))
            ImGui.SetTooltip(heading);
        ImGui.Dummy(new Vector2(1, ImGui.GetTextLineHeight()));
    }

    /// <summary>Draws the table: rows in its own order, sorted by a clicked column or grouped by account. fitRows: only as
    /// tall as its rows, for a page with several tables one under another (the page scrolls instead); otherwise it fills
    /// the space left and scrolls itself.</summary>
    public void Draw(IReadOnlyList<T> rows, Action<T>? afterRow = null, bool fitRows = false)
    {
        drawnUnder = TableExportUi.Heading;
        var shown = Drawn();
        if (shown.Count == 0) return;
        if (extras != null)
        {
            var wanted = shown.Where(c => extraGroups.ContainsKey(c.Key)).Select(c => c.Key).ToList();
            if (wanted.Count > 0) extras.Want(subject, wanted);
        }
        // A table of its own for each choice of columns, so ImGui's saved widths always fit the columns shown ("|w":
        // widths saved before columns kept their own width were shares of the window, which don't carry over).
        // A little more room in each row, so long tables read easily.
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.CellPadding, new Vector2(ImGui.GetStyle().CellPadding.X + 2, ImGui.GetStyle().CellPadding.Y + 2) );
        // The table's right edge (it takes the width left), for the note lines drawn across a row.
        var tableRight = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        var lead = RowTools != null ? 1 : 0;
        var tableId = $"##{id}|{string.Join(",", shown.Select(c => c.Key))}|w2{(lead > 0 ? "|t" : "")}";
        using var table = Ui.Table(tableId, shown.Count + lead,
            fitRows ? Flags & ~(ImGuiTableFlags.ScrollX | ImGuiTableFlags.ScrollY) : Flags);
        if (!table) return;
        var live = TableCapture.Current == null;
        if (!fitRows) Ui.ScrollFreeze(1 + lead, 1);
        if (lead > 0) Ui.SetupColumn("##rowTools", ImGuiTableColumnFlags.NoSort | ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoResize | ImGuiTableColumnFlags.NoReorder | ImGuiTableColumnFlags.NoHide);
        foreach (var c in shown) Ui.SetupColumn(c.Label, c.SortKey == null ? ImGuiTableColumnFlags.NoSort : ImGuiTableColumnFlags.None);
        if (resetSort)
        {
            for (var i = 0; i < shown.Count; i++) ImGuiP.TableSetColumnSortDirection(i + lead, ImGuiSortDirection.None, false);
            resetSort = false;
        }
        else if (live && drawnTable != null && drawnTable != tableId)
        {
            // Another table for these rows: sorted as the one before it (or not at all).
            var at = drawnSortKey == null ? -1 : shown.FindIndex(c => c.Key == drawnSortKey && c.SortKey != null);
            if (at >= 0) ImGuiP.TableSetColumnSortDirection(at + lead, drawnAscending ? ImGuiSortDirection.Ascending : ImGuiSortDirection.Descending, false);
            else for (var i = 0; i < shown.Count; i++) ImGuiP.TableSetColumnSortDirection(i + lead, ImGuiSortDirection.None, false);
        }
        Ui.HeadersRow();

        FleetColumn<T>? by = null;
        var ascending = true;
        var specs = ImGui.TableGetSortSpecs();
        if (specs.SpecsCount > 0 && specs.Specs.ColumnIndex - lead is var sortAt && sortAt >= 0 && sortAt < shown.Count && specs.Specs.SortDirection != ImGuiSortDirection.None)
        {
            by = shown[sortAt];
            ascending = specs.Specs.SortDirection != ImGuiSortDirection.Descending;
        }
        sorted = by?.SortKey != null;
        if (live)
        {
            drawnTable = tableId;
            drawnSortKey = sorted ? by!.Key : null;
            drawnAscending = ascending;
        }

        List<Line> lines;
        if (by?.SortKey != null)
        {
            var sortKey = by.SortKey;
            lines = sortCache.Sorted(rows, by.Key, ascending, r => sortKey(r), by.Missing, DateTime.UtcNow).Select(r => new Line(r, null)).ToList();
        }
        else if (account != null && GroupByAccount)
        {
            lines = new List<Line>();
            foreach (var (label, groupRows) in FleetOrder.ByAccount(rows, account))
            {
                // The account's band: its name, how many rows, and anything the table adds ("synced on ...").
                var band = label;
                if (countNoun.Length > 0) band += $" · {groupRows.Count} {(groupRows.Count == 1 ? Singular(countNoun) : countNoun)}";
                if (groupNote?.Invoke(groupRows) is { Length: > 0 } note) band += $" · {note}";
                lines.Add(new Line(default!, band));
                lines.AddRange(groupRows.Select(r => new Line(r, null)));
            }
        }
        else if (Band != null || Before != null)
        {
            lines = new List<Line>();
            string? was = null;
            foreach (var r in rows)
            {
                if (Band != null)
                {
                    var band = Band(r);
                    if (band != was) lines.Add(new Line(default!, band));
                    was = band;
                }
                if (Before != null) foreach (var note in Before(r)) lines.Add(new Line(default!, note, BeforeColor));
                lines.Add(new Line(r, null));
            }
        }
        else
        {
            lines = rows.Select(r => new Line(r, null)).ToList();
        }
        lastLines = lines;

        // Every row (account bands too) at least as tall as a row with a tickbox, so all rows are the same height: the
        // clipper measures the first row and spaces the rest by it, so a shorter band on top hid the last rows of a long
        // list. ImGui 1.88's minimum row height includes the cell padding above and below (pushed above for this table).
        var rowHeight = ImGui.GetFrameHeight() + 2 * ImGui.GetStyle().CellPadding.Y;
        // A table that scrolls itself only draws the rows in view (the clipper, which spaces the rest by the first row's
        // height). One as tall as its rows (fitRows) draws them all: a row taller than one line (a wrapped note) would
        // otherwise end the table early, under what follows it.
        var clipper = ImGui.ImGuiListClipper();
        clipper.Begin(fitRows ? 0 : lines.Count, -1f);
        var all = fitRows;
        while (all || clipper.Step())
        {
            var (from, to) = all ? (0, lines.Count) : (clipper.DisplayStart, clipper.DisplayEnd);
            all = false;
            for (var i = from; i < to; i++)
            {
                var line = lines[i];
                Ui.NextRow(rowHeight);
                if (line.Heading != null && line.Note is Vector4 noteColor)
                {
                    // A note across the whole row, in its colour on a soft patch of it. Drawn past the first column's edge
                    // (a cell clips its text to its own width), up to the table's right edge (the window's content, not
                    // over its scrollbar); cut short there, the whole text shows on hover.
                    Ui.SetColumnIndex(0);
                    Ui.SetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(noteColor with { W = 0.14f }));
                    if (TableCapture.Current != null) { Ui.Text(line.Heading); continue; }
                    var at = ImGui.GetCursorScreenPos();
                    var draw = ImGui.GetWindowDrawList();
                    var right = Math.Min(tableRight, ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X);
                    var bottom = at.Y + ImGui.GetTextLineHeight();
                    // Not within the current clip (the first cell's): the line would be cut at the first column again.
                    // Nor above or below the rows in view (scrolled under the column headers).
                    var (noteTop, noteBottom) = (Math.Max(at.Y, draw.GetClipRectMin().Y), Math.Min(bottom, draw.GetClipRectMax().Y));
                    if (noteBottom <= noteTop) { ImGui.Dummy(new Vector2(1, ImGui.GetTextLineHeight())); continue; }
                    draw.PushClipRect(new Vector2(at.X, noteTop), new Vector2(right, noteBottom), false);
                    draw.AddText(at, ImGui.GetColorU32(noteColor), line.Heading);
                    draw.PopClipRect();
                    if (at.X + ImGui.CalcTextSize(line.Heading).X > right && ImGui.IsMouseHoveringRect(new Vector2(at.X, noteTop), new Vector2(right, noteBottom)))
                        ImGui.SetTooltip(line.Heading);
                    ImGui.Dummy(new Vector2(1, ImGui.GetTextLineHeight()));
                    continue;
                }
                if (line.Heading != null)
                {
                    // An account's heading, as the app's: its name large in the heading colour, then the rest ("· 40
                    // characters · synced by ...") dim, with a line above it across the table. Drawn over the row rather
                    // than as the first cell's text, so it doesn't widen the first column to its own length.
                    Ui.SetColumnIndex(0);
                    if (TableCapture.Current != null) { Ui.Text(line.Heading); continue; }
                    // No row shading under it, as the app's heading.
                    Ui.SetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(ImGuiCol.WindowBg));
                    DrawHeading(line.Heading, tableRight);
                    continue;
                }
                using var rowId = ImRaii.PushId(i);
                SameAsAbove = runKey != null && !sorted && i > 0 && lines[i - 1].Heading == null && runKey(lines[i - 1].Row) == runKey(line.Row);
                if (RowTools != null)
                {
                    Ui.NextColumn();
                    RowTools(line.Row);
                }
                foreach (var c in shown)
                {
                    Ui.NextColumn();
                    c.Draw(line.Row);
                }
                afterRow?.Invoke(line.Row);
            }
        }
        clipper.Destroy();
        SameAsAbove = false;
        // A right-click on the table opens its Export menu (Copy table, Export to CSV), as the app's.
        if (TableCapture.Current == null && ImGui.IsMouseClicked(ImGuiMouseButton.Right)
            && Enumerable.Range(0, ImGui.TableGetColumnCount()).Any(c => (ImGui.TableGetColumnFlags(c) & ImGuiTableColumnFlags.IsHovered) != 0)
            && !ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId))
            TableExportUi.RightClicked(id);
    }
}

/// <summary>Cells shared by the in-game tables: numbers on the right, and dots for counts.</summary>
public static class TableCells
{
    /// <summary>The main window's gil cell (gold, millions shortened), for cells drawn outside it.</summary>
    public static Action<long?>? Gil;

    /// <summary>The room a right-aligned value keeps before its column's right edge (about a character), so it doesn't
    /// run into the next column's text when that starts at its left edge.</summary>
    public static float RightGap => ImGui.GetFontSize() * 0.6f;

    /// <summary>Text pushed to the right of its cell, short of the edge by RightGap, so numbers line up (color: null for
    /// the usual).</summary>
    public static void Right(string text, Vector4? color = null)
    {
        if (TableCapture.Current != null) { Ui.Text(text); return; }
        var gap = RightGap;
        var width = ImGui.CalcTextSize(text).X;
        var room = ImGui.GetContentRegionAvail().X - gap;
        if (room > width) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + room - width);
        // One item with its gap, so a hover asked for after it is the value's.
        using (ImRaii.Group())
        {
            if (color is Vector4 c)
            {
                using (ImRaii.PushColor(ImGuiCol.Text, c)) Ui.Text(text);
            }
            else Ui.Text(text);
            KeepGap(gap);
        }
    }

    /// <summary>After a right-aligned value: the gap kept as part of the cell, so a column fitted to its contents (a
    /// double-click on its edge) leaves it. Inside a group with the value, so a hover after it is the value's.</summary>
    public static void KeepGap(float gap)
    {
        ImGui.SameLine(0, 0);
        ImGui.Dummy(new Vector2(gap, 1));
    }

    /// <summary>A thin bar, filled to fraction (0 to 1), centred on the line, in the look's accent on a frame-coloured
    /// track; then the cell goes on beside it.</summary>
    public static void Bar(double fraction, float width)
    {
        var height = ImGui.GetTextLineHeight();
        var thickness = Math.Max(3f, height * 0.22f);
        var start = ImGui.GetCursorScreenPos();
        var top = start.Y + (height - thickness) / 2;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(new Vector2(start.X, top), new Vector2(start.X + width, top + thickness), ImGui.GetColorU32(ImGuiCol.FrameBgActive), thickness / 2);
        var filled = (float)Math.Clamp(fraction, 0, 1) * width;
        if (filled > 0) draw.AddRectFilled(new Vector2(start.X, top), new Vector2(start.X + filled, top + thickness), ImGui.GetColorU32(ImGuiCol.CheckMark), thickness / 2);
        ImGui.Dummy(new Vector2(width, height));
    }

    /// <summary>Filled and empty dots, filled out of total (for example subs out of the sub slots unlocked).</summary>
    public static void Pips(int filled, int total, Vector4 on, Vector4 off)
    {
        var height = ImGui.GetTextLineHeight();
        var radius = height * 0.27f;
        var step = radius * 2.7f;
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        for (var i = 0; i < total; i++)
        {
            var center = new Vector2(start.X + radius + i * step, start.Y + height / 2);
            if (i < filled) draw.AddCircleFilled(center, radius, ImGui.GetColorU32(on));
            else draw.AddCircle(center, radius, ImGui.GetColorU32(off), 12, 1.5f);
        }
        ImGui.Dummy(new Vector2(Math.Max(1, total) * step, height));
    }
}
