using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

namespace XIVFleetCompanion.Windows;

/// <summary>
/// The window's text, ticks, boxes and tables. Each draws as ImGui does, except while a table is being read for Copy
/// table or Export to CSV (TableCapture): then it adds what it would show to its cell and draws nothing.
/// </summary>
internal static class Ui
{
    private static TableCapture? Capture => TableCapture.Current;

    public static void Text(string text)
    {
        if (Capture is { } c) c.Add(text);
        else ImGui.TextUnformatted(text);
    }

    public static void Wrapped(string text)
    {
        if (Capture is { } c) c.Add(text);
        else ImGui.TextWrapped(text);
    }

    public static void Disabled(string text)
    {
        if (Capture is { } c) c.Add(text);
        else ImGui.TextDisabled(text);
    }

    public static void Bullet(string text)
    {
        if (Capture is { } c) c.Add(text);
        else ImGui.BulletText(text);
    }

    public static bool Checkbox(string label, ref bool value)
    {
        if (Capture is { } c)
        {
            c.Add(value ? "Yes" : "No");
            return false;
        }
        return ImGui.Checkbox(label, ref value);
    }

    public static bool Selectable(string label, bool selected = false, ImGuiSelectableFlags flags = ImGuiSelectableFlags.None, Vector2 size = default)
    {
        if (Capture is { } c)
        {
            c.Add(TableCapture.Visible(label));
            return false;
        }
        return ImGui.Selectable(label, selected, flags, size);
    }

    // A small button in a table cell; nothing in an export.
    public static bool SmallButton(string label)
    {
        if (Capture is { } c)
        {
            c.Add("");
            return false;
        }
        return ImGui.SmallButton(label);
    }

    // A number box without the −/+ step buttons (as the app's boxes).
    public static bool InputInt(string label, ref int value, int step = 0, int stepFast = 0)
    {
        if (Capture is { } c)
        {
            c.Add(value.ToString(CultureInfo.InvariantCulture));
            return false;
        }
        return ImGui.InputInt(label, ref value, step, stepFast);
    }

    /// <summary>The colour of link-style buttons (set from the look each frame).</summary>
    public static Vector4 LinkColor { get; set; } = new(0.478f, 0.655f, 0.878f, 1f);
    // The look's softer text colour, for column titles (MainWindow sets it each frame).
    public static Vector4 SoftColor { get; set; } = new(0.6f, 0.62f, 0.66f, 1f);

    /// <summary>A link-style button, as the app's: blue underlined text, a hand on hover. label may end in ##id.</summary>
    public static bool LinkButton(string label)
    {
        if (Capture is { } c)
        {
            c.Add("");
            return false;
        }
        var shown = TableCapture.Visible(label);
        var size = ImGui.CalcTextSize(shown);
        var start = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(label.Contains("##", StringComparison.Ordinal) ? label : $"{label}##link", size);
        var hovered = ImGui.IsItemHovered();
        var color = hovered ? LinkColor with { W = 1f } * new Vector4(1.15f, 1.15f, 1.15f, 1f) : LinkColor;
        var draw = ImGui.GetWindowDrawList();
        draw.AddText(start, ImGui.GetColorU32(color), shown);
        draw.AddLine(new Vector2(start.X, start.Y + size.Y), new Vector2(start.X + size.X, start.Y + size.Y), ImGui.GetColorU32(color));
        if (hovered) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        return clicked;
    }

    /// <summary>A dotted line under the last item, as the app marks a value that has a hover.</summary>
    public static void HoverMark()
    {
        if (Capture != null) return;
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        // Square dots with clear gaps between them, sized to the display scale (fixed 2-pixel dashes ran together into a
        // line when scaled up).
        var dot = Math.Max(1f, MathF.Round(ImGuiHelpers.GlobalScale));
        var y = MathF.Round(max.Y + dot);
        var color = ImGui.GetColorU32(ImGuiCol.Text, 0.6f);
        var draw = ImGui.GetWindowDrawList();
        for (var x = MathF.Round(min.X); x + dot <= max.X; x += dot * 3) draw.AddRectFilled(new Vector2(x, y), new Vector2(x + dot, y + dot), color);
    }

    public static Scope Combo(string label, string preview, ImGuiComboFlags flags = ImGuiComboFlags.None)
    {
        if (Capture is { } c)
        {
            c.Add(preview);
            return new Scope(false);
        }
        var combo = flags == ImGuiComboFlags.None ? ImRaii.Combo(label, preview) : ImRaii.Combo(label, preview, flags);
        return new Scope(combo);
    }

    public static Scope Table(string id, int columns, ImGuiTableFlags flags = ImGuiTableFlags.None, Vector2 outerSize = default)
    {
        if (Capture != null) return new Scope(true);
        return new Scope(ImRaii.Table(id, columns, flags, outerSize));
    }

    public static void SetupColumn(string label, ImGuiTableColumnFlags flags = ImGuiTableColumnFlags.None, float width = 0)
    {
        // Shown in capitals, as the app's column titles (copied and exported as written).
        if (Capture is { } c) c.Header(label);
        else ImGui.TableSetupColumn(Capitals(label), flags, width);
    }

    // "Still needed" -> "STILL NEEDED"; what follows "##" (the column's id) is left as it is.
    private static string Capitals(string label)
    {
        var at = label.IndexOf("##", StringComparison.Ordinal);
        return at < 0 ? label.ToUpperInvariant() : label[..at].ToUpperInvariant() + label[at..];
    }

