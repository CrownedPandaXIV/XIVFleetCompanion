using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace XIVFleetCompanion.Windows;

// 2.x Trends stage: the Trends page, as the app's Trends tab (renderer/trends.jsx): any recorded value (gil, ceruleum,
// repair kits, retainers, subs, sub slots, FC points, salvage) for the whole fleet, or characters or Free Companies side
// by side, over 24 hours to all time; drag across the chart to zoom in, hover for the values, or see it as a table. Under
// the chart, each line's value now, its change over the span and a day on average, and its lowest and highest. Also: the
// Summary's small trend tiles, a chart at the top of the Roster, Salvage and Free Companies pages, and each character's
// or Free Company's own trends (the chart button beside its name). Read in the background (FleetReader.Trend), with the
// same chart query as the app; drawn here.
public partial class MainWindow
{
    // Each line keeps its colour (slot) when others are removed, as the app's.
    private static readonly Vector4[] TrendColors =
    {
        Hex(0x3987e5), Hex(0xd95926), Hex(0x199e70), Hex(0xc98500), Hex(0xd55181), Hex(0x008300), Hex(0x9085e9), Hex(0xe66767),
    };
    private static Vector4 Hex(int rgb) => new(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);

    private string trendScope = "fleet"; // fleet | characters | fcs

    // Values that are gil (gil, salvage value) show in gil's gold, as everywhere else.
    private Vector4? TrendValueColor(string metricKey) => metricKey is "gil" or "salvage_value" ? Palette.Gil : null;
    private readonly List<(string Id, int Slot)> trendSelection = new();
    private (double From, double To)? trendZoom;
    private bool trendTable;
    private string trendFind = "";
    // The character's or Free Company's own trends (the chart button beside a name): kind ("character" or "fc"), id and name.
    private (string Kind, string Id, string Name)? trendDetail;
    private int trendDetailDays = 90;
    private readonly Dictionary<string, float> chartDragFrom = new();
    private readonly Dictionary<string, int> cardDays = new();

    private string TrendMetricKey
    {
        get => plugin.Configuration.TrendsMetric ?? "gil";
        set { plugin.Configuration.TrendsMetric = value; plugin.Configuration.Save(); }
    }

    private string TrendRangeKey
    {
        get => TrendsMath.Ranges.Any(r => r.Key == plugin.Configuration.TrendsRange) ? plugin.Configuration.TrendsRange! : "30d";
        set { plugin.Configuration.TrendsRange = value; plugin.Configuration.Save(); }
    }

    /// <summary>Opens the Trends page on one value: for the whole fleet, or one character or Free Company ("characters" or "fcs").</summary>
    private void OpenTrends(string metricKey, string scope = "fleet", string? subjectId = null, string rangeKey = "30d")
    {
        TrendMetricKey = metricKey;
        TrendRangeKey = rangeKey;
        trendScope = subjectId != null && scope is "characters" or "fcs" ? scope : "fleet";
        trendSelection.Clear();
        if (subjectId != null && trendScope != "fleet") trendSelection.Add((subjectId, 0));
        trendZoom = null;
        if (trendDetail != null) trendDetailClose = true; // the box closes (Open in Trends from inside it)
        Show(Tab.Trends);
    }

    /// <summary>Opens a character's or Free Company's own trends (kind: "character" or "fc").</summary>
    private void OpenTrendDetail(string kind, string id, string name)
    {
        trendDetail = (kind, id, name);
        trendDetailOpen = true;
    }
    private bool trendDetailOpen, trendDetailClose;

