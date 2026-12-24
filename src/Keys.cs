using System;
using System.Collections.Generic;
using System.Text;

namespace CopilotRadial
{
    internal static class Keys
    {
        private static readonly Dictionary<int, string> Names = BuildNames();

        private static Dictionary<int, string> BuildNames()
        {
            Dictionary<int, string> d = new Dictionary<int, string>();
            d[0x08] = "Backspace";
            d[0x09] = "Tab";
            d[0x0C] = "Clear";
            d[0x0D] = "Enter";
            d[0x13] = "Pause";
            d[0x14] = "Caps Lock";
            d[0x1B] = "Esc";
            d[0x20] = "Space";
            d[0x21] = "Page Up";
            d[0x22] = "Page Down";
            d[0x23] = "End";
            d[0x24] = "Home";
            d[0x25] = "←";
            d[0x26] = "↑";
            d[0x27] = "→";
            d[0x28] = "↓";
            d[0x2C] = "Print Screen";
            d[0x2D] = "Insert";
            d[0x2E] = "Delete";
            d[0x5B] = "Win";
            d[0x5C] = "Win";
            d[0x5D] = "Menu";
            d[0x6A] = "Num *";
            d[0x6B] = "Num +";
            d[0x6D] = "Num -";
            d[0x6E] = "Num .";
            d[0x6F] = "Num /";
            d[0x90] = "Num Lock";
            d[0x91] = "Scroll Lock";
            d[0xA0] = "Shift";
            d[0xA1] = "Shift";
            d[0xA2] = "Ctrl";
            d[0xA3] = "右 Ctrl";
            d[0xA4] = "Alt";
            d[0xA5] = "右 Alt";
            d[0xBA] = ";";
            d[0xBB] = "=";
            d[0xBC] = ",";
            d[0xBD] = "-";
            d[0xBE] = ".";
            d[0xBF] = "/";
            d[0xC0] = "`";
            d[0xDB] = "[";
            d[0xDC] = "\\";
            d[0xDD] = "]";
            d[0xDE] = "'";
            for (int i = 0; i < 24; i++) d[0x70 + i] = "F" + (i + 1);
            for (int i = 0; i < 10; i++) d[0x60 + i] = "Num " + i;
            return d;
        }

        public static bool IsModifier(int vk)
        {
            return vk == Nat.VK_SHIFT || vk == Nat.VK_LSHIFT || vk == Nat.VK_RSHIFT
                || vk == Nat.VK_CONTROL || vk == Nat.VK_LCONTROL || vk == Nat.VK_RCONTROL
                || vk == Nat.VK_MENU || vk == Nat.VK_LMENU || vk == Nat.VK_RMENU
                || vk == Nat.VK_LWIN || vk == Nat.VK_RWIN;
        }

        public static string Name(int vk)
        {
            if (vk <= 0) return "未设置";
            string n;
            if (Names.TryGetValue(vk, out n)) return n;
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
            try
            {
                uint scan = Nat.MapVirtualKey((uint)vk, 0);
                int lParam = (int)(scan << 16);
                if (IsExtended(vk)) lParam |= 1 << 24;
                StringBuilder sb = new StringBuilder(64);
                int got = Nat.GetKeyNameText(lParam, sb, sb.Capacity);
                if (got > 0 && sb.Length > 0) return sb.ToString();
            }
            catch
            {
            }
            return "VK 0x" + vk.ToString("X2");
        }

        private static bool IsExtended(int vk)
        {
            return vk == 0x21 || vk == 0x22 || vk == 0x23 || vk == 0x24 || vk == 0x25 || vk == 0x26
                || vk == 0x27 || vk == 0x28 || vk == 0x2D || vk == 0x2E || vk == 0x90 || vk == 0x2C
                || vk == Nat.VK_RCONTROL || vk == Nat.VK_RMENU || vk == 0x6F;
        }

        public static string DescribeChord(int vk, bool ctrl, bool alt, bool shift, bool win)
        {
            if (vk <= 0) return "未设置";
            List<string> parts = new List<string>();
            if (win) parts.Add("Win");
            if (ctrl) parts.Add("Ctrl");
            if (alt) parts.Add("Alt");
            if (shift) parts.Add("Shift");
            parts.Add(Name(vk));
            return string.Join(" + ", parts.ToArray());
        }

        public static List<string> ChordParts(int vk, bool ctrl, bool alt, bool shift, bool win)
        {
            List<string> parts = new List<string>();
            if (win) parts.Add("Win");
            if (ctrl) parts.Add("Ctrl");
            if (alt) parts.Add("Alt");
            if (shift) parts.Add("Shift");
            if (vk > 0) parts.Add(Name(vk));
            return parts;
        }
    }
}