    // Column titles in the softer colour, as the app's.
    public static void HeadersRow()
    {
        if (Capture is { } c) c.HeadersRow();
        else
            using (ImRaii.PushColor(ImGuiCol.Text, SoftColor))
                ImGui.TableHeadersRow();
    }

    public static void NextRow(float minHeight = 0)
    {
        if (Capture is { } c) c.NextRow();
        else ImGui.TableNextRow(ImGuiTableRowFlags.None, minHeight);
    }

    public static bool NextColumn()
    {
        if (Capture is { } c)
        {
            c.NextColumn();
            return true;
        }
        return ImGui.TableNextColumn();
    }

    public static bool SetColumnIndex(int index)
    {
        if (Capture is { } c)
        {
            c.SetColumn(index);
            return true;
        }
        return ImGui.TableSetColumnIndex(index);
    }

    public static void ScrollFreeze(int columns, int rows)
    {
        if (Capture == null) ImGui.TableSetupScrollFreeze(columns, rows);
    }

    public static void SetBgColor(ImGuiTableBgTarget target, uint color, int column = -1)
    {
        if (Capture == null) ImGui.TableSetBgColor(target, color, column);
    }

    /// <summary>A table or list as ImRaii gives it (ended when disposed), or, while a table is read, one that isn't
    /// drawn: open (its rows are read) or closed (a list shows only its choice).</summary>
    public ref struct Scope
    {
        private ImRaii.TableDisposable table;
        private ImRaii.ComboDisposable combo;
        private readonly int kind;

        public Scope(bool success)
        {
            Success = success;
        }

        public Scope(ImRaii.TableDisposable table)
        {
            this.table = table;
            kind = 1;
            Success = table.Success;
        }

        public Scope(ImRaii.ComboDisposable combo)
        {
            this.combo = combo;
            kind = 2;
            Success = combo.Success;
        }

        public bool Success { get; }

        public static implicit operator bool(Scope s) => s.Success;

        public void Dispose()
        {
            if (kind == 1) table.Dispose();
            else if (kind == 2) combo.Dispose();
        }
    }
}

/// <summary>
/// Every table's Export button (beside Columns, or above a table of its own): Copy table puts it on the clipboard to
/// paste into a spreadsheet; Export to CSV asks where to save it (Documents to start with) and writes the same file
/// the app does. The table is read as text off the screen, every row of it, in the order shown.
/// </summary>
internal static class TableExportUi
{
    private static readonly FileDialogManager Dialog = new();
    private static string? note;
    private static DateTime noteUntil;

    /// <summary>The page shown (its name starts an export's file name).</summary>
    public static string Page { get; set; } = "";

    /// <summary>The last heading drawn on the page; a table drawn under it is named after it in an export, as the app's
    /// nearest heading above a table.</summary>
    public static string Heading { get; set; } = "";

    private static string? openNext;

    /// <summary>A right-click on table id: its Export menu opens (at the mouse), as the app's right-click on a table.</summary>
    public static void RightClicked(string id) => openNext = id;

    /// <summary>Draws the Export button and its menu. rows: the table read as text (called only when asked).</summary>
    public static void Button(string id, string title, Func<List<List<string>>> rows)
    {
        if (TableCapture.Current != null) return;
        if (ImGui.Button($"Export##export{id}") || openNext == id) ImGui.OpenPopup($"export##{id}");
        if (openNext == id) openNext = null;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Copy this table, or save it as a CSV file for Excel or Google Sheets.");
        using var popup = ImRaii.Popup($"export##{id}");
        if (!popup) return;
        var name = string.Join(" - ", new[] { Page, title }.Where(s => s.Length > 0).Distinct());
        if (ImGui.Selectable("Copy table"))
        {
            var read = Read(rows);
            if (read.Count == 0) Note("The table is empty.");
            else
            {
                ImGui.SetClipboardText(TableExport.Tsv(read));
                Note("Table copied: paste it into a spreadsheet.");
            }
        }
        if (ImGui.Selectable("Export to CSV"))
        {
            var read = Read(rows);
            if (read.Count == 0) Note("The table is empty.");
            else
            {
                var folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                Dialog.SaveFileDialog("Export table to CSV", ".csv", TableExport.FileName(name, DateTime.Now), ".csv", (ok, path) =>
                {
                    if (!ok) return;
                    try
                    {
                        File.WriteAllText(path, TableExport.Csv(read), new System.Text.UTF8Encoding(false));
                        Note($"Saved {path}");
                    }
                    catch (Exception e)
                    {
                        Note($"Export failed: {e.Message}");
                    }
                }, folder.Length > 0 ? folder : null);
            }
        }
    }

    /// <summary>Draws the save dialog and the last note (call once a frame).</summary>
    public static void Draw()
    {
        Dialog.Draw();
        if (note != null && DateTime.Now < noteUntil)
        {
            ImGui.SetNextWindowPos(ImGui.GetMainViewport().WorkPos + new Vector2(ImGui.GetMainViewport().WorkSize.X / 2, 40), ImGuiCond.Always, new Vector2(0.5f, 0));
            ImGui.SetNextWindowBgAlpha(0.9f);
            using var tip = ImRaii.Tooltip();
            ImGui.TextUnformatted(note);
        }
    }

    private static void Note(string text)
    {
        note = text;
        noteUntil = DateTime.Now.AddSeconds(4);
    }

    // Read off the screen: in a child window too small to show anything, so nothing flickers while it's read.
    private static List<List<string>> Read(Func<List<List<string>>> rows)
    {
        using var child = ImRaii.Child("##tableExportRead", new Vector2(1, 1), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoNav);
        ImGui.SetCursorPos(new Vector2(0, 100000));
        return rows();
    }
}
