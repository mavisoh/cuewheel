using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CopilotRadial
{
    /// <summary>
    /// The discovery surface: a curated, offline leaderboard of MCP servers,
    /// agent skills and CLI tools. It deliberately only shows GitHub metadata
    /// and opens the repository externally; nothing is installed or executed
    /// from here.
    /// </summary>
    internal sealed class DiscoveryWindow : Window
    {
        private readonly AppConfig _config;
        private readonly DiscoveryCatalog _catalog;
        private readonly Palette _p;

        private string _view = "featured";
        private string _sort = "stars";
        private string _query = "";
        private string _selectedId;
        private DiscoveryItem _selected;
        private List<DiscoveryRow> _rows = new List<DiscoveryRow>();
        private bool _loadingList;
        private bool _disposed;

        private Grid _root;
        private StackPanel _navStack;
        private StackPanel _sceneStack;
        private StackPanel _sortRow;
        private TextField _search;
        private ListBox _list;
        private StackPanel _emptyState;
        private TextBlock _emptyTitle;
        private TextBlock _emptyHint;
        private TextBlock _subtitle;
        private TextBlock _resultInfo;
        private TextBlock _footerInfo;
        private TextBlock _statusText;
        private TextBlock _noteDate;
        private Border _refreshButton;
        private TextBlock _refreshText;
        private TextBlock _refreshHint;
        private Border _refreshLine;
        private ScaleTransform _refreshLineScale;
        private Border _refreshFill;
        private ScaleTransform _refreshFillScale;
        private bool _refreshing;
        private Grid _previewHost;
        private Grid _previewContent;
        private FrameworkElement _previewEmpty;
        private TextBlock _previewTitle;
        private TextBlock _previewStars;
        private WrapPanel _previewMeta;
        private TextBlock _previewUrl;
        private TextBlock _previewBody;
        private StackPanel _previewInfo;
        private WrapPanel _previewActions;
        private ScrollViewer _previewScroll;
        private Border _titleBar;
        private HwndSource _hwndSource;
        private DispatcherTimer _searchTimer;
        private DispatcherTimer _statusTimer;

        public DiscoveryWindow(AppConfig config)
        {
            _config = config;
            _catalog = DiscoveryCatalog.Instance;
            _p = AppSkin.Console(Palette.Get(config.Appearance.Theme));

            Title = Brand.DiscoverTitle;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;
            Background = Ui.Lin(_p.WindowTop, _p.WindowBottom, 90);
            ResizeMode = ResizeMode.CanResize;
            MinWidth = 1080;
            MinHeight = 640;
            ShowInTaskbar = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = Ui.FontUi;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            double targetDpi;
            Rect work = Ui.WorkAreaAtCursor(out targetDpi);
            double w = Math.Min(1440, Math.Max(900, work.Width * 0.78));
            double h = Math.Min(940, Math.Max(560, work.Height * 0.82));
            if (w > work.Width - 48) w = Math.Max(640, work.Width - 48);
            if (h > work.Height - 48) h = Math.Max(480, work.Height - 48);
            w = Math.Max(1080, w);
            h = Math.Max(640, h);
            double leftDip = work.Left + Math.Max(0, (work.Width - w) / 2);
            double topDip = work.Top + Math.Max(0, (work.Height - h) / 2);
            Width = w;
            Height = h;
            Left = leftDip * targetDpi;
            Top = topDip * targetDpi;

            SourceInitialized += OnSourceInitialized;
            Closed += OnClosed;
            PreviewKeyDown += OnWindowKeyDown;
            BuildAll();
            ReloadAll();
        }

        public void ShowAndActivate()
        {
            Show();
            try { Nat.ForceForeground(new WindowInteropHelper(this).Handle); }
            catch { }
            Activate();
            if (_list != null && _rows.Count > 0) _list.Focus();
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                int style = Nat.GetWindowLongPtr(hwnd, Nat.GWL_STYLE).ToInt32();
                style |= Nat.WS_MINIMIZEBOX | Nat.WS_SYSMENU | Nat.WS_CAPTION | Nat.WS_THICKFRAME;
                style &= ~Nat.WS_MAXIMIZEBOX;
                Nat.SetWindowLongPtr(hwnd, Nat.GWL_STYLE, new IntPtr(style));
                Nat.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                    Nat.SWP_FRAMECHANGED | Nat.SWP_NOMOVE | Nat.SWP_NOSIZE |
                    Nat.SWP_NOZORDER | Nat.SWP_NOACTIVATE);
                int pref = Nat.DWMWCP_ROUND;
                Nat.DwmSetWindowAttribute(hwnd, Nat.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
                int dark = _p.IsDark ? 1 : 0;
                Nat.DwmSetWindowAttribute(hwnd, Nat.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                _hwndSource = HwndSource.FromHwnd(hwnd);
                if (_hwndSource != null) _hwndSource.AddHook(WndProc);
            }
            catch { }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (WindowEdge.IsMaximizeCommand(msg, wParam))
            {
                handled = true;
                return IntPtr.Zero;
            }
            if (msg == Nat.WM_NCCALCSIZE && wParam != IntPtr.Zero)
            {
                handled = true;
                return IntPtr.Zero;
            }
            if (msg == Nat.WM_NCHITTEST)
            {
                handled = true;
                return WindowEdge.HitTest(this, lParam, 6);
            }
            return IntPtr.Zero;
        }

        private void OnClosed(object sender, EventArgs e)
        {
            _disposed = true;
            if (_hwndSource != null)
            {
                try { _hwndSource.RemoveHook(WndProc); } catch { }
                _hwndSource = null;
            }
            if (_searchTimer != null) { _searchTimer.Stop(); _searchTimer = null; }
            if (_statusTimer != null) { _statusTimer.Stop(); _statusTimer = null; }
        }

        // ------------------------------------------------------------------
        // Layout
        // ------------------------------------------------------------------

        private void BuildAll()
        {
            _root = new Grid();
            _root.Opacity = 0;
            _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _root.Children.Add(BuildTitleBar());

            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(232) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(body, 1);
            body.Children.Add(BuildSidebar());

            Border main = new Border();
            main.Background = new SolidColorBrush(_p.SidebarTint);
            Grid.SetColumn(main, 1);
            main.Child = BuildMain();
            body.Children.Add(main);
            _root.Children.Add(body);
            Content = _root;
            if (_config.Appearance.ReduceMotion) _root.Opacity = 1;
            else Ui.FadeIn(_root, 190, 1);
        }

        private FrameworkElement BuildTitleBar()
        {
            _titleBar = new Border();
            _titleBar.Height = 56;
            _titleBar.Background = new SolidColorBrush(Color.FromArgb(
                _p.IsDark ? (byte)24 : (byte)18,
                _p.TextPrimary.R, _p.TextPrimary.G, _p.TextPrimary.B));
            _titleBar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch { }
                }
            };

            Grid g = new Grid();
            g.Margin = new Thickness(18, 0, 10, 0);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel brand = new StackPanel();
            brand.Orientation = Orientation.Horizontal;
            brand.VerticalAlignment = VerticalAlignment.Center;
            brand.Children.Add(Ui.AppLogoElement(25));
            TextBlock name = Ui.Text(Brand.DisplayName, 13.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            name.VerticalAlignment = VerticalAlignment.Center;
            name.Margin = new Thickness(9, 0, 0, 0);
            brand.Children.Add(name);
            Border pill = new Border();
            pill.Background = new SolidColorBrush(Ui.Alpha(_p.Accent, _p.IsDark ? (byte)32 : (byte)22));
            pill.CornerRadius = new CornerRadius(6);
            pill.Padding = new Thickness(7, 2, 7, 3);
            pill.Margin = new Thickness(9, 0, 0, 0);
            pill.VerticalAlignment = VerticalAlignment.Center;
            pill.Child = Ui.Text("发现", 11, _p.Accent, FontWeights.SemiBold, Ui.FontUi);
            brand.Children.Add(pill);
            g.Children.Add(brand);

            StackPanel controls = new StackPanel();
            controls.Orientation = Orientation.Horizontal;
            controls.VerticalAlignment = VerticalAlignment.Center;
            controls.Children.Add(WindowButton(0xE921, "最小化", false, delegate { WindowState = WindowState.Minimized; }));
            controls.Children.Add(WindowButton(0xE8BB, "关闭", true, delegate { Close(); }));
            Grid.SetColumn(controls, 2);
            g.Children.Add(controls);

            _titleBar.Child = g;
            return _titleBar;
        }

        private Border WindowButton(int glyphCode, string tooltip, bool closeStyle, Action click)
        {
            Border b = new Border();
            b.Width = 32;
            b.Height = 30;
            b.CornerRadius = new CornerRadius(8);
            b.Background = new SolidColorBrush(Colors.Transparent);
            b.Cursor = Cursors.Hand;
            b.ToolTip = tooltip;
            b.Margin = new Thickness(2, 0, 0, 0);
            TextBlock t = Ui.Text(((char)glyphCode).ToString(), 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontIcon);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
            SolidColorBrush bg = (SolidColorBrush)b.Background;
            SolidColorBrush fg = (SolidColorBrush)t.Foreground;
            b.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
            b.MouseEnter += delegate
            {
                Ui.AnimateColor(bg, closeStyle ? Color.FromArgb(225, 226, 64, 57) : _p.SurfaceHover, 110);
                Ui.AnimateColor(fg, closeStyle ? Colors.White : _p.TextPrimary, 110);
            };
            b.MouseLeave += delegate
            {
                Ui.AnimateColor(bg, Colors.Transparent, 150);
                Ui.AnimateColor(fg, _p.TextSecondary, 150);
            };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (click != null) click();
            };
            return b;
        }

        private FrameworkElement BuildSidebar()
        {
            Border side = new Border();
            side.Background = new SolidColorBrush(_p.SidebarTint);
            side.BorderBrush = new SolidColorBrush(_p.Divider);
            side.BorderThickness = new Thickness(0, 0, 1, 0);
            side.Padding = new Thickness(13, 15, 13, 13);

            ScrollViewer scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;

            StackPanel host = new StackPanel();
            host.Children.Add(SectionLabel("内容"));

            _navStack = new StackPanel();
            host.Children.Add(_navStack);

            host.Children.Add(SectionLabel("场景"));
            _sceneStack = new StackPanel();
            host.Children.Add(_sceneStack);

            Border note = new Border();
            note.Background = new SolidColorBrush(_p.CardTop);
            note.BorderBrush = new SolidColorBrush(_p.CardBorder);
            note.BorderThickness = new Thickness(1);
            note.CornerRadius = new CornerRadius(12);
            note.Padding = new Thickness(13, 12, 13, 12);
            note.Margin = new Thickness(2, 14, 2, 0);
            StackPanel noteContent = new StackPanel();
            TextBlock noteTitle = Ui.Text("本地榜单", 12, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi);
            noteContent.Children.Add(noteTitle);
            _noteDate = Ui.Text("更新于 " + _catalog.GeneratedDateText, 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _noteDate.Margin = new Thickness(0, 5, 0, 0);
            noteContent.Children.Add(_noteDate);
            TextBlock noteSource = Ui.Text("GitHub 主题 + 精选仓库\nStar 为最近同步值\n仅展示，不安装", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            noteSource.Margin = new Thickness(0, 6, 0, 0);
            noteSource.LineHeight = 17;
            noteSource.TextWrapping = TextWrapping.Wrap;
            noteContent.Children.Add(noteSource);

            _refreshButton = new Border();
            _refreshButton.Height = 36;
            _refreshButton.CornerRadius = new CornerRadius(9);
            _refreshButton.Padding = new Thickness(12, 0, 12, 0);
            _refreshButton.Margin = new Thickness(0, 12, 0, 0);
            _refreshButton.BorderThickness = new Thickness(1);
            _refreshButton.BorderBrush = new SolidColorBrush(Colors.Transparent);
            SolidColorBrush refreshBg = new SolidColorBrush(AppSkin.Ink(_p));
            _refreshButton.Background = refreshBg;
            _refreshButton.Cursor = Cursors.Hand;
            _refreshButton.ToolTip = "从 GitHub 更新本地榜单，不需要重新构建";
            Grid refreshRow = new Grid();
            refreshRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            refreshRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock refreshIcon = Ui.Text(((char)0xE72C).ToString(), 12, AppSkin.OnInk(_p), FontWeights.Normal, Ui.FontIcon);
            refreshIcon.VerticalAlignment = VerticalAlignment.Center;
            refreshRow.Children.Add(refreshIcon);
            _refreshText = Ui.Text("刷新同步", 12.5, AppSkin.OnInk(_p), FontWeights.Medium, Ui.FontUi);
            _refreshText.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_refreshText, 1);
            refreshRow.Children.Add(_refreshText);

            Grid refreshHost = new Grid();
            _refreshFill = new Border();
            _refreshFill.CornerRadius = new CornerRadius(8);
            _refreshFill.Background = new SolidColorBrush(Ui.Alpha(AppSkin.OnInk(_p), 30));
            _refreshFill.HorizontalAlignment = HorizontalAlignment.Stretch;
            _refreshFill.VerticalAlignment = VerticalAlignment.Stretch;
            _refreshFill.Visibility = Visibility.Collapsed;
            _refreshFillScale = new ScaleTransform(0, 1);
            _refreshFill.RenderTransform = _refreshFillScale;
            _refreshFill.RenderTransformOrigin = new Point(0, 0.5);
            refreshHost.Children.Add(_refreshFill);
            refreshHost.Children.Add(refreshRow);
            _refreshLine = new Border();
            _refreshLine.Height = 2;
            _refreshLine.CornerRadius = new CornerRadius(1);
            _refreshLine.Margin = new Thickness(0, 0, 0, 3);
            _refreshLine.Background = new SolidColorBrush(Ui.Alpha(AppSkin.OnInk(_p), 120));
            _refreshLine.HorizontalAlignment = HorizontalAlignment.Stretch;
            _refreshLine.VerticalAlignment = VerticalAlignment.Bottom;
            _refreshLine.Visibility = Visibility.Collapsed;
            _refreshLineScale = new ScaleTransform(0, 1);
            _refreshLine.RenderTransform = _refreshLineScale;
            _refreshLine.RenderTransformOrigin = new Point(0, 0.5);
            refreshHost.Children.Add(_refreshLine);
            _refreshButton.Child = refreshHost;
            _refreshButton.MouseEnter += delegate { if (!_refreshing) Ui.AnimateColor(refreshBg, AppSkin.InkHover(_p), 110); };
            _refreshButton.MouseLeave += delegate { if (!_refreshing) Ui.AnimateColor(refreshBg, AppSkin.Ink(_p), 150); };
            _refreshButton.MouseLeftButtonUp += delegate
            {
                if (_refreshing) return;
                BeginRefresh();
            };
            noteContent.Children.Add(_refreshButton);

            _refreshHint = Ui.Text("从 GitHub 更新本地快照", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _refreshHint.Margin = new Thickness(0, 7, 0, 0);
            _refreshHint.LineHeight = 16;
            _refreshHint.TextWrapping = TextWrapping.Wrap;
            noteContent.Children.Add(_refreshHint);
            note.Child = noteContent;

            // Pin the local-snapshot card to the bottom of the sidebar. The
            // content/scene list above it scrolls when the window is short;
            // otherwise resizing down would clip the refresh button itself.
            scroll.Content = host;
            Grid sideGrid = new Grid();
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sideGrid.Children.Add(scroll);
            Grid.SetRow(note, 1);
            sideGrid.Children.Add(note);
            side.Child = sideGrid;
            return side;
        }

        private TextBlock SectionLabel(string text)
        {
            TextBlock t = Ui.Text(text, 11.5, _p.TextSecondary, FontWeights.SemiBold, Ui.FontUi);
            t.Margin = new Thickness(9, 16, 0, 8);
            return t;
        }

        private void RefreshNav()
        {
            if (_navStack == null) return;
            _navStack.Children.Clear();
            _sceneStack.Children.Clear();

            AddNavRow(_navStack, "featured", "精选推荐", _catalog.Count("featured"));
            AddNavRow(_navStack, "mcp", "MCP Servers", _catalog.Count("mcp"));
            AddNavRow(_navStack, "skill", "Skills", _catalog.Count("skill"));
            AddNavRow(_navStack, "tool", "Agent / CLI", _catalog.Count("tool"));

            AddNavRow(_sceneStack, "research", "科研", _catalog.Count("research"));
            AddNavRow(_sceneStack, "coding", "编程", _catalog.Count("coding"));
            AddNavRow(_sceneStack, "browser", "浏览器", _catalog.Count("browser"));
            AddNavRow(_sceneStack, "data", "数据", _catalog.Count("data"));
            AddNavRow(_sceneStack, "office", "办公", _catalog.Count("office"));
        }

        private void AddNavRow(StackPanel host, string view, string label, int count)
        {
            bool selected = string.Equals(_view, view, StringComparison.OrdinalIgnoreCase);
            Border row = new Border();
            row.Height = 38;
            row.CornerRadius = new CornerRadius(9);
            row.Padding = new Thickness(10, 0, 9, 0);
            row.Margin = new Thickness(0, 1, 0, 1);
            row.Cursor = Cursors.Hand;
            SolidColorBrush bg = new SolidColorBrush(selected ? _p.AccentSoft : Colors.Transparent);
            row.Background = bg;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border bar = new Border();
            bar.Width = 3;
            bar.Height = 15;
            bar.CornerRadius = new CornerRadius(1.5);
            bar.HorizontalAlignment = HorizontalAlignment.Left;
            bar.VerticalAlignment = VerticalAlignment.Center;
            bar.Background = new SolidColorBrush(selected ? _p.Accent : Colors.Transparent);
            g.Children.Add(bar);

            TextBlock text = Ui.Text(label, 13, selected ? _p.TextPrimary : _p.TextSecondary,
                selected ? FontWeights.Medium : FontWeights.Normal, Ui.FontUi);
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(7, 0, 0, 0);
            Grid.SetColumn(text, 1);
            g.Children.Add(text);

            TextBlock number = Ui.Text(count.ToString(), 11, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            number.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(number, 2);
            g.Children.Add(number);

            row.Child = g;
            if (!selected)
            {
                row.MouseEnter += delegate { Ui.AnimateColor(bg, _p.SurfaceHover, 120); };
                row.MouseLeave += delegate { Ui.AnimateColor(bg, Colors.Transparent, 160); };
            }
            row.MouseLeftButtonUp += delegate { ActivateView(view); };
            host.Children.Add(row);
        }

        private void ActivateView(string view)
        {
            if (string.Equals(_view, view, StringComparison.OrdinalIgnoreCase)) return;
            _view = view;
            _selectedId = null;
            _selected = null;
            RefreshNav();
            RefreshHeader();
            RefreshList();
            if (_list != null && _rows.Count > 0) _list.Focus();
        }

        private FrameworkElement BuildMain()
        {
            Grid main = new Grid();
            main.Margin = new Thickness(26, 20, 26, 14);
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            main.Children.Add(BuildHeader());

            FrameworkElement filters = BuildFilters();
            Grid.SetRow(filters, 1);
            main.Children.Add(filters);

            Grid content = new Grid();
            content.Margin = new Thickness(0, 10, 0, 0);
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
            content.Children.Add(BuildListCard());

            Border previewCard = Card(null, 0, 14);
            Grid.SetColumn(previewCard, 2);
            previewCard.Child = BuildPreview();
            content.Children.Add(previewCard);
            Grid.SetRow(content, 2);
            main.Children.Add(content);

            Grid footer = new Grid();
            footer.Margin = new Thickness(2, 9, 2, 0);
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _footerInfo = Ui.Text("", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _footerInfo.VerticalAlignment = VerticalAlignment.Center;
            footer.Children.Add(_footerInfo);
            _statusText = Ui.Text("", 11.5, _p.Success, FontWeights.Medium, Ui.FontUi);
            _statusText.VerticalAlignment = VerticalAlignment.Center;
            _statusText.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(_statusText, 1);
            footer.Children.Add(_statusText);
            Grid.SetRow(footer, 3);
            main.Children.Add(footer);
            return main;
        }

        private FrameworkElement BuildHeader()
        {
            Grid header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });

            StackPanel titles = new StackPanel();
            TextBlock title = Ui.Text("发现", 27, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            titles.Children.Add(title);
            _subtitle = Ui.Text("", 13, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _subtitle.Margin = new Thickness(0, 6, 0, 0);
            _subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
            titles.Children.Add(_subtitle);
            header.Children.Add(titles);

            _search = new TextField(_p, "搜索名称、简介、标签或场景", "", false);
            _search.Root.Height = 38;
            _search.Root.VerticalAlignment = VerticalAlignment.Center;
            _search.Root.Margin = new Thickness(14, 0, 0, 0);
            _search.Box.TextChanged += delegate
            {
                _query = _search.Box.Text == null ? "" : _search.Box.Text;
                if (_searchTimer == null)
                {
                    _searchTimer = new DispatcherTimer();
                    _searchTimer.Interval = TimeSpan.FromMilliseconds(120);
                    _searchTimer.Tick += delegate
                    {
                        _searchTimer.Stop();
                        RefreshList();
                    };
                }
                _searchTimer.Stop();
                _searchTimer.Start();
            };
            Grid.SetColumn(_search.Root, 1);
            header.Children.Add(_search.Root);
            return header;
        }

        private FrameworkElement BuildFilters()
        {
            Grid row = new Grid();
            row.Margin = new Thickness(0, 14, 0, 0);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _sortRow = new StackPanel();
            _sortRow.Orientation = Orientation.Horizontal;
            row.Children.Add(_sortRow);

            _resultInfo = Ui.Text("", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _resultInfo.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_resultInfo, 1);
            row.Children.Add(_resultInfo);
            return row;
        }

        private Border SortChip(string label, string sort)
        {
            bool selected = string.Equals(_sort, sort, StringComparison.OrdinalIgnoreCase);
            Border b = new Border();
            b.Height = 32;
            b.CornerRadius = new CornerRadius(8);
            b.Padding = new Thickness(12, 0, 12, 0);
            b.Margin = new Thickness(0, 0, 6, 0);
            b.Cursor = Cursors.Hand;
            SolidColorBrush bg = new SolidColorBrush(selected ? AppSkin.Ink(_p) : Colors.Transparent);
            b.Background = bg;
            b.BorderBrush = new SolidColorBrush(Colors.Transparent);
            b.BorderThickness = new Thickness(1);
            TextBlock t = Ui.Text(label, 12,
                selected ? AppSkin.OnInk(_p) : _p.TextSecondary,
                selected ? FontWeights.Medium : FontWeights.Normal, Ui.FontUi);
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
            if (!selected)
            {
                b.MouseEnter += delegate { Ui.AnimateColor(bg, _p.SurfaceHover, 120); };
                b.MouseLeave += delegate { Ui.AnimateColor(bg, Colors.Transparent, 160); };
            }
            b.MouseLeftButtonUp += delegate
            {
                if (string.Equals(_sort, sort, StringComparison.OrdinalIgnoreCase)) return;
                _sort = sort;
                RefreshSort();
                RefreshList();
            };
            return b;
        }

        private void RefreshSort()
        {
            if (_sortRow == null) return;
            _sortRow.Children.Clear();
            _sortRow.Children.Add(SortChip("最多 Star", "stars"));
            _sortRow.Children.Add(SortChip("近 7 天增长", "growth"));
            _sortRow.Children.Add(SortChip("最近更新", "updated"));
            _sortRow.Children.Add(SortChip("名称", "name"));
        }

        private FrameworkElement BuildListCard()
        {
            Border card = Card(null, 7, 14);
            Grid host = new Grid();
            _list = new ListBox();
            _list.Background = Brushes.Transparent;
            _list.BorderThickness = new Thickness(0);
            _list.Padding = new Thickness(0);
            _list.ItemTemplate = BuildItemTemplate();
            _list.ItemContainerStyle = BuildItemContainerStyle();
            _list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(_list, ScrollBarVisibility.Hidden);
            VirtualizingStackPanel.SetIsVirtualizing(_list, true);
            VirtualizingStackPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
            _list.SelectionChanged += delegate
            {
                if (_loadingList) return;
                DiscoveryRow row = _list.SelectedItem as DiscoveryRow;
                _selected = row == null ? null : row.Item;
                _selectedId = _selected == null ? null : _selected.FullName;
                UpdatePreview(_selected);
            };
            _list.MouseDoubleClick += delegate
            {
                if (_selected != null) OpenRepo(_selected);
            };
            host.Children.Add(_list);

            _emptyState = new StackPanel();
            _emptyState.VerticalAlignment = VerticalAlignment.Center;
            _emptyState.HorizontalAlignment = HorizontalAlignment.Center;
            _emptyState.Margin = new Thickness(24, 0, 24, 0);
            TextBlock emptyIcon = Ui.Text("☆", 26, _p.TextTertiary, FontWeights.Normal, Ui.FontUi);
            emptyIcon.HorizontalAlignment = HorizontalAlignment.Center;
            _emptyState.Children.Add(emptyIcon);
            _emptyTitle = Ui.Text("", 15, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            _emptyTitle.HorizontalAlignment = HorizontalAlignment.Center;
            _emptyTitle.Margin = new Thickness(0, 9, 0, 0);
            _emptyState.Children.Add(_emptyTitle);
            _emptyHint = Ui.Text("", 12.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _emptyHint.HorizontalAlignment = HorizontalAlignment.Center;
            _emptyHint.TextAlignment = TextAlignment.Center;
            _emptyHint.TextWrapping = TextWrapping.Wrap;
            _emptyHint.MaxWidth = 330;
            _emptyHint.Margin = new Thickness(0, 7, 0, 0);
            _emptyState.Children.Add(_emptyHint);
            host.Children.Add(_emptyState);
            card.Child = host;
            return card;
        }

        private DataTemplate BuildItemTemplate()
        {
            DataTemplate template = new DataTemplate(typeof(DiscoveryRow));
            FrameworkElementFactory root = new FrameworkElementFactory(typeof(Border));
            root.SetValue(Border.PaddingProperty, new Thickness(12, 10, 13, 10));

            FrameworkElementFactory dock = new FrameworkElementFactory(typeof(DockPanel));
            dock.SetValue(DockPanel.LastChildFillProperty, true);

            FrameworkElementFactory rank = new FrameworkElementFactory(typeof(TextBlock));
            rank.SetBinding(TextBlock.TextProperty, new Binding("RankText"));
            rank.SetBinding(TextBlock.ForegroundProperty, new Binding("RankBrush"));
            rank.SetBinding(TextBlock.FontWeightProperty, new Binding("RankWeight"));
            rank.SetValue(TextBlock.FontSizeProperty, 13.0);
            rank.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            rank.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            rank.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
            rank.SetValue(FrameworkElement.WidthProperty, 26.0);
            rank.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 13, 0));
            rank.SetValue(DockPanel.DockProperty, Dock.Left);
            dock.AppendChild(rank);

            FrameworkElementFactory tile = new FrameworkElementFactory(typeof(Border));
            tile.SetValue(FrameworkElement.WidthProperty, 32.0);
            tile.SetValue(FrameworkElement.HeightProperty, 32.0);
            tile.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            tile.SetBinding(Border.BackgroundProperty, new Binding("KindBg"));
            tile.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            tile.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            tile.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 12, 0));
            tile.SetValue(DockPanel.DockProperty, Dock.Left);
            FrameworkElementFactory kind = new FrameworkElementFactory(typeof(TextBlock));
            kind.SetBinding(TextBlock.TextProperty, new Binding("KindShort"));
            kind.SetBinding(TextBlock.ForegroundProperty, new Binding("KindFg"));
            kind.SetValue(TextBlock.FontSizeProperty, 9.5);
            kind.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            kind.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            kind.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            tile.AppendChild(kind);
            dock.AppendChild(tile);

            FrameworkElementFactory text = new FrameworkElementFactory(typeof(StackPanel));
            text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            text.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));

            FrameworkElementFactory titleLine = new FrameworkElementFactory(typeof(StackPanel));
            titleLine.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            FrameworkElementFactory title = new FrameworkElementFactory(typeof(TextBlock));
            title.SetBinding(TextBlock.TextProperty, new Binding("Name"));
            title.SetValue(TextBlock.FontSizeProperty, 14.0);
            title.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            title.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(_p.TextPrimary));
            title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            title.SetValue(FrameworkElement.MaxWidthProperty, 320.0);
            titleLine.AppendChild(title);

            FrameworkElementFactory badge = new FrameworkElementFactory(typeof(Border));
            badge.SetBinding(UIElement.VisibilityProperty, new Binding("BadgeVisibility"));
            badge.SetBinding(Border.BackgroundProperty, new Binding("BadgeBg"));
            badge.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            badge.SetValue(Border.PaddingProperty, new Thickness(6, 2, 6, 3));
            badge.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            badge.SetValue(FrameworkElement.MarginProperty, new Thickness(7, 0, 0, 0));
            FrameworkElementFactory badgeText = new FrameworkElementFactory(typeof(TextBlock));
            badgeText.SetBinding(TextBlock.TextProperty, new Binding("BadgeText"));
            badgeText.SetBinding(TextBlock.ForegroundProperty, new Binding("BadgeFg"));
            badgeText.SetValue(TextBlock.FontSizeProperty, 10.0);
            badgeText.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            badge.AppendChild(badgeText);
            titleLine.AppendChild(badge);
            text.AppendChild(titleLine);

            FrameworkElementFactory summary = new FrameworkElementFactory(typeof(TextBlock));
            summary.SetBinding(TextBlock.TextProperty, new Binding("Summary"));
            summary.SetValue(TextBlock.FontSizeProperty, 12.5);
            summary.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(_p.TextSecondary));
            summary.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            summary.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 3, 0, 0));
            text.AppendChild(summary);

            FrameworkElementFactory meta = new FrameworkElementFactory(typeof(TextBlock));
            meta.SetBinding(TextBlock.TextProperty, new Binding("MetaText"));
            meta.SetValue(TextBlock.FontSizeProperty, 11.5);
            meta.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(_p.TextSecondary));
            meta.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            meta.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 3, 0, 0));
            text.AppendChild(meta);

            FrameworkElementFactory starCol = new FrameworkElementFactory(typeof(StackPanel));
            starCol.SetValue(StackPanel.OrientationProperty, Orientation.Vertical);
            starCol.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            starCol.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            starCol.SetValue(FrameworkElement.WidthProperty, 124.0);
            starCol.SetValue(DockPanel.DockProperty, Dock.Right);

            FrameworkElementFactory stars = new FrameworkElementFactory(typeof(StackPanel));
            stars.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            stars.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            stars.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            FrameworkElementFactory starGlyph = new FrameworkElementFactory(typeof(TextBlock));
            starGlyph.SetValue(TextBlock.TextProperty, "★");
            starGlyph.SetValue(TextBlock.FontSizeProperty, 12.0);
            starGlyph.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(_p.Warning));
            starGlyph.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            stars.AppendChild(starGlyph);
            FrameworkElementFactory starText = new FrameworkElementFactory(typeof(TextBlock));
            starText.SetBinding(TextBlock.TextProperty, new Binding("StarText"));
            starText.SetValue(TextBlock.FontSizeProperty, 12.5);
            starText.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            starText.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(_p.Warning));
            starText.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 0, 0));
            starText.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            stars.AppendChild(starText);
            starCol.AppendChild(stars);

            FrameworkElementFactory growth = new FrameworkElementFactory(typeof(TextBlock));
            growth.SetBinding(TextBlock.TextProperty, new Binding("GrowthText"));
            growth.SetBinding(UIElement.VisibilityProperty, new Binding("GrowthVisibility"));
            growth.SetBinding(TextBlock.ForegroundProperty, new Binding("GrowthBrush"));
            growth.SetValue(TextBlock.FontSizeProperty, 12.0);
            growth.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
            growth.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            growth.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            growth.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 2, 0, 0));
            starCol.AppendChild(growth);
            dock.AppendChild(starCol);

            FrameworkElementFactory chevron = new FrameworkElementFactory(typeof(TextBlock));
            chevron.SetValue(TextBlock.TextProperty, "›");
            chevron.SetValue(TextBlock.FontSizeProperty, 17.0);
            chevron.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(_p.TextTertiary));
            chevron.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            chevron.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            chevron.SetValue(FrameworkElement.WidthProperty, 14.0);
            chevron.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 0, 0));
            chevron.SetValue(DockPanel.DockProperty, Dock.Right);
            dock.AppendChild(chevron);

            dock.AppendChild(text);
            root.AppendChild(dock);
            template.VisualTree = root;
            return template;
        }

        private Style BuildItemContainerStyle()
        {
            Style style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(Control.MarginProperty, new Thickness(3, 1, 3, 1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));

            ControlTemplate template = new ControlTemplate(typeof(ListBoxItem));
            FrameworkElementFactory root = new FrameworkElementFactory(typeof(Border));
            root.Name = "B";
            root.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            root.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            root.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Colors.Transparent));
            root.SetValue(Border.BackgroundProperty, new SolidColorBrush(Colors.Transparent));

            FrameworkElementFactory grid = new FrameworkElementFactory(typeof(Grid));
            FrameworkElementFactory bar = new FrameworkElementFactory(typeof(Border));
            bar.Name = "Bar";
            bar.SetValue(FrameworkElement.WidthProperty, 3.0);
            bar.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            bar.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Stretch);
            bar.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 8, 0, 8));
            bar.SetValue(Border.CornerRadiusProperty, new CornerRadius(1.5));
            bar.SetValue(Border.BackgroundProperty, new SolidColorBrush(Colors.Transparent));
            grid.AppendChild(bar);

            FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.ContentSourceProperty, "Content");
            presenter.SetValue(FrameworkElement.MarginProperty, new Thickness(9, 0, 0, 0));
            grid.AppendChild(presenter);
            root.AppendChild(grid);
            template.VisualTree = root;

            Trigger hover = new Trigger();
            hover.Property = ListBoxItem.IsMouseOverProperty;
            hover.Value = true;
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(_p.SurfaceHover), "B"));
            template.Triggers.Add(hover);

            Trigger selected = new Trigger();
            selected.Property = ListBoxItem.IsSelectedProperty;
            selected.Value = true;
            selected.Setters.Add(new Setter(Border.BackgroundProperty,
                new SolidColorBrush(Ui.Alpha(_p.Accent, _p.IsDark ? (byte)34 : (byte)22)), "B"));
            selected.Setters.Add(new Setter(Border.BorderBrushProperty,
                new SolidColorBrush(Ui.Alpha(_p.Accent, _p.IsDark ? (byte)70 : (byte)45)), "B"));
            selected.Setters.Add(new Setter(Border.BackgroundProperty,
                new SolidColorBrush(_p.Accent), "Bar"));
            template.Triggers.Add(selected);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private FrameworkElement BuildPreview()
        {
            _previewHost = new Grid();
            _previewHost.Margin = new Thickness(18, 16, 18, 16);

            _previewContent = new Grid();
            _previewContent.Visibility = Visibility.Collapsed;
            _previewContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _previewContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _previewContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _previewContent.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _previewContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _previewTitle = Ui.Text("", 20, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            _previewTitle.TextWrapping = TextWrapping.Wrap;
            _previewTitle.LineHeight = 26;
            _previewTitle.MaxWidth = 245;
            head.Children.Add(_previewTitle);

            StackPanel stars = new StackPanel();
            stars.HorizontalAlignment = HorizontalAlignment.Right;
            stars.Margin = new Thickness(8, 2, 0, 0);
            _previewStars = Ui.Text("", 20, _p.Warning, FontWeights.SemiBold, Ui.FontDisplay);
            _previewStars.HorizontalAlignment = HorizontalAlignment.Right;
            stars.Children.Add(_previewStars);
            TextBlock starLabel = Ui.Text("GitHub Stars", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            starLabel.HorizontalAlignment = HorizontalAlignment.Right;
            starLabel.Margin = new Thickness(0, 1, 0, 0);
            stars.Children.Add(starLabel);
            Grid.SetColumn(stars, 1);
            head.Children.Add(stars);
            _previewContent.Children.Add(head);

            _previewMeta = new WrapPanel();
            _previewMeta.Margin = new Thickness(0, 9, 0, 0);
            Grid.SetRow(_previewMeta, 1);
            _previewContent.Children.Add(_previewMeta);

            Border repo = new Border();
            repo.Background = new SolidColorBrush(Ui.Alpha(_p.SurfaceStrong, _p.IsDark ? (byte)66 : (byte)95));
            repo.BorderBrush = new SolidColorBrush(_p.Divider);
            repo.BorderThickness = new Thickness(1);
            repo.CornerRadius = new CornerRadius(8);
            repo.Padding = new Thickness(9, 7, 9, 7);
            repo.Margin = new Thickness(0, 11, 0, 0);
            repo.Cursor = Cursors.Hand;
            _previewUrl = Ui.Text("", 11.5, _p.Accent, FontWeights.Normal, Ui.FontUi);
            _previewUrl.TextTrimming = TextTrimming.CharacterEllipsis;
            repo.Child = _previewUrl;
            repo.MouseLeftButtonUp += delegate { if (_selected != null) OpenRepo(_selected); };
            Grid.SetRow(repo, 2);
            _previewContent.Children.Add(repo);

            _previewScroll = new ScrollViewer();
            _previewScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _previewScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _previewScroll.Margin = new Thickness(0, 11, 0, 0);
            _previewScroll.Focusable = false;
            StackPanel body = new StackPanel();
            _previewBody = Ui.Text("", 13, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _previewBody.TextWrapping = TextWrapping.Wrap;
            _previewBody.LineHeight = 21;
            body.Children.Add(_previewBody);
            _previewInfo = new StackPanel();
            _previewInfo.Margin = new Thickness(0, 13, 0, 0);
            body.Children.Add(_previewInfo);
            _previewScroll.Content = body;
            Grid.SetRow(_previewScroll, 3);
            _previewContent.Children.Add(_previewScroll);

            _previewActions = new WrapPanel();
            _previewActions.Margin = new Thickness(0, 14, 0, 0);
            Grid.SetRow(_previewActions, 4);
            _previewContent.Children.Add(_previewActions);
            _previewHost.Children.Add(_previewContent);

            StackPanel empty = new StackPanel();
            empty.VerticalAlignment = VerticalAlignment.Center;
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            TextBlock emptyIcon = Ui.Text("☆", 28, _p.TextTertiary, FontWeights.Normal, Ui.FontUi);
            emptyIcon.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(emptyIcon);
            TextBlock emptyText = Ui.Text("选择一个项目\n查看详情并打开 GitHub", 13, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            emptyText.TextAlignment = TextAlignment.Center;
            emptyText.LineHeight = 22;
            emptyText.Margin = new Thickness(0, 12, 0, 0);
            empty.Children.Add(emptyText);
            _previewHost.Children.Add(empty);
            _previewEmpty = empty;
            return _previewHost;
        }

        private Border Card(UIElement child, double padding, double radius)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(radius);
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = new SolidColorBrush(_p.CardBorder);
            b.Background = Ui.Lin(_p.CardTop, _p.CardBottom, 90);
            b.Padding = new Thickness(padding);
            if (child != null) b.Child = child;
            return b;
        }

        // ------------------------------------------------------------------
        // Data binding
        // ------------------------------------------------------------------

        private void ReloadAll()
        {
            RefreshNav();
            RefreshHeader();
            RefreshSort();
            RefreshList();
        }

        private void BeginRefresh()
        {
            if (_refreshing || _disposed) return;
            _refreshing = true;
            if (_refreshText != null) _refreshText.Text = "同步中 0%";
            if (_refreshFill != null)
            {
                _refreshFill.Visibility = Visibility.Visible;
                _refreshFillScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _refreshFillScale.ScaleX = 0;
            }
            if (_refreshLine != null)
            {
                _refreshLine.Visibility = Visibility.Visible;
                _refreshLineScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _refreshLineScale.ScaleX = 0;
            }
            if (_refreshButton != null)
            {
                _refreshButton.Cursor = Cursors.Arrow;
                _refreshButton.Opacity = 0.78;
            }
            if (_refreshHint != null) _refreshHint.Text = "正在连接 GitHub…";
            ShowStatus("正在更新本地榜单…");

            List<DiscoveryItem> snapshot = _catalog.Snapshot();
            ThreadPool.QueueUserWorkItem(delegate
            {
                DiscoveryUpdateResult result;
                try
                {
                    result = DiscoveryUpdater.Refresh(snapshot, delegate(int percent, string message)
                    {
                        PostToUi(delegate
                        {
                            SetRefreshProgress(percent, message);
                        });
                    });
                }
                catch (Exception ex)
                {
                    Log.Warn("刷新发现榜单异常: " + ex.Message);
                    result = new DiscoveryUpdateResult();
                    result.Success = false;
                    result.Message = "刷新失败：" + ex.Message;
                }
                PostToUi(delegate { FinishRefresh(result); });
            });
        }

        private void SetRefreshProgress(int percent, string message)
        {
            if (_disposed || !_refreshing) return;
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            if (_refreshText != null) _refreshText.Text = "同步中 " + percent + "%";
            if (_refreshHint != null && !string.IsNullOrEmpty(message)) _refreshHint.Text = message;
            if (_refreshFill != null)
            {
                _refreshFill.Visibility = Visibility.Visible;
                double fill = Math.Max(0.02, percent / 100.0);
                Ui.AnimateDouble(_refreshFillScale, ScaleTransform.ScaleXProperty, fill, 220, Ui.EaseOut);
            }
            if (_refreshLine != null)
            {
                _refreshLine.Visibility = Visibility.Visible;
                double target = Math.Max(0.02, percent / 100.0);
                Ui.AnimateDouble(_refreshLineScale, ScaleTransform.ScaleXProperty, target, 220, Ui.EaseOut);
            }
        }

        private void FinishRefresh(DiscoveryUpdateResult result)
        {
            if (_disposed) return;
            try
            {
                _refreshing = false;
                if (_refreshText != null) _refreshText.Text = "刷新同步";
                if (_refreshFill != null)
                {
                    _refreshFill.Visibility = Visibility.Collapsed;
                    _refreshFillScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    _refreshFillScale.ScaleX = 0;
                }
                if (_refreshLine != null)
                {
                    _refreshLine.Visibility = Visibility.Collapsed;
                    _refreshLineScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    _refreshLineScale.ScaleX = 0;
                }
                if (_refreshButton != null)
                {
                    _refreshButton.Cursor = Cursors.Hand;
                    _refreshButton.Opacity = 1;
                }

                if (result == null || !result.Success)
                {
                    string message = result == null ? "刷新失败" : result.Message;
                    if (_refreshHint != null) _refreshHint.Text = message;
                    ShowStatus(message);
                    return;
                }

                // Re-read the freshly written local snapshot, so the window
                // reflects it immediately as well as on the next launch.
                _catalog.Reload();
                if (_noteDate != null) _noteDate.Text = "更新于 " + _catalog.GeneratedDateText;
                ReloadAll();
                if (_refreshHint != null) _refreshHint.Text = result.Message;
                ShowStatus(result.Message);
                Log.Info("刷新发现榜单完成: " + result.Message);
            }
            catch (Exception ex)
            {
                Log.Warn("刷新发现榜单界面更新失败: " + ex.Message);
                ShowStatus("刷新完成，但界面更新失败");
            }
        }

        private void PostToUi(Action action)
        {
            if (_disposed) return;
            try
            {
                Dispatcher.BeginInvoke(action, DispatcherPriority.Background);
            }
            catch
            {
            }
        }

        private void RefreshHeader()
        {
            if (_subtitle == null) return;
            if (string.Equals(_view, "mcp", StringComparison.OrdinalIgnoreCase))
                _subtitle.Text = "MCP Servers · 给智能体接上浏览器、数据库、文档与外部服务";
            else if (string.Equals(_view, "skill", StringComparison.OrdinalIgnoreCase))
                _subtitle.Text = "Skills · 可复用的工作流、领域知识与 Agent 能力";
            else if (string.Equals(_view, "tool", StringComparison.OrdinalIgnoreCase))
                _subtitle.Text = "Agent / CLI · 在终端和编辑器里工作的智能体工具";
            else if (string.Equals(_view, "research", StringComparison.OrdinalIgnoreCase))
                _subtitle.Text = "科研 · 论文、文献、实验、写作与学术工作流";
            else if (string.Equals(_view, "coding", StringComparison.OrdinalIgnoreCase))
                _subtitle.Text = "编程 · 代码理解、调试、测试与开发自动化";
            else if (string.Equals(_view, "browser", StringComparison.OrdinalIgnoreCase))
                _subtitle.Text = "浏览器 · 网页抓取、自动化与真实浏览器控制";
            else if (string.Equals(_view, "data", StringComparison.OrdinalIgnoreCase))
                _subtitle.Text = "数据 · 数据库、表格、分析与可视化";
            else if (string.Equals(_view, "office", StringComparison.OrdinalIgnoreCase))
                _subtitle.Text = "办公 · 文档、邮件、日历、笔记与个人知识库";
            else
                _subtitle.Text = "编辑精选 · 值得先看的 MCP、Skills 与 Agent 工具";

            if (_footerInfo != null)
                _footerInfo.Text = "本地榜单 · 更新于 " + _catalog.GeneratedDateText +
                    " · 共 " + _catalog.TotalCount + " 个项目";
        }

        private void RefreshList()
        {
            if (_disposed || _list == null) return;
            string keep = _selectedId;
            List<DiscoveryItem> items = _catalog.Query(_view, _query, _sort);
            _rows.Clear();
            for (int i = 0; i < items.Count; i++)
                _rows.Add(new DiscoveryRow(items[i], i + 1, _p));

            _loadingList = true;
            _list.ItemsSource = null;
            _list.ItemsSource = _rows;
            _loadingList = false;
            _selected = null;
            _selectedId = null;

            bool empty = _rows.Count == 0;
            if (_emptyState != null) _emptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            if (_list != null) _list.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            if (empty)
            {
                _emptyTitle.Text = "没有找到匹配的项目";
                _emptyHint.Text = "试试清空搜索，或切换到其它分类与场景。";
                UpdatePreview(null);
            }
            else
            {
                int index = 0;
                if (!string.IsNullOrEmpty(keep))
                {
                    for (int i = 0; i < _rows.Count; i++)
                    {
                        if (string.Equals(_rows[i].Item.FullName, keep, StringComparison.OrdinalIgnoreCase))
                        {
                            index = i;
                            break;
                        }
                    }
                }
                _list.SelectedIndex = index;
                DiscoveryRow row = _list.SelectedItem as DiscoveryRow;
                if (row != null)
                {
                    _selected = row.Item;
                    _selectedId = row.Item.FullName;
                    UpdatePreview(_selected);
                }
                // A freshly opened list can keep a stale virtualized offset from
                // the previous ItemsSource. Put the first row back under the
                // header when there is no selection to preserve.
                if (string.IsNullOrEmpty(keep) && _rows.Count > 0)
                {
                    DiscoveryRow first = _rows[0];
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (_list != null && _list.IsVisible) _list.ScrollIntoView(first);
                    }), DispatcherPriority.Loaded);
                }
            }

            if (_resultInfo != null)
            {
                string info = _rows.Count + " 个项目";
                if (string.Equals(_sort, "growth", StringComparison.OrdinalIgnoreCase))
                {
                    int known = 0;
                    for (int i = 0; i < _rows.Count; i++)
                        if (_rows[i].Item.HasGrowth) known++;
                    if (known < _rows.Count) info += " · 增长数据 " + known + "/" + _rows.Count;
                }
                _resultInfo.Text = info;
            }
        }

        private void UpdatePreview(DiscoveryItem item)
        {
            if (_previewContent == null) return;
            if (item == null)
            {
                _previewContent.Visibility = Visibility.Collapsed;
                _previewEmpty.Visibility = Visibility.Visible;
                return;
            }
            _previewEmpty.Visibility = Visibility.Collapsed;
            _previewContent.Visibility = Visibility.Visible;
            _previewTitle.Text = item.Name;
            _previewTitle.ToolTip = item.FullNameText;
            _previewStars.Text = "★ " + item.StarText;
            _previewUrl.Text = item.RepoUrl;
            _previewBody.Text = item.SummaryText;

            _previewMeta.Children.Clear();
            _previewMeta.Children.Add(MetaTag(item.DisplayKind, KindColor(item.Kind)));
            if (item.Official) _previewMeta.Children.Add(MetaTag("官方", _p.Accent));
            if (item.Curated) _previewMeta.Children.Add(MetaTag("精选", _p.Accent2));
            for (int i = 0; i < item.Categories.Count && i < 3; i++)
                _previewMeta.Children.Add(MetaTag(item.Categories[i], _p.TextSecondary));

            _previewInfo.Children.Clear();
            _previewInfo.Children.Add(InfoRow("仓库", item.FullNameText));
            _previewInfo.Children.Add(InfoRow("Star", item.StarExactText));
            _previewInfo.Children.Add(InfoRow("近 7 天", item.GrowthExactText));
            _previewInfo.Children.Add(InfoRow("语言", string.IsNullOrEmpty(item.Language) ? "—" : item.Language));
            _previewInfo.Children.Add(InfoRow("许可证", item.LicenseText));
            _previewInfo.Children.Add(InfoRow("最近更新", string.IsNullOrEmpty(item.UpdatedText) ? "—" : item.UpdatedText));
            _previewInfo.Children.Add(InfoRow("分类", item.CategoriesText));
            _previewInfo.Children.Add(InfoRow("标签", item.TopicsText));

            _previewActions.Children.Clear();
            ModernButton open = new ModernButton(_p, "在 GitHub 打开", true);
            open.Height = 32;
            open.Padding = new Thickness(12, 0, 12, 0);
            open.Click += delegate { OpenRepo(item); };
            _previewActions.Children.Add(open);
            ModernButton copy = new ModernButton(_p, "复制地址", false);
            copy.Height = 32;
            copy.Margin = new Thickness(7, 0, 0, 0);
            copy.Padding = new Thickness(11, 0, 11, 0);
            copy.Click += delegate { CopyUrl(item); };
            _previewActions.Children.Add(copy);
            if (!string.IsNullOrEmpty(item.Homepage))
            {
                ModernButton home = new ModernButton(_p, "主页", false);
                home.Height = 32;
                home.Margin = new Thickness(7, 0, 0, 0);
                home.Padding = new Thickness(11, 0, 11, 0);
                home.Click += delegate { OpenUrl(item.Homepage); };
                _previewActions.Children.Add(home);
            }
            if (_previewScroll != null) _previewScroll.ScrollToTop();
        }

        private Border MetaTag(string text, Color color)
        {
            Border tag = Ui.Tag(_p, text, color);
            tag.Margin = new Thickness(0, 0, 5, 5);
            return tag;
        }

        private FrameworkElement InfoRow(string label, string value)
        {
            Grid row = new Grid();
            row.Margin = new Thickness(0, 0, 0, 6);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock l = Ui.Text(label, 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            l.VerticalAlignment = VerticalAlignment.Top;
            row.Children.Add(l);
            TextBlock v = Ui.Text(value, 11.5, _p.TextPrimary, FontWeights.Normal, Ui.FontUi);
            v.TextWrapping = TextWrapping.Wrap;
            v.LineHeight = 17;
            Grid.SetColumn(v, 1);
            row.Children.Add(v);
            return row;
        }

        private static Color KindColor(string kind)
        {
            if (string.Equals(kind, "mcp", StringComparison.OrdinalIgnoreCase)) return Color.FromRgb(0x4F, 0x8C, 0xFF);
            if (string.Equals(kind, "skill", StringComparison.OrdinalIgnoreCase)) return Color.FromRgb(0xA8, 0x75, 0xFF);
            return Color.FromRgb(0xE8, 0xA3, 0x3D);
        }

        // ------------------------------------------------------------------
        // Actions
        // ------------------------------------------------------------------

        private void OpenRepo(DiscoveryItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.RepoUrl)) return;
            OpenUrl(item.RepoUrl);
        }

        private void OpenUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = url;
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                Log.Warn("打开发现链接失败: " + ex.Message);
                ShowStatus("无法打开链接");
            }
        }

        private void CopyUrl(DiscoveryItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.RepoUrl)) return;
            try
            {
                Clipboard.SetText(item.RepoUrl);
                ShowStatus("已复制 GitHub 地址");
            }
            catch
            {
                ShowStatus("复制失败，请重试");
            }
        }

        private void ShowStatus(string message)
        {
            if (_statusText == null) return;
            _statusText.Text = message;
            if (_statusTimer == null)
            {
                _statusTimer = new DispatcherTimer();
                _statusTimer.Interval = TimeSpan.FromSeconds(1.8);
                _statusTimer.Tick += delegate
                {
                    _statusTimer.Stop();
                    if (_statusText != null) _statusText.Text = "";
                };
            }
            _statusTimer.Stop();
            _statusTimer.Start();
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            bool searchFocused = _search != null && _search.Box.IsKeyboardFocusWithin;
            if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                e.Handled = true;
                if (_search != null)
                {
                    _search.Box.Focus();
                    _search.Box.SelectAll();
                }
                return;
            }
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (searchFocused && !string.IsNullOrEmpty(_search.Box.Text))
                {
                    _search.Box.Text = "";
                    _search.Box.Focus();
                }
                else
                {
                    Close();
                }
                return;
            }
            if (!searchFocused)
            {
                string view = null;
                if (e.Key == Key.D1) view = "featured";
                else if (e.Key == Key.D2) view = "mcp";
                else if (e.Key == Key.D3) view = "skill";
                else if (e.Key == Key.D4) view = "tool";
                else if (e.Key == Key.D5) view = "research";
                else if (e.Key == Key.D6) view = "coding";
                else if (e.Key == Key.D7) view = "browser";
                else if (e.Key == Key.D8) view = "data";
                else if (e.Key == Key.D9) view = "office";
                if (view != null)
                {
                    e.Handled = true;
                    ActivateView(view);
                    return;
                }
            }
            if (e.Key == Key.Enter)
            {
                if (searchFocused && _rows.Count > 0)
                {
                    e.Handled = true;
                    _list.SelectedIndex = 0;
                    _list.Focus();
                    return;
                }
                if (!searchFocused && _selected != null)
                {
                    e.Handled = true;
                    OpenRepo(_selected);
                }
            }
        }
    }

    internal sealed class DiscoveryRow
    {
        public readonly DiscoveryItem Item;
        private readonly string _rankText;
        private readonly Brush _rankBrush;
        private readonly FontWeight _rankWeight;
        private readonly Brush _kindBg;
        private readonly Brush _kindFg;
        private readonly Brush _badgeBg;
        private readonly Brush _badgeFg;
        private readonly Visibility _badgeVisibility;
        private readonly Brush _starBrush;
        private readonly Brush _growthBrush;

        public DiscoveryRow(DiscoveryItem item, int rank, Palette p)
        {
            Item = item;
            _rankText = rank < 10 ? "0" + rank : rank.ToString();
            Color rankColor = rank == 1 ? (p.IsDark ? Color.FromRgb(0xF2, 0xC4, 0x5C) : Color.FromRgb(0xA1, 0x62, 0x07))
                : rank == 2 ? (p.IsDark ? Color.FromRgb(0xD5, 0xDE, 0xE8) : Color.FromRgb(0x64, 0x74, 0x8B))
                : rank == 3 ? (p.IsDark ? Color.FromRgb(0xE5, 0xA8, 0x76) : Color.FromRgb(0x9A, 0x5B, 0x2E))
                : p.TextSecondary;
            _rankBrush = new SolidColorBrush(rankColor);
            _rankWeight = rank <= 3 ? FontWeights.Bold : FontWeights.SemiBold;
            Color kind = item.Kind == "mcp" ? (p.IsDark ? Color.FromRgb(0x7A, 0xB0, 0xFF) : Color.FromRgb(0x25, 0x63, 0xEB))
                : item.Kind == "skill" ? (p.IsDark ? Color.FromRgb(0xC4, 0xA0, 0xFF) : Color.FromRgb(0x7C, 0x3A, 0xED))
                : (p.IsDark ? Color.FromRgb(0xF0, 0xBE, 0x6A) : Color.FromRgb(0xB4, 0x53, 0x09));
            _kindBg = new SolidColorBrush(Ui.Alpha(kind, p.IsDark ? (byte)44 : (byte)28));
            _kindFg = new SolidColorBrush(kind);
            Color badgeColor = item.Official ? p.Accent : p.Accent2;
            _badgeBg = new SolidColorBrush(Ui.Alpha(badgeColor, p.IsDark ? (byte)38 : (byte)24));
            _badgeFg = new SolidColorBrush(badgeColor);
            _badgeVisibility = item.HasBadge ? Visibility.Visible : Visibility.Collapsed;
            _starBrush = new SolidColorBrush(p.Warning);
            _growthBrush = new SolidColorBrush(item.Stars7d > 0 ? p.Success : p.TextSecondary);
        }

        public string RankText { get { return _rankText; } }
        public Brush RankBrush { get { return _rankBrush; } }
        public FontWeight RankWeight { get { return _rankWeight; } }
        public string KindShort { get { return Item.KindShort; } }
        public Brush KindBg { get { return _kindBg; } }
        public Brush KindFg { get { return _kindFg; } }
        public string Name { get { return Item.Name; } }
        public string Summary { get { return Item.SummaryText; } }
        public string MetaText { get { return Item.MetaText; } }
        public string StarText { get { return Item.StarText; } }
        public string GrowthText { get { return Item.GrowthText; } }
        public Visibility GrowthVisibility { get { return Item.HasGrowth ? Visibility.Visible : Visibility.Collapsed; } }
        public Brush GrowthBrush { get { return _growthBrush; } }
        public string BadgeText { get { return Item.BadgeText; } }
        public Brush BadgeBg { get { return _badgeBg; } }
        public Brush BadgeFg { get { return _badgeFg; } }
        public Visibility BadgeVisibility { get { return _badgeVisibility; } }
    }
}
