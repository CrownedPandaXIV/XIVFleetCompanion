using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace XIVFleetCompanion
{
    // The looks' colours in the window (ImGui); the colours themselves are in ThemeLooks.cs.
    public static partial class Theme
    {
        /// <summary>The window's own colors for a look (none for Dalamud's), from its tokens: worked out once per look
        /// (they're pushed every frame). Read only.</summary>
        public static (ImGuiCol Col, Vector4 Color)[] Colors(ThemeChoice theme) => colorsMade.GetOrAdd(theme, MakeColors);
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<ThemeChoice, (ImGuiCol Col, Vector4 Color)[]> colorsMade = new();

        private static (ImGuiCol Col, Vector4 Color)[] MakeColors(ThemeChoice theme)
        {
            if (Info(theme).Tokens is not { } t) return System.Array.Empty<(ImGuiCol, Vector4)>();
            Vector4 C(string hex, float alpha = 1f) => Hex(hex, alpha);
            return new[]
            {
                (ImGuiCol.WindowBg, C(t.Bg, 0.97f)), (ImGuiCol.ChildBg, C(t.Bg, 0f)), (ImGuiCol.PopupBg, C(t.Modal, 0.98f)),
                (ImGuiCol.Separator, C(t.Border)),
                (ImGuiCol.Text, C(t.Text)), (ImGuiCol.TextDisabled, C(t.Dim)), (ImGuiCol.TextSelectedBg, C(t.Accent, 0.35f)),
                (ImGuiCol.TitleBg, C(t.Sidebar)), (ImGuiCol.TitleBgActive, C(t.Panel)), (ImGuiCol.TitleBgCollapsed, C(t.Sidebar)),
                (ImGuiCol.FrameBg, C(t.Panel)), (ImGuiCol.FrameBgHovered, C(t.Hover)), (ImGuiCol.FrameBgActive, C(t.Border)),
                (ImGuiCol.Button, C(t.Hover)), (ImGuiCol.ButtonHovered, C(t.HoverStrong)), (ImGuiCol.ButtonActive, C(t.Accent, 0.6f)),
                (ImGuiCol.Header, C(t.Accent, t.HeaderAlpha)), (ImGuiCol.HeaderHovered, C(t.Accent, t.HeaderAlpha >= 1 ? 0.55f : t.HeaderAlpha * 0.65f)),
                (ImGuiCol.HeaderActive, C(t.HeaderAlpha >= 1 ? t.AccentStrong : t.Accent, t.HeaderAlpha >= 1 ? 1f : 0.4f)),
                (ImGuiCol.CheckMark, C(t.Check)), (ImGuiCol.SliderGrab, C(t.Accent)), (ImGuiCol.SliderGrabActive, C(t.AccentStrong)),
                (ImGuiCol.Tab, C(t.Hover)), (ImGuiCol.TabHovered, C(t.Accent, 0.5f)),
                // The tab that's open in the accent, as the app's (not Dalamud's red).
                (ImGuiCol.TabActive, C(t.Accent, 0.45f)), (ImGuiCol.TabUnfocused, C(t.Hover)), (ImGuiCol.TabUnfocusedActive, C(t.Accent, 0.45f)),
                (ImGuiCol.Border, C(t.BorderStrong)),
                (ImGuiCol.TableHeaderBg, C(t.Panel)), (ImGuiCol.TableBorderStrong, C(t.Border)), (ImGuiCol.TableBorderLight, C(t.Hover)),
                (ImGuiCol.TableRowBg, C(t.Bg, 0f)), (ImGuiCol.TableRowBgAlt, C(t.RowAlt, t.RowAltAlpha)),
                (ImGuiCol.ScrollbarBg, C(t.Sidebar, 0.6f)), (ImGuiCol.ScrollbarGrab, C(t.Border)), (ImGuiCol.ScrollbarGrabHovered, C(t.BorderStrong)),
                (ImGuiCol.ResizeGrip, C(t.Accent, 0.2f)), (ImGuiCol.ResizeGripHovered, C(t.Accent, 0.5f)),
                (ImGuiCol.PlotLines, C(t.Accent)), (ImGuiCol.PlotHistogram, C(t.Accent)),
            };
        }

        /// <summary>Pushes a look's colors (before the window is drawn); disposing it pops them all.</summary>
        public static IDisposable? Push(ThemeChoice theme)
        {
            var colors = Colors(theme);
            if (colors.Length == 0) return null;
            var pushed = ImRaii.PushColor(colors[0].Item1, colors[0].Item2);
            foreach (var (col, color) in colors.Skip(1)) pushed.Push(col, color);
            return pushed;
        }
    }
}
