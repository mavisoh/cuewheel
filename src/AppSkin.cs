using System;
using System.Windows.Media;

namespace CopilotRadial
{
    /// <summary>
    /// The product chrome shared by the console, discovery, prompt search and
    /// dialogs. The wheel keeps its own theme palette; these surfaces use a
    /// quieter ink/porcelain system so the console feels like one application.
    /// </summary>
    internal static class AppSkin
    {
        public static bool IsConsole(Palette p)
        {
            return p != null && p.Id != null && p.Id.EndsWith(".app", StringComparison.Ordinal);
        }

        public static Palette Console(Palette source)
        {
            if (source == null) return null;
            if (IsConsole(source)) return source;

            bool dark = source.IsDark;
            Palette p = new Palette();
            p.Id = source.Id + ".app";
            p.Name = source.Name;
            p.Note = source.Note;
            p.SortOrder = source.SortOrder;
            p.IsDark = dark;

            if (dark)
            {
                p.WindowTop = Palette.Hex("111114");
                p.WindowBottom = Palette.Hex("0C0C0F");
                p.WindowGlowA = Palette.Hex("A5A0FF");
                p.WindowGlowB = Palette.Hex("67E8F9");
                p.SidebarTint = Palette.Hex("D9141418");
                p.Surface = Palette.Hex("18FFFFFF");
                p.SurfaceHover = Palette.Hex("24FFFFFF");
                p.SurfaceStrong = Palette.Hex("30FFFFFF");
                p.Divider = Palette.Hex("1FFFFFFF");

                p.CardTop = Palette.Hex("1A1A1F");
                p.CardBottom = Palette.Hex("16161A");
                p.CardHoverTop = Palette.Hex("222228");
                p.CardHoverBottom = Palette.Hex("1D1D23");
                p.CardBorder = Palette.Hex("2A2A32");
                p.CardBorderHover = Palette.Hex("3A3A44");

                p.TextPrimary = Palette.Hex("F4F4F6");
                p.TextSecondary = Palette.Hex("A6A6B2");
                p.TextTertiary = Palette.Hex("777783");
                p.TextOnAccent = Palette.Hex("111114");
                p.Accent = Palette.Hex("A5A0FF");
                p.Accent2 = Palette.Hex("67E8F9");
                p.AccentSoft = Palette.Hex("24243A");
                p.Success = Palette.Hex("4ADE80");
                p.Warning = Palette.Hex("FBBF24");
                p.Danger = Palette.Hex("F87171");
                p.HintBg = Palette.Hex("222228");
                p.HintText = Palette.Hex("F4F4F6");
                p.BadgeBg = Palette.Hex("22FFFFFF");
                p.Shadow = Palette.Hex("66000000");
                p.Glow = Palette.Hex("33A5A0FF");
            }
            else
            {
                p.WindowTop = Palette.Hex("F8F8FA");
                p.WindowBottom = Palette.Hex("F2F2F5");
                p.WindowGlowA = Palette.Hex("DCD8FF");
                p.WindowGlowB = Palette.Hex("D9F2FA");
                p.SidebarTint = Palette.Hex("EAF4F4F6");
                p.Surface = Palette.Hex("B8FFFFFF");
                p.SurfaceHover = Palette.Hex("EAF0F0F4");
                p.SurfaceStrong = Palette.Hex("F0E9E9EF");
                p.Divider = Palette.Hex("E7E7EC");

                p.CardTop = Palette.Hex("FFFFFF");
                p.CardBottom = Palette.Hex("FCFCFD");
                p.CardHoverTop = Palette.Hex("FFFFFF");
                p.CardHoverBottom = Palette.Hex("F7F7F9");
                p.CardBorder = Palette.Hex("E4E4EA");
                p.CardBorderHover = Palette.Hex("D5D5DF");

                p.TextPrimary = Palette.Hex("17171A");
                p.TextSecondary = Palette.Hex("5E5E6A");
                p.TextTertiary = Palette.Hex("8A8A96");
                p.TextOnAccent = Palette.Hex("FFFFFF");
                p.Accent = Palette.Hex("5B5BD6");
                p.Accent2 = Palette.Hex("0E7490");
                p.AccentSoft = Palette.Hex("EEEEFB");
                p.Success = Palette.Hex("15803D");
                p.Warning = Palette.Hex("B45309");
                p.Danger = Palette.Hex("DC2626");
                p.HintBg = Palette.Hex("F0F0F4");
                p.HintText = Palette.Hex("3A3A44");
                p.BadgeBg = Palette.Hex("F1F1F5");
                p.Shadow = Palette.Hex("24000000");
                p.Glow = Palette.Hex("1F5B5BD6");
            }

            // The console does not render the wheel glass, but keeping the
            // remaining fields valid avoids surprises if a shared helper reads
            // them (for example a theme preview card).
            p.RingTextPrimary = source.RingTextPrimary;
            p.RingTextSecondary = source.RingTextSecondary;
            p.RingTextInkPrimary = source.RingTextInkPrimary;
            p.RingTextInkSecondary = source.RingTextInkSecondary;
            p.RingTintTop = source.RingTintTop;
            p.RingTintBottom = source.RingTintBottom;
            p.RingEdge = source.RingEdge;
            p.RingEdgeSoft = source.RingEdgeSoft;
            p.HubTintTop = source.HubTintTop;
            p.HubTintBottom = source.HubTintBottom;
            p.Noise = source.Noise;
            p.BlurBrightness = source.BlurBrightness;
            p.BlurSaturation = source.BlurSaturation;
            p.HeavyGlass = source.HeavyGlass;
            p.LiquidGlass = source.LiquidGlass;
            p.GlassKind = source.GlassKind;
            return p;
        }

        public static Color Ink(Palette p)
        {
            return p == null ? Colors.Black : p.TextPrimary;
        }

        public static Color OnInk(Palette p)
        {
            if (p == null) return Colors.White;
            return p.IsDark ? p.WindowBottom : Colors.White;
        }

        public static Color InkHover(Palette p)
        {
            if (p == null) return Colors.Gray;
            return p.IsDark
                ? Palette.Mix(p.TextPrimary, Colors.Black, 0.08)
                : Palette.Mix(p.TextPrimary, Colors.White, 0.12);
        }

        public static Color InkPressed(Palette p)
        {
            if (p == null) return Colors.Black;
            return p.IsDark
                ? Palette.Mix(p.TextPrimary, Colors.Black, 0.16)
                : Palette.Mix(p.TextPrimary, Colors.Black, 0.12);
        }
    }
}
