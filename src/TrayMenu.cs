using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace CopilotRadial
{
    internal sealed class TrayIcon : IDisposable
    {
        private readonly IAppHost _host;
        private readonly WinForms.NotifyIcon _notify;
        private readonly System.Drawing.Icon _icon;
        private readonly bool _ownsIcon;
        private WinForms.ContextMenuStrip _menu;
        private WinForms.ToolStripMenuItem _autoStartItem;
        private bool _disposed;

        public TrayIcon(IAppHost host)
        {
            _host = host;
            _icon = LoadAppIcon(out _ownsIcon);
            _notify = new WinForms.NotifyIcon();
            _notify.Icon = _icon;
            _notify.Text = Brand.DisplayName + " · 智能体、提示词与发现";
            _notify.Visible = true;
            _notify.MouseUp += OnMouseUp;
            BuildMenu();
            _notify.ContextMenuStrip = _menu;
        }

        private void BuildMenu()
        {
            WinForms.ContextMenuStrip menu = new WinForms.ContextMenuStrip();
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = true;
            menu.Font = System.Drawing.SystemFonts.MenuFont;
            menu.RenderMode = WinForms.ToolStripRenderMode.Professional;
            ApplyMenuTheme(menu);

            WinForms.ToolStripMenuItem ring = Item("打开轮盘");
            ring.Click += delegate { _host.ShowRingPreview(); };
            menu.Items.Add(ring);

            WinForms.ToolStripMenuItem prompts = Item("打开提示词面板");
            prompts.Click += delegate { _host.ShowPromptPalette(); };
            menu.Items.Add(prompts);

            WinForms.ToolStripMenuItem plaza = Item("提示词广场");
            plaza.Click += delegate { _host.ShowPromptPlaza(true); };
            menu.Items.Add(plaza);

            WinForms.ToolStripMenuItem discover = Item("发现工具与技能");
            discover.Click += delegate { _host.ShowDiscover(); };
            menu.Items.Add(discover);

            WinForms.ToolStripMenuItem settings = Item("设置");
            settings.Click += delegate { _host.ShowSettings(); };
            menu.Items.Add(settings);

            WinForms.ToolStripMenuItem scan = Item("重新扫描智能体");
            scan.Click += delegate
            {
                _host.ShowSettings();
                _host.RescanAgents(true);
            };
            menu.Items.Add(scan);

            menu.Items.Add(new WinForms.ToolStripSeparator());

            _autoStartItem = Item("开机启动");
            _autoStartItem.Click += delegate
            {
                bool next = !_host.GetAutoStart();
                _host.SetAutoStart(next);
                _host.ShowToast(next ? "已开启开机启动" : "已关闭开机启动");
            };
            menu.Items.Add(_autoStartItem);

            WinForms.ToolStripMenuItem folder = Item("打开配置目录");
            folder.Click += delegate { _host.OpenConfigFolder(); };
            menu.Items.Add(folder);

            menu.Items.Add(new WinForms.ToolStripSeparator());

            WinForms.ToolStripMenuItem exit = Item("退出 " + Brand.DisplayName);
            exit.Click += delegate { _host.ExitApp(); };
            menu.Items.Add(exit);

            menu.Opening += delegate
            {
                ApplyMenuTheme(menu);
                if (_autoStartItem != null) _autoStartItem.Checked = _host.GetAutoStart();
            };
            _menu = menu;
        }

        private static WinForms.ToolStripMenuItem Item(string text)
        {
            return new WinForms.ToolStripMenuItem(text);
        }

        private static bool SystemUsesDarkMenus()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object value = key == null ? null : key.GetValue("AppsUseLightTheme");
                    if (value is int) return (int)value == 0;
                }
            }
            catch { }
            return false;
        }

        private static void ApplyMenuTheme(WinForms.ContextMenuStrip menu)
        {
            ApplyMenuTheme(menu, SystemUsesDarkMenus());
        }

        private static void ApplyMenuTheme(WinForms.ContextMenuStrip menu, bool dark)
        {
            MenuColors colors = new MenuColors(dark);
            menu.Renderer = new MenuRenderer(colors);
            menu.BackColor = colors.Background;
            menu.ForeColor = colors.Text;
            for (int i = 0; i < menu.Items.Count; i++)
            {
                WinForms.ToolStripItem item = menu.Items[i];
                item.ForeColor = colors.Text;
                item.BackColor = colors.Background;
            }
        }

        private sealed class MenuColors : WinForms.ProfessionalColorTable
        {
            public readonly Color Background;
            public readonly Color Text;
            public readonly Color Hover;
            public readonly Color Border;
            public readonly Color Separator;

            public MenuColors(bool dark)
            {
                if (dark)
                {
                    Background = Color.FromArgb(32, 33, 36);
                    Text = Color.FromArgb(238, 239, 241);
                    Hover = Color.FromArgb(58, 60, 64);
                    Border = Color.FromArgb(64, 66, 70);
                    Separator = Color.FromArgb(62, 64, 68);
                }
                else
                {
                    Background = Color.FromArgb(250, 250, 250);
                    Text = Color.FromArgb(28, 28, 30);
                    Hover = Color.FromArgb(232, 232, 234);
                    Border = Color.FromArgb(206, 206, 208);
                    Separator = Color.FromArgb(220, 220, 222);
                }
            }

            public override Color ToolStripDropDownBackground { get { return Background; } }
            public override Color ImageMarginGradientBegin { get { return Background; } }
            public override Color ImageMarginGradientMiddle { get { return Background; } }
            public override Color ImageMarginGradientEnd { get { return Background; } }
            public override Color MenuItemSelected { get { return Hover; } }
            public override Color MenuItemSelectedGradientBegin { get { return Hover; } }
            public override Color MenuItemSelectedGradientEnd { get { return Hover; } }
            public override Color MenuItemPressedGradientBegin { get { return Hover; } }
            public override Color MenuItemPressedGradientEnd { get { return Hover; } }
            public override Color MenuItemBorder { get { return Hover; } }
            public override Color MenuBorder { get { return Border; } }
            public override Color ToolStripBorder { get { return Border; } }
            public override Color SeparatorDark { get { return Separator; } }
            public override Color SeparatorLight { get { return Separator; } }
            public override Color CheckBackground { get { return Background; } }
            public override Color CheckSelectedBackground { get { return Hover; } }
            public override Color CheckPressedBackground { get { return Hover; } }
        }

        private sealed class MenuRenderer : WinForms.ToolStripProfessionalRenderer
        {
            private readonly MenuColors _colors;

            public MenuRenderer(MenuColors colors)
                : base(colors)
            {
                _colors = colors;
                RoundedEdges = false;
            }

            protected override void OnRenderItemCheck(WinForms.ToolStripItemImageRenderEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = e.ImageRectangle;
                int x = r.IsEmpty ? 7 : r.Left + (r.Width - 13) / 2;
                int y = r.IsEmpty ? (e.Item.Bounds.Height - 12) / 2 : r.Top + (r.Height - 12) / 2;
                using (Pen pen = new Pen(_colors.Text, 1.8f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, new Point[]
                    {
                        new Point(x + 2, y + 6),
                        new Point(x + 5, y + 9),
                        new Point(x + 11, y + 2)
                    });
                }
            }
        }

        private void OnMouseUp(object sender, WinForms.MouseEventArgs e)
        {
            if (_disposed) return;
            try
            {
                if (e.Button == WinForms.MouseButtons.Left)
                {
                    if (_menu != null) _menu.Close();
                    _host.ShowSettings();
                }
                // Right-click is handled by NotifyIcon's ContextMenuStrip.
            }
            catch (Exception ex)
            {
                Log.Error("托盘点击处理失败", ex);
            }
        }

        public void ShowBalloon(string title, string text, WinForms.ToolTipIcon icon, int ms)
        {
            if (_disposed) return;
            try
            {
                _notify.BalloonTipTitle = title ?? "";
                _notify.BalloonTipText = text ?? "";
                _notify.BalloonTipIcon = icon;
                _notify.ShowBalloonTip(Math.Max(1000, ms));
            }
            catch (Exception ex)
            {
                Log.Warn("托盘通知失败: " + ex.Message);
            }
        }

        private static System.Drawing.Icon LoadAppIcon(out bool owns)
        {
            owns = false;
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                {
                    if (s != null)
                    {
                        System.Drawing.Icon ic = new System.Drawing.Icon(s);
                        owns = true;
                        return ic;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("加载托盘图标失败: " + ex.Message);
            }
            try
            {
                string path = Path.Combine(AppPaths.AssetsDir, "app.ico");
                if (File.Exists(path)) return new System.Drawing.Icon(path);
            }
            catch { }
            return System.Drawing.SystemIcons.Application;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                _notify.Visible = false;
                _notify.MouseUp -= OnMouseUp;
                _notify.ContextMenuStrip = null;
                _notify.Dispose();
            }
            catch { }
            if (_menu != null)
            {
                try { _menu.Dispose(); } catch { }
                _menu = null;
            }
            if (_ownsIcon && _icon != null)
            {
                try { _icon.Dispose(); } catch { }
            }
        }
    }
}