    // The small chart button beside a character's or Free Company's name: the app's step line (no axes), dim, brighter
    // when hovered.
    private void TrendButton(string kind, string id, string name)
    {
        ImGui.SameLine(0, ImGui.CalcTextSize(" ").X);
        var size = ImGui.GetTextLineHeight();
        var at = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton($"##trend{kind}{id}", new Vector2(size, size))) OpenTrendDetail(kind, id, name);
        var color = ImGui.GetColorU32(ImGui.IsItemHovered() ? headingColor ?? ImGui.GetStyle().Colors[(int)ImGuiCol.Text] : Dim);
        // The app's 14 x 14 path: M1 11 H4 V7 H7 V9 H10 V3 H13, scaled to the line.
        var k = size / 14f;
        var points = new[] { (1, 11), (4, 11), (4, 7), (7, 7), (7, 9), (10, 9), (10, 3), (13, 3) }
            .Select(p => at + new Vector2(p.Item1 * k, p.Item2 * k)).ToArray();
        var draw = ImGui.GetWindowDrawList();
        for (var i = 1; i < points.Length; i++) draw.AddLine(points[i - 1], points[i], color, Math.Max(1f, 1.6f * k));
        Hover($"Show trends for {name}");
    }

    // ---- Building a chart's request ----

    // A chart of one value over `ms` up to now (or over the zoom), for the whole fleet or some characters or Free Companies.
    private static (TrendRequest? Request, string? Error) TrendAsk(TrendMetric metric, string scope, List<string>? ids, double from, double to, int points)
    {
        List<TrendPart>? parts;
        if (scope == "fleet") parts = metric.FleetParts;
        else
        {
            parts = metric.PartsFor(scope == "characters" || scope == "character" ? "character" : "fc");
            if (parts == null || ids == null || ids.Count == 0) return (null, null);
        }
        return TrendsMath.Check(from, to, points, parts, scope == "fleet" ? null : ids);
    }

    // ---- Drawing a chart ----

    private static string TrendTime(double ms) =>
        DateTimeOffset.FromUnixTimeMilliseconds((long)ms).ToLocalTime().ToString("MMM d, yyyy, HH:mm", CultureInfo.CurrentCulture);

    // A time on the chart's axis, as short as the span allows.
    private static string TrendTick(double ms, double span)
    {
        var t = DateTimeOffset.FromUnixTimeMilliseconds((long)ms).ToLocalTime();
        if (span <= 2 * TrendsMath.Day) return t.ToString("HH:mm", CultureInfo.CurrentCulture);
        if (span <= 400 * TrendsMath.Day) return t.ToString("MMM d", CultureInfo.CurrentCulture);
        return t.ToString("MMM yyyy", CultureInfo.CurrentCulture);
    }

    /// <summary>Draws a chart: each line as steps (a value holds until the next one), the value axis on the left in short
    /// numbers, times along the bottom; a single line is shaded below. Hover for the values at that time; with zoomable,
    /// drag across to zoom into that span (returned once let go, at least 10 minutes).</summary>
    private (double From, double To)? TrendChart(string id, IReadOnlyList<double> timestamps, IReadOnlyList<(string Name, Vector4 Color, IReadOnlyList<double?> Values)> lines,
        float height, bool dimmed = false, bool zoomable = true)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var width = Math.Max(240 * scale, ImGui.GetContentRegionAvail().X);
        var start = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton($"##chart{id}", new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();
        var released = ImGui.IsItemDeactivated();
        var after = ImGui.GetCursorScreenPos();
        if (timestamps.Count < 2 || lines.Count == 0) return null;

        var (low, high) = TrendsMath.Range(lines.SelectMany(l => l.Values));
        var ticks = TrendsMath.NiceTicks(low, high, 4);
        var labelWidth = ticks.Select(t => ImGui.CalcTextSize(TrendsMath.Compact(t)).X).DefaultIfEmpty(0).Max() + 8 * scale;
        var lineHeight = ImGui.GetTextLineHeight();
        var left = start.X + labelWidth;
        var top = start.Y + lineHeight / 2;
        var right = start.X + width - 8 * scale;
        var bottom = start.Y + height - lineHeight - 6 * scale;
        var from = timestamps[0];
        var to = timestamps[^1];
        float X(double t) => (float)(left + (t - from) / (to - from) * (right - left));
        float Y(double v) => (float)(bottom - (v - low) / (high - low) * (bottom - top));
        var baseY = low < 0 && high > 0 ? Y(0) : low >= 0 ? bottom : top;
        var draw = ImGui.GetWindowDrawList();
        var alpha = dimmed ? 0.5f : 1f;
        var grid = ImGui.GetColorU32(new Vector4(Dim.X, Dim.Y, Dim.Z, 0.18f));
        var muted = ImGui.GetColorU32(new Vector4(Dim.X, Dim.Y, Dim.Z, 1f));

        // The value axis: round values, with faint lines across.
        foreach (var t in ticks)
        {
            var y = Y(t);
            draw.AddLine(new Vector2(left, y), new Vector2(right, y), grid, 1);
            var text = TrendsMath.Compact(t);
            draw.AddText(new Vector2(left - 6 * scale - ImGui.CalcTextSize(text).X, y - lineHeight / 2), muted, text);
        }
        // The time axis: about one label per 110 pixels.
        var count = Math.Clamp((int)((right - left) / (110 * scale)), 2, 8);
        for (var k = 0; k <= count; k++)
        {
            var t = from + (to - from) * k / count;
            var text = TrendTick(t, to - from);
            var w = ImGui.CalcTextSize(text).X;
            var x = Math.Max(left, Math.Min(X(t) - w / 2, right - w));
            draw.AddText(new Vector2(x, bottom + 4 * scale), muted, text);
        }

        // The lines, as steps; a gap where nothing was recorded yet.
        draw.PushClipRect(new Vector2(left, top - 2), new Vector2(right + 1, bottom + 1), true);
        foreach (var (_, color, values) in lines)
        {
            var c = ImGui.GetColorU32(color with { W = alpha });
            var shade = ImGui.GetColorU32(color with { W = 0.1f * alpha });
            for (var i = 0; i < values.Count; i++)
            {
                if (values[i] is not double v) continue;
                var x0 = X(timestamps[i]);
                var x1 = i + 1 < values.Count ? X(timestamps[i + 1]) : x0;
                var y0 = Y(v);
                // Shaded down to 0 (not into the room left below it), as the app's.
                if (lines.Count == 1 && x1 > x0) draw.AddRectFilled(new Vector2(x0, Math.Min(y0, baseY)), new Vector2(x1, Math.Max(y0, baseY)), shade);
                if (x1 > x0) draw.AddLine(new Vector2(x0, y0), new Vector2(x1, y0), c, 2 * scale);
                if (i + 1 < values.Count && values[i + 1] is double next) draw.AddLine(new Vector2(x1, y0), new Vector2(x1, Y(next)), c, 2 * scale);
            }
        }
        draw.PopClipRect();

        var mouse = ImGui.GetIO().MousePos;
        // Dragging across: the span chosen, shaded.
        if (zoomable && active)
        {
            if (!chartDragFrom.ContainsKey(id)) chartDragFrom[id] = Math.Clamp(mouse.X, left, right);
            var a = chartDragFrom[id];
            var b = Math.Clamp(mouse.X, left, right);
            draw.AddRectFilled(new Vector2(Math.Min(a, b), top), new Vector2(Math.Max(a, b), bottom), ImGui.GetColorU32(ImGuiCol.TextSelectedBg));
        }
        (double, double)? zoomTo = null;
        if (zoomable && released && chartDragFrom.Remove(id, out var dragFrom))
        {
            var dragTo = Math.Clamp(mouse.X, left, right);
            if (Math.Abs(dragTo - dragFrom) >= 8 * scale)
            {
                double T(float x) => from + (x - left) / (right - left) * (to - from);
                var (z0, z1) = (T(Math.Min(dragFrom, dragTo)), T(Math.Max(dragFrom, dragTo)));
                if (z1 - z0 >= 10 * 60 * 1000) zoomTo = (Math.Round(z0), Math.Round(z1));
            }
        }

        // Hovering: a line at that time, a dot on each line, and the values.
        if (hovered && mouse.X >= left && mouse.X <= right)
        {
            var index = 0;
            for (var i = 1; i < timestamps.Count; i++) if (Math.Abs(X(timestamps[i]) - mouse.X) < Math.Abs(X(timestamps[index]) - mouse.X)) index = i;
            var x = X(timestamps[index]);
            draw.AddLine(new Vector2(x, top), new Vector2(x, bottom), muted, 1);
            foreach (var (_, color, values) in lines)
                if (values[index] is double v)
                {
                    draw.AddCircleFilled(new Vector2(x, Y(v)), 5 * scale, ImGui.GetColorU32(ImGuiCol.WindowBg));
                    draw.AddCircleFilled(new Vector2(x, Y(v)), 3.5f * scale, ImGui.GetColorU32(color));
                }
            using (ImRaii.Tooltip())
            {
                Ui.Text(TrendTime(timestamps[index]));
                foreach (var (name, color, values) in lines)
                {
                    Colored(color, "■");
                    ImGui.SameLine();
                    Ui.Text($"{TrendsMath.Full(values[index])}  {name}");
                }
                if (zoomable) Colored(Dim, "Drag across the chart to zoom into that span.");
            }
        }
        ImGui.SetCursorScreenPos(after);
        return zoomTo;
    }

    // A tiny step line with no axes, and a dot at its end (the Summary's tiles).
    private static void Sparkline(IReadOnlyList<double?> values, float width, float height, Vector4 color)
    {
        var start = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(width, height));
        var known = values.Select((v, i) => (I: i, V: v)).Where(p => p.V != null).ToList();
        if (known.Count < 2) return;
        var min = known.Min(p => p.V!.Value);
        var max = known.Max(p => p.V!.Value);
        float X(int i) => start.X + 4 + i * (width - 8) / Math.Max(1, values.Count - 1);
        float Y(double v) => max == min ? start.Y + height / 2 : (float)(start.Y + height - 6 - (v - min) * (height - 12) / (max - min));
        var draw = ImGui.GetWindowDrawList();
        var c = ImGui.GetColorU32(color);
        for (var k = 1; k < known.Count; k++)
        {
            var (i0, v0) = known[k - 1];
            var (i1, v1) = known[k];
            draw.AddLine(new Vector2(X(i0), Y(v0!.Value)), new Vector2(X(i1), Y(v0.Value)), c, 2);
            draw.AddLine(new Vector2(X(i1), Y(v0.Value)), new Vector2(X(i1), Y(v1!.Value)), c, 2);
        }
        var (li, lv) = known[^1];
        draw.AddCircleFilled(new Vector2(X(li), Y(lv!.Value)), 5, ImGui.GetColorU32(ImGuiCol.WindowBg));
        draw.AddCircleFilled(new Vector2(X(li), Y(lv.Value)), 3.5f, c);
    }

    // "(+12.5%)" of the start, green up, amber down (as the app's); nothing from a start of nothing.
    private void ChangeText(TrendStats s)
    {
        if (s.Change is not double change || s.Percent is not double pct) return;
        Colored(change > 0 ? Green : change < 0 ? Amber : Dim, $"({(pct > 0 ? "+" : "")}{pct:0.0}%)");
    }

    // "▲ 12.5%" / "▼ 12.5%" (or the amount, from a start of nothing), green up, amber down: the tiles and cards, as the app's.
    private void ArrowChangeText(TrendStats s)
    {
        if (s.Change is not double change) return;
        var arrow = change > 0 ? "\u25B2" : change < 0 ? "\u25BC" : "\u25AC";
        Colored(change > 0 ? Green : change < 0 ? Amber : Dim, $"{arrow} {(s.Percent is double pct ? $"{Math.Abs(pct):0.0}%" : TrendsMath.Full(Math.Abs(change)))}");
    }

    private static string Signed(double? n) => n is double v ? (v > 0 ? "+" : "") + TrendsMath.Full(v) : "—";

    // The rate under a chart: a day on average, or for salvage (which drops back when it's sold) what was gained a day.
    private static string RateLabel(string metricKey) => TrendsMath.SoldOff(metricKey) ? "Gained a day" : "A day on average";
    private static double? Rate(string metricKey, TrendStats s) => TrendsMath.SoldOff(metricKey) ? s.GainedPerDay : s.PerDay;
    private static string RateHint(string metricKey) => TrendsMath.SoldOff(metricKey)
        ? "Every rise over this span added up, divided by the days between the first and last recorded values shown. Drops from selling aren't taken off."
        : "The change over this span, divided by the days between the first and last recorded values shown.";

    // Under a chart: each line's value now, its change over the span (and as a share of the start), a day on average,
    // and its lowest and highest.
    private void TrendStatsTable(string id, string metricKey, IReadOnlyList<double> timestamps, IReadOnlyList<(string Name, Vector4 Color, IReadOnlyList<double?> Values)> lines)
    {
        using var table = Ui.Table($"##trendStats{id}", 7, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.Resizable);
        if (!table) return;
        foreach (var label in new[] { lines.Count == 1 ? "" : "Line", "Now", "Change", "Change %", RateLabel(metricKey), "Lowest", "Highest" }) Ui.SetupColumn(label);
        Ui.HeadersRow();
        foreach (var (name, color, values) in lines)
        {
            var s = TrendsMath.Stats(values, timestamps);
            Ui.NextRow();
            Ui.NextColumn();
            Colored(color, "■");
            ImGui.SameLine();
            Ui.Text(lines.Count == 1 && name.Length == 0 ? "" : name);
            Ui.NextColumn();
            TableCells.Right(TrendsMath.Full(s.Current));
            Ui.NextColumn();
            TableCells.Right(Signed(s.Change), s.Change > 0 ? Green : s.Change < 0 ? Amber : null);
            Ui.NextColumn();
            TableCells.Right(s.Percent is double p ? $"{(p > 0 ? "+" : "")}{p:0.0}%" : "—", s.Change > 0 ? Green : s.Change < 0 ? Amber : null);
            Ui.NextColumn();
            TableCells.Right(Signed(Rate(metricKey, s)));
            Hover(RateHint(metricKey));
            Ui.NextColumn();
            TableCells.Right(TrendsMath.Full(s.Low));
            Ui.NextColumn();
            TableCells.Right(TrendsMath.Full(s.High));
        }
    }

    // ---- The Trends page ----

    private void DrawTrends()
    {
        reader.ReadTrendsIfDue();
        ReadLine(reader.Trends, FleetReader.TrendsEvery);
        if (reader.Trends.Data is not { } meta)
        {
            if (reader.Trends.Error == null) Ui.Text("Loading...");
            return;
        }
        var metric = TrendsMath.Metric(TrendMetricKey);
        var scale = ImGuiHelpers.GlobalScale;
        // Value, whose, the span and chart or table, each with its label above, as the app's.
        LabelAbove("Value", () =>
        {
            ImGui.SetNextItemWidth(190 * scale);
            using var combo = Ui.Combo("##trendMetric", metric.Label);
            if (combo)
                foreach (var m in TrendsMath.Metrics)
                    if (Ui.Selectable(m.Label, m.Key == metric.Key))
                    {
                        TrendMetricKey = m.Key;
                        var type = trendScope == "characters" ? "character" : trendScope == "fcs" ? "fc" : null;
                        if (type != null && m.PartsFor(type) == null) PickTrendScope("fleet", meta);
                        trendZoom = null;
                    }
        });
        metric = TrendsMath.Metric(TrendMetricKey);
        ImGui.SameLine(0, 16 * scale);
        var scopeLabel = trendScope == "characters" ? "Characters (compare)" : trendScope == "fcs" ? "Free Companies (compare)" : "Whole fleet (total)";
        var shownMetric = metric;
        LabelAbove("Show", () =>
        {
            ImGui.SetNextItemWidth(210 * scale);
            using var combo = Ui.Combo("##trendScope", scopeLabel);
            if (combo)
            {
                if (Ui.Selectable("Whole fleet (total)", trendScope == "fleet")) PickTrendScope("fleet", meta);
                if (shownMetric.Character != null && Ui.Selectable("Characters (compare)", trendScope == "characters")) PickTrendScope("characters", meta);
                if (shownMetric.Fc != null && Ui.Selectable("Free Companies (compare)", trendScope == "fcs")) PickTrendScope("fcs", meta);
            }
        });
        ImGui.SameLine(0, 16 * scale);
        LabelAbove("Time span", () =>
        {
            foreach (var r in TrendsMath.Ranges)
            {
                if (r != TrendsMath.Ranges[0]) ImGui.SameLine(0, 2 * scale);
                var on = trendZoom == null && TrendRangeKey == r.Key;
                using (ImRaii.PushColor(ImGuiCol.Button, ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonActive], on))
                {
                    if (ImGui.Button($"{r.Label}##trendRange"))
                    {
                        TrendRangeKey = r.Key;
                        trendZoom = null;
                    }
                }
            }
        });
        ImGui.SameLine(0, 16 * scale);
        LabelAbove("View", () =>
        {
            foreach (var (label, table) in new[] { ("Chart", false), ("Table", true) })
            {
                if (table) ImGui.SameLine(0, 2 * scale);
                using (ImRaii.PushColor(ImGuiCol.Button, ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonActive], trendTable == table))
                {
                    if (ImGui.Button($"{label}##trendView")) trendTable = table;
                }
            }
        });

        // Whose, in compare: each with its colour, and a list to add more from.
        var items = trendScope == "characters" ? meta.Characters.Select(c => (c.Id, c.Label)).ToList()
            : trendScope == "fcs" ? meta.Fcs.Select(f => (f.Id, f.Label)).ToList() : new List<(string Id, string Label)>();
        string LabelOf(string id) => items.FirstOrDefault(x => x.Id == id).Label ?? id;
        if (trendScope != "fleet") DrawTrendPicker(items);
        if (trendScope == "characters" && metric.Key.StartsWith("salvage", StringComparison.Ordinal))
            Colored(Dim, "Character totals cover bags and retainers. Free Company chests are counted under Free Companies.");

        // The request: the span chosen (All time: from the first time this value was recorded), or the zoom.
        var range = TrendsMath.Ranges.First(r => r.Key == TrendRangeKey);
        var now = NowMs;
        var firstRecorded = TrendsMath.FirstRecorded(metric, meta.Catalog);
        var (from, to) = trendZoom ?? (range.Ms is double ms ? (now - ms, now) : (firstRecorded ?? now - 30 * TrendsMath.Day, now));
        var (request, error) = TrendAsk(metric, trendScope, trendSelection.Select(s => s.Id).ToList(), from, to, trendZoom != null ? 150 : range.Points);
        if (trendZoom is { } z)
        {
            Colored(Dim, $"Showing {TrendTime(z.From)} to {TrendTime(z.To)}");
            ImGui.SameLine();
            if (ImGui.SmallButton("Reset zoom")) trendZoom = null;
        }
        if (error != null) Colored(Amber, $"Could not chart this: {error}");
        if (request == null)
        {
            if (trendScope != "fleet") Ui.Text("Pick at least one to chart.");
            return;
        }
        var (result, readError, loading) = reader.Trend("trends", request);
        if (readError != null)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Amber))
                Ui.Wrapped($"Could not load this chart: {readError}");
        }
        if (result == null)
        {
            if (loading) Ui.Text("Loading...");
            return;
        }
        var lines = trendScope == "fleet"
            ? new List<(string, Vector4, IReadOnlyList<double?>)> { ("Whole fleet", TrendColors[0], result.Series[0].Values) }
            : trendSelection.Select(s => (LabelOf(s.Id), TrendColors[s.Slot % TrendColors.Length],
                (IReadOnlyList<double?>)(result.Series.FirstOrDefault(x => x.SubjectId == s.Id)?.Values ?? Enumerable.Repeat<double?>(null, result.Timestamps.Count).ToList()))).ToList();
        if (!lines.Any(l => l.Item3.Any(v => v != null)))
        {
            Ui.Wrapped("No history recorded for this yet in this time span." + (firstRecorded is double first ? $" Recording of this value began {TrendTime(first)}." : ""));
            return;
        }

        if (loading)
        {
            ImGui.SameLine();
            Colored(Dim, "Updating...");
        }
        if (lines.Count == 1)
        {
            var s = TrendsMath.Stats(lines[0].Item3, result.Timestamps);
            // Three blocks side by side at the left, 40 apart, a small label over a large number, as the app's.
            ImGui.Spacing();
            using (ImRaii.Group())
            {
                Colored(softColor, "Now");
                using (Plugin.FigureFont?.Push())
                    Tinted(TrendValueColor(metric.Key), TrendsMath.Full(s.Current));
            }
            ImGui.SameLine(0, 40 * scale);
            using (ImRaii.Group())
            {
                Colored(softColor, "Change over this span");
                using (Plugin.FigureFont?.Push())
                    Ui.Text(Signed(s.Change));
                if (s.Percent != null) { ImGui.SameLine(); ChangeText(s); }
            }
            ImGui.SameLine(0, 40 * scale);
            using (ImRaii.Group())
            {
                Colored(softColor, RateLabel(metric.Key));
                Hover(RateHint(metric.Key));
                using (Plugin.FigureFont?.Push())
                    Ui.Text(Signed(Rate(metric.Key, s)));
            }
        }
        if (trendTable)
        {
            TableExportUi.Button("trendTable", metric.Label, () => TableCapture.Run(() => DrawTrendTable(result, lines)));
            DrawTrendTable(result, lines);
            Colored(Dim, "Drag the bottom-right corner of the table to make it taller or shorter.");
        }
        else
        {
            var picked = TrendChart("trends", result.Timestamps, lines, 320 * scale, loading);
            if (picked != null) trendZoom = picked;
            Colored(Dim, "Drag across the chart to zoom into that span.");
        }
        if (lines.Count > 1)
        {
            TableExportUi.Button("trendStats", $"{metric.Label} - lines", () => TableCapture.Run(() => TrendStatsTable("trends", metric.Key, result.Timestamps, lines)));
            TrendStatsTable("trends", metric.Key, result.Timestamps, lines);
        }
    }

    private void PickTrendScope(string scope, TrendsMeta meta)
    {
        trendScope = scope;
        trendSelection.Clear();
        var first = scope == "characters" ? meta.Characters.FirstOrDefault()?.Id : scope == "fcs" ? meta.Fcs.FirstOrDefault()?.Id : null;
        if (first != null) trendSelection.Add((first, 0));
        trendZoom = null;
    }

    // Who's charted (each in its colour, with a button to take it off) and a searchable list to add up to 8.
    private void DrawTrendPicker(List<(string Id, string Label)> items)
    {
        foreach (var (id, slot) in trendSelection.ToList())
        {
            Colored(TrendColors[slot % TrendColors.Length], "■");
            ImGui.SameLine();
            Ui.Text(items.FirstOrDefault(x => x.Id == id).Label ?? id);
            ImGui.SameLine();
            if (ImGui.SmallButton($"x##trendRemove{id}")) trendSelection.RemoveAll(s => s.Id == id);
            Hover("Remove");
            ImGui.SameLine(0, 14 * ImGuiHelpers.GlobalScale);
        }
        ImGui.NewLine();
        if (trendSelection.Count >= TrendsMath.MaxSeries)
        {
            Colored(Dim, $"Up to {TrendsMath.MaxSeries} at a time. Remove one to add another.");
            return;
        }
        var noun = trendScope == "characters" ? "a character" : "a Free Company";
        ImGui.SetNextItemWidth(300 * ImGuiHelpers.GlobalScale);
        using var combo = Ui.Combo("##trendAdd", $"Add {noun}...");
        if (!combo) return;
        ImGui.SetNextItemWidth(-1);
        ImGui.InputText("##trendFind", ref trendFind, 64);
        var chosen = trendSelection.Select(s => s.Id).ToHashSet();
        var shown = 0;
        foreach (var (id, label) in items)
        {
            if (chosen.Contains(id) || !Matches(trendFind, label)) continue;
            if (++shown > 60) break;
            if (Ui.Selectable($"{label}##trendPick{id}"))
            {
                var used = trendSelection.Select(s => s.Slot).ToHashSet();
                var slot = 0;
                while (used.Contains(slot)) slot++;
                trendSelection.Add((id, slot));
                trendFind = "";
            }
        }
        if (shown == 0) Colored(Dim, "Nothing matches.");
    }

    // The chart as a table: each time and every line's value then.
    private void DrawTrendTable(TrendResult result, List<(string Name, Vector4 Color, IReadOnlyList<double?> Values)> lines)
    {
        var scale = ImGuiHelpers.GlobalScale;
        // As tall as last dragged (at least 160), as the app's table box.
        var height = Math.Clamp(plugin.Configuration.TrendTableHeight, 160, 4000) * scale;
        using (var table = Ui.Table("##trendTable", lines.Count + 1, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.Resizable,
            new Vector2(0, height)))
        {
            if (!table) return;
            Ui.ScrollFreeze(1, 1);
            Ui.SetupColumn("Time");
            foreach (var l in lines) Ui.SetupColumn(l.Name);
            Ui.HeadersRow();
            for (var i = 0; i < result.Timestamps.Count; i++)
            {
                Ui.NextRow();
                Ui.NextColumn();
                Ui.Text(TrendTime(result.Timestamps[i]));
                foreach (var l in lines)
                {
                    Ui.NextColumn();
                    TableCells.Right(TrendsMath.Full(l.Values[i]), l.Values[i] == null ? Dim : null);
                }
            }
        }
        if (TableCapture.Current != null) return;
        // The corner to drag: three short slanted lines at the table's bottom right, as a browser's resize corner.
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var grip = 14 * scale;
        ImGui.SetCursorScreenPos(new Vector2(max.X - grip, max.Y - grip));
        ImGui.InvisibleButton("##trendTableGrip", new Vector2(grip, grip));
        var hot = ImGui.IsItemHovered() || ImGui.IsItemActive();
        if (hot) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNs);
        if (ImGui.IsItemActive())
            plugin.Configuration.TrendTableHeight = Math.Clamp(plugin.Configuration.TrendTableHeight + ImGui.GetIO().MouseDelta.Y / scale, 160, 4000);
        if (ImGui.IsItemDeactivated()) plugin.Configuration.Save();
        var color = ImGui.GetColorU32(hot ? HeadingColorOrText : Dim);
        var draw = ImGui.GetWindowDrawList();
        for (var k = 1; k <= 3; k++)
        {
            var d = grip * k / 3.5f;
            draw.AddLine(new Vector2(max.X - 2 * scale - d, max.Y - 2 * scale), new Vector2(max.X - 2 * scale, max.Y - 2 * scale - d), color, 1);
        }
        ImGui.SetCursorScreenPos(new Vector2(min.X, max.Y + ImGui.GetStyle().ItemSpacing.Y));
        ImGui.Dummy(Vector2.Zero);
    }

    // ---- A compact chart (the cards on other pages and a character's or Free Company's own trends) ----

    /// <summary>One value for the whole fleet, a character ("character") or a Free Company ("fc") over `days`, as the app's
    /// cards: a dim title over its value now (large) and change; at the right its own 7 / 30 / 90 days (ownDays), Open in
    /// Trends and, with openKey, Hide / Show chart (remembered under that key); then the chart.</summary>
    private void TrendCard(string title, string metricKey, string scope, string? subjectId, int days, float height, bool ownDays,
        string emptyNote = "No history recorded for this yet.", string? openKey = null)
    {
        var key = $"{metricKey}|{scope}|{subjectId}";
        if (ownDays) days = cardDays.TryGetValue(key, out var chosenDays) ? chosenDays : days;
        var config = plugin.Configuration;
        var open = openKey == null || !config.TrendCardsOpen.TryGetValue(openKey, out var kept) || kept;
        var metric = TrendsMath.Metric(metricKey);
        var now = NowMs;
        var (request, _) = TrendAsk(metric, scope, subjectId == null ? null : new List<string> { subjectId }, now - days * TrendsMath.Day, now, 120);
        (TrendResult? Result, string? Error, bool Loading) answer = default;
        if (open && request != null) answer = reader.Trend($"card:{key}", request);
        var values = answer.Result?.Series.FirstOrDefault()?.Values;
        var stats = values != null ? TrendsMath.Stats(values, answer.Result!.Timestamps) : null;

        // The card's own right edge (a cell's, when the cards are side by side), for the buttons.
        var cardRight = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        // The title, and under it the value now (large) and its change.
        using (ImRaii.Group())
        {
            Colored(Dim, title);
            if (open && stats?.Current != null)
            {
                using (Plugin.FigureFont?.Push())
                    Tinted(TrendValueColor(metricKey) ?? headingColor, TrendsMath.Full(stats.Current));
                ImGui.SameLine();
                ArrowChangeText(stats);
            }
        }

        // The buttons at the right.
        var style = ImGui.GetStyle();
        float ButtonWidth(string text) => ImGui.CalcTextSize(text).X + style.FramePadding.X * 2;
        var dayLabels = new[] { 7, 30, 90 }.Select(d => $"{d} d").ToList();
        var hideLabel = open ? "Hide" : "Show chart";
        var width = ButtonWidth("Open in Trends") + (openKey != null ? style.ItemSpacing.X + ButtonWidth(hideLabel) : 0)
            + (open && ownDays ? dayLabels.Sum(ButtonWidth) + 2 * (dayLabels.Count - 1) + style.ItemSpacing.X : 0);
        // Just after the title and value when the card is too narrow for them to sit at its right.
        var afterText = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + ImGui.GetScrollX() + style.ItemSpacing.X;
        ImGui.SameLine(Math.Max(afterText, cardRight - width));
        if (open && ownDays)
        {
            foreach (var d in new[] { 7, 30, 90 })
            {
                if (d != 7) ImGui.SameLine(0, 2);
                using (ImRaii.PushColor(ImGuiCol.Button, style.Colors[(int)ImGuiCol.ButtonActive], days == d))
                {
                    if (ImGui.Button($"{d} d##card{key}{d}")) cardDays[key] = d;
                }
            }
            ImGui.SameLine();
        }
        if (ImGui.Button($"Open in Trends##card{key}"))
            OpenTrends(metricKey, scope == "character" ? "characters" : scope == "fc" ? "fcs" : "fleet", subjectId, days >= 365 ? "1y" : days >= 90 ? "90d" : days >= 30 ? "30d" : "7d");
        if (openKey != null)
        {
            ImGui.SameLine();
            if (ImGui.Button($"{hideLabel}##cardOpen{key}"))
            {
                config.TrendCardsOpen[openKey] = !open;
                config.Save();
            }
        }
        if (!open) return;

        if (request == null) Colored(Dim, "Not recorded for this.");
        else if (answer.Error != null) Colored(Amber, $"Could not load this chart: {answer.Error}");
        else if (answer.Result == null) Colored(Dim, "Loading...");
        else if (stats?.Current == null) Colored(Dim, emptyNote);
        else TrendChart($"card{key}", answer.Result.Timestamps, new List<(string, Vector4, IReadOnlyList<double?>)> { (title, TrendColors[0], values!) }, height, answer.Loading, zoomable: false);
    }

    /// <summary>A chart at the top of a page, as the app's: shown until hidden with its Hide button (remembered).</summary>
    private void TrendCardSection(string title, string metricKey)
    {
        reader.ReadTrendsIfDue();
        ImGui.Spacing();
        TrendCard(title, metricKey, "fleet", null, 30, 150 * ImGuiHelpers.GlobalScale, ownDays: true, openKey: $"page:{metricKey}");
        ImGui.Spacing();
    }

    // A character's or Free Company's own trends, in a box over the page (as the app's): its name, "Character trends", each
    // of its values over 30 days, 90 days or a year, and Close.
    private void DrawTrendDetailBox()
    {
        const string popupId = "###trendDetail";
        if (trendDetail is not { } detail) return;
        if (trendDetailOpen) { ImGui.OpenPopup(popupId); trendDetailOpen = false; }
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowSize(new Vector2(Math.Min(900 * ImGuiHelpers.GlobalScale, viewport.WorkSize.X * 0.9f), Math.Min(640 * ImGuiHelpers.GlobalScale, viewport.WorkSize.Y * 0.85f)), ImGuiCond.Appearing);
        var open = true;
        using var modal = ImRaii.PopupModal($"Trends for {detail.Name}{popupId}", ref open, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoTitleBar);
        if (!modal) { trendDetail = null; return; }
        if (trendDetailClose)
        {
            trendDetailClose = false;
            trendDetail = null;
            ImGui.CloseCurrentPopup();
            return;
        }
        reader.ReadTrendsIfDue();
        var scale = ImGuiHelpers.GlobalScale;
        using (ImRaii.Group())
        {
            using (ImRaii.PushColor(ImGuiCol.Text, headingColor))
            {
                using (Plugin.FigureFont?.Push())
                    Ui.Text(detail.Name);
            }
            Colored(Dim, detail.Kind == "character" ? "Character trends" : "Free Company trends");
        }
        // The span and Close at the right, as the app's.
        var labels = new[] { (30, "30 days"), (90, "90 days"), (365, "1 year") };
        var style = ImGui.GetStyle();
        var width = labels.Sum(l => ImGui.CalcTextSize(l.Item2).X + style.FramePadding.X * 2 + 2) + 12 * scale + ImGui.CalcTextSize("Close").X + style.FramePadding.X * 2;
        ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - width));
        foreach (var (d, label) in labels)
        {
            if (d != 30) ImGui.SameLine(0, 2);
            using (ImRaii.PushColor(ImGuiCol.Button, ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonActive], trendDetailDays == d))
            {
                if (ImGui.Button($"{label}##trendDetailDays")) trendDetailDays = d;
            }
        }
        ImGui.SameLine(0, 12 * scale);
        if (ImGui.Button("Close##trendDetail") || ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            trendDetail = null;
            ImGui.CloseCurrentPopup();
            return;
        }
        ImGui.Spacing();
        if (reader.Trends.Data is not { } meta)
        {
            Colored(Dim, reader.Trends.Error != null ? $"Trends are unavailable right now: {reader.Trends.Error}" : "Loading...");
            return;
        }
        using var body = ImRaii.Child("##trendDetailBody", Vector2.Zero, false);
        if (!body) return;
        var cards = detail.Kind == "character"
            ? new[] { ("Gil", "gil"), ("Ceruleum", "ceruleum"), ("Repair kits", "repair_kits"), ("FC points (as FC leader)", "fc_points"), ("Salvage value, bags and retainers (gil)", "salvage_value") }
            : new[] { ("FC points", "fc_points"), ("Salvage value in the FC chest (gil)", "salvage_value"), ("Salvage items in the FC chest", "salvage_items") };
        // Only what's recorded for it.
        var recorded = meta.Catalog.Where(r => r.SubjectType == detail.Kind).Select(r => r.Metric).ToHashSet();
        using var table = Ui.Table("##trendDetailCards", 2, ImGuiTableFlags.SizingStretchSame);
        if (!table) return;
        foreach (var (title, key) in cards)
        {
            var metric = TrendsMath.Metric(key);
            if (metric.PartsFor(detail.Kind)?.Any(p => recorded.Contains(p.Metric)) != true) continue;
            Ui.NextColumn();
            // Recorded only for an FC's leader: for anyone else it's empty, and says why, as in the app.
            TrendCard(title, key, detail.Kind, detail.Id, trendDetailDays, 150 * ImGuiHelpers.GlobalScale, ownDays: false,
                detail.Kind == "character" && key == "fc_points" ? "Recorded only for a character that leads its Free Company. See the Free Company's own trends." : "No history recorded for this yet.");
            ImGui.Spacing();
        }
    }

    // ---- The Summary's tiles ----

    private static readonly string[] TileKeys = { "gil", "ceruleum", "repair_kits", "fc_points", "salvage_value" };

    /// <summary>A small trend line for each fleet-wide value over the last 30 days, with its value now and change, and a
    /// button to open it on the Trends page. The sub values only when the fleet has subs.</summary>
    private void DrawTrendTiles()
    {
        reader.ReadTrendsIfDue();
        // As the app's: the sub figures only when What do you run? includes subs.
        var hasSubs = reader.Settings.Data?.UsesSubs ?? true;
        var metrics = TileKeys.Select(TrendsMath.Metric).Where(m => hasSubs || !m.ForSubs).ToList();
        Heading("Trends, last 30 days");
        if (reader.Trends.Data == null)
        {
            Colored(Dim, reader.Trends.Error != null ? $"Trends are unavailable right now: {reader.Trends.Error}" : "Loading...");
            return;
        }
        // The span moves on by the minute, so the charts are read again then, not every frame.
        var now = Math.Floor(NowMs / 60000) * 60000;
        using var table = Ui.Table("##trendTiles", metrics.Count, ImGuiTableFlags.SizingStretchSame);
        if (!table) return;
        foreach (var metric in metrics)
        {
            Ui.NextColumn();
            Colored(Dim, metric.Label);
            var (request, _) = TrendAsk(metric, "fleet", null, now - 30 * TrendsMath.Day, now, 30);
            var (result, _, _) = request != null ? reader.Trend($"tile:{metric.Key}", request) : (null, null, false);
            var values = result?.Series.FirstOrDefault()?.Values;
            var stats = values != null ? TrendsMath.Stats(values, result!.Timestamps) : null;
            Tinted(TrendValueColor(metric.Key), TrendsMath.Full(stats?.Current));
            if (stats?.Change != null) ArrowChangeText(stats);
            else Colored(Dim, result == null ? " " : "No history yet");
            Sparkline(values ?? new List<double?>(), ImGui.GetContentRegionAvail().X, 40 * ImGuiHelpers.GlobalScale, TrendColors[0]);
            if (ImGui.SmallButton($"View trend##tile{metric.Key}")) OpenTrends(metric.Key);
        }
    }
}
