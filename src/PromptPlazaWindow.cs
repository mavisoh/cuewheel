using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CopilotRadial
{
    /// <summary>
    /// The full prompt library: personal prompts on the left, the community
    /// plaza on the right. This is the large-scale management surface; the
    /// floating palette stays intentionally small and fast.
    /// </summary>
    internal sealed class PromptPlazaWindow : Window
    {
        private readonly IAppHost _host;
        private readonly PromptLibrary _library;
        private readonly PromptConfig _config;
        private Palette _p;

        private string _view = "mine";
        private string _category = "";
        private string _source = "";
        private string _query = "";
        private string _selectedId;
        private PromptItem _selected;
        private List<PromptItem> _items = new List<PromptItem>();
        private bool _loadingList;
        private bool _onlineLoading;
        private bool _disposed;

        private Grid _root;
        private StackPanel _navStack;
        private StackPanel _categoryStack;
        private StackPanel _modeHost;
        private TextBlock _title;
        private TextBlock _subtitle;
        private TextField _search;
        private ModernButton _newButton;
        private ModernButton _syncButton;
        private StackPanel _sourceRow;
        private Border _listCard;
        private ListBox _list;
        private StackPanel _emptyState;
        private TextBlock _emptyTitle;
        private TextBlock _emptyHint;
        private StackPanel _emptyActions;
        private Grid _previewHost;
        private Grid _previewContent;
        private TextBlock _previewTitle;
        private WrapPanel _previewMeta;
        private TextBlock _previewBody;
        private ScrollViewer _previewScroll;
        private WrapPanel _previewActions;
        private TextBlock _statusText;
        private TextBlock _footerInfo;
        private Border _titleBar;
        private HwndSource _hwndSource;
        private DispatcherTimer _searchTimer;
        private DispatcherTimer _statusTimer;

        public void ShowAndActivate()
        {
            Show();
            try { Nat.ForceForeground(new WindowInteropHelper(this).Handle); }
            catch { }
            Activate();
        }

        public PromptPlazaWindow(IAppHost host, bool startInPlaza)
        {
            _host = host;
            _library = host.Prompts;
            _config = host.Config.Prompts;
            _p = AppSkin.Console(Palette.Get(host.Config.Appearance.Theme));
            if (startInPlaza) _view = "plaza";

            Title = Brand.PlazaTitle;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;
            Background = Ui.Lin(_p.WindowTop, _p.WindowBottom, 90);
            ResizeMode = ResizeMode.CanResize;
            MinWidth = 1120;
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
            double w = Math.Min(1400, Math.Max(760, work.Width * 0.68));
            double h = Math.Min(940, Math.Max(520, work.Height * 0.82));
            if (w > work.Width - 48) w = Math.Max(520, work.Width - 48);
            if (h > work.Height - 48) h = Math.Max(420, work.Height - 48);
            w = Math.Max(1120, w);
            h = Math.Max(640, h);
            double leftDip = work.Left + Math.Max(0, (work.Width - w) / 2);
            double topDip = work.Top + Math.Max(0, (work.Height - h) / 2);
            Width = w;
            Height = h;
            // The window is created on the primary monitor, so its initial
            // Left/Top are in 96-DPI pixels; convert the target monitor's DIP
            // position explicitly rather than letting WPF reinterpret it.
            Left = leftDip * targetDpi;
            Top = topDip * targetDpi;

            SourceInitialized += OnSourceInitialized;
            Closed += OnClosed;

            _host.PromptSyncProgress += OnSyncProgress;
            _host.PromptSyncCompleted += OnSyncCompleted;
            _library.Changed += OnLibraryChanged;

            PreviewKeyDown += OnPlazaKeyDown;
            BuildAll();
            ReloadAll();
            if (_library.IsOnlineMode && _library.OnlineCount == 0) EnsureOnline();
        }

        private void OnPlazaKeyDown(object sender, KeyEventArgs e)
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
            if (e.Key == Key.N && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                e.Handled = true;
                NewPrompt();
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
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (searchFocused)
                {
                    if (_items.Count > 0)
                    {
                        _list.SelectedIndex = 0;
                        _list.Focus();
                    }
                }
                else if (_selected != null)
                {
                    PrimaryAction(_selected);
                }
                return;
            }
            if (e.Key == Key.Delete && !searchFocused && _selected != null && _selected.IsLocal)
            {
                e.Handled = true;
                DeleteSelected();
            }
        }

        // ------------------------------------------------------------------
        // Window chrome
        // ------------------------------------------------------------------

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
            _host.PromptSyncProgress -= OnSyncProgress;
            _host.PromptSyncCompleted -= OnSyncCompleted;
            _library.Changed -= OnLibraryChanged;
        }

        // ------------------------------------------------------------------
        // Layout
        // ------------------------------------------------------------------

        private void BuildAll()
        {
            Resources.Clear();
            AddToolTipStyle();

            _root = new Grid();
            _root.Opacity = 0;
            _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _root.Children.Add(BuildTitleBar());

            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(228) });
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
            if (_host.Config.Appearance.ReduceMotion) _root.Opacity = 1;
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
            pill.Child = Ui.Text("提示词广场", 11, _p.Accent, FontWeights.SemiBold, Ui.FontUi);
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

            Grid host = new Grid();
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _navStack = new StackPanel();
            host.Children.Add(_navStack);

            TextBlock catLabel = SectionLabel("分类");
            Grid.SetRow(catLabel, 1);
            host.Children.Add(catLabel);

            ScrollViewer catScroll = new ScrollViewer();
            catScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            catScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            catScroll.Margin = new Thickness(0, 2, 0, 8);
            _categoryStack = new StackPanel();
            catScroll.Content = _categoryStack;
            Grid.SetRow(catScroll, 2);
            host.Children.Add(catScroll);

            _modeHost = new StackPanel();
            _modeHost.Margin = new Thickness(0, 6, 0, 0);
            Grid.SetRow(_modeHost, 3);
            host.Children.Add(_modeHost);

            side.Child = host;
            return side;
        }

        private FrameworkElement BuildMain()
        {
            Grid main = new Grid();
            main.Margin = new Thickness(22, 16, 22, 12);
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            main.Children.Add(BuildMainHeader());

            FrameworkElement filters = BuildFilters();
            Grid.SetRow(filters, 1);
            main.Children.Add(filters);

            Grid content = new Grid();
            content.Margin = new Thickness(0, 10, 0, 0);
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(350) });
            content.Children.Add(BuildListCard());

            Border previewCard = Card(null, 0, 14);
            previewCard.Margin = new Thickness(0, 0, 0, 0);
            Grid.SetColumn(previewCard, 2);
            previewCard.Child = BuildPreview();
            content.Children.Add(previewCard);

            Grid.SetRow(content, 2);
            main.Children.Add(content);

            Grid footer = new Grid();
            footer.Margin = new Thickness(2, 9, 2, 0);
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _statusText = Ui.Text("", 11.5, _p.Success, FontWeights.Medium, Ui.FontUi);
            _statusText.VerticalAlignment = VerticalAlignment.Center;
            footer.Children.Add(_statusText);
            _footerInfo = Ui.Text("", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _footerInfo.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_footerInfo, 1);
            footer.Children.Add(_footerInfo);
            Grid.SetRow(footer, 3);
            main.Children.Add(footer);

            return main;
        }

        private FrameworkElement BuildMainHeader()
        {
            Grid header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel titles = new StackPanel();
            _title = Ui.Text("", 22, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            titles.Children.Add(_title);
            _subtitle = Ui.Text("", 12.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _subtitle.Margin = new Thickness(0, 4, 0, 0);
            _subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
            titles.Children.Add(_subtitle);
            header.Children.Add(titles);

            _search = new TextField(_p, "搜索标题、内容、:短码 或 #分类", "", false);
            _search.Root.Height = 36;
            _search.Root.VerticalAlignment = VerticalAlignment.Center;
            _search.Root.Margin = new Thickness(14, 0, 8, 0);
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
                        ReloadList();
                    };
                }
                _searchTimer.Stop();
                _searchTimer.Start();
            };
            Grid.SetColumn(_search.Root, 1);
            header.Children.Add(_search.Root);

            _newButton = new ModernButton(_p, "新建", true);
            _newButton.Height = 36;
            _newButton.VerticalAlignment = VerticalAlignment.Center;
            _newButton.Click += delegate { NewPrompt(); };
            Grid.SetColumn(_newButton, 2);
            header.Children.Add(_newButton);

            _syncButton = new ModernButton(_p, SyncLabel(), false);
            _syncButton.Height = 36;
            _syncButton.Margin = new Thickness(8, 0, 0, 0);
            _syncButton.VerticalAlignment = VerticalAlignment.Center;
            _syncButton.Click += delegate { SyncOrRefresh(); };
            Grid.SetColumn(_syncButton, 3);
            _syncButton.Visibility = _library.IsOffMode ? Visibility.Collapsed : Visibility.Visible;
            header.Children.Add(_syncButton);

            return header;
        }

        private FrameworkElement BuildFilters()
        {
            Grid row = new Grid();
            row.Margin = new Thickness(0, 14, 0, 0);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _sourceRow = new StackPanel();
            _sourceRow.Orientation = Orientation.Horizontal;
            row.Children.Add(_sourceRow);

            _filterInfo = Ui.Text("", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _filterInfo.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_filterInfo, 1);
            row.Children.Add(_filterInfo);
            return row;
        }

        private FrameworkElement BuildListCard()
        {
            _listCard = Card(null, 7, 14);
            Grid host = new Grid();
            _list = new ListBox();
            _list.Background = Brushes.Transparent;
            _list.BorderThickness = new Thickness(0);
            _list.Padding = new Thickness(0);
            _list.ItemTemplate = BuildPromptTemplate();
            _list.ItemContainerStyle = BuildPromptContainerStyle();
            _list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(_list, ScrollBarVisibility.Hidden);
            VirtualizingStackPanel.SetIsVirtualizing(_list, true);
            VirtualizingStackPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
            _list.SelectionChanged += delegate
            {
                if (_loadingList) return;
                PromptItem item = _list.SelectedItem as PromptItem;
                _selected = item;
                _selectedId = item == null ? null : item.Id;
                UpdatePreview();
            };
            _list.MouseDoubleClick += delegate
            {
                if (_selected != null) PrimaryAction(_selected);
            };
            host.Children.Add(_list);

            _emptyState = new StackPanel();
            _emptyState.VerticalAlignment = VerticalAlignment.Center;
            _emptyState.HorizontalAlignment = HorizontalAlignment.Center;
            _emptyState.Margin = new Thickness(24, 0, 24, 0);
            _emptyTitle = Ui.Text("", 15, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            _emptyTitle.HorizontalAlignment = HorizontalAlignment.Center;
            _emptyState.Children.Add(_emptyTitle);
            _emptyHint = Ui.Text("", 12.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _emptyHint.HorizontalAlignment = HorizontalAlignment.Center;
            _emptyHint.TextAlignment = TextAlignment.Center;
            _emptyHint.TextWrapping = TextWrapping.Wrap;
            _emptyHint.MaxWidth = 330;
            _emptyHint.Margin = new Thickness(0, 7, 0, 0);
            _emptyState.Children.Add(_emptyHint);
            _emptyActions = new StackPanel();
            _emptyActions.Orientation = Orientation.Horizontal;
            _emptyActions.HorizontalAlignment = HorizontalAlignment.Center;
            _emptyActions.Margin = new Thickness(0, 14, 0, 0);
            _emptyState.Children.Add(_emptyActions);
            host.Children.Add(_emptyState);

            _listCard.Child = host;
            return _listCard;
        }

        private FrameworkElement BuildPreview()
        {
            _previewHost = new Grid();
            _previewHost.Margin = new Thickness(18, 16, 18, 16);

            _previewContent = new Grid();
            _previewContent.Visibility = Visibility.Collapsed;

            // Title, metadata and body live in their own grid so the action
            // row can stay pinned to the bottom of the card.
            Grid inner = new Grid();
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _previewTitle = Ui.Text("", 20, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            _previewTitle.TextWrapping = TextWrapping.Wrap;
            _previewTitle.LineHeight = 27;
            inner.Children.Add(_previewTitle);

            _previewMeta = new WrapPanel();
            _previewMeta.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(_previewMeta, 1);
            inner.Children.Add(_previewMeta);

            _previewScroll = new ScrollViewer();
            _previewScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _previewScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _previewScroll.Margin = new Thickness(0, 13, 0, 0);
            _previewScroll.Focusable = false;
            _previewBody = Ui.Text("", 13, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _previewBody.TextWrapping = TextWrapping.Wrap;
            _previewBody.LineHeight = 21.5;
            _previewScroll.Content = _previewBody;
            Grid.SetRow(_previewScroll, 2);
            inner.Children.Add(_previewScroll);

            _previewActions = new WrapPanel();
            _previewActions.Margin = new Thickness(0, 14, 0, 0);
            Grid.SetRow(_previewActions, 3);
            inner.Children.Add(_previewActions);

            _previewContent.Children.Add(inner);
            _previewHost.Children.Add(_previewContent);

            StackPanel empty = new StackPanel();
            empty.VerticalAlignment = VerticalAlignment.Center;
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            TextBlock emptyIcon = Ui.Text(((char)0xE8A5).ToString(), 24, _p.TextTertiary, FontWeights.Normal, Ui.FontIcon);
            emptyIcon.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(emptyIcon);
            TextBlock emptyText = Ui.Text("选择一条提示词\n查看完整内容和操作", 13, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            emptyText.TextAlignment = TextAlignment.Center;
            emptyText.LineHeight = 22;
            emptyText.Margin = new Thickness(0, 12, 0, 0);
            empty.Children.Add(emptyText);
            _previewHost.Children.Add(empty);
            _previewEmpty = empty;

            return _previewHost;
        }

        private FrameworkElement _previewEmpty;
        private TextBlock _filterInfo;

        // ------------------------------------------------------------------
        // Palette-aware controls
        // ------------------------------------------------------------------

        private Border Card(UIElement child, double padding, double radius)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(radius);
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = new SolidColorBrush(_p.IsDark
                ? Color.FromArgb(42, 255, 255, 255)
                : Color.FromArgb(120, 255, 255, 255));
            b.Background = Ui.Lin(_p.CardTop, _p.CardBottom, 90);
            b.Padding = new Thickness(padding);
            if (child != null) b.Child = child;
            return b;
        }

        private TextBlock SectionLabel(string text)
        {
            TextBlock t = Ui.Text(text, 11.5, _p.TextSecondary, FontWeights.SemiBold, Ui.FontUi);
            t.Margin = new Thickness(9, 15, 0, 7);
            return t;
        }

        private ModernButton SmallButton(string text, bool primary, Action click)
        {
            ModernButton b = new ModernButton(_p, text, primary);
            b.Height = 30;
            b.Padding = new Thickness(11, 0, 11, 0);
            b.Click += delegate { if (click != null) click(); };
            return b;
        }

        private void AddToolTipStyle()
        {
            Style style = new Style(typeof(ToolTip));
            ControlTemplate template = new ControlTemplate(typeof(ToolTip));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new SolidColorBrush(_p.IsDark
                ? Color.FromArgb(248, 24, 27, 36)
                : Color.FromArgb(250, 253, 253, 255)));
            border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(_p.IsDark
                ? Color.FromArgb(42, 255, 255, 255)
                : Color.FromArgb(36, 0, 0, 0)));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            border.SetValue(Border.PaddingProperty, new Thickness(8, 4, 8, 5));
            FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            border.AppendChild(presenter);
            template.VisualTree = border;
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            style.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(_p.TextPrimary)));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 11.5));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, Ui.FontUi));
            Resources.Add(typeof(ToolTip), style);
            ToolTipService.SetInitialShowDelay(this, 380);
        }

        // ------------------------------------------------------------------
        // List template and chrome refresh
        // ------------------------------------------------------------------

        private DataTemplate BuildPromptTemplate()
        {
            DataTemplate template = new DataTemplate(typeof(PromptItem));
            FrameworkElementFactory root = new FrameworkElementFactory(typeof(Border));
            root.SetValue(Border.PaddingProperty, new Thickness(10, 9, 12, 9));

            FrameworkElementFactory dock = new FrameworkElementFactory(typeof(DockPanel));
            dock.SetValue(DockPanel.LastChildFillProperty, true);

            FrameworkElementFactory star = new FrameworkElementFactory(typeof(TextBlock));
            star.Name = "Star";
            star.SetBinding(TextBlock.TextProperty, new Binding("FavoriteGlyph"));
            star.SetValue(TextBlock.FontFamilyProperty, Ui.FontIcon);
            star.SetValue(TextBlock.FontSizeProperty, 12.5);
            star.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(_p.TextSecondary));
            star.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            star.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));
            star.SetValue(DockPanel.DockProperty, Dock.Left);
            dock.AppendChild(star);

            FrameworkElementFactory text = new FrameworkElementFactory(typeof(StackPanel));
            text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            FrameworkElementFactory title = new FrameworkElementFactory(typeof(TextBlock));
            title.SetBinding(TextBlock.TextProperty, new Binding("DisplayTitle"));
            title.SetValue(TextBlock.FontSizeProperty, 14.0);
            title.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            title.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(_p.TextPrimary));
            title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.AppendChild(title);

            FrameworkElementFactory meta = new FrameworkElementFactory(typeof(TextBlock));
            meta.SetBinding(TextBlock.TextProperty, new Binding("MetaText"));
            meta.SetValue(TextBlock.FontSizeProperty, 11.5);
            meta.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(_p.TextSecondary));
            meta.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            meta.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 3, 0, 0));
            text.AppendChild(meta);

            FrameworkElementFactory preview = new FrameworkElementFactory(typeof(TextBlock));
            preview.SetBinding(TextBlock.TextProperty, new Binding("Preview"));
            preview.SetValue(TextBlock.FontSizeProperty, 12.5);
            preview.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(_p.TextSecondary));
            preview.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            preview.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 3, 0, 0));
            text.AppendChild(preview);

            FrameworkElementFactory sourceTag = new FrameworkElementFactory(typeof(Border));
            sourceTag.Name = "SourceTag";
            sourceTag.SetValue(DockPanel.DockProperty, Dock.Right);
            sourceTag.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            sourceTag.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
            sourceTag.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            sourceTag.SetValue(Border.PaddingProperty, new Thickness(7, 2, 7, 3));
            sourceTag.SetValue(Border.BackgroundProperty,
                new SolidColorBrush(Ui.Alpha(_p.Accent2, _p.IsDark ? (byte)30 : (byte)22)));
            FrameworkElementFactory sourceText = new FrameworkElementFactory(typeof(TextBlock));
            sourceText.Name = "SourceText";
            sourceText.SetBinding(TextBlock.TextProperty, new Binding("SourceLabel"));
            sourceText.SetValue(TextBlock.FontSizeProperty, 10.5);
            sourceText.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            sourceText.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(_p.Accent2));
            sourceTag.AppendChild(sourceText);
            dock.AppendChild(sourceTag);
            dock.AppendChild(text);

            root.AppendChild(dock);
            template.VisualTree = root;

            DataTrigger favorite = new DataTrigger();
            favorite.Binding = new Binding("IsFavorite");
            favorite.Value = true;
            favorite.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(_p.Accent), "Star"));
            template.Triggers.Add(favorite);

            DataTrigger online = new DataTrigger();
            online.Binding = new Binding("IsTransient");
            online.Value = true;
            online.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(_p.Warning), "SourceText"));
            template.Triggers.Add(online);
            return template;
        }

        private Style BuildPromptContainerStyle()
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

        // ------------------------------------------------------------------
        // Data
        // ------------------------------------------------------------------

        private string ViewScope
        {
            get
            {
                if (_view == "favorite") return "favorite";
                if (_view == "plaza") return "community";
                return "mine";
            }
        }

        private void ReloadAll()
        {
            ReloadAll(false);
        }

        private void ReloadAll(bool keepSelection)
        {
            if (_disposed) return;
            if (!keepSelection) _selectedId = _selected == null ? null : _selected.Id;
            RefreshHeader();
            RefreshNav();
            RefreshCategories();
            RefreshModeCard();
            RefreshSources();
            ReloadList();
        }

        private void ReloadList()
        {
            if (_disposed) return;
            string keepId = _selectedId;
            _items = _library.Search(_query, ViewScope, _category, _source, 400);
            _loadingList = true;
            _list.ItemsSource = _items;
            _loadingList = false;
            _selected = null;
            if (_items.Count > 0)
            {
                int selectedIndex = 0;
                if (!string.IsNullOrEmpty(keepId))
                {
                    for (int i = 0; i < _items.Count; i++)
                    {
                        if (string.Equals(_items[i].Id, keepId, StringComparison.OrdinalIgnoreCase))
                        {
                            selectedIndex = i;
                            break;
                        }
                    }
                }
                _list.SelectedIndex = selectedIndex;
                _selected = _items[selectedIndex];
                _selectedId = _selected.Id;
                try { _list.ScrollIntoView(_selected); } catch { }
            }
            UpdateEmptyState();
            UpdatePreview();
            UpdateFilterInfo();
        }

        private void UpdateEmptyState()
        {
            bool empty = _items.Count == 0;
            _emptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            _list.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            if (!empty) return;

            _emptyActions.Children.Clear();
            string title;
            string hint;
            if (_view == "plaza")
            {
                if (_library.IsOffMode)
                {
                    title = "社区词库已关闭";
                    hint = "在设置 → 提示词中切换为本地同步或在线搜索。";
                    _emptyActions.Children.Add(SmallButton("打开设置", true, delegate { _host.ShowSettings(); }));
                }
                else if (_library.IsOnlineMode && _onlineLoading)
                {
                    title = "正在加载在线词库…";
                    hint = "首次加载约 5 MB，不会写入本地磁盘。";
                }
                else if (_library.IsOnlineMode && _library.OnlineCount == 0)
                {
                    title = "在线词库未加载";
                    hint = "检查网络后重试，或切换到本地同步模式。";
                    _emptyActions.Children.Add(SmallButton("重新加载", true, delegate { EnsureOnline(); }));
                }
                else if (!_library.IsOnlineMode && _library.CommunityCount == 0)
                {
                    title = "还没有社区词库";
                    hint = "同步 prompts.chat、ChatGPT-Shortcut 与 AI 科研写作，浏览开源社区提示词。";
                    _emptyActions.Children.Add(SmallButton("立即同步", true, delegate { SyncOrRefresh(); }));
                }
                else
                {
                    title = "没有匹配的提示词";
                    hint = "换个关键词，或清除分类和来源筛选。";
                    _emptyActions.Children.Add(SmallButton("清除筛选", false, delegate { ClearFilters(); }));
                }
            }
            else if (_view == "favorite")
            {
                title = "还没有收藏";
                hint = "在词条右侧点星标，之后可以从这里快速找到。";
            }
            else
            {
                title = _library.LocalCount == 0 ? "还没有自己的提示词" : "没有匹配的提示词";
                hint = _library.LocalCount == 0
                    ? "新建一条，或从提示词广场加入社区词条。"
                    : "换个关键词，或清除分类筛选。";
                _emptyActions.Children.Add(SmallButton(
                    _library.LocalCount == 0 ? "新建提示词" : "清除筛选",
                    true,
                    delegate
                    {
                        if (_library.LocalCount == 0) NewPrompt();
                        else ClearFilters();
                    }));
            }
            _emptyTitle.Text = title;
            _emptyHint.Text = hint;
        }

        private void ClearFilters()
        {
            _query = "";
            _category = "";
            _source = "";
            if (_search != null && !string.IsNullOrEmpty(_search.Box.Text)) _search.Box.Text = "";
            ReloadAll();
        }

        private void UpdatePreview()
        {
            if (_selected == null)
            {
                _previewContent.Visibility = Visibility.Collapsed;
                _previewEmpty.Visibility = Visibility.Visible;
                return;
            }

            _previewContent.Visibility = Visibility.Visible;
            _previewEmpty.Visibility = Visibility.Collapsed;
            _previewTitle.Text = _selected.Title ?? "未命名提示词";
            _previewMeta.Children.Clear();
            _previewMeta.Children.Add(TagWithMargin(_selected.Category ?? "通用",
                _selected.IsLocal ? _p.Accent : _p.Accent2));
            _previewMeta.Children.Add(TagWithMargin(
                _selected.Transient ? "在线 · 不保存" : _selected.SourceLabel,
                _selected.IsLocal ? _p.Accent2 : _p.Accent));
            if (!_selected.IsLocal && !string.IsNullOrEmpty(_selected.LanguageLabel))
                _previewMeta.Children.Add(TagWithMargin(_selected.LanguageLabel, _p.TextSecondary));
            if (!string.IsNullOrEmpty(_selected.Trigger))
                _previewMeta.Children.Add(TagWithMargin(":" + _selected.Trigger, _p.Warning));
            if (!string.IsNullOrEmpty(_selected.OriginLabel))
                _previewMeta.Children.Add(TagWithMargin(_selected.OriginLabel, _p.TextSecondary));
            if (_selected.UseCount > 0)
                _previewMeta.Children.Add(TagWithMargin("用过 " + _selected.UseCount + " 次", _p.TextSecondary));

            string body = _selected.Body ?? "";
            string description = _selected.Description ?? "";
            _previewBody.Text = string.IsNullOrEmpty(description)
                ? body : description + "\n\n" + body;
            if (_previewScroll != null) _previewScroll.ScrollToTop();
            _previewActions.Children.Clear();
            if (_selected.IsLocal)
            {
                _previewActions.Children.Add(PreviewButton("复制内容", true, delegate { CopySelected(); }));
                _previewActions.Children.Add(PreviewButton("编辑", false, delegate { EditSelected(); }));
                _previewActions.Children.Add(PreviewIcon(_selected.FavoriteGlyph,
                    _selected.Favorite ? "取消收藏" : "收藏",
                    delegate { ToggleSelectedFavorite(); }));
                _previewActions.Children.Add(PreviewIcon(((char)0xE74D).ToString(), "删除", delegate { DeleteSelected(); }));
            }
            else
            {
                _previewActions.Children.Add(PreviewButton("加入我的提示词", true, delegate { AddSelected(false); }));
                _previewActions.Children.Add(PreviewButton("复制", false, delegate { CopySelected(); }));
                if (_selected.Transient)
                {
                    _previewActions.Children.Add(PreviewIcon(((char)0xE734).ToString(),
                        "收藏并加入", delegate { AddSelected(true); }));
                }
                else if (!_library.IsOnlineMode)
                {
                    _previewActions.Children.Add(PreviewIcon(_selected.FavoriteGlyph,
                        _selected.Favorite ? "取消收藏" : "收藏",
                        delegate { ToggleSelectedFavorite(); }));
                }
            }
        }

        private Border PreviewButton(string text, bool primary, Action click)
        {
            ModernButton b = new ModernButton(_p, text, primary);
            b.Height = 32;
            b.Padding = new Thickness(12, 0, 12, 0);
            b.Margin = new Thickness(0, 0, 7, 7);
            b.Click += delegate { if (click != null) click(); };
            return b;
        }

        private Border PreviewIcon(string glyph, string tooltip, Action click)
        {
            Border b = Ui.IconGlyphButton(_p, glyph, tooltip, click, 32);
            b.Margin = new Thickness(0, 0, 3, 7);
            return b;
        }

        private Border TagWithMargin(string text, Color color)
        {
            Border b = Ui.Tag(_p, string.IsNullOrEmpty(text) ? "通用" : text, color);
            b.Margin = new Thickness(0, 0, 5, 5);
            return b;
        }

        private void OnLibraryChanged()
        {
            if (_disposed) return;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (_disposed) return;
                ReloadAll(true);
            }));
        }

        public void RefreshFromHost()
        {
            if (_disposed) return;
            ReloadAll(true);
            if (_library.IsOnlineMode && _library.OnlineCount == 0 &&
                !_host.IsOnlinePromptsLoading && !_onlineLoading) EnsureOnline();
        }

        private void EnsureOnline()
        {
            if (_onlineLoading || !_library.IsOnlineMode) return;
            _onlineLoading = true;
            UpdateEmptyState();
            RefreshHeader();
            SetStatus("正在从网络加载在线词库…");
            _host.EnsureOnlinePrompts(delegate(bool ok, string message)
            {
                if (_disposed) return;
                _onlineLoading = false;
                if (!ok && !string.IsNullOrEmpty(message)) SetStatus(message);
                else if (ok) SetStatus("在线词库已就绪");
                ReloadAll(true);
            });
        }

        // ------------------------------------------------------------------
        // Sidebar and header
        // ------------------------------------------------------------------

        private void RefreshHeader()
        {
            if (_title == null) return;
            string title;
            string subtitle;
            if (_view == "favorite")
            {
                title = "收藏";
                subtitle = _library.FavoriteCount + " 条 · 收藏的提示词";
            }
            else if (_view == "plaza")
            {
                title = "提示词广场";
                if (_library.IsOffMode) subtitle = "社区词库已关闭";
                else if (_library.IsOnlineMode)
                    subtitle = (_onlineLoading ? "正在加载" : _library.OnlineCount + " 条") +
                        " · 在线加载，不写入本地磁盘";
                else subtitle = _library.CommunityCount + " 条 · 来自 " + EnabledSourceSummary();
            }
            else
            {
                title = "我的提示词";
                subtitle = _library.LocalCount + " 条 · 搜索、编辑和整理你的常用指令";
            }
            _title.Text = title;
            _subtitle.Text = subtitle;
            if (_newButton != null) _newButton.Visibility = Visibility.Visible;
            if (_syncButton != null)
            {
                TextBlock tb = _syncButton.Child as TextBlock;
                if (tb != null) tb.Text = SyncLabel();
                _syncButton.Visibility = _library.IsOffMode ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        private string SyncLabel()
        {
            if (_library.IsOnlineMode) return "刷新在线词库";
            return "同步词库";
        }

        private string EnabledSourceSummary()
        {
            if (_config == null || _config.Sources == null) return "社区词库";
            List<string> names = new List<string>();
            for (int i = 0; i < _config.Sources.Count; i++)
            {
                PromptSourceConfig source = _config.Sources[i];
                if (source != null && source.Enabled && !string.IsNullOrEmpty(source.Name))
                    names.Add(source.Name);
            }
            if (names.Count == 0) return "社区词库";
            return string.Join("、", names.ToArray());
        }

        private void RefreshNav()
        {
            if (_navStack == null) return;
            _navStack.Children.Clear();
            _navStack.Children.Add(NavRow("mine", "我的提示词", 0xE8A5, _library.LocalCount));
            _navStack.Children.Add(NavRow("favorite", "收藏", 0xE734, _library.FavoriteCount));
            int plazaCount = _library.IsOffMode ? 0 : _library.CommunityCount;
            _navStack.Children.Add(NavRow("plaza", "提示词广场", 0xE774, plazaCount));
        }

        private Border NavRow(string view, string label, int glyphCode, int count)
        {
            bool selected = string.Equals(_view, view, StringComparison.OrdinalIgnoreCase);
            Border row = new Border();
            row.Height = 38;
            row.CornerRadius = new CornerRadius(9);
            row.Padding = new Thickness(10, 0, 8, 0);
            row.Margin = new Thickness(0, 1, 0, 1);
            row.Cursor = Cursors.Hand;
            SolidColorBrush bg = new SolidColorBrush(selected ? _p.AccentSoft : Colors.Transparent);
            row.Background = bg;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock icon = Ui.Text(((char)glyphCode).ToString(), 14,
                selected ? _p.Accent : _p.TextSecondary, FontWeights.Normal, Ui.FontIcon);
            icon.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(icon);
            TextBlock text = Ui.Text(label, 13, selected ? _p.TextPrimary : _p.TextSecondary,
                selected ? FontWeights.Medium : FontWeights.Normal, Ui.FontUi);
            text.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            TextBlock n = Ui.Text(count > 0 ? count.ToString() : "",
                11, selected ? _p.Accent : _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            n.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(n, 2);
            g.Children.Add(n);
            row.Child = g;

            row.MouseEnter += delegate { if (!selected) Ui.AnimateColor(bg, _p.SurfaceHover, 100); };
            row.MouseLeave += delegate { if (!selected) Ui.AnimateColor(bg, Colors.Transparent, 140); };
            row.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                SetView(view);
            };
            return row;
        }

        public void ShowView(string view)
        {
            if (_disposed) return;
            SetView(view);
        }

        private void SetView(string view)
        {
            if (string.Equals(_view, view, StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrEmpty(_category) && string.IsNullOrEmpty(_source)) return;
            _view = view;
            _category = "";
            _source = "";
            _selectedId = null;
            _selected = null;
            ReloadAll();
            if (view == "plaza" && _library.IsOnlineMode && _library.OnlineCount == 0) EnsureOnline();
        }

        private void RefreshCategories()
        {
            if (_categoryStack == null) return;
            _categoryStack.Children.Clear();
            List<PromptCategoryCount> categories = _library.Categories(ViewScope);
            int total = 0;
            for (int i = 0; i < categories.Count; i++) total += categories[i].Count;

            _categoryStack.Children.Add(CategoryRow("全部分类", "", total));
            for (int i = 0; i < categories.Count; i++)
                _categoryStack.Children.Add(CategoryRow(categories[i].Name, categories[i].Name, categories[i].Count));
        }

        private Border CategoryRow(string label, string value, int count)
        {
            bool selected = string.Equals(_category ?? "", value ?? "", StringComparison.OrdinalIgnoreCase);
            Border row = new Border();
            row.Height = 32;
            row.CornerRadius = new CornerRadius(8);
            row.Padding = new Thickness(10, 0, 9, 0);
            row.Margin = new Thickness(0, 1, 0, 1);
            row.Cursor = Cursors.Hand;
            SolidColorBrush bg = new SolidColorBrush(selected ? _p.AccentSoft : Colors.Transparent);
            row.Background = bg;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Border dot = new Border();
            dot.Width = 4;
            dot.Height = 4;
            dot.CornerRadius = new CornerRadius(2);
            dot.VerticalAlignment = VerticalAlignment.Center;
            dot.Margin = new Thickness(0, 0, 8, 0);
            dot.Background = new SolidColorBrush(selected ? _p.Accent : _p.TextSecondary);
            dot.Opacity = selected ? 1 : 0.7;
            g.Children.Add(dot);
            TextBlock text = Ui.Text(label, 12, selected ? _p.TextPrimary : _p.TextSecondary,
                selected ? FontWeights.Medium : FontWeights.Normal, Ui.FontUi);
            text.VerticalAlignment = VerticalAlignment.Center;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            TextBlock n = Ui.Text(count.ToString(), 11, selected ? _p.Accent : _p.TextSecondary,
                FontWeights.Normal, Ui.FontUi);
            n.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(n, 2);
            g.Children.Add(n);
            row.Child = g;

            row.MouseEnter += delegate { if (!selected) Ui.AnimateColor(bg, _p.SurfaceHover, 100); };
            row.MouseLeave += delegate { if (!selected) Ui.AnimateColor(bg, Colors.Transparent, 140); };
            row.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _category = value ?? "";
                ReloadAll(true);
            };
            return row;
        }

        private void RefreshModeCard()
        {
            if (_modeHost == null) return;
            _modeHost.Children.Clear();
            Border card = Card(null, 11, 10);
            StackPanel sp = new StackPanel();
            TextBlock label = Ui.Text("词库模式", 12, _p.TextSecondary, FontWeights.SemiBold, Ui.FontUi);
            sp.Children.Add(label);
            string value;
            string detail;
            if (_library.IsOffMode)
            {
                value = "已关闭";
                detail = "仅使用我的提示词";
            }
            else if (_library.IsOnlineMode)
            {
                value = "在线搜索";
                detail = _library.OnlineCount + " 条 · 不写入本地磁盘";
            }
            else
            {
                value = "本地同步";
                long bytes = _library.CommunityDiskBytes;
                detail = _library.CommunityCount + " 条" +
                    (bytes > 0 ? " · 缓存 " + FormatBytes(bytes) : " · 尚未同步");
            }
            TextBlock v = Ui.Text(value, 13, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi);
            v.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(v);
            TextBlock d = Ui.Text(detail, 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            d.Margin = new Thickness(0, 3, 0, 0);
            d.TextWrapping = TextWrapping.Wrap;
            sp.Children.Add(d);
            ModernButton settings = new ModernButton(_p, "管理来源", false);
            settings.Height = 32;
            settings.Margin = new Thickness(0, 9, 0, 0);
            settings.Click += delegate { _host.ShowSettings(); };
            sp.Children.Add(settings);
            card.Child = sp;
            _modeHost.Children.Add(card);

            if (_footerInfo != null)
            {
                if (_library.IsOffMode) _footerInfo.Text = "仅我的 · " + _library.LocalCount + " 条";
                else if (_library.IsOnlineMode) _footerInfo.Text = "在线模式 · 不占用本地磁盘";
                else _footerInfo.Text = "本地模式 · 社区缓存 " + FormatBytes(_library.CommunityDiskBytes);
            }
        }

        private void RefreshSources()
        {
            if (_sourceRow == null) return;
            _sourceRow.Children.Clear();
            bool show = _view == "plaza" || (_view == "favorite" && _library.CommunityCount > 0);
            if (!show || _library.IsOffMode) { _source = ""; return; }

            List<PromptSourceConfig> sources = _config.Sources;
            bool stillThere = string.IsNullOrEmpty(_source);
            if (!stillThere && sources != null)
            {
                for (int i = 0; i < sources.Count; i++)
                    if (sources[i] != null && sources[i].Enabled &&
                        string.Equals(sources[i].Id, _source, StringComparison.OrdinalIgnoreCase)) { stillThere = true; break; }
            }
            if (!stillThere) _source = "";

            _sourceRow.Children.Add(SourceChip("全部来源", ""));
            if (sources != null)
            {
                for (int i = 0; i < sources.Count; i++)
                {
                    PromptSourceConfig src = sources[i];
                    if (src == null || !src.Enabled) continue;
                    _sourceRow.Children.Add(SourceChip(src.Name, src.Id));
                }
            }
        }

        private Border SourceChip(string label, string value)
        {
            bool selected = string.Equals(_source ?? "", value ?? "", StringComparison.OrdinalIgnoreCase);
            Border chip = new Border();
            chip.Height = 32;
            chip.CornerRadius = new CornerRadius(8);
            chip.Padding = new Thickness(12, 0, 12, 0);
            chip.Margin = new Thickness(0, 0, 6, 0);
            chip.Cursor = Cursors.Hand;
            SolidColorBrush bg = new SolidColorBrush(selected ? AppSkin.Ink(_p) : Colors.Transparent);
            chip.Background = bg;
            chip.BorderThickness = new Thickness(1);
            chip.BorderBrush = new SolidColorBrush(Colors.Transparent);
            TextBlock text = Ui.Text(label, 12, selected ? AppSkin.OnInk(_p) : _p.TextSecondary,
                selected ? FontWeights.Medium : FontWeights.Normal, Ui.FontUi);
            text.VerticalAlignment = VerticalAlignment.Center;
            chip.Child = text;
            chip.MouseEnter += delegate { if (!selected) Ui.AnimateColor(bg, _p.SurfaceHover, 100); };
            chip.MouseLeave += delegate { if (!selected) Ui.AnimateColor(bg, Colors.Transparent, 140); };
            chip.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _source = value ?? "";
                ReloadAll(true);
            };
            return chip;
        }

        private void UpdateFilterInfo()
        {
            if (_filterInfo == null) return;
            List<string> parts = new List<string>();
            if (!string.IsNullOrEmpty(_category)) parts.Add(_category);
            if (!string.IsNullOrEmpty(_source) && _config.Sources != null)
            {
                for (int i = 0; i < _config.Sources.Count; i++)
                {
                    if (_config.Sources[i] != null &&
                        string.Equals(_config.Sources[i].Id, _source, StringComparison.OrdinalIgnoreCase))
                    {
                        parts.Add(_config.Sources[i].Name);
                        break;
                    }
                }
            }
            if (!string.IsNullOrEmpty((_query ?? "").Trim())) parts.Add("搜索“" + _query.Trim() + "”");
            string count = _items.Count >= 400 ? "显示前 400 条 · 用搜索缩小范围" : _items.Count + " 条";
            _filterInfo.Text = parts.Count == 0 ? count : count + " · 筛选：" + string.Join(" · ", parts.ToArray());
        }

        // ------------------------------------------------------------------
        // Actions
        // ------------------------------------------------------------------

        private void PrimaryAction(PromptItem item)
        {
            if (item == null) return;
            if (item.IsLocal) EditPrompt(item);
            else AddToMine(item, false);
        }

        private void NewPrompt()
        {
            PromptItem result;
            if (PromptEditorDialog.ShowResult(this, _p, _library, null, out result))
            {
                _view = "mine";
                _category = "";
                _source = "";
                _selectedId = result == null ? null : result.Id;
                ReloadAll(true);
                SetStatus("已创建提示词");
            }
        }

        private void EditSelected()
        {
            if (_selected != null) EditPrompt(_selected);
        }

        private void EditPrompt(PromptItem item)
        {
            if (item == null || !item.IsLocal) return;
            PromptItem result;
            if (PromptEditorDialog.ShowResult(this, _p, _library, item, out result))
            {
                _selectedId = result == null ? item.Id : result.Id;
                ReloadAll(true);
                SetStatus("已保存修改");
            }
        }

        private void DeleteSelected()
        {
            PromptItem item = _selected;
            if (item == null || !item.IsLocal) return;
            if (!ConfirmDialog.Show(this, _p, "删除提示词",
                "确定删除“" + (item.Title ?? "未命名提示词") + "”吗？此操作不可撤销。", "删除", true))
                return;
            _library.Delete(item);
            _selected = null;
            _selectedId = null;
            ReloadAll();
            SetStatus("已删除提示词");
        }

        private void ToggleSelectedFavorite()
        {
            PromptItem item = _selected;
            if (item == null) return;
            if (item.Transient)
            {
                AddToMine(item, true);
                return;
            }
            _library.ToggleFavorite(item);
            _selectedId = item.Id;
            ReloadAll(true);
        }

        private void AddSelected(bool favorite)
        {
            if (_selected != null) AddToMine(_selected, favorite);
        }

        private void AddToMine(PromptItem item, bool favorite)
        {
            if (item == null) return;
            if (item.IsLocal) return;
            bool created;
            PromptItem local = _library.CopyToLocal(item, favorite, out created);
            if (local == null) return;
            _view = "mine";
            _category = "";
            _source = "";
            _selectedId = local.Id;
            ReloadAll(true);
            SetStatus(created ? "已加入我的提示词" : "这条提示词已在我的词库中");
        }

        private void CopySelected()
        {
            if (_selected == null) return;
            if (TryCopy(_selected.Body)) SetStatus("已复制到剪贴板");
            else SetStatus("剪贴板正被其它程序占用，请重试");
        }

        private static bool TryCopy(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    Clipboard.SetText(text);
                    return true;
                }
                catch
                {
                    System.Threading.Thread.Sleep(14);
                }
            }
            return false;
        }

        private void SyncOrRefresh()
        {
            if (_library.IsOffMode) return;
            if (_library.IsOnlineMode)
            {
                SetStatus("正在刷新在线词库…");
                _onlineLoading = true;
                UpdateEmptyState();
                RefreshHeader();
                _host.RefreshOnlinePrompts(delegate(bool ok, string message)
                {
                    if (_disposed) return;
                    _onlineLoading = false;
                    if (!string.IsNullOrEmpty(message)) SetStatus(message);
                    ReloadAll(true);
                });
            }
            else
            {
                SetStatus("正在同步社区词库…");
                _host.SyncPrompts(delegate(bool ok, string message)
                {
                    if (_disposed) return;
                    if (!string.IsNullOrEmpty(message)) SetStatus(message);
                    ReloadAll(true);
                });
            }
        }

        // ------------------------------------------------------------------
        // Host events
        // ------------------------------------------------------------------

        private void OnSyncProgress(string message)
        {
            if (_disposed) return;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (!_disposed && !string.IsNullOrEmpty(message)) SetStatus(message);
            }));
        }

        private void OnSyncCompleted(bool ok, string message)
        {
            if (_disposed) return;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (_disposed) return;
                _onlineLoading = false;
                if (!string.IsNullOrEmpty(message)) SetStatus(message);
                ReloadAll(true);
            }));
        }

        private void SetStatus(string text)
        {
            if (_statusText == null) return;
            _statusText.Text = text ?? "";
            if (_statusTimer == null)
            {
                _statusTimer = new DispatcherTimer();
                _statusTimer.Interval = TimeSpan.FromSeconds(4.5);
                _statusTimer.Tick += delegate
                {
                    _statusTimer.Stop();
                    if (_statusText != null && !_statusText.Text.StartsWith("正在", StringComparison.Ordinal))
                        _statusText.Text = "";
                };
            }
            _statusTimer.Stop();
            _statusTimer.Start();
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "0 MB";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";
        }
    }
}
