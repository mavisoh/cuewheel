using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CopilotRadial
{
    internal enum SettingsPage
    {
        Agents,
        Prompts,
        PromptLibrary,
        Bindings,
        Appearance,
        General
    }

    internal sealed class SettingsWindow : Window
    {
        private readonly IAppHost _host;
        private Palette _p;
        private SettingsPage _page = SettingsPage.Agents;

        private Grid _sidebarHost;
        private StackPanel _navStack;
        private StackPanel _sidebarFooter;
        private StackPanel _pageStack;
        private ScrollViewer _scroll;
        private Border _scrollThumb;
        private Grid _scrollBarHost;
        private bool _thumbDragging;
        private double _thumbDragStartY;
        private double _thumbDragStartOffset;
        private TextBlock _pageTitle;
        private TextBlock _pageSubtitle;
        private Border _overlay;
        private Border _overlayCard;
        private TextBlock _overlayTitle;
        private TextBlock _overlayHint;
        private TextBlock _overlayKey;
        private bool _learning;
        private bool _learningAlternate;
        private bool _learningPrompt;
        private string _promptSyncMessage = "";
        private string _promptQuery = "";
        private StackPanel _promptLocalHost;
        private TextBlock _promptSyncHint;
        private DispatcherTimer _saveTimer;
        private bool _disposed;
        private bool _introStarted;
        private double _restTop;
        private HwndSource _source;

        private const string NoDragTag = "no-drag";
        private Border _dropLine;
        private Grid _agentListHost;
        private readonly List<FrameworkElement> _agentRows = new List<FrameworkElement>();
        private readonly List<FrameworkElement> _agentDividers = new List<FrameworkElement>();
        private bool _dragPending;
        private bool _dragging;
        private Point _dragStartPoint;
        private double _dragGrabOffsetY;
        private FrameworkElement _dragRow;
        private AgentConfig _dragAgent;
        private int _dragInsertIndex;
        private int _dragSourceIndex;
        private double _dragPitch;
        private double _dragRowLayoutTop;
        private double[] _dragRowTops;
        private double[] _dragRowShifts;
        private TranslateTransform[] _dragRowTransforms;
        private TranslateTransform _dragLiftTranslate;
        private ScaleTransform _dragLiftScale;
        private Brush _dragOriginalBackground;
        private Effect _dragOriginalEffect;
        private int _dragOriginalZIndex;
        private Transform _dragOriginalTransform;
        private Point _dragOriginalOrigin;
        private DispatcherTimer _dragScrollTimer;

        public SettingsWindow(IAppHost host)
        {
            _host = host;
            _p = AppSkin.Console(Palette.Get(host.Config.Appearance.Theme));

            Title = Brand.SettingsTitle;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;
            Background = Ui.Lin(_p.WindowTop, _p.WindowBottom, 90);
            ResizeMode = ResizeMode.CanResize;
            MinWidth = 1000;
            MinHeight = 640;
            ShowInTaskbar = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = Ui.FontUi;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            SourceInitialized += OnSourceInitialized;

            double targetDpi;
            Rect work = Ui.WorkAreaAtCursor(out targetDpi);
            double w = Math.Min(1280, Math.Max(900, work.Width * 0.72));
            double h = Math.Min(860, Math.Max(600, work.Height * 0.82));
            if (w > work.Width - 56) w = Math.Max(760, work.Width - 56);
            if (h > work.Height - 56) h = Math.Max(500, work.Height - 56);
            w = Math.Max(1000, w);
            h = Math.Max(640, h);
            double leftDip = work.Left + Math.Max(0, (work.Width - w) / 2);
            double topDip = work.Top + Math.Max(0, (work.Height - h) / 2);
            Width = w;
            Height = h;
            // Before the window has a HWND, WPF interprets Left/Top in the
            // primary monitor's DPI context. Use the target monitor's physical
            // pixels for the initial placement, then keep _restTop in DIPs for
            // the intro animation that runs after WM_DPICHANGED.
            Left = leftDip * targetDpi;
            Top = topDip * targetDpi;
            _restTop = topDip;
            if (!host.Config.Appearance.ReduceMotion && SystemParameters.ClientAreaAnimation)
            {
                Top = topDip * targetDpi + 14 * targetDpi;
                Loaded += OnIntroLoaded;
            }

            _host.BindingLearned += OnBindingLearned;
            _host.BindingLearnCancelled += OnBindingLearnCancelled;
            _host.ScanStateChanged += OnScanStateChanged;
            _host.PromptSyncProgress += OnPromptSyncProgress;
            _host.PromptSyncCompleted += OnPromptSyncCompleted;
            Closed += OnClosed;

            BuildAll();
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            ApplyWindowStyle();
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            _source = HwndSource.FromHwnd(hwnd);
            if (_source != null) _source.AddHook(WndProc);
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
                // The native caption and thick frame stay in the window style
                // (DWM only plays the minimize/restore transition for a normal
                // framed window), but the whole window is client area so the
                // custom chrome still fills it edge to edge.
                handled = true;
                return IntPtr.Zero;
            }
            if (msg == Nat.WM_NCHITTEST)
            {
                // The custom chrome has no native frame, so expose the same
                // edge/corner resize zones a normal window would have.
                handled = true;
                return WindowEdge.HitTest(this, lParam, 6);
            }
            return IntPtr.Zero;
        }

        private void OnIntroLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnIntroLoaded;
            if (_introStarted) return;
            _introStarted = true;
            DoubleAnimation rise = new DoubleAnimation(_restTop + 14, _restTop,
                new Duration(TimeSpan.FromMilliseconds(230)));
            rise.EasingFunction = Ui.EaseOutExpo;
            rise.FillBehavior = FillBehavior.Stop;
            BeginAnimation(Window.TopProperty, rise);
            Top = _restTop;
        }

        private void ApplyWindowStyle()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                // A normal framed window gets the DWM minimize/restore
                // transition; a bare WindowStyle=None popup does not. Keep the
                // frame styles and remove the non-client area in WndProc.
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
            }
            catch
            {
            }
        }

        private void OnClosed(object sender, EventArgs e)
        {
            _disposed = true;
            if (_source != null)
            {
                _source.RemoveHook(WndProc);
                _source = null;
            }
            ResetDragState(false);
            if (_learning) _host.CancelLearnBinding();
            if (_saveTimer != null) { _saveTimer.Stop(); _saveTimer = null; }
            _host.BindingLearned -= OnBindingLearned;
            _host.BindingLearnCancelled -= OnBindingLearnCancelled;
            _host.ScanStateChanged -= OnScanStateChanged;
            _host.PromptSyncProgress -= OnPromptSyncProgress;
            _host.PromptSyncCompleted -= OnPromptSyncCompleted;
            _host.NotifyConfigChanged();
        }

        private void OnBindingLearned(TriggerBinding binding)
        {
            _learning = false;
            _learningAlternate = false;
            _learningPrompt = false;
            HideLearnOverlay();
            RefreshFromConfig();
            if (binding != null) _host.ShowToast("快捷键已更新为 " + binding.Describe());
        }

        private void OnBindingLearnCancelled()
        {
            _learning = false;
            _learningAlternate = false;
            _learningPrompt = false;
            HideLearnOverlay();
            RefreshFromConfig();
        }

        private void OnScanStateChanged()
        {
            if (_disposed) return;
            if (_learning) return;
            ShowPage(_page, false);
        }

        private void OnPromptSyncProgress(string message)
        {
            if (_disposed) return;
            _promptSyncMessage = message ?? "";
            if (_promptSyncHint != null) _promptSyncHint.Text = _promptSyncMessage;
        }

        private void OnPromptSyncCompleted(bool ok, string message)
        {
            if (_disposed) return;
            _promptSyncMessage = message ?? "";
            _promptSyncHint = null;
            if (_page == SettingsPage.Prompts || _page == SettingsPage.PromptLibrary)
                ShowPage(_page, false);
            if (!string.IsNullOrEmpty(message)) _host.ShowToast((ok ? "提示词同步完成：" : "提示词同步：") + message);
        }

        public void BeginLearnVisual(bool alternate)
        {
            _learning = true;
            _learningAlternate = alternate;
            _learningPrompt = false;
            ShowLearnOverlay(alternate);
        }

        public void BeginLearnPromptVisual()
        {
            _learning = true;
            _learningAlternate = false;
            _learningPrompt = true;
            ShowLearnOverlay(false);
        }

        public void RefreshFromConfig()
        {
            if (_disposed) return;
            ShowPage(_page, false);
        }

        // ------------------------------------------------------------------
        // Shell
        // ------------------------------------------------------------------

        private void BuildAll()
        {
            _p = AppSkin.Console(Palette.Get(_host.Config.Appearance.Theme));
            Background = Ui.Lin(_p.WindowTop, _p.WindowBottom, 90);
            Resources.Clear();
            AddToolTipStyle();
            FrameworkElement root = BuildRoot();
            root.Opacity = 0;
            Content = root;
            ShowPage(_page, false);
            ApplyWindowStyle();
            Ui.FadeIn(root, 190, 1);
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

        private FrameworkElement BuildRoot()
        {
            Grid outer = new Grid();

            Border shell = new Border();
            shell.Margin = new Thickness(0);
            shell.CornerRadius = new CornerRadius(8);
            shell.BorderThickness = new Thickness(1);
            shell.BorderBrush = new SolidColorBrush(_p.IsDark
                ? Color.FromArgb(32, 255, 255, 255)
                : Color.FromArgb(210, 255, 255, 255));
            shell.Background = Ui.Lin(_p.WindowTop, _p.WindowBottom, 90);
            outer.Children.Add(shell);

            Grid inner = new Grid();
            shell.Child = inner;
            inner.SizeChanged += delegate
            {
                double r = 7;
                inner.Clip = new RectangleGeometry(new Rect(0, 0, inner.ActualWidth, inner.ActualHeight), r, r);
            };

            // A barely-there tonal tint keeps the surface from feeling flat.
            Grid glows = new Grid();
            glows.IsHitTestVisible = false;
            Ellipse glowA = new Ellipse();
            glowA.Width = 560;
            glowA.Height = 560;
            glowA.HorizontalAlignment = HorizontalAlignment.Right;
            glowA.VerticalAlignment = VerticalAlignment.Top;
            glowA.Margin = new Thickness(0, -190, -160, 0);
            glowA.Fill = RadialGlow(_p.WindowGlowA, _p.IsDark ? (byte)18 : (byte)34);
            glows.Children.Add(glowA);

            Ellipse glowB = new Ellipse();
            glowB.Width = 520;
            glowB.Height = 520;
            glowB.HorizontalAlignment = HorizontalAlignment.Left;
            glowB.VerticalAlignment = VerticalAlignment.Bottom;
            glowB.Margin = new Thickness(-180, 0, 0, -220);
            glowB.Fill = RadialGlow(_p.WindowGlowB, _p.IsDark ? (byte)12 : (byte)22);
            glows.Children.Add(glowB);
            inner.Children.Add(glows);

            Grid main = new Grid();
            main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(64) });
            main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            inner.Children.Add(main);

            Grid title = BuildTitleBar();
            Grid.SetRow(title, 0);
            main.Children.Add(title);

            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(252) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(body, 1);
            main.Children.Add(body);

            Border sidebar = new Border();
            sidebar.Background = new SolidColorBrush(_p.SidebarTint);
            sidebar.BorderBrush = new SolidColorBrush(_p.Divider);
            sidebar.BorderThickness = new Thickness(0, 0, 1, 0);
            sidebar.Padding = new Thickness(16, 8, 16, 18);
            _sidebarHost = new Grid();
            sidebar.Child = _sidebarHost;
            Grid.SetColumn(sidebar, 0);
            body.Children.Add(sidebar);

            Grid content = new Grid();
            content.Margin = new Thickness(40, 10, 40, 28);
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            StackPanel header = new StackPanel();
            header.Margin = new Thickness(2, 12, 0, 20);
            _pageTitle = Ui.Text("智能体", 27, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            _pageSubtitle = Ui.Text("", 13, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _pageSubtitle.Margin = new Thickness(0, 7, 0, 0);
            _pageSubtitle.TextWrapping = TextWrapping.Wrap;
            header.Children.Add(_pageTitle);
            header.Children.Add(_pageSubtitle);
            content.Children.Add(header);

            _scroll = new ScrollViewer();
            _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _scroll.PanningMode = PanningMode.VerticalOnly;
            _scroll.Focusable = false;
            _scroll.Margin = new Thickness(0, 0, 4, 0);
            _pageStack = new StackPanel();
            _pageStack.Margin = new Thickness(0, 0, 6, 8);
            _pageStack.HorizontalAlignment = HorizontalAlignment.Stretch;
            _pageStack.MaxWidth = 900;
            _scroll.Content = _pageStack;

            Grid scrollHost = new Grid();
            scrollHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            scrollHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            scrollHost.Children.Add(_scroll);
            _scrollBarHost = BuildScrollBar();
            Grid.SetColumn(_scrollBarHost, 1);
            scrollHost.Children.Add(_scrollBarHost);
            Grid.SetRow(scrollHost, 1);
            content.Children.Add(scrollHost);

            _scroll.ScrollChanged += delegate { UpdateScrollThumb(); };
            scrollHost.SizeChanged += delegate { UpdateScrollThumb(); };

            Grid.SetColumn(content, 1);
            body.Children.Add(content);

            _overlay = BuildLearnOverlay();
            Panel.SetZIndex(_overlay, 50);
            inner.Children.Add(_overlay);

            return outer;
        }

        private RadialGradientBrush RadialGlow(Color color, byte alpha)
        {
            RadialGradientBrush b = new RadialGradientBrush();
            b.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, color.R, color.G, color.B), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(alpha / 3), color.R, color.G, color.B), 0.62));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1));
            b.Freeze();
            return b;
        }

        private Grid BuildTitleBar()
        {
            Grid bar = new Grid();
            bar.Background = Brushes.Transparent;
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(252) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel brand = new StackPanel();
            brand.Orientation = Orientation.Horizontal;
            brand.VerticalAlignment = VerticalAlignment.Center;
            brand.Margin = new Thickness(30, 0, 0, 0);
            FrameworkElement logo = Ui.AppLogoElement(30);
            logo.Margin = new Thickness(0, 0, 10, 0);
            brand.Children.Add(logo);
            TextBlock brandName = Ui.Text(Brand.DisplayName, 14.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            brandName.VerticalAlignment = VerticalAlignment.Center;
            brand.Children.Add(brandName);
            Grid.SetColumn(brand, 0);
            bar.Children.Add(brand);

            StackPanel controls = new StackPanel();
            controls.Orientation = Orientation.Horizontal;
            controls.VerticalAlignment = VerticalAlignment.Center;
            controls.Margin = new Thickness(0, 0, 18, 0);
            Border minimize = WindowButton("", false, delegate { SystemCommands.MinimizeWindow(this); });
            Border close = WindowButton("", true, delegate { Close(); });
            controls.Children.Add(minimize);
            controls.Children.Add(close);
            Grid.SetColumn(controls, 2);
            bar.Children.Add(controls);

            Border drag = new Border();
            drag.Background = Brushes.Transparent;
            drag.Margin = new Thickness(0, 0, 100, 0);
            drag.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState != MouseButtonState.Pressed) return;
                try { DragMove(); }
                catch { }
            };
            Grid.SetColumn(drag, 1);
            bar.Children.Add(drag);

            return bar;
        }

        private Border WindowButton(string glyph, bool close, Action action)
        {
            Border b = new Border();
            b.Width = 34;
            b.Height = 30;
            b.CornerRadius = new CornerRadius(7);
            SolidColorBrush bg = new SolidColorBrush(Colors.Transparent);
            b.Background = bg;
            b.Margin = new Thickness(3, 0, 0, 0);
            b.Cursor = Cursors.Hand;
            TextBlock t = Ui.Text(glyph, 12, _p.TextSecondary, FontWeights.Normal, Ui.FontIcon);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
            SolidColorBrush fg = (SolidColorBrush)t.Foreground;
            Color hover = close
                ? Color.FromArgb(230, 226, 64, 57)
                : (_p.IsDark ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(20, 0, 0, 0));
            b.MouseEnter += delegate
            {
                Ui.AnimateColor(bg, hover, 110);
                Ui.AnimateColor(fg, close ? Colors.White : _p.TextPrimary, 110);
            };
            b.MouseLeave += delegate
            {
                Ui.AnimateColor(bg, Colors.Transparent, 150);
                Ui.AnimateColor(fg, _p.TextSecondary, 150);
            };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (action != null) action();
            };
            return b;
        }

        // ------------------------------------------------------------------
        // Sidebar & pages
        // ------------------------------------------------------------------

        private void ShowPage(SettingsPage page, bool animate)
        {
            if (_pageStack == null || _disposed) return;
            ResetDragState(false);
            _agentRows.Clear();
            _agentDividers.Clear();
            _agentListHost = null;
            _dropLine = null;
            _promptLocalHost = null;
            _promptSyncHint = null;
            _page = page;

            string title;
            string subtitle;
            switch (page)
            {
                case SettingsPage.Prompts:
                    title = "提示词面板";
                    subtitle = "按 Ctrl + Alt + Space 打开悬浮搜索；双击手势可选，但会增加点按延迟。";
                    break;
                case SettingsPage.PromptLibrary:
                    title = "词库与来源";
                    subtitle = "管理我的提示词、导入导出，以及社区词库的存储与来源。";
                    break;
                case SettingsPage.Bindings:
                    title = "按键与手势";
                    subtitle = "点按唤醒默认助手，长按呼出轮盘，松开按键启动所选项。";
                    break;
                case SettingsPage.Appearance:
                    title = "外观";
                    subtitle = "液态玻璃、动态细节与轮盘尺寸，都会随屏幕自动适配。";
                    break;
                case SettingsPage.General:
                    title = "通用";
                    subtitle = "启动、通知与本地配置。";
                    break;
                default:
                    title = "智能体";
                    subtitle = "自动发现本机的 AI 助手，管理轮盘里出现的应用。";
                    break;
            }
            _pageTitle.Text = title;
            _pageSubtitle.Text = subtitle;

            BuildSidebar();

            FrameworkElement content;
            switch (page)
            {
                case SettingsPage.Prompts: content = BuildPromptPanelPage(); break;
                case SettingsPage.PromptLibrary: content = BuildPromptLibraryPage(); break;
                case SettingsPage.Bindings: content = BuildBindingsPage(); break;
                case SettingsPage.Appearance: content = BuildAppearancePage(); break;
                case SettingsPage.General: content = BuildGeneralPage(); break;
                default: content = BuildAgentsPage(); break;
            }

            _pageStack.Children.Clear();
            _pageStack.Children.Add(content);
            if (_scroll != null)
            {
                _scroll.ScrollToTop();
                Dispatcher.BeginInvoke(new Action(UpdateScrollThumb), DispatcherPriority.Background);
            }

            if (animate)
            {
                content.Opacity = 0;
                TranslateTransform tt = new TranslateTransform(0, 10);
                content.RenderTransform = tt;
                Ui.FadeIn(content, 170, 1);
                Ui.AnimateDouble(tt, TranslateTransform.YProperty, 0, 240, Ui.EaseOutExpo);
            }
        }

        private void RefreshAgentsPage()
        {
            double offset = _scroll == null ? 0 : _scroll.VerticalOffset;
            ShowPage(SettingsPage.Agents, false);
            if (_scroll != null)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    try
                    {
                        _scroll.ScrollToVerticalOffset(offset);
                        UpdateScrollThumb();
                    }
                    catch { }
                }), DispatcherPriority.Loaded);
            }
        }

        private void BuildSidebar()
        {
            if (_sidebarHost == null) return;
            _sidebarHost.Children.Clear();
            _sidebarHost.RowDefinitions.Clear();
            _sidebarHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _sidebarHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _sidebarHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _navStack = new StackPanel();
            _navStack.Margin = new Thickness(0, 4, 0, 0);
            AddNavSection(_navStack, "智能体轮盘", true);
            AddNav(_navStack, SettingsPage.Agents, "", "智能体");
            AddNav(_navStack, SettingsPage.Appearance, "", "外观");
            AddNav(_navStack, SettingsPage.Bindings, "", "按键与手势");
            AddNavSection(_navStack, "提示词", false);
            AddNav(_navStack, SettingsPage.Prompts, ((char)0xE8A5).ToString(), "提示词面板");
            AddNav(_navStack, SettingsPage.PromptLibrary, ((char)0xE8F1).ToString(), "词库与来源");
            AddNavSection(_navStack, "发现", false);
            AddNavAction(_navStack, ((char)0xE774).ToString(), "工具与技能榜单",
                delegate { _host.ShowDiscover(); });
            _navStack.Children.Add(Divider(2, 10));
            AddNav(_navStack, SettingsPage.General, "", "通用设置");
            _sidebarHost.Children.Add(_navStack);

            _sidebarFooter = new StackPanel();
            _sidebarFooter.Margin = new Thickness(2, 0, 2, 0);
            _sidebarFooter.Children.Add(Divider(0, 8));

            Border status = new Border();
            status.CornerRadius = new CornerRadius(9);
            status.Padding = new Thickness(9, 7, 9, 7);
            status.Cursor = Cursors.Hand;
            SolidColorBrush statusBg = new SolidColorBrush(Colors.Transparent);
            status.Background = statusBg;
            Grid statusRow = new Grid();
            statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Ellipse dot = new Ellipse();
            dot.Width = 6;
            dot.Height = 6;
            dot.Fill = new SolidColorBrush(_host.IsHookInstalled ? _p.Success : _p.Danger);
            dot.HorizontalAlignment = HorizontalAlignment.Left;
            dot.VerticalAlignment = VerticalAlignment.Center;
            statusRow.Children.Add(dot);
            TextBlock statusText = Ui.Text(_host.IsHookInstalled ? "按键已连接" : "按键不可用",
                11.5, _host.IsHookInstalled ? _p.TextSecondary : _p.Danger, FontWeights.Medium, Ui.FontUi);
            statusText.VerticalAlignment = VerticalAlignment.Center;
            statusText.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(statusText, 1);
            statusRow.Children.Add(statusText);
            status.Child = statusRow;
            status.MouseEnter += delegate { Ui.AnimateColor(statusBg, _p.SurfaceHover, 100); };
            status.MouseLeave += delegate { Ui.AnimateColor(statusBg, Colors.Transparent, 140); };
            status.MouseLeftButtonUp += delegate
            {
                if (_page != SettingsPage.General) ShowPage(SettingsPage.General, true);
            };
            _sidebarFooter.Children.Add(status);
            Grid.SetRow(_sidebarFooter, 2);
            _sidebarHost.Children.Add(_sidebarFooter);
        }

        private void AddNavSection(StackPanel host, string label, bool first)
        {
            TextBlock text = Ui.Text(label, 11.5, _p.TextSecondary, FontWeights.SemiBold, Ui.FontUi);
            text.Margin = new Thickness(12, first ? 6 : 20, 0, 6);
            host.Children.Add(text);
        }

        private void AddNav(StackPanel host, SettingsPage page, string glyph, string label)
        {
            bool selected = _page == page;
            Border item = new Border();
            item.Height = 38;
            item.CornerRadius = new CornerRadius(9);
            item.Padding = new Thickness(12, 0, 10, 0);
            item.Margin = new Thickness(0, 1, 0, 1);
            item.Cursor = Cursors.Hand;
            SolidColorBrush bg = new SolidColorBrush(selected ? _p.AccentSoft : Colors.Transparent);
            item.Background = bg;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(27) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock icon = Ui.Text(glyph, 15, selected ? _p.Accent : _p.TextTertiary, FontWeights.Normal, Ui.FontIcon);
            icon.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(icon);
            TextBlock text = Ui.Text(label, 13, selected ? _p.TextPrimary : _p.TextSecondary,
                selected ? FontWeights.SemiBold : FontWeights.Medium, Ui.FontUi);
            text.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            item.Child = g;
            SolidColorBrush iconBrush = (SolidColorBrush)icon.Foreground;
            SolidColorBrush textBrush = (SolidColorBrush)text.Foreground;
            item.MouseEnter += delegate
            {
                if (!selected)
                {
                    Ui.AnimateColor(bg, _p.SurfaceHover, 110);
                    Ui.AnimateColor(iconBrush, _p.TextPrimary, 110);
                    Ui.AnimateColor(textBrush, _p.TextPrimary, 110);
                }
            };
            item.MouseLeave += delegate
            {
                if (!selected)
                {
                    Ui.AnimateColor(bg, Colors.Transparent, 150);
                    Ui.AnimateColor(iconBrush, _p.TextTertiary, 150);
                    Ui.AnimateColor(textBrush, _p.TextSecondary, 150);
                }
            };
            item.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (_page != page) ShowPage(page, true);
            };
            host.Children.Add(item);
        }

        /// <summary>
        /// A sidebar entry that opens another surface instead of switching the
        /// settings page. Used for the third top-level module, 发现.
        /// </summary>
        private void AddNavAction(StackPanel host, string glyph, string label, Action action)
        {
            Border item = new Border();
            item.Height = 38;
            item.CornerRadius = new CornerRadius(9);
            item.Padding = new Thickness(12, 0, 10, 0);
            item.Margin = new Thickness(0, 1, 0, 1);
            item.Cursor = Cursors.Hand;
            SolidColorBrush bg = new SolidColorBrush(Colors.Transparent);
            item.Background = bg;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(27) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock icon = Ui.Text(glyph, 15, _p.TextTertiary, FontWeights.Normal, Ui.FontIcon);
            icon.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(icon);
            TextBlock text = Ui.Text(label, 13, _p.TextSecondary, FontWeights.Medium, Ui.FontUi);
            text.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            TextBlock arrow = Ui.Text(((char)0xE8A7).ToString(), 9.5, _p.TextTertiary,
                FontWeights.Normal, Ui.FontIcon);
            arrow.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(arrow, 2);
            g.Children.Add(arrow);
            item.Child = g;
            SolidColorBrush iconBrush = (SolidColorBrush)icon.Foreground;
            SolidColorBrush textBrush = (SolidColorBrush)text.Foreground;
            item.MouseEnter += delegate
            {
                Ui.AnimateColor(bg, _p.SurfaceHover, 110);
                Ui.AnimateColor(iconBrush, _p.TextPrimary, 110);
                Ui.AnimateColor(textBrush, _p.TextPrimary, 110);
            };
            item.MouseLeave += delegate
            {
                Ui.AnimateColor(bg, Colors.Transparent, 150);
                Ui.AnimateColor(iconBrush, _p.TextTertiary, 150);
                Ui.AnimateColor(textBrush, _p.TextSecondary, 150);
            };
            item.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                try { action(); } catch { }
            };
            host.Children.Add(item);
        }

        // ------------------------------------------------------------------
        // Shared widgets
        // ------------------------------------------------------------------

        private Grid BuildScrollBar()
        {
            Grid host = new Grid();
            host.Width = 6;
            host.Margin = new Thickness(0, 6, 0, 12);
            host.Background = Brushes.Transparent;
            host.VerticalAlignment = VerticalAlignment.Stretch;
            host.Visibility = Visibility.Collapsed;
            _scrollThumb = new Border();
            _scrollThumb.Width = 4;
            _scrollThumb.CornerRadius = new CornerRadius(2);
            _scrollThumb.Background = new SolidColorBrush(_p.IsDark
                ? Color.FromArgb(115, 255, 255, 255)
                : Color.FromArgb(90, 0, 0, 0));
            _scrollThumb.HorizontalAlignment = HorizontalAlignment.Right;
            _scrollThumb.VerticalAlignment = VerticalAlignment.Top;
            _scrollThumb.Cursor = Cursors.Hand;
            host.Children.Add(_scrollThumb);

            host.MouseEnter += delegate { _scrollThumb.Background = new SolidColorBrush(_p.IsDark ? Color.FromArgb(170, 255, 255, 255) : Color.FromArgb(130, 0, 0, 0)); };
            host.MouseLeave += delegate { _scrollThumb.Background = new SolidColorBrush(_p.IsDark ? Color.FromArgb(115, 255, 255, 255) : Color.FromArgb(90, 0, 0, 0)); };
            _scrollThumb.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton != MouseButton.Left) return;
                e.Handled = true;
                _thumbDragging = true;
                _thumbDragStartY = e.GetPosition(host).Y;
                _thumbDragStartOffset = _scroll == null ? 0 : _scroll.VerticalOffset;
                _scrollThumb.CaptureMouse();
            };
            _scrollThumb.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!_thumbDragging || _scroll == null) return;
                double travel = host.ActualHeight - _scrollThumb.ActualHeight;
                if (travel <= 0) return;
                double dy = e.GetPosition(host).Y - _thumbDragStartY;
                double target = _thumbDragStartOffset + dy / travel * _scroll.ScrollableHeight;
                _scroll.ScrollToVerticalOffset(target);
            };
            _scrollThumb.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (!_thumbDragging) return;
                _thumbDragging = false;
                _scrollThumb.ReleaseMouseCapture();
                e.Handled = true;
            };
            return host;
        }

        private void UpdateScrollThumb()
        {
            if (_scroll == null || _scrollThumb == null || _scrollBarHost == null) return;
            double viewport = _scroll.ViewportHeight;
            double extent = _scroll.ExtentHeight;
            if (extent <= viewport + 1 || viewport <= 0)
            {
                _scrollBarHost.Visibility = Visibility.Collapsed;
                return;
            }
            _scrollBarHost.Visibility = Visibility.Visible;
            double hostH = _scrollBarHost.ActualHeight;
            if (hostH <= 0) hostH = Math.Max(40, viewport - 18);
            double thumbH = Math.Max(28, viewport / extent * hostH);
            if (thumbH > hostH) thumbH = hostH;
            _scrollThumb.Height = thumbH;
            double maxOffset = Math.Max(0, extent - viewport);
            double ratio = maxOffset <= 0 ? 0 : _scroll.VerticalOffset / maxOffset;
            if (ratio < 0) ratio = 0;
            if (ratio > 1) ratio = 1;
            _scrollThumb.Margin = new Thickness(0, ratio * (hostH - thumbH), 0, 0);
        }

        private Border Glass(UIElement child, double padding, double radius)
        {
            Border b = new Border();
            b.Background = new SolidColorBrush(_p.CardTop);
            b.BorderBrush = new SolidColorBrush(_p.CardBorder);
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(radius);
            b.Padding = new Thickness(padding);
            b.Child = child;
            return b;
        }

        private Border GlassWarm(UIElement child)
        {
            Border b = new Border();
            b.Background = new SolidColorBrush(Color.FromArgb(_p.IsDark ? (byte)26 : (byte)18, _p.Warning.R, _p.Warning.G, _p.Warning.B));
            b.BorderBrush = new SolidColorBrush(Color.FromArgb(_p.IsDark ? (byte)70 : (byte)50, _p.Warning.R, _p.Warning.G, _p.Warning.B));
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(14);
            b.Padding = new Thickness(16, 13, 16, 13);
            b.Child = child;
            return b;
        }

        private Border Divider(double top, double bottom)
        {
            Border b = new Border();
            b.Height = 1;
            b.Background = new SolidColorBrush(_p.Divider);
            b.Margin = new Thickness(0, top, 0, bottom);
            return b;
        }

        private TextBlock SectionLabel(string text)
        {
            TextBlock t = Ui.Text(text, 12.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi);
            t.Margin = new Thickness(4, 24, 0, 10);
            return t;
        }

        private TextBlock Muted(string text, double size)
        {
            TextBlock t = Ui.Text(text, size, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            t.TextWrapping = TextWrapping.Wrap;
            t.LineHeight = size * 1.55;
            return t;
        }

        private FrameworkElement ToggleRow(string title, string desc, bool value, Action<bool> changed)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel left = new StackPanel();
            left.VerticalAlignment = VerticalAlignment.Center;
            left.Margin = new Thickness(0, 0, 24, 0);
            TextBlock t = Ui.Text(title, 13, _p.TextPrimary, FontWeights.Medium, Ui.FontUi);
            left.Children.Add(t);
            if (!string.IsNullOrEmpty(desc))
            {
                TextBlock d = Muted(desc, 12);
                d.Margin = new Thickness(0, 4, 0, 0);
                d.Foreground = new SolidColorBrush(_p.TextSecondary);
                left.Children.Add(d);
            }
            g.Children.Add(left);
            ModernToggle toggle = new ModernToggle(_p, value);
            toggle.VerticalAlignment = VerticalAlignment.Center;
            toggle.Changed += changed;
            Grid.SetColumn(toggle, 1);
            g.Children.Add(toggle);
            Border row = new Border();
            row.CornerRadius = new CornerRadius(8);
            row.Padding = new Thickness(16, 13, 16, 13);
            row.Child = g;
            SolidColorBrush rowBg = new SolidColorBrush(Colors.Transparent);
            row.Background = rowBg;
            row.MouseEnter += delegate { Ui.AnimateColor(rowBg, _p.SurfaceHover, 100); };
            row.MouseLeave += delegate { Ui.AnimateColor(rowBg, Colors.Transparent, 160); };
            return row;
        }

        private FrameworkElement StaticRow(string title, string desc, UIElement right)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel left = new StackPanel();
            left.VerticalAlignment = VerticalAlignment.Center;
            left.Margin = new Thickness(0, 0, 20, 0);
            left.Children.Add(Ui.Text(title, 13, _p.TextPrimary, FontWeights.Medium, Ui.FontUi));
            if (!string.IsNullOrEmpty(desc))
            {
                TextBlock d = Muted(desc, 12);
                d.Margin = new Thickness(0, 4, 0, 0);
                d.Foreground = new SolidColorBrush(_p.TextSecondary);
                left.Children.Add(d);
            }
            g.Children.Add(left);
            if (right != null)
            {
                right.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                Grid.SetColumn(right, 1);
                g.Children.Add(right);
            }
            Border row = new Border();
            row.CornerRadius = new CornerRadius(8);
            row.Padding = new Thickness(16, 13, 16, 13);
            row.Child = g;
            return row;
        }

        private ModernButton SmallButton(string text, bool primary, Action click)
        {
            ModernButton b = new ModernButton(_p, text, primary);
            b.Height = 36;
            b.Click += click;
            return b;
        }

        private Border TextLink(string text, Color color, Action click)
        {
            Border b = new Border();
            b.Padding = new Thickness(6, 4, 6, 4);
            b.CornerRadius = new CornerRadius(6);
            b.Cursor = Cursors.Hand;
            SolidColorBrush bg = new SolidColorBrush(Colors.Transparent);
            b.Background = bg;
            b.Child = Ui.Text(text, 12, color, FontWeights.Medium, Ui.FontUi);
            b.MouseEnter += delegate { Ui.AnimateColor(bg, _p.SurfaceHover, 100); };
            b.MouseLeave += delegate { Ui.AnimateColor(bg, Colors.Transparent, 150); };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (click != null) click();
            };
            return b;
        }

        private void AddGap(StackPanel sp, double h)
        {
            if (h <= 0) return;
            Border b = new Border();
            b.Height = h;
            sp.Children.Add(b);
        }

        // ------------------------------------------------------------------
        // Agents page
        // ------------------------------------------------------------------

        private FrameworkElement BuildAgentsPage()
        {
            StackPanel root = new StackPanel();
            if (_host.ShowWelcome) root.Children.Add(BuildWelcome());
            if (!_host.IsHookInstalled) root.Children.Add(BuildHookWarning());
            root.Children.Add(BuildDefaultCard());

            Grid toolbar = new Grid();
            toolbar.Margin = new Thickness(3, 24, 3, 10);
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel titleWrap = new StackPanel();
            titleWrap.Children.Add(Ui.Text("全部智能体", 15, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay));
            TextBlock status = Ui.Text("", 12, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            status.Margin = new Thickness(0, 5, 0, 0);
            status.TextTrimming = TextTrimming.CharacterEllipsis;
            status.Text = _host.IsScanning
                ? "正在扫描…"
                : _host.Config.Agents.Count + " 个智能体 · 拖动任意一行排序";
            titleWrap.Children.Add(status);
            toolbar.Children.Add(titleWrap);

            ModernButton scan = SmallButton("重新扫描", false, delegate
            {
                _host.RescanAgents(true);
            });
            scan.Margin = new Thickness(0, 10, 8, 0);
            scan.VerticalAlignment = VerticalAlignment.Top;
            scan.IsEnabled = !_host.IsScanning;
            Grid.SetColumn(scan, 1);
            toolbar.Children.Add(scan);

            ModernButton add = SmallButton("添加智能体", true, delegate
            {
                ManualAgentDialog dlg = new ManualAgentDialog(_host, _p);
                dlg.Owner = this;
                if (dlg.ShowDialog() == true)
                {
                    RefreshFromConfig();
                    _host.ShowToast("已添加 " + (dlg.Result == null ? "智能体" : dlg.Result.Name));
                }
            });
            add.Margin = new Thickness(0, 10, 0, 0);
            add.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(add, 2);
            toolbar.Children.Add(add);
            root.Children.Add(toolbar);

            Border listCard = Glass(null, 0, 16);
            StackPanel list = new StackPanel();
            list.Margin = new Thickness(0, 4, 0, 4);
            _agentRows.Clear();
            _agentDividers.Clear();
            List<AgentConfig> agents = _host.Config.Agents;
            if (agents.Count == 0)
            {
                StackPanel empty = new StackPanel();
                empty.Margin = new Thickness(26, 38, 26, 40);
                TextBlock glyph = Ui.Text("", 26, _p.TextTertiary, FontWeights.Normal, Ui.FontIcon);
                glyph.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Children.Add(glyph);
                TextBlock title = Ui.Text("还没有智能体", 15, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi);
                title.HorizontalAlignment = HorizontalAlignment.Center;
                title.Margin = new Thickness(0, 14, 0, 0);
                empty.Children.Add(title);
                TextBlock hint = Muted("扫描开始菜单，或手动添加一个程序。", 11.5);
                hint.HorizontalAlignment = HorizontalAlignment.Center;
                hint.TextAlignment = TextAlignment.Center;
                hint.Margin = new Thickness(0, 5, 0, 0);
                hint.Foreground = new SolidColorBrush(_p.TextSecondary);
                empty.Children.Add(hint);
                ModernButton add2 = SmallButton("添加智能体", true, delegate
                {
                    ManualAgentDialog dlg = new ManualAgentDialog(_host, _p);
                    dlg.Owner = this;
                    if (dlg.ShowDialog() == true) RefreshFromConfig();
                });
                add2.HorizontalAlignment = HorizontalAlignment.Center;
                add2.Margin = new Thickness(0, 18, 0, 0);
                empty.Children.Add(add2);
                list.Children.Add(empty);
            }
            else
            {
                for (int i = 0; i < agents.Count; i++)
                {
                    AgentConfig a = agents[i];
                    FrameworkElement row = BuildAgentRow(a, i, agents.Count);
                    _agentRows.Add(row);
                    list.Children.Add(row);
                    if (i < agents.Count - 1)
                    {
                        FrameworkElement divider = AgentDivider();
                        _agentDividers.Add(divider);
                        list.Children.Add(divider);
                    }
                }
            }

            Grid listHost = new Grid();
            listHost.Children.Add(list);
            Canvas listOverlay = new Canvas();
            listOverlay.IsHitTestVisible = false;
            Panel.SetZIndex(listOverlay, -1);
            listHost.Children.Add(listOverlay);
            _agentListHost = listHost;

            _dropLine = new Border();
            _dropLine.Height = 2;
            _dropLine.CornerRadius = new CornerRadius(1);
            _dropLine.Background = new SolidColorBrush(_p.Accent);
            _dropLine.IsHitTestVisible = false;
            _dropLine.Visibility = Visibility.Collapsed;
            listOverlay.Children.Add(_dropLine);

            listCard.Child = listHost;
            root.Children.Add(listCard);

            TextBlock footer = Muted("自动发现的应用来自开始菜单。轮盘按此列表顺序均匀排列；拖动任意一行即可调整图标位置，也可以从行尾菜单上移 / 下移。点击星标可设置默认助手。", 11.5);
            footer.Margin = new Thickness(4, 12, 4, 0);
            footer.Foreground = new SolidColorBrush(_p.TextSecondary);
            root.Children.Add(footer);
            return root;
        }

        private Border BuildWelcome()
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(16);
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = new SolidColorBrush(_p.Divider);
            b.Background = new SolidColorBrush(_p.Surface);
            b.Padding = new Thickness(20, 17, 16, 17);
            b.Margin = new Thickness(0, 0, 0, 14);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel left = new StackPanel();
            StackPanel eyebrow = new StackPanel();
            eyebrow.Orientation = Orientation.Horizontal;
            Ellipse dot = new Ellipse();
            dot.Width = 5;
            dot.Height = 5;
            dot.Fill = new SolidColorBrush(_p.Accent);
            dot.VerticalAlignment = VerticalAlignment.Center;
            dot.Margin = new Thickness(0, 1, 7, 0);
            eyebrow.Children.Add(dot);
            TextBlock label = Ui.Text("快速开始", 11.5, _p.TextSecondary, FontWeights.Medium, Ui.FontUi);
            label.VerticalAlignment = VerticalAlignment.Center;
            eyebrow.Children.Add(label);
            left.Children.Add(eyebrow);
            TextBlock title = Ui.Text("把 AI 助手放进一个轮盘里", 16, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            title.Margin = new Thickness(0, 6, 0, 0);
            left.Children.Add(title);
            TextBlock sub = Muted("点按快速召唤，长按展开选择。所有操作都在本机完成。", 11.5);
            sub.Margin = new Thickness(0, 4, 0, 0);
            sub.Foreground = new SolidColorBrush(_p.TextSecondary);
            left.Children.Add(sub);
            WrapPanel steps = new WrapPanel();
            steps.Margin = new Thickness(0, 12, 0, 0);
            steps.Children.Add(WelcomeStep("点按", "唤醒 / 最小化"));
            steps.Children.Add(WelcomeStep("长按", "呼出轮盘"));
            steps.Children.Add(WelcomeStep("松开", "启动所选"));
            left.Children.Add(steps);
            g.Children.Add(left);

            StackPanel right = new StackPanel();
            right.VerticalAlignment = VerticalAlignment.Center;
            ModernButton start = SmallButton("开始使用", true, delegate
            {
                _host.Config.General.OnboardingDone = true;
                _host.NotifyConfigChanged();
                ShowPage(SettingsPage.Agents, false);
            });
            start.Margin = new Thickness(12, 0, 0, 0);
            right.Children.Add(start);
            Border later = TextLink("以后再说", _p.TextSecondary, delegate
            {
                _host.Config.General.OnboardingDone = true;
                _host.NotifyConfigChanged();
                ShowPage(SettingsPage.Agents, false);
            });
            later.HorizontalAlignment = HorizontalAlignment.Right;
            later.Margin = new Thickness(0, 5, 0, 0);
            right.Children.Add(later);
            Grid.SetColumn(right, 1);
            g.Children.Add(right);

            b.Child = g;
            return b;
        }

        private FrameworkElement WelcomeStep(string key, string text)
        {
            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            sp.Margin = new Thickness(0, 0, 16, 6);
            Border cap = Ui.Keycap(_p, key);
            cap.Height = 24;
            cap.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(cap);
            TextBlock t = Ui.Text(text, 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            t.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(t);
            return sp;
        }

        private Border BuildHookWarning()
        {
            StackPanel sp = new StackPanel();
            TextBlock title = Ui.Text("全局按键未生效", 12.5, _p.Warning, FontWeights.SemiBold, Ui.FontUi);
            sp.Children.Add(title);
            TextBlock desc = Muted("无法安装键盘/鼠标钩子：" + (_host.HookError ?? "未知原因") +
                "。可能有安全软件拦截，或需要以管理员身份运行。", 11.5);
            desc.Margin = new Thickness(0, 4, 0, 0);
            desc.Foreground = new SolidColorBrush(_p.TextSecondary);
            sp.Children.Add(desc);
            Border b = GlassWarm(sp);
            b.Margin = new Thickness(0, 0, 0, 14);
            return b;
        }

        private Border BuildDefaultCard()
        {
            AgentConfig def = _host.Config.DefaultAgent;
            Border b = new Border();
            b.CornerRadius = new CornerRadius(16);
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = new SolidColorBrush(_p.Divider);
            b.Background = new SolidColorBrush(_p.Surface);
            b.Padding = new Thickness(20, 16, 18, 16);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            if (def != null)
            {
                FrameworkElement icon = Ui.AgentIcon(def, 44, _p);
                icon.VerticalAlignment = VerticalAlignment.Center;
                icon.HorizontalAlignment = HorizontalAlignment.Left;
                g.Children.Add(icon);
            }
            else
            {
                Border emptyIcon = new Border();
                emptyIcon.Width = 44;
                emptyIcon.Height = 44;
                emptyIcon.CornerRadius = new CornerRadius(12);
                emptyIcon.Background = new SolidColorBrush(_p.SurfaceStrong);
                emptyIcon.BorderBrush = new SolidColorBrush(_p.Divider);
                emptyIcon.BorderThickness = new Thickness(1);
                TextBlock q = Ui.Text("?", 19, _p.TextTertiary, FontWeights.Medium, Ui.FontDisplay);
                q.HorizontalAlignment = HorizontalAlignment.Center;
                q.VerticalAlignment = VerticalAlignment.Center;
                emptyIcon.Child = q;
                g.Children.Add(emptyIcon);
            }

            StackPanel text = new StackPanel();
            text.VerticalAlignment = VerticalAlignment.Center;
            StackPanel eyebrow = new StackPanel();
            eyebrow.Orientation = Orientation.Horizontal;
            Ellipse dot = new Ellipse();
            dot.Width = 5;
            dot.Height = 5;
            dot.Fill = new SolidColorBrush(_p.Accent);
            dot.VerticalAlignment = VerticalAlignment.Center;
            dot.Margin = new Thickness(0, 0, 6, 0);
            eyebrow.Children.Add(dot);
            TextBlock label = Ui.Text("默认助手", 11.5, _p.TextSecondary, FontWeights.Medium, Ui.FontUi);
            label.VerticalAlignment = VerticalAlignment.Center;
            eyebrow.Children.Add(label);
            text.Children.Add(eyebrow);
            TextBlock name = Ui.Text(def == null ? "尚未设置" : def.Name, 17, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            name.Margin = new Thickness(0, 4, 0, 0);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(name);
            TextBlock hint = Ui.Text(def == null ? "点击下方任意智能体右侧的星标即可设为默认。" : "点按唤醒或最小化 · 长按呼出轮盘",
                11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            hint.Margin = new Thickness(0, 4, 0, 0);
            hint.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(hint);
            Grid.SetColumn(text, 1);
            g.Children.Add(text);

            Border keys = new Border();
            keys.CornerRadius = new CornerRadius(8);
            keys.Background = new SolidColorBrush(_p.SurfaceStrong);
            keys.BorderBrush = new SolidColorBrush(_p.Divider);
            keys.BorderThickness = new Thickness(1);
            keys.Padding = new Thickness(11, 6, 11, 7);
            keys.VerticalAlignment = VerticalAlignment.Center;
            StackPanel keyText = new StackPanel();
            TextBlock rctrl = Ui.Text("右 Ctrl", 12, _p.TextPrimary, FontWeights.Medium, Ui.FontUi);
            rctrl.HorizontalAlignment = HorizontalAlignment.Center;
            keyText.Children.Add(rctrl);
            TextBlock action = Ui.Text("唤醒 / 轮盘", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            action.HorizontalAlignment = HorizontalAlignment.Center;
            action.Margin = new Thickness(0, 2, 0, 0);
            keyText.Children.Add(action);
            keys.Child = keyText;
            Grid.SetColumn(keys, 2);
            g.Children.Add(keys);

            b.Child = g;
            return b;
        }

        private FrameworkElement AgentDivider()
        {
            Border b = new Border();
            b.Height = 1;
            b.Background = new SolidColorBrush(_p.Divider);
            b.Margin = new Thickness(84, 0, 14, 0);
            return b;
        }

        private FrameworkElement BuildAgentRow(AgentConfig a, int index, int count)
        {
            bool isDefault = _host.Config.DefaultAgentId == a.Id;
            bool available = a.RuntimeAvailable && a.IsTargetValid();
            bool usable = a.Enabled && available;

            Border row = new Border();
            row.CornerRadius = new CornerRadius(12);
            row.Padding = new Thickness(8, 10, 12, 10);
            row.Margin = new Thickness(2, 1, 2, 1);
            SolidColorBrush bg = new SolidColorBrush(Colors.Transparent);
            row.Background = bg;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock grip = Ui.Text("", 13, _p.TextTertiary, FontWeights.Normal, Ui.FontIcon);
            grip.HorizontalAlignment = HorizontalAlignment.Center;
            grip.VerticalAlignment = VerticalAlignment.Center;
            grip.Opacity = 0.4;
            grip.Cursor = Cursors.SizeAll;
            grip.ToolTip = "拖动调整轮盘位置";
            Grid.SetColumn(grip, 0);
            g.Children.Add(grip);

            FrameworkElement icon = Ui.AgentIcon(a, 38, _p);
            icon.VerticalAlignment = VerticalAlignment.Center;
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.Margin = new Thickness(6, 0, 0, 0);
            icon.Cursor = Cursors.SizeAll;
            if (!available) icon.Opacity = 0.45;
            else if (!a.Enabled) icon.Opacity = 0.6;
            Grid.SetColumn(icon, 1);
            g.Children.Add(icon);

            StackPanel main = new StackPanel();
            main.VerticalAlignment = VerticalAlignment.Center;
            main.Cursor = Cursors.SizeAll;
            StackPanel nameRow = new StackPanel();
            nameRow.Orientation = Orientation.Horizontal;
            TextBlock name = Ui.Text(a.Name, 13.5, _p.TextPrimary, FontWeights.Medium, Ui.FontUi);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.MaxWidth = 340;
            name.VerticalAlignment = VerticalAlignment.Center;
            if (!a.Enabled) name.Foreground = new SolidColorBrush(_p.TextSecondary);
            nameRow.Children.Add(name);
            if (!available)
            {
                Border tag = Ui.Tag(_p, "未找到", _p.Warning);
                tag.Margin = new Thickness(9, 1, 0, 0);
                nameRow.Children.Add(tag);
            }
            main.Children.Add(nameRow);

            string meta = a.CategoryLabel + "  ·  " + (a.IsAuto ? "自动发现" : "手动添加");
            TextBlock metaText = Ui.Text(meta, 12, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            metaText.Margin = new Thickness(0, 3, 0, 0);
            metaText.TextTrimming = TextTrimming.CharacterEllipsis;
            metaText.MaxWidth = 400;
            metaText.HorizontalAlignment = HorizontalAlignment.Left;
            main.Children.Add(metaText);
            Grid.SetColumn(main, 2);
            g.Children.Add(main);

            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.VerticalAlignment = VerticalAlignment.Center;
            actions.Margin = new Thickness(8, 0, 10, 0);
            actions.Opacity = 0.72;
            actions.Tag = NoDragTag;

            Border star = Ui.IconGlyphButton(_p, isDefault ? "" : "",
                isDefault ? "当前默认助手" : "设为默认助手", delegate
                {
                    if (!usable) { _host.ShowToast("该智能体不可用，无法设为默认。"); return; }
                    _host.SetDefaultAgent(a);
                    ShowPage(SettingsPage.Agents, false);
                }, 30);
            if (isDefault)
            {
                TextBlock st = star.Child as TextBlock;
                if (st != null) st.Foreground = new SolidColorBrush(_p.Accent);
            }
            else if (!usable)
            {
                star.Opacity = 0.4;
            }
            actions.Children.Add(star);

            Border more = null;
            more = Ui.IconGlyphButton(_p, "", "更多操作", delegate
            {
                ShowAgentMenu(more, a, index, count);
            }, 30);
            actions.Children.Add(more);

            Grid.SetColumn(actions, 3);
            g.Children.Add(actions);

            StackPanel toggleWrap = new StackPanel();
            toggleWrap.VerticalAlignment = VerticalAlignment.Center;
            toggleWrap.Tag = NoDragTag;
            ModernToggle toggle = new ModernToggle(_p, a.Enabled);
            toggle.Changed += delegate(bool on)
            {
                _host.SetAgentEnabled(a, on);
                StartRebuildDelay();
            };
            toggleWrap.Children.Add(toggle);
            Grid.SetColumn(toggleWrap, 4);
            g.Children.Add(toggleWrap);

            row.Child = g;
            Color hover = _p.IsDark ? Color.FromArgb(14, 255, 255, 255) : Color.FromArgb(10, 0, 0, 0);
            row.MouseEnter += delegate
            {
                Ui.AnimateColor(bg, hover, 100);
                actions.Opacity = 1;
                grip.Opacity = 0.85;
            };
            row.MouseLeave += delegate
            {
                Ui.AnimateColor(bg, Colors.Transparent, 160);
                actions.Opacity = 0.72;
                grip.Opacity = 0.4;
            };
            AttachAgentDrag(row, a);
            return row;
        }

        // ------------------------------------------------------------------
        // Drag to reorder the agent list (which is also the wheel order)
        // ------------------------------------------------------------------

        private static bool IsNoDragSource(DependencyObject source, DependencyObject stop)
        {
            DependencyObject d = source;
            while (d != null && d != stop)
            {
                FrameworkElement fe = d as FrameworkElement;
                if (fe != null && object.Equals(fe.Tag, NoDragTag)) return true;
                d = (d is Visual || d is System.Windows.Media.Media3D.Visual3D)
                    ? VisualTreeHelper.GetParent(d)
                    : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        private void AttachAgentDrag(FrameworkElement row, AgentConfig agent)
        {
            row.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton != MouseButton.Left) return;
                if (IsNoDragSource(e.OriginalSource as DependencyObject, row)) return;
                _dragPending = true;
                _dragging = false;
                _dragAgent = agent;
                _dragRow = row;
                _dragStartPoint = e.GetPosition(this);
                _dragGrabOffsetY = e.GetPosition(row).Y;
                try { row.CaptureMouse(); } catch { }
            };

            row.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (_dragRow != row || _dragAgent != agent) return;
                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    _dragPending = false;
                    return;
                }
                if (_dragging)
                {
                    UpdateAgentDrag(e.GetPosition(_agentListHost));
                    return;
                }
                if (!_dragPending) return;
                Point p = e.GetPosition(this);
                if (Math.Abs(p.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(p.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
                    return;
                BeginAgentDrag(row, agent, e.GetPosition(_agentListHost));
            };

            row.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (_dragRow != row || _dragAgent != agent) return;
                if (_dragging)
                {
                    EndAgentDrag(true);
                }
                else
                {
                    _dragPending = false;
                    try { row.ReleaseMouseCapture(); } catch { }
                }
            };

            row.LostMouseCapture += delegate(object s, MouseEventArgs e)
            {
                if (_dragRow != row) return;
                if (_dragging) EndAgentDrag(false);
                else _dragPending = false;
            };
        }

        private void BeginAgentDrag(FrameworkElement row, AgentConfig agent, Point pointer)
        {
            if (_agentListHost == null || _agentRows.Count == 0) { _dragPending = false; return; }
            int count = _agentRows.Count;
            int source = _agentRows.IndexOf(row);
            if (source < 0) { _dragPending = false; return; }

            _dragging = true;
            _dragPending = false;
            _dragSourceIndex = source;
            _dragRowTops = new double[count];
            _dragRowShifts = new double[count];
            _dragRowTransforms = new TranslateTransform[count];
            for (int i = 0; i < count; i++)
            {
                FrameworkElement r = _agentRows[i];
                _dragRowTops[i] = r.TranslatePoint(new Point(0, 0), _agentListHost).Y;
                if (i == source)
                {
                    Border sourceBorder = row as Border;
                    _dragOriginalBackground = sourceBorder == null ? null : sourceBorder.Background;
                    _dragOriginalEffect = row.Effect;
                    _dragOriginalZIndex = Panel.GetZIndex(row);
                    _dragOriginalTransform = row.RenderTransform;
                    _dragOriginalOrigin = row.RenderTransformOrigin;

                    _dragLiftScale = new ScaleTransform(1, 1);
                    _dragLiftTranslate = new TranslateTransform(0, 0);
                    TransformGroup group = new TransformGroup();
                    group.Children.Add(_dragLiftScale);
                    group.Children.Add(_dragLiftTranslate);
                    row.RenderTransform = group;
                    row.RenderTransformOrigin = new Point(0.5, 0.5);
                    _dragRowTransforms[i] = _dragLiftTranslate;
                }
                else
                {
                    TranslateTransform shift = new TranslateTransform(0, 0);
                    r.RenderTransform = shift;
                    _dragRowTransforms[i] = shift;
                }
            }
            _dragPitch = count > 1 ? _dragRowTops[1] - _dragRowTops[0] : row.ActualHeight + 2;
            if (_dragPitch < 1) _dragPitch = row.ActualHeight + 2;
            _dragRowLayoutTop = _dragRowTops[source];
            _dragInsertIndex = source;

            Border liftedBorder = row as Border;
            if (liftedBorder != null) liftedBorder.Background = Ui.Lin(_p.WindowTop, _p.WindowBottom, 90);
            DropShadowEffect shadow = new DropShadowEffect();
            shadow.Color = Color.FromRgb(8, 10, 16);
            shadow.BlurRadius = 30;
            shadow.ShadowDepth = 10;
            shadow.Direction = 270;
            shadow.Opacity = _p.IsDark ? 0.72 : 0.32;
            row.Effect = shadow;
            Panel.SetZIndex(row, 200);
            Ui.AnimateDouble(_dragLiftScale, ScaleTransform.ScaleXProperty, 1.012, 140, Ui.EaseOut);
            Ui.AnimateDouble(_dragLiftScale, ScaleTransform.ScaleYProperty, 1.012, 140, Ui.EaseOut);

            for (int i = 0; i < _agentDividers.Count; i++)
                Ui.AnimateDouble(_agentDividers[i], UIElement.OpacityProperty, 0, 120, Ui.EaseOut);

            if (_dropLine != null) _dropLine.Visibility = Visibility.Visible;
            Mouse.OverrideCursor = Cursors.SizeAll;
            UpdateAgentDrag(pointer);
            StartDragScroll();
        }

        private void UpdateAgentDrag(Point point)
        {
            if (!_dragging || _dragRow == null || _agentListHost == null) return;
            double desiredTop = point.Y - _dragGrabOffsetY;
            double maxTop = Math.Max(0, _agentListHost.ActualHeight - _dragRow.ActualHeight);
            if (desiredTop < 0) desiredTop = 0;
            if (desiredTop > maxTop) desiredTop = maxTop;
            if (_dragLiftTranslate != null) _dragLiftTranslate.Y = desiredTop - _dragRowLayoutTop;
            UpdateDropTarget(point);
        }

        private void UpdateDropTarget(Point point)
        {
            if (!_dragging || _agentListHost == null || _agentRows.Count == 0 || _dragRowTops == null) return;
            int count = _agentRows.Count;
            int insert = count;
            for (int i = 0; i < count; i++)
            {
                if (point.Y < _dragRowTops[i] + _agentRows[i].ActualHeight / 2)
                {
                    insert = i;
                    break;
                }
            }
            _dragInsertIndex = insert;

            int source = _dragSourceIndex;
            for (int i = 0; i < count; i++)
            {
                if (i == source) continue;
                double shift = 0;
                if (insert <= source)
                {
                    if (i >= insert && i < source) shift = _dragPitch;
                }
                else
                {
                    if (i > source && i < insert) shift = -_dragPitch;
                }
                if (Math.Abs(shift - _dragRowShifts[i]) > 0.5)
                {
                    _dragRowShifts[i] = shift;
                    Ui.AnimateDouble(_dragRowTransforms[i], TranslateTransform.YProperty, shift, 160, Ui.EaseOut);
                }
            }

            if (_dropLine != null)
            {
                int target = insert > source ? insert - 1 : insert;
                if (target < 0) target = 0;
                if (target >= count) target = count - 1;
                _dropLine.Width = Math.Max(0, _agentListHost.ActualWidth - 28);
                Canvas.SetLeft(_dropLine, 14);
                Canvas.SetTop(_dropLine, Math.Max(0, _dragRowTops[target] - 1));
                _dropLine.Visibility = Visibility.Visible;
            }
        }

        private void EndAgentDrag(bool commit)
        {
            FrameworkElement row = _dragRow;
            AgentConfig agent = _dragAgent;
            int insert = _dragInsertIndex;
            bool wasDragging = _dragging;

            _dragPending = false;
            _dragging = false;
            _dragRow = null;
            _dragAgent = null;
            StopDragScroll();
            Mouse.OverrideCursor = null;
            if (_dropLine != null) _dropLine.Visibility = Visibility.Collapsed;
            if (row != null)
            {
                try { row.ReleaseMouseCapture(); } catch { }
            }

            bool changed = false;
            if (commit && wasDragging && agent != null)
            {
                int source = _host.Config.Agents.IndexOf(agent);
                if (source >= 0)
                {
                    int target = insert;
                    if (target > source) target--;
                    if (target < 0) target = 0;
                    if (target >= _host.Config.Agents.Count) target = _host.Config.Agents.Count - 1;
                    if (target != source)
                    {
                        _host.MoveAgentTo(agent, target);
                        changed = true;
                    }
                }
            }

            if (changed) RefreshAgentsPage();
            else RestoreDragVisuals(row);
        }

        private void RestoreDragVisuals(FrameworkElement sourceRow)
        {
            if (_dragRowTransforms != null)
            {
                for (int i = 0; i < _agentRows.Count && i < _dragRowTransforms.Length; i++)
                {
                    if (_agentRows[i] != sourceRow) _agentRows[i].RenderTransform = null;
                }
            }
            if (sourceRow != null)
            {
                sourceRow.RenderTransform = _dragOriginalTransform;
                sourceRow.RenderTransformOrigin = _dragOriginalOrigin;
                Border sourceBorder = sourceRow as Border;
                if (sourceBorder != null) sourceBorder.Background = _dragOriginalBackground;
                sourceRow.Effect = _dragOriginalEffect;
                Panel.SetZIndex(sourceRow, _dragOriginalZIndex);
            }
            for (int i = 0; i < _agentDividers.Count; i++)
                Ui.AnimateDouble(_agentDividers[i], UIElement.OpacityProperty, 1, 160, Ui.EaseOut);
            _dragLiftTranslate = null;
            _dragLiftScale = null;
            _dragRowTops = null;
            _dragRowShifts = null;
            _dragRowTransforms = null;
        }

        private void ResetDragState(bool restoreRow)
        {
            FrameworkElement row = _dragRow;
            _dragPending = false;
            _dragging = false;
            _dragRow = null;
            _dragAgent = null;
            StopDragScroll();
            Mouse.OverrideCursor = null;
            if (_dropLine != null) _dropLine.Visibility = Visibility.Collapsed;
            if (row != null)
            {
                try { row.ReleaseMouseCapture(); } catch { }
            }
            if (restoreRow)
            {
                RestoreDragVisuals(row);
            }
            else
            {
                if (_dragRowTransforms != null)
                {
                    for (int i = 0; i < _agentRows.Count && i < _dragRowTransforms.Length; i++)
                        _agentRows[i].RenderTransform = null;
                }
                _dragLiftTranslate = null;
                _dragLiftScale = null;
                _dragRowTops = null;
                _dragRowShifts = null;
                _dragRowTransforms = null;
            }
        }

        private void StartDragScroll()
        {
            if (_dragScrollTimer == null)
            {
                _dragScrollTimer = new DispatcherTimer(DispatcherPriority.Render);
                _dragScrollTimer.Interval = TimeSpan.FromMilliseconds(28);
                _dragScrollTimer.Tick += delegate { DragScrollTick(); };
            }
            _dragScrollTimer.Start();
        }

        private void StopDragScroll()
        {
            if (_dragScrollTimer != null) _dragScrollTimer.Stop();
        }

        private void DragScrollTick()
        {
            if (!_dragging || _scroll == null || _agentListHost == null)
            {
                StopDragScroll();
                return;
            }
            Point p = Mouse.GetPosition(_scroll);
            double edge = 54;
            double dy = 0;
            if (p.Y < edge) dy = -Math.Min(18, Math.Max(3, (edge - p.Y) * 0.45));
            else if (p.Y > _scroll.ActualHeight - edge)
                dy = Math.Min(18, Math.Max(3, (p.Y - (_scroll.ActualHeight - edge)) * 0.45));
            if (dy == 0) return;
            double max = Math.Max(0, _scroll.ScrollableHeight);
            double target = Math.Max(0, Math.Min(max, _scroll.VerticalOffset + dy));
            if (Math.Abs(target - _scroll.VerticalOffset) < 0.5) return;
            _scroll.ScrollToVerticalOffset(target);
            if (_dragging && _agentListHost != null) UpdateAgentDrag(Mouse.GetPosition(_agentListHost));
        }

        private void ShowAgentMenu(FrameworkElement anchor, AgentConfig a, int index, int count)
        {
            bool available = a.RuntimeAvailable && a.IsTargetValid();
            bool usable = a.Enabled && available;

            Popup popup = new Popup();
            popup.AllowsTransparency = true;
            popup.StaysOpen = false;
            popup.PlacementTarget = anchor;
            popup.Placement = PlacementMode.Bottom;
            popup.HorizontalOffset = -152;
            popup.VerticalOffset = 6;
            popup.PopupAnimation = PopupAnimation.Fade;

            Border card = new Border();
            card.Width = 200;
            card.CornerRadius = new CornerRadius(12);
            card.Padding = new Thickness(6);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = new SolidColorBrush(_p.CardBorder);
            card.Background = new SolidColorBrush(_p.CardTop);
            DropShadowEffect shadow = new DropShadowEffect();
            shadow.Color = Colors.Black;
            shadow.BlurRadius = 24;
            shadow.ShadowDepth = 4;
            shadow.Direction = 270;
            shadow.Opacity = _p.IsDark ? 0.5 : 0.2;
            card.Effect = shadow;

            StackPanel menu = new StackPanel();
            menu.Children.Add(AgentMenuItem(popup, "", "设为默认助手", usable && _host.Config.DefaultAgentId != a.Id,
                false, delegate
                {
                    _host.SetDefaultAgent(a);
                    ShowPage(SettingsPage.Agents, false);
                }));
            menu.Children.Add(AgentMenuItem(popup, "", "立即打开", available, false, delegate
            {
                _host.OpenAgentNow(a);
            }));
            menu.Children.Add(AgentMenuItem(popup, "", "上移", index > 0, false, delegate
            {
                _host.MoveAgent(a, -1);
                RefreshAgentsPage();
            }));
            menu.Children.Add(AgentMenuItem(popup, "", "下移", index < count - 1, false, delegate
            {
                _host.MoveAgent(a, 1);
                RefreshAgentsPage();
            }));
            Border line = new Border();
            line.Height = 1;
            line.Margin = new Thickness(9, 4, 9, 4);
            line.Background = new SolidColorBrush(_p.Divider);
            menu.Children.Add(line);
            menu.Children.Add(AgentMenuItem(popup, "", a.IsAuto ? "移除并忽略" : "移除", true, true, delegate
            {
                bool ok = ConfirmDialog.Show(this, _p,
                    a.IsAuto ? "移除这个自动发现的智能体？" : "移除这个智能体？",
                    a.IsAuto
                        ? "「" + a.Name + "」会加入忽略列表，之后的自动扫描不会再添加它。你仍可稍后手动添加。"
                        : "「" + a.Name + "」会从轮盘列表中移除，应用本身不会被卸载。",
                    a.IsAuto ? "移除并忽略" : "移除", true);
                if (ok)
                {
                    _host.RemoveAgent(a);
                    ShowPage(SettingsPage.Agents, false);
                }
            }));
            card.Child = menu;
            popup.Child = card;
            popup.IsOpen = true;
        }

        private FrameworkElement AgentMenuItem(Popup popup, string glyph, string label, bool enabled, bool danger, Action action)
        {
            Border row = new Border();
            row.Height = 36;
            row.CornerRadius = new CornerRadius(8);
            row.Padding = new Thickness(10, 0, 11, 0);
            SolidColorBrush bg = new SolidColorBrush(Colors.Transparent);
            row.Background = bg;
            if (!enabled) row.Opacity = 0.42;
            else row.Cursor = Cursors.Hand;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock icon = Ui.Text(glyph, 13, danger ? _p.Danger : _p.TextSecondary, FontWeights.Normal, Ui.FontIcon);
            icon.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(icon);
            TextBlock text = Ui.Text(label, 12, danger ? _p.Danger : _p.TextPrimary, FontWeights.Medium, Ui.FontUi);
            text.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            row.Child = g;

            if (enabled)
            {
                Color hover = danger
                    ? Color.FromArgb(_p.IsDark ? (byte)24 : (byte)16, _p.Danger.R, _p.Danger.G, _p.Danger.B)
                    : (_p.IsDark ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(12, 0, 0, 0));
                row.MouseEnter += delegate { Ui.AnimateColor(bg, hover, 100); };
                row.MouseLeave += delegate { Ui.AnimateColor(bg, Colors.Transparent, 140); };
                row.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    popup.IsOpen = false;
                    if (action != null) action();
                };
            }
            return row;
        }

        private DispatcherTimer _rebuildTimer;

        private void StartRebuildDelay()
        {
            if (_rebuildTimer == null)
            {
                _rebuildTimer = new DispatcherTimer();
                _rebuildTimer.Interval = TimeSpan.FromMilliseconds(230);
                _rebuildTimer.Tick += delegate
                {
                    _rebuildTimer.Stop();
                    if (!_disposed) ShowPage(_page, false);
                };
            }
            _rebuildTimer.Stop();
            _rebuildTimer.Start();
        }

        // ------------------------------------------------------------------
        // Bindings page
        // ------------------------------------------------------------------

        // ------------------------------------------------------------------
        // Prompts page
        // ------------------------------------------------------------------

        private static string Glyph(int code)
        {
            return ((char)code).ToString();
        }

        private FrameworkElement BuildPromptPanelPage()
        {
            StackPanel root = new StackPanel();

            root.Children.Add(SectionLabel("提示词面板"));
            Border panelCard = Glass(null, 0, 15);
            StackPanel panel = new StackPanel();

            Grid header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel headerLeft = new StackPanel();
            headerLeft.Children.Add(Ui.Text("在任意输入框里搜索并插入", 12.5, _p.TextPrimary,
                FontWeights.SemiBold, Ui.FontUi));
            TextBlock headerHint = Muted("按 Ctrl + Alt + Space，或使用下面自定义的面板快捷键打开搜索。选中后自动粘贴到刚才的输入框。", 11.5);
            headerHint.Foreground = new SolidColorBrush(_p.TextSecondary);
            headerHint.Margin = new Thickness(0, 3, 16, 0);
            headerLeft.Children.Add(headerHint);
            header.Children.Add(headerLeft);
            ModernButton open = SmallButton("打开面板", false, delegate { _host.ShowPromptPalette(); });
            open.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(open, 1);
            header.Children.Add(open);
            panel.Children.Add(Pad(header, 16, 14, 16, 14));

            panel.Children.Add(IndentedDivider());
            panel.Children.Add(Pad(BuildPromptBindingRow(), 16, 14, 16, 14));

            panel.Children.Add(IndentedDivider());
            panel.Children.Add(ToggleRow("双击右 Ctrl 打开", "开启后，单击右 Ctrl 需要等待双击间隔才会启动助手；追求即时响应时请保持关闭。",
                _host.Config.Bindings.PromptDoubleTapRightCtrl, delegate(bool on)
                {
                    _host.Config.Bindings.PromptDoubleTapRightCtrl = on;
                    _host.NotifyConfigChanged();
                }));

            panel.Children.Add(IndentedDivider());
            panel.Children.Add(ToggleRow("双击主快捷键打开", "开启后，主快捷键的每次单击都会先等待双击间隔，再决定是召唤还是打开面板。",
                _host.Config.Bindings.PromptDoubleTapPrimary, delegate(bool on)
                {
                    _host.Config.Bindings.PromptDoubleTapPrimary = on;
                    _host.NotifyConfigChanged();
                }));

            panel.Children.Add(IndentedDivider());
            StackPanel doubleRow = new StackPanel();
            Grid doubleGrid = new Grid();
            doubleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            doubleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            StackPanel doubleLeft = new StackPanel();
            doubleLeft.Children.Add(Ui.Text("双击间隔", 12.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi));
            TextBlock doubleHint = Muted("只在开启双击手势时生效；时间越长，单击召唤越慢。", 11.5);
            doubleHint.Foreground = new SolidColorBrush(_p.TextSecondary);
            doubleHint.Margin = new Thickness(0, 3, 0, 0);
            doubleLeft.Children.Add(doubleHint);
            doubleGrid.Children.Add(doubleLeft);
            ModernSlider doubleSlider = new ModernSlider(_p, 180, 700, _host.Config.Bindings.PromptDoubleTapMs,
                delegate(double v) { return ((int)Math.Round(v)) + " ms"; });
            doubleSlider.VerticalAlignment = VerticalAlignment.Center;
            doubleSlider.Changed += delegate(double v)
            {
                _host.Config.Bindings.PromptDoubleTapMs = (int)Math.Round(v);
                QueueSave();
            };
            Grid.SetColumn(doubleSlider, 1);
            doubleGrid.Children.Add(doubleSlider);
            doubleRow.Children.Add(doubleGrid);
            panel.Children.Add(Pad(doubleRow, 16, 12, 16, 12));

            panel.Children.Add(IndentedDivider());
            panel.Children.Add(ToggleRow("插入后恢复原剪贴板", "粘贴完成后把剪贴板内容还原，避免覆盖你刚复制的东西。",
                _host.Config.Prompts.KeepClipboard, delegate(bool on)
                {
                    _host.Config.Prompts.KeepClipboard = on;
                    _host.NotifyConfigChanged();
                }));

            panel.Children.Add(IndentedDivider());
            panel.Children.Add(ToggleRow("失去焦点时自动收起", "点击其他窗口后面板立即关闭；关闭此项后只有 Esc 或再次按快捷键才会收起。",
                _host.Config.Prompts.CloseOnBlur, delegate(bool on)
                {
                    _host.Config.Prompts.CloseOnBlur = on;
                    _host.NotifyConfigChanged();
                }));
            panelCard.Child = panel;
            root.Children.Add(panelCard);
            return root;
        }

        private FrameworkElement BuildPromptLibraryPage()
        {
            StackPanel root = new StackPanel();

            root.Children.Add(SectionLabel("我的词库"));
            Border myCard = Glass(null, 0, 15);
            StackPanel myPanel = new StackPanel();

            Grid myHeader = new Grid();
            myHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            myHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel myLeft = new StackPanel();
            myLeft.Children.Add(Ui.Text("提示词广场", 12.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi));
            TextBlock myHint = Muted("完整词库管理器：按分类和来源浏览、搜索、预览、收藏和编辑。适合维护大量提示词。", 11.5);
            myHint.Foreground = new SolidColorBrush(_p.TextSecondary);
            myHint.Margin = new Thickness(0, 3, 16, 0);
            myHint.TextWrapping = TextWrapping.Wrap;
            myLeft.Children.Add(myHint);
            TextBlock myCount = Ui.Text(_host.Prompts.LocalCount + " 条我的提示词 · " +
                _host.Prompts.FavoriteCount + " 条收藏", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            myCount.Margin = new Thickness(0, 6, 0, 0);
            myLeft.Children.Add(myCount);
            myHeader.Children.Add(myLeft);

            StackPanel myActions = new StackPanel();
            myActions.Orientation = Orientation.Horizontal;
            myActions.VerticalAlignment = VerticalAlignment.Center;
            ModernButton openPlaza = SmallButton("打开词库", true, delegate { _host.ShowPromptPlaza(false); });
            myActions.Children.Add(openPlaza);
            ModernButton newPrompt = SmallButton("新建", false, delegate
            {
                if (PromptEditorDialog.Show(this, _p, _host.Prompts, null))
                    ShowPage(SettingsPage.PromptLibrary, false);
            });
            newPrompt.Margin = new Thickness(8, 0, 0, 0);
            myActions.Children.Add(newPrompt);
            Grid.SetColumn(myActions, 1);
            myHeader.Children.Add(myActions);
            myPanel.Children.Add(Pad(myHeader, 16, 14, 16, 14));

            myPanel.Children.Add(IndentedDivider());
            Grid ioRow2 = new Grid();
            ioRow2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ioRow2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel ioLeft2 = new StackPanel();
            ioLeft2.Children.Add(Ui.Text("导入 / 导出", 12.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi));
            TextBlock ioHint2 = Muted("只导出“我的提示词”；JSON 便于备份，CSV 支持 act/prompt 表头（兼容 prompts.chat）。", 11.5);
            ioHint2.Foreground = new SolidColorBrush(_p.TextSecondary);
            ioHint2.Margin = new Thickness(0, 3, 16, 0);
            ioHint2.TextWrapping = TextWrapping.Wrap;
            ioLeft2.Children.Add(ioHint2);
            ioRow2.Children.Add(ioLeft2);
            StackPanel ioButtons2 = new StackPanel();
            ioButtons2.Orientation = Orientation.Horizontal;
            ioButtons2.VerticalAlignment = VerticalAlignment.Center;
            ModernButton import2 = SmallButton("导入", false, delegate { ImportPrompts(); });
            import2.Margin = new Thickness(0, 0, 8, 0);
            ioButtons2.Children.Add(import2);
            ModernButton export2 = SmallButton("导出", false, delegate { ExportPrompts(); });
            ioButtons2.Children.Add(export2);
            Grid.SetColumn(ioButtons2, 1);
            ioRow2.Children.Add(ioButtons2);
            myPanel.Children.Add(Pad(ioRow2, 16, 12, 16, 12));

            myCard.Child = myPanel;
            root.Children.Add(myCard);

            root.Children.Add(SectionLabel("社区词库"));
            Border communityCard = Glass(null, 0, 15);
            StackPanel community = new StackPanel();

            community.Children.Add(Pad(BuildCommunityModeChooser(), 16, 14, 16, 14));

            community.Children.Add(IndentedDivider());
            StackPanel sourceList = new StackPanel();
            List<PromptSourceConfig> sources = _host.Config.Prompts.Sources;
            for (int i = 0; i < sources.Count; i++)
            {
                PromptSourceConfig source = sources[i];
                if (source == null) continue;
                if (sourceList.Children.Count > 0) sourceList.Children.Add(IndentedDivider());
                sourceList.Children.Add(ToggleRow(source.Name, PromptSourceDescription(source), source.Enabled,
                    delegate(bool on)
                    {
                        source.Enabled = on;
                        _host.NotifyConfigChanged();
                        if (_host.Prompts.IsOnlineMode) _host.InvalidateOnlinePrompts();
                    }));
            }
            community.Children.Add(sourceList);
            TextBlock sourceNote = Muted("prompts.chat 为英文词库；ChatGPT-Shortcut 优先使用中文标题和简介；AI 科研写作来自 Leey21/awesome-ai-research-writing 的 README；Awesome Prompts 收录 2900+ 条中英双语日常提示词，默认使用中文版本并标注机器翻译。英文分类标签会显示为中文，正文保留原作者语言。", 11.5);
            sourceNote.Foreground = new SolidColorBrush(_p.TextSecondary);
            sourceNote.Margin = new Thickness(16, 9, 16, 4);
            sourceNote.TextWrapping = TextWrapping.Wrap;
            community.Children.Add(sourceNote);

            community.Children.Add(IndentedDivider());
            Grid syncRow = new Grid();
            syncRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            syncRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel syncLeft = new StackPanel();
            syncLeft.Children.Add(Ui.Text("同步 / 在线加载", 12.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi));
            bool busy = _host.IsPromptSyncRunning || _host.IsOnlinePromptsLoading;
            string statusText;
            if (busy)
                statusText = _host.IsOnlinePromptsLoading ? "正在从网络加载…" : "正在同步…";
            else if (!string.IsNullOrEmpty(_promptSyncMessage)) statusText = _promptSyncMessage;
            else if (_host.Prompts.IsOnlineMode)
                statusText = _host.Prompts.OnlineCount > 0
                    ? "本次运行已加载 " + _host.Prompts.OnlineCount + " 条 · 不写入磁盘"
                    : "尚未加载。打开提示词面板或广场时会按需联网。";
            else if (_host.Prompts.IsOffMode)
                statusText = "社区词库已关闭，只使用我的提示词。";
            else if (_host.Config.Prompts.LastSync > 0)
                statusText = "上次同步：" + FormatPromptTime(_host.Config.Prompts.LastSync) + " · 社区 " +
                    _host.Prompts.CommunityCount + " 条";
            else statusText = "尚未同步。内置示例之外，可一键拉取开源社区词库。";
            TextBlock syncHint = Muted(statusText, 11.5);
            syncHint.Foreground = new SolidColorBrush(_p.TextSecondary);
            syncHint.Margin = new Thickness(0, 3, 16, 0);
            syncHint.TextWrapping = TextWrapping.Wrap;
            _promptSyncHint = syncHint;
            syncLeft.Children.Add(syncHint);
            syncRow.Children.Add(syncLeft);
            ModernButton sync = SmallButton(
                busy ? "请稍候…" : (_host.Prompts.IsOnlineMode ? "刷新在线词库" : "立即同步"),
                false, delegate
                {
                    if (_host.IsPromptSyncRunning || _host.IsOnlinePromptsLoading) return;
                    _promptSyncMessage = _host.Prompts.IsOnlineMode
                        ? "正在从网络加载社区词库…" : "正在同步社区词库…";
                    _host.SyncPrompts(delegate(bool ok, string message) { });
                    ShowPage(SettingsPage.PromptLibrary, false);
                });
            sync.VerticalAlignment = VerticalAlignment.Center;
            sync.IsEnabled = !busy;
            Grid.SetColumn(sync, 1);
            syncRow.Children.Add(sync);
            community.Children.Add(Pad(syncRow, 16, 13, 16, 13));

            community.Children.Add(IndentedDivider());
            community.Children.Add(ToggleRow("启动时预加载", "本地模式会检查社区更新；在线模式会在启动后联网预加载。收藏和我的提示词不受影响。",
                _host.Config.Prompts.SyncOnStartup, delegate(bool on)
                {
                    _host.Config.Prompts.SyncOnStartup = on;
                    _host.NotifyConfigChanged();
                }));

            communityCard.Child = community;
            root.Children.Add(communityCard);
            return root;
        }

        private FrameworkElement BuildCommunityModeChooser()
        {
            StackPanel root = new StackPanel();
            root.Children.Add(Ui.Text("存储方式", 12.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi));
            TextBlock hint = Muted("本地同步适合离线使用；在线搜索只在本次运行占用内存，不写入磁盘。", 11.5);
            hint.Foreground = new SolidColorBrush(_p.TextSecondary);
            hint.Margin = new Thickness(0, 3, 0, 10);
            hint.TextWrapping = TextWrapping.Wrap;
            root.Children.Add(hint);

            string mode = _host.Config.Prompts.CommunityMode;
            if (string.IsNullOrEmpty(mode)) mode = "local";
            Grid choices = new Grid();
            choices.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            choices.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            choices.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            choices.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            choices.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            choices.Children.Add(ModeChoice("local", "本地同步",
                "下载一次，离线可用。解析后的社区缓存约 10 MB。", mode));
            Grid.SetColumn((UIElement)choices.Children[choices.Children.Count - 1], 0);
            choices.Children.Add(ModeChoice("online", "在线搜索",
                "按需联网，只在内存中搜索，不占用本地磁盘。", mode));
            Grid.SetColumn((UIElement)choices.Children[choices.Children.Count - 1], 2);
            choices.Children.Add(ModeChoice("off", "关闭",
                "不加载社区，只使用我的提示词。", mode));
            Grid.SetColumn((UIElement)choices.Children[choices.Children.Count - 1], 4);
            root.Children.Add(choices);

            Grid storage = new Grid();
            storage.Margin = new Thickness(0, 12, 0, 0);
            storage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            storage.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            string storageText;
            if (_host.Prompts.IsOnlineMode)
                storageText = "在线模式：已加载 " + _host.Prompts.OnlineCount + " 条，不写入本地磁盘。";
            else if (_host.Prompts.IsOffMode)
                storageText = "社区词库已关闭。我的提示词：" + FormatBytes(_host.Prompts.PersonalDiskBytes) + "。";
            else
                storageText = "本地缓存：" + FormatBytes(_host.Prompts.CommunityDiskBytes) +
                    " · 我的提示词：" + FormatBytes(_host.Prompts.PersonalDiskBytes) +
                    " · " + _host.Prompts.CommunityCount + " 条社区词条。";
            TextBlock storageLabel = Muted(storageText, 11.5);
            storageLabel.Foreground = new SolidColorBrush(_p.TextSecondary);
            storageLabel.VerticalAlignment = VerticalAlignment.Center;
            storageLabel.TextWrapping = TextWrapping.Wrap;
            storage.Children.Add(storageLabel);
            if (_host.Prompts.CommunityDiskBytes > 0)
            {
                ModernButton clear = SmallButton("清除本地缓存", false, delegate
                {
                    if (!ConfirmDialog.Show(this, _p, "清除本地社区词库",
                        "会删除已下载的社区词库缓存，我的提示词和收藏不会受影响。下次同步会重新下载。",
                        "清除", true)) return;
                    _host.ClearPromptCommunityCache();
                    ShowPage(SettingsPage.PromptLibrary, false);
                });
                clear.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(clear, 1);
                storage.Children.Add(clear);
            }
            root.Children.Add(storage);
            return root;
        }

        private Border ModeChoice(string value, string title, string description, string current)
        {
            bool selected = string.Equals(value, current, StringComparison.OrdinalIgnoreCase);
            Border card = new Border();
            card.CornerRadius = new CornerRadius(10);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = new SolidColorBrush(selected
                ? Ui.Alpha(_p.Accent, _p.IsDark ? (byte)150 : (byte)120)
                : _p.Divider);
            card.Background = new SolidColorBrush(selected
                ? Ui.Alpha(_p.Accent, _p.IsDark ? (byte)30 : (byte)18)
                : Colors.Transparent);
            card.Padding = new Thickness(11, 9, 11, 9);
            card.Cursor = Cursors.Hand;
            card.MouseEnter += delegate
            {
                if (!selected) Ui.AnimateColor((SolidColorBrush)card.Background, _p.SurfaceHover, 100);
            };
            card.MouseLeave += delegate
            {
                if (!selected) Ui.AnimateColor((SolidColorBrush)card.Background, Colors.Transparent, 150);
            };
            card.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (selected) return;
                _host.SetPromptCommunityMode(value);
                if (value == "online")
                    _host.ShowToast("在线模式不会写入本地社区缓存。");
                else if (value == "off")
                    _host.ShowToast("社区词库已关闭。");
                ShowPage(SettingsPage.PromptLibrary, false);
            };

            StackPanel sp = new StackPanel();
            TextBlock t = Ui.Text(title, 13, selected ? _p.Accent : _p.TextPrimary,
                FontWeights.SemiBold, Ui.FontUi);
            sp.Children.Add(t);
            TextBlock d = Ui.Text(description, 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            d.Margin = new Thickness(0, 3, 0, 0);
            d.TextWrapping = TextWrapping.Wrap;
            sp.Children.Add(d);
            card.Child = sp;
            return card;
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "0 KB";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";
        }

        private FrameworkElement BuildPromptBindingRow()
        {
            TriggerBinding binding = _host.Config.Bindings.Prompt;
            if (binding == null) binding = TriggerBinding.CreateDisabled();
            bool enabled = binding.Enabled && binding.VirtualKey > 0;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel();
            left.Children.Add(Ui.Text("面板快捷键", 12.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi));
            StackPanel caps = new StackPanel();
            caps.Orientation = Orientation.Horizontal;
            caps.Margin = new Thickness(0, 8, 0, 0);
            if (enabled)
            {
                List<string> parts = Keys.ChordParts(binding.VirtualKey, binding.Ctrl, binding.Alt, binding.Shift, binding.Win);
                for (int i = 0; i < parts.Count; i++)
                {
                    Border cap = Ui.Keycap(_p, parts[i]);
                    cap.Height = 29;
                    cap.Padding = new Thickness(9, 4, 9, 5);
                    TextBlock capText = cap.Child as TextBlock;
                    if (capText != null) capText.FontSize = 12;
                    caps.Children.Add(cap);
                    if (i < parts.Count - 1)
                    {
                        TextBlock plus = Ui.Text("+", 10, _p.TextTertiary, FontWeights.Normal, Ui.FontUi);
                        plus.VerticalAlignment = VerticalAlignment.Center;
                        plus.Margin = new Thickness(2, 0, 2, 0);
                        caps.Children.Add(plus);
                    }
                }
            }
            else
            {
                TextBlock none = Ui.Text("未设置（可在下方开启双击手势）", 12, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
                none.VerticalAlignment = VerticalAlignment.Center;
                caps.Children.Add(none);
            }
            left.Children.Add(caps);
            TextBlock desc = Muted("打开提示词搜索面板；与轮盘的快捷键相互独立。", 11.5);
            desc.Foreground = new SolidColorBrush(_p.TextSecondary);
            desc.Margin = new Thickness(0, 7, 0, 0);
            left.Children.Add(desc);
            g.Children.Add(left);

            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.VerticalAlignment = VerticalAlignment.Center;
            ModernButton learn = SmallButton(enabled ? "重新录制" : "录制", false, delegate { _host.BeginLearnPromptBinding(); });
            actions.Children.Add(learn);
            if (enabled)
            {
                Border remove = TextLink("移除", _p.TextSecondary, delegate
                {
                    _host.Config.Bindings.Prompt = TriggerBinding.CreateDisabled();
                    _host.NotifyConfigChanged();
                    ShowPage(SettingsPage.Prompts, false);
                });
                remove.VerticalAlignment = VerticalAlignment.Center;
                remove.Margin = new Thickness(6, 0, 0, 0);
                actions.Children.Add(remove);
            }
            Grid.SetColumn(actions, 1);
            g.Children.Add(actions);
            return g;
        }

        private void RefreshLocalPromptRows()
        {
            if (_promptLocalHost == null || _disposed) return;
            _promptLocalHost.Children.Clear();

            List<PromptItem> mine = _host.Prompts.Search(_promptQuery, "mine", "", 200);
            bool hasQuery = !string.IsNullOrEmpty((_promptQuery ?? "").Trim());

            if (mine.Count == 0)
            {
                TextBlock empty = Muted(hasQuery
                    ? "没有匹配的提示词。"
                    : "还没有自己的提示词。保存几条常用指令，之后在任何输入框按 Ctrl + Alt + Space 即可调用。", 11.5);
                empty.Foreground = new SolidColorBrush(_p.TextSecondary);
                _promptLocalHost.Children.Add(Pad(empty, 16, 15, 16, 18));
                return;
            }

            for (int i = 0; i < mine.Count; i++)
            {
                if (i > 0) _promptLocalHost.Children.Add(IndentedDivider());
                _promptLocalHost.Children.Add(BuildLocalPromptRow(mine[i]));
            }
            if (mine.Count >= 200)
            {
                TextBlock more = Muted("最多显示 200 条，请使用搜索缩小范围。", 11.5);
                more.Foreground = new SolidColorBrush(_p.TextSecondary);
                _promptLocalHost.Children.Add(Pad(more, 16, 7, 16, 12));
            }
        }

        private FrameworkElement BuildLocalPromptRow(PromptItem item)
        {
            Border row = new Border();
            row.Padding = new Thickness(16, 10, 12, 10);
            SolidColorBrush bg = new SolidColorBrush(Colors.Transparent);
            row.Background = bg;
            row.MouseEnter += delegate { Ui.AnimateColor(bg, _p.SurfaceHover, 100); };
            row.MouseLeave += delegate { Ui.AnimateColor(bg, Colors.Transparent, 150); };

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel();
            Grid titleRow = new Grid();
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock title = Ui.Text(item.Title, 12.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.Margin = new Thickness(0, 0, 8, 0);
            titleRow.Children.Add(title);
            if (!string.IsNullOrEmpty(item.Trigger))
            {
                Border triggerTag = Ui.Tag(_p, ":" + item.Trigger, _p.Accent);
                triggerTag.Margin = new Thickness(0, 0, 0, 0);
                triggerTag.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(triggerTag, 1);
                titleRow.Children.Add(triggerTag);
            }
            if (!string.IsNullOrEmpty(item.Category))
            {
                Border catTag = Ui.Tag(_p, item.Category, _p.TextTertiary);
                catTag.Margin = new Thickness(6, 0, 0, 0);
                catTag.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(catTag, 2);
                titleRow.Children.Add(catTag);
            }
            left.Children.Add(titleRow);
            TextBlock preview = Ui.Text(item.Preview, 12, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            preview.TextTrimming = TextTrimming.CharacterEllipsis;
            preview.Margin = new Thickness(0, 3, 0, 0);
            left.Children.Add(preview);
            g.Children.Add(left);

            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.VerticalAlignment = VerticalAlignment.Center;
            actions.Margin = new Thickness(10, 0, 0, 0);
            Border star = Ui.IconGlyphButton(_p, item.Favorite ? Glyph(0xE735) : Glyph(0xE734),
                item.Favorite ? "取消收藏" : "收藏", delegate
                {
                    _host.Prompts.ToggleFavorite(item);
                    RefreshLocalPromptRows();
                }, 28);
            actions.Children.Add(star);
            Border edit = Ui.IconGlyphButton(_p, Glyph(0xE70F), "编辑", delegate
            {
                if (PromptEditorDialog.Show(this, _p, _host.Prompts, item))
                    RefreshLocalPromptRows();
            }, 28);
            actions.Children.Add(edit);
            Border delete = Ui.IconGlyphButton(_p, Glyph(0xE74D), "删除", delegate
            {
                if (ConfirmDialog.Show(this, _p, "删除提示词",
                    "确定删除“" + (item.Title ?? "未命名提示词") + "”吗？此操作不可撤销。", "删除", true))
                {
                    _host.Prompts.Delete(item);
                    RefreshLocalPromptRows();
                }
            }, 28);
            actions.Children.Add(delete);
            Grid.SetColumn(actions, 1);
            g.Children.Add(actions);

            row.Child = g;
            return row;
        }

        private string PromptSourceDescription(PromptSourceConfig source)
        {
            string count = source.ItemCount > 0 ? source.ItemCount + " 条" : "尚未同步";
            if (source.LastSync > 0)
                count += " · 上次 " + FormatPromptTime(source.LastSync);
            return count + " · 来源：" + ShortenUrl(source.Url);
        }

        private static string FormatPromptTime(long ticks)
        {
            try
            {
                if (ticks <= 0) return "从未";
                DateTime t = new DateTime(ticks);
                return t.ToString("MM-dd HH:mm");
            }
            catch
            {
                return "从未";
            }
        }

        private static string ShortenUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            string u = url.Replace("https://", "").Replace("http://", "");
            if (u.Length > 46) u = u.Substring(0, 43) + "…";
            return u;
        }

        private void ImportPrompts()
        {
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Title = "导入提示词";
            dlg.Filter = "提示词文件 (*.json;*.csv)|*.json;*.csv|JSON 文件 (*.json)|*.json|CSV 文件 (*.csv)|*.csv";
            if (dlg.ShowDialog(this) != true) return;
            int count;
            if (dlg.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                count = _host.Prompts.ImportCsv(dlg.FileName);
            else
                count = _host.Prompts.ImportJson(dlg.FileName);
            if (count > 0)
            {
                _promptSyncMessage = "已导入 " + count + " 条提示词";
                _promptQuery = "";
                ShowPage(SettingsPage.PromptLibrary, false);
                _host.ShowToast("已导入 " + count + " 条提示词");
            }
            else
            {
                _host.ShowToast("没有导入任何提示词，请检查文件格式。");
            }
        }

        private void ExportPrompts()
        {
            SaveFileDialog dlg = new SaveFileDialog();
            dlg.Title = "导出提示词库";
            dlg.Filter = "JSON 文件 (*.json)|*.json";
            dlg.FileName = "cuewheel-prompts.json";
            if (dlg.ShowDialog(this) != true) return;
            bool ok = _host.Prompts.ExportJson(dlg.FileName);
            _host.ShowToast(ok ? "提示词库已导出。" : "导出失败，请查看日志。");
        }

        // ------------------------------------------------------------------
        // Bindings page
        // ------------------------------------------------------------------

        private FrameworkElement BuildBindingsPage()
        {
            StackPanel root = new StackPanel();

            root.Children.Add(SectionLabel("触发快捷键"));
            Border keysCard = Glass(null, 0, 15);
            StackPanel keys = new StackPanel();
            keys.Children.Add(Pad(BuildBindingRow(true), 16, 14, 16, 14));
            keys.Children.Add(IndentedDivider());
            keys.Children.Add(Pad(BuildBindingRow(false), 16, 14, 16, 14));
            TextBlock note = Muted("Copilot 键在 Windows 11 上通常发送 Win + Shift + F23。若你的键盘发送其他组合，点「录制」后按下即可。", 11.5);
            note.Margin = new Thickness(16, 0, 16, 14);
            note.Foreground = new SolidColorBrush(_p.TextSecondary);
            keys.Children.Add(note);
            keysCard.Child = keys;
            root.Children.Add(keysCard);

            root.Children.Add(SectionLabel("额外按键"));
            Border extraCard = Glass(null, 0, 15);
            StackPanel extra = new StackPanel();
            extra.Children.Add(ToggleRow("右 Ctrl 智能键", "单独点按或长按触发；与其它键组合时仍保留 Ctrl 功能。",
                _host.Config.Bindings.RightCtrl, delegate(bool on)
                {
                    _host.Config.Bindings.RightCtrl = on;
                    _host.NotifyConfigChanged();
                }));
            extra.Children.Add(IndentedDivider());
            extra.Children.Add(ToggleRow("鼠标后退键", "使用鼠标侧键触发同样的点按 / 长按操作。",
                _host.Config.Bindings.MouseBack, delegate(bool on)
                {
                    _host.Config.Bindings.MouseBack = on;
                    _host.NotifyConfigChanged();
                }));
            extra.Children.Add(IndentedDivider());
            extra.Children.Add(ToggleRow("鼠标前进键", "部分鼠标侧键会被厂商驱动映射为其它按键，必要时在驱动中调整。",
                _host.Config.Bindings.MouseForward, delegate(bool on)
                {
                    _host.Config.Bindings.MouseForward = on;
                    _host.NotifyConfigChanged();
                }));
            extraCard.Child = extra;
            root.Children.Add(extraCard);

            root.Children.Add(SectionLabel("长按判定"));
            Border holdCard = Glass(null, 0, 15);
            StackPanel hold = new StackPanel();
            Grid holdRow = new Grid();
            holdRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            holdRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            StackPanel holdLeft = new StackPanel();
            holdLeft.Children.Add(Ui.Text("多久算长按", 12.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi));
            TextBlock holdHint = Muted("时间越短，呼出轮盘越迅速；越长，越不容易误触。", 11.5);
            holdHint.Foreground = new SolidColorBrush(_p.TextSecondary);
            holdHint.Margin = new Thickness(0, 3, 0, 0);
            holdLeft.Children.Add(holdHint);
            holdRow.Children.Add(holdLeft);
            ModernSlider holdSlider = new ModernSlider(_p, 160, 700, _host.Config.Bindings.HoldMs,
                delegate(double v) { return ((int)Math.Round(v)) + " ms"; });
            holdSlider.VerticalAlignment = VerticalAlignment.Center;
            holdSlider.Changed += delegate(double v)
            {
                _host.Config.Bindings.HoldMs = (int)Math.Round(v);
                QueueSave();
            };
            Grid.SetColumn(holdSlider, 1);
            holdRow.Children.Add(holdSlider);
            hold.Children.Add(Pad(holdRow, 16, 14, 16, 8));
            StackPanel scaleLabels = new StackPanel();
            scaleLabels.Orientation = Orientation.Horizontal;
            TextBlock fast = Ui.Text("灵敏", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            TextBlock steady = Ui.Text("稳重", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            steady.HorizontalAlignment = HorizontalAlignment.Right;
            Grid labelGrid = new Grid();
            labelGrid.Margin = new Thickness(16, 0, 18, 12);
            labelGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            labelGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            labelGrid.Children.Add(fast);
            Grid.SetColumn(steady, 1);
            labelGrid.Children.Add(steady);
            hold.Children.Add(labelGrid);
            holdCard.Child = hold;
            root.Children.Add(holdCard);

            root.Children.Add(SectionLabel("手势一览"));
            Border gestureCard = Glass(null, 0, 15);
            StackPanel gestures = new StackPanel();
            gestures.Children.Add(Pad(GestureRow("点按", "唤醒默认助手；如果它已在前台，则最小化。"), 16, 10, 16, 10));
            gestures.Children.Add(IndentedDivider());
            gestures.Children.Add(Pad(GestureRow("双击（可选）", "打开提示词面板；默认关闭，开启后单击召唤会等待双击判定。"), 16, 10, 16, 10));
            gestures.Children.Add(IndentedDivider());
            gestures.Children.Add(Pad(GestureRow("长按", "打开轮盘，移动鼠标悬浮选择，松开按键启动。"), 16, 10, 16, 10));
            gestures.Children.Add(IndentedDivider());
            gestures.Children.Add(Pad(GestureRow("轮盘内", "左键确认 · 右键或 Esc 取消 · 滚轮不会穿透到窗口。"), 16, 10, 16, 10));
            gestureCard.Child = gestures;
            root.Children.Add(gestureCard);
            return root;
        }

        private FrameworkElement BuildBindingRow(bool primary)
        {
            TriggerBinding binding = primary ? _host.Config.Bindings.Primary : _host.Config.Bindings.Alternate;
            if (binding == null) binding = primary ? TriggerBinding.CreateDefaultCopilot() : TriggerBinding.CreateDisabled();
            bool enabled = binding.Enabled && binding.VirtualKey > 0;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel();
            StackPanel titleRow = new StackPanel();
            titleRow.Orientation = Orientation.Horizontal;
            titleRow.Children.Add(Ui.Text(primary ? "主快捷键" : "备用快捷键", 12.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi));
            if (primary && enabled && binding.VirtualKey == Nat.VK_F23 && binding.Win && binding.Shift && !binding.Ctrl && !binding.Alt)
            {
                Border tag = Ui.Tag(_p, "Copilot 键", _p.Accent);
                tag.Margin = new Thickness(9, 0, 0, 0);
                titleRow.Children.Add(tag);
            }
            left.Children.Add(titleRow);

            StackPanel caps = new StackPanel();
            caps.Orientation = Orientation.Horizontal;
            caps.Margin = new Thickness(0, 9, 0, 0);
            if (enabled)
            {
                List<string> parts = Keys.ChordParts(binding.VirtualKey, binding.Ctrl, binding.Alt, binding.Shift, binding.Win);
                for (int i = 0; i < parts.Count; i++)
                {
                    Border cap = Ui.Keycap(_p, parts[i]);
                    cap.Height = 29;
                    cap.Padding = new Thickness(9, 4, 9, 5);
                    TextBlock capText = cap.Child as TextBlock;
                    if (capText != null) capText.FontSize = 12;
                    caps.Children.Add(cap);
                    if (i < parts.Count - 1)
                    {
                        TextBlock plus = Ui.Text("+", 10, _p.TextTertiary, FontWeights.Normal, Ui.FontUi);
                        plus.VerticalAlignment = VerticalAlignment.Center;
                        plus.Margin = new Thickness(2, 0, 2, 0);
                        caps.Children.Add(plus);
                    }
                }
            }
            else
            {
                TextBlock none = Ui.Text("未设置", 12.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
                none.VerticalAlignment = VerticalAlignment.Center;
                caps.Children.Add(none);
            }
            left.Children.Add(caps);

            string desc = primary ? "点按 = 召唤 / 最小化，长按 = 轮盘。" : "可选的第二组快捷键，行为与主快捷键相同。";
            TextBlock d = Muted(desc, 11.5);
            d.Margin = new Thickness(0, 7, 0, 0);
            d.Foreground = new SolidColorBrush(_p.TextSecondary);
            left.Children.Add(d);
            g.Children.Add(left);

            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.VerticalAlignment = VerticalAlignment.Center;
            ModernButton learn = SmallButton(enabled ? "重新录制" : "录制", false, delegate
            {
                _host.BeginLearnBinding(!primary);
            });
            learn.Margin = new Thickness(0, 0, 0, 0);
            actions.Children.Add(learn);
            if (!primary && enabled)
            {
                Border remove = TextLink("移除", _p.TextSecondary, delegate
                {
                    _host.Config.Bindings.Alternate = TriggerBinding.CreateDisabled();
                    _host.NotifyConfigChanged();
                    ShowPage(SettingsPage.Bindings, false);
                });
                remove.VerticalAlignment = VerticalAlignment.Center;
                remove.Margin = new Thickness(6, 0, 0, 0);
                actions.Children.Add(remove);
            }
            if (primary)
            {
                Border restore = TextLink("恢复默认", _p.TextSecondary, delegate
                {
                    _host.Config.Bindings.Primary = TriggerBinding.CreateDefaultCopilot();
                    _host.NotifyConfigChanged();
                    ShowPage(SettingsPage.Bindings, false);
                });
                restore.VerticalAlignment = VerticalAlignment.Center;
                restore.Margin = new Thickness(6, 0, 0, 0);
                actions.Children.Add(restore);
            }
            Grid.SetColumn(actions, 1);
            g.Children.Add(actions);
            return g;
        }

        private FrameworkElement GestureRow(string key, string text)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Border cap = Ui.Keycap(_p, key);
            cap.HorizontalAlignment = HorizontalAlignment.Left;
            g.Children.Add(cap);
            TextBlock t = Ui.Text(text, 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            t.TextWrapping = TextWrapping.Wrap;
            t.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(t, 1);
            g.Children.Add(t);
            return g;
        }

        private Border IndentedDivider()
        {
            Border b = new Border();
            b.Height = 1;
            b.Background = new SolidColorBrush(_p.Divider);
            b.Margin = new Thickness(16, 0, 16, 0);
            return b;
        }

        private Border Pad(UIElement child, double left, double top, double right, double bottom)
        {
            Border b = new Border();
            b.Padding = new Thickness(left, top, right, bottom);
            b.Child = child;
            return b;
        }

        // ------------------------------------------------------------------
        // Appearance page
        // ------------------------------------------------------------------

        private FrameworkElement BuildAppearancePage()
        {
            StackPanel root = new StackPanel();
            root.Children.Add(SectionLabel("主题"));
            Grid themes = new Grid();
            themes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            themes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            List<Palette> all = new List<Palette>(Palette.All);
            all.Sort(delegate(Palette x, Palette y) { return x.SortOrder.CompareTo(y.SortOrder); });
            int rows = (all.Count + 1) / 2;
            for (int r = 0; r < rows; r++)
                themes.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < all.Count; i++)
            {
                Palette theme = all[i];
                bool selected = string.Equals(_host.Config.Appearance.Theme, theme.Id, StringComparison.OrdinalIgnoreCase);
                Border card = BuildThemeCard(theme, selected);
                card.Margin = new Thickness(0, 0, i % 2 == 0 ? 12 : 0, i / 2 < rows - 1 ? 12 : 0);
                Grid.SetColumn(card, i % 2);
                Grid.SetRow(card, i / 2);
                themes.Children.Add(card);
            }
            root.Children.Add(themes);

            root.Children.Add(SectionLabel("轮盘布局"));
            Border sizeCard = Glass(null, 0, 15);
            StackPanel size = new StackPanel();
            size.Children.Add(Pad(SliderRow("大小微调", "轮盘会根据屏幕尺寸自动适配，这里可以再整体放大或缩小。",
                0.75, 1.35, _host.Config.Appearance.RingScale,
                delegate(double v) { return ((int)Math.Round(v * 100)) + "%"; },
                delegate(double v) { _host.Config.Appearance.RingScale = v; QueueSave(); }), 16, 14, 16, 14));
            size.Children.Add(IndentedDivider());
            size.Children.Add(Pad(SliderRow("内圈留白", "图标与中心圆盘之间的空白；数值越小越紧凑。",
                0.60, 1.40, _host.Config.Appearance.InnerGap,
                delegate(double v) { return ((int)Math.Round(v * 100)) + "%"; },
                delegate(double v) { _host.Config.Appearance.InnerGap = v; QueueSave(); }), 16, 12, 16, 14));
            size.Children.Add(IndentedDivider());
            size.Children.Add(Pad(SliderRow("图标大小", "单独调整轮盘中应用图标的尺寸。",
                0.80, 1.25, _host.Config.Appearance.IconScale,
                delegate(double v) { return ((int)Math.Round(v * 100)) + "%"; },
                delegate(double v) { _host.Config.Appearance.IconScale = v; QueueSave(); }), 16, 12, 16, 14));
            sizeCard.Child = size;
            root.Children.Add(sizeCard);

            root.Children.Add(SectionLabel("轮盘内容"));
            Border contentCard = Glass(null, 0, 15);
            StackPanel contentPanel = new StackPanel();
            contentPanel.Children.Add(ToggleRow("显示图标名称", "在图标下方显示应用名称。关闭后只保留图标，轮盘更简洁。",
                !_host.Config.Appearance.HideLabels, delegate(bool on)
                {
                    _host.Config.Appearance.HideLabels = !on;
                    _host.NotifyConfigChanged();
                }));
            contentPanel.Children.Add(IndentedDivider());
            contentPanel.Children.Add(ToggleRow("统一图标圆角", "把方形、圆形等不同形状的应用图标裁切成一致的圆角方形。",
                _host.Config.Appearance.IconRounding, delegate(bool on)
                {
                    _host.Config.Appearance.IconRounding = on;
                    Ui.ConfigureIconRounding(on, _host.Config.Appearance.IconCorner);
                    _host.NotifyConfigChanged();
                    BuildAll();
                }));
            contentPanel.Children.Add(IndentedDivider());
            contentPanel.Children.Add(Pad(SliderRow("圆角大小", "数值越大，图标四角越圆；50% 接近圆形。",
                0.04, 0.50, _host.Config.Appearance.IconCorner,
                delegate(double v) { return ((int)Math.Round(v * 100)) + "%"; },
                delegate(double v)
                {
                    _host.Config.Appearance.IconCorner = v;
                    Ui.ConfigureIconRounding(_host.Config.Appearance.IconRounding, v);
                    QueueSave();
                }), 16, 14, 16, 14));
            contentCard.Child = contentPanel;
            root.Children.Add(contentCard);

            root.Children.Add(SectionLabel("轮盘背景"));
            Border backdropCard = Glass(null, 0, 15);
            StackPanel backdropPanel = new StackPanel();
            backdropPanel.Children.Add(Pad(SliderRow("背景透明度", "调低圆盘底色的浓度，数值越高越通透；图标与文字保持清晰。",
                0.0, 0.75, _host.Config.Appearance.WheelTransparency,
                delegate(double v) { return ((int)Math.Round(v * 100)) + "%"; },
                delegate(double v) { _host.Config.Appearance.WheelTransparency = v; QueueSave(); }), 16, 14, 16, 14));
            backdropCard.Child = backdropPanel;
            root.Children.Add(backdropCard);

            root.Children.Add(SectionLabel("呼出动画"));
            Border animCard = Glass(null, 0, 15);
            StackPanel animPanel = new StackPanel();
            animPanel.Children.Add(Pad(EntranceStyleRow(), 16, 14, 16, 14));
            animCard.Child = animPanel;
            root.Children.Add(animCard);

            root.Children.Add(SectionLabel("效果"));
            Border effectsCard = Glass(null, 0, 15);
            StackPanel effects = new StackPanel();
            effects.Children.Add(ToggleRow("实时背景模糊", "捕获并模糊轮盘下方的桌面，呈现真实的玻璃折射感。关闭可进一步降低占用。",
                _host.Config.Appearance.Blur, delegate(bool on)
                {
                    _host.Config.Appearance.Blur = on;
                    _host.NotifyConfigChanged();
                }));
            effects.Children.Add(IndentedDivider());
            effects.Children.Add(ToggleRow("细微噪点", "给玻璃增加轻微的颗粒与层次，减少大面积渐变的色带。",
                _host.Config.Appearance.Noise, delegate(bool on)
                {
                    _host.Config.Appearance.Noise = on;
                    _host.NotifyConfigChanged();
                }));
            effects.Children.Add(IndentedDivider());
            effects.Children.Add(ToggleRow("减弱动态效果", "关闭弹性与错峰入场动画，适合低配设备、远程桌面或晕动敏感场景。",
                _host.Config.Appearance.ReduceMotion, delegate(bool on)
                {
                    _host.Config.Appearance.ReduceMotion = on;
                    _host.NotifyConfigChanged();
                }));
            effectsCard.Child = effects;
            root.Children.Add(effectsCard);

            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.Margin = new Thickness(0, 16, 0, 0);
            ModernButton preview = SmallButton("预览轮盘", true, delegate { _host.ShowRingPreview(); });
            actions.Children.Add(preview);
            Border reset = TextLink("恢复默认外观", _p.TextSecondary, delegate
            {
                _host.Config.Appearance = AppearanceConfig.CreateDefault();
                _host.NotifyConfigChanged();
                BuildAll();
            });
            reset.VerticalAlignment = VerticalAlignment.Center;
            reset.Margin = new Thickness(10, 0, 0, 0);
            actions.Children.Add(reset);
            root.Children.Add(actions);

            TextBlock tip = Muted("轮盘会出现在鼠标所在的位置，Esc 或右键可取消。", 11.5);
            tip.Foreground = new SolidColorBrush(_p.TextSecondary);
            tip.Margin = new Thickness(4, 8, 0, 0);
            root.Children.Add(tip);
            return root;
        }

        private Grid SliderRow(string title, string hint, double min, double max, double value,
            Func<double, string> format, Action<double> changed)
        {
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            StackPanel left = new StackPanel();
            left.Children.Add(Ui.Text(title, 12.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi));
            TextBlock h = Muted(hint, 11.5);
            h.Foreground = new SolidColorBrush(_p.TextSecondary);
            h.Margin = new Thickness(0, 3, 0, 0);
            left.Children.Add(h);
            row.Children.Add(left);
            ModernSlider slider = new ModernSlider(_p, min, max, value, format);
            slider.VerticalAlignment = VerticalAlignment.Center;
            slider.Changed += changed;
            Grid.SetColumn(slider, 1);
            row.Children.Add(slider);
            return row;
        }

        private Grid EntranceStyleRow()
        {
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });

            StackPanel left = new StackPanel();
            left.Children.Add(Ui.Text("图标出现方式", 13, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi));
            TextBlock hint = Muted("依次浮现带一点节奏；同时淡入更利落；弹性展开会从中心弹出并轻微回弹。", 11.5);
            hint.Foreground = new SolidColorBrush(_p.TextSecondary);
            hint.Margin = new Thickness(0, 3, 0, 0);
            left.Children.Add(hint);
            row.Children.Add(left);

            Border segment = new Border();
            segment.CornerRadius = new CornerRadius(10);
            segment.Background = new SolidColorBrush(_p.HintBg);
            segment.BorderBrush = new SolidColorBrush(Colors.Transparent);
            segment.BorderThickness = new Thickness(1);
            segment.Padding = new Thickness(3);
            segment.VerticalAlignment = VerticalAlignment.Center;

            Grid options = new Grid();
            options.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            options.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            options.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            string[] keys = { "stagger", "fade", "spring" };
            string[] labels = { "依次浮现", "同时淡入", "弹性展开" };
            Border[] buttons = new Border[keys.Length];
            TextBlock[] texts = new TextBlock[keys.Length];

            Action refresh = null;
            for (int i = 0; i < keys.Length; i++)
            {
                Border b = new Border();
                b.CornerRadius = new CornerRadius(8);
                b.Height = 32;
                b.Cursor = Cursors.Hand;
                TextBlock t = Ui.Text(labels[i], 12, _p.TextSecondary, FontWeights.Medium, Ui.FontUi);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.VerticalAlignment = VerticalAlignment.Center;
                b.Child = t;
                b.Background = new SolidColorBrush(Colors.Transparent);
                Grid.SetColumn(b, i);
                options.Children.Add(b);
                buttons[i] = b;
                texts[i] = t;
                int index = i;
                b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    _host.Config.Appearance.EntranceStyle = keys[index];
                    QueueSave();
                    if (refresh != null) refresh();
                };
            }

            refresh = delegate
            {
                string current = _host.Config.Appearance.EntranceStyle;
                if (string.IsNullOrEmpty(current)) current = "stagger";
                for (int i = 0; i < keys.Length; i++)
                {
                    bool on = keys[i] == current;
                    buttons[i].Background = new SolidColorBrush(on ? AppSkin.Ink(_p) : Colors.Transparent);
                    texts[i].Foreground = new SolidColorBrush(on ? AppSkin.OnInk(_p) : _p.TextSecondary);
                    texts[i].FontWeight = FontWeights.Medium;
                }
            };
            refresh();

            segment.Child = options;
            Grid.SetColumn(segment, 1);
            row.Children.Add(segment);
            return row;
        }

        private Border BuildThemeCard(Palette theme, bool selected)
        {
            Border card = new Border();
            card.CornerRadius = new CornerRadius(14);
            card.BorderThickness = new Thickness(selected ? 1.6 : 1);
            card.BorderBrush = new SolidColorBrush(selected
                ? Ui.Alpha(_p.Accent, 210)
                : (theme.IsDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(90, 255, 255, 255)));
            card.Background = Ui.Lin(theme.WindowTop, theme.WindowBottom, 65);
            card.Padding = new Thickness(12);
            card.Cursor = Cursors.Hand;
            card.Height = 144;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Grid preview = new Grid();
            preview.Width = 116;
            preview.Height = 116;
            preview.HorizontalAlignment = HorizontalAlignment.Left;
            preview.VerticalAlignment = VerticalAlignment.Center;

            if (theme.LiquidGlass)
            {
                // Theme cards have no desktop behind them, so paint a small
                // colourful environment for the miniature glass to sample.
                string glassKind = theme.GlassKind ?? "";
                Grid wash = new Grid();
                wash.Width = 116;
                wash.Height = 116;
                wash.Clip = new RectangleGeometry(new Rect(0, 0, 116, 116), 14, 14);
                LinearGradientBrush wb = new LinearGradientBrush();
                wb.StartPoint = new Point(0.05, 0.02);
                wb.EndPoint = new Point(0.95, 1);
                if (glassKind == "iris")
                {
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("254A73"), 0));
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("176C86"), 0.40));
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("2B9BAA"), 0.72));
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("6A5637"), 1));
                }
                else if (glassKind == "native")
                {
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("12334F"), 0));
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("0E6675"), 0.42));
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("3C8E9A"), 0.74));
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("223C4A"), 1));
                }
                else if (glassKind == "frost")
                {
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("2A3038"), 0));
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("1B2026"), 0.42));
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("353B42"), 0.74));
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("1A1F25"), 1));
                }
                else if (!theme.IsDark)
                {
                    if (glassKind == "lens")
                    {
                        wb.GradientStops.Add(new GradientStop(Palette.Hex("E4F0FB"), 0));
                        wb.GradientStops.Add(new GradientStop(Palette.Hex("AFD4EE"), 0.40));
                        wb.GradientStops.Add(new GradientStop(Palette.Hex("C2E1E8"), 0.72));
                        wb.GradientStops.Add(new GradientStop(Palette.Hex("F3EADF"), 1));
                    }
                    else
                    {
                        wb.GradientStops.Add(new GradientStop(Palette.Hex("F2A7C9"), 0));
                        wb.GradientStops.Add(new GradientStop(Palette.Hex("9FD8F2"), 0.40));
                        wb.GradientStops.Add(new GradientStop(Palette.Hex("8DE0CF"), 0.72));
                        wb.GradientStops.Add(new GradientStop(Palette.Hex("F6E0A0"), 1));
                    }
                }
                else
                {
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("3A2A63"), 0));
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("1D4E7E"), 0.42));
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("246E74"), 0.74));
                    wb.GradientStops.Add(new GradientStop(Palette.Hex("6A6132"), 1));
                }
                wb.Freeze();
                wash.Background = wb;

                Ellipse warm = new Ellipse();
                warm.Width = 84;
                warm.Height = 84;
                warm.HorizontalAlignment = HorizontalAlignment.Right;
                warm.VerticalAlignment = VerticalAlignment.Top;
                warm.Margin = new Thickness(0, -18, -20, 0);
                RadialGradientBrush warmBrush = new RadialGradientBrush();
                Color warmColor = glassKind == "iris" ? Palette.Hex("BFE9FF")
                    : glassKind == "native" ? Palette.Hex("9BE7FF")
                    : glassKind == "frost" ? Palette.Hex("C7D2E0")
                    : Palette.Hex("FFE28A");
                byte warmAlpha = glassKind == "frost" ? (byte)50 : (byte)(theme.IsDark ? 90 : 120);
                warmBrush.GradientStops.Add(new GradientStop(
                    Color.FromArgb(warmAlpha, warmColor.R, warmColor.G, warmColor.B), 0));
                warmBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, warmColor.R, warmColor.G, warmColor.B), 1));
                warmBrush.Freeze();
                warm.Fill = warmBrush;
                wash.Children.Add(warm);

                Ellipse cool = new Ellipse();
                cool.Width = 100;
                cool.Height = 100;
                cool.HorizontalAlignment = HorizontalAlignment.Left;
                cool.VerticalAlignment = VerticalAlignment.Bottom;
                cool.Margin = new Thickness(-28, 0, 0, -28);
                RadialGradientBrush coolBrush = new RadialGradientBrush();
                Color coolColor = glassKind == "iris" ? Palette.Hex("D8F3FF")
                    : glassKind == "native" ? Palette.Hex("FFFFFF")
                    : glassKind == "lens" ? Palette.Hex("D6ECFF")
                    : Colors.White;
                coolBrush.GradientStops.Add(new GradientStop(
                    Color.FromArgb(theme.IsDark ? (byte)80 : (byte)70, coolColor.R, coolColor.G, coolColor.B), 0));
                coolBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, coolColor.R, coolColor.G, coolColor.B), 1));
                coolBrush.Freeze();
                cool.Fill = coolBrush;
                wash.Children.Add(cool);
                preview.Children.Add(wash);
            }

            Ellipse disc = new Ellipse();
            disc.Width = 90;
            disc.Height = 90;
            disc.Fill = Ui.Lin(theme.RingTintTop, theme.RingTintBottom, 90);
            disc.Stroke = new SolidColorBrush(Ui.Alpha(theme.RingEdge,
                theme.LiquidGlass ? (byte)(theme.GlassKind == "lens" ? 255 : 235) : (theme.IsDark ? (byte)90 : (byte)190)));
            disc.StrokeThickness = theme.LiquidGlass ? 1.4 : 1;
            disc.HorizontalAlignment = HorizontalAlignment.Center;
            disc.VerticalAlignment = VerticalAlignment.Center;
            preview.Children.Add(disc);

            Ellipse hub = new Ellipse();
            hub.Width = 32;
            hub.Height = 32;
            hub.Fill = Ui.Lin(theme.HubTintTop, theme.HubTintBottom, 90);
            hub.Stroke = new SolidColorBrush(Ui.Alpha(theme.RingEdge, theme.LiquidGlass ? (byte)200 : (byte)130));
            hub.StrokeThickness = 1;
            hub.HorizontalAlignment = HorizontalAlignment.Center;
            hub.VerticalAlignment = VerticalAlignment.Center;
            preview.Children.Add(hub);

            for (int i = 0; i < 6; i++)
            {
                double angle = -Math.PI / 2 + i * Math.PI / 3;
                Border node = new Border();
                node.Width = 8;
                node.Height = 8;
                node.CornerRadius = new CornerRadius(4);
                Color nodeColor;
                if (i == 0) nodeColor = theme.Accent;
                else if (theme.LiquidGlass)
                    nodeColor = theme.IsDark
                        ? Color.FromArgb(230, 255, 255, 255)
                        : Color.FromArgb(165, 18, 34, 48);
                else nodeColor = Ui.Alpha(theme.TextSecondary, 120);
                node.Background = new SolidColorBrush(nodeColor);
                node.HorizontalAlignment = HorizontalAlignment.Center;
                node.VerticalAlignment = VerticalAlignment.Center;
                node.RenderTransform = new TranslateTransform(Math.Cos(angle) * 37, Math.Sin(angle) * 37);
                preview.Children.Add(node);
            }
            Grid.SetColumn(preview, 0);
            g.Children.Add(preview);

            StackPanel text = new StackPanel();
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(6, 0, 0, 0);
            TextBlock name = Ui.Text(theme.Name, 14, theme.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            name.TextWrapping = TextWrapping.Wrap;
            text.Children.Add(name);
            TextBlock note = Ui.Text(theme.Note, 11.5, theme.TextSecondary, FontWeights.Normal, Ui.FontUi);
            note.Margin = new Thickness(0, 5, 0, 0);
            note.TextWrapping = TextWrapping.Wrap;
            note.LineHeight = 17;
            text.Children.Add(note);
            Grid.SetColumn(text, 1);
            g.Children.Add(text);

            if (selected)
            {
                Border check = new Border();
                check.Width = 17;
                check.Height = 17;
                check.CornerRadius = new CornerRadius(8.5);
                check.Background = new SolidColorBrush(_p.Accent);
                check.HorizontalAlignment = HorizontalAlignment.Right;
                check.VerticalAlignment = VerticalAlignment.Top;
                check.Margin = new Thickness(0, -2, -2, 0);
                TextBlock cg = Ui.Text("", 8.5, _p.TextOnAccent, FontWeights.Bold, Ui.FontIcon);
                cg.HorizontalAlignment = HorizontalAlignment.Center;
                cg.VerticalAlignment = VerticalAlignment.Center;
                check.Child = cg;
                Grid.SetColumnSpan(check, 2);
                g.Children.Add(check);
            }

            card.Child = g;
            SolidColorBrush borderBrush = (SolidColorBrush)card.BorderBrush;
            card.MouseEnter += delegate
            {
                if (!selected) Ui.AnimateColor(borderBrush, Ui.Alpha(_p.Accent, 130), 130);
            };
            card.MouseLeave += delegate
            {
                if (!selected) Ui.AnimateColor(borderBrush, theme.IsDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(90, 255, 255, 255), 170);
            };
            card.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (selected) return;
                _host.Config.Appearance.Theme = theme.Id;
                _host.NotifyConfigChanged();
                BuildAll();
            };
            return card;
        }

        // ------------------------------------------------------------------
        // General page
        // ------------------------------------------------------------------

        private FrameworkElement BuildGeneralPage()
        {
            StackPanel root = new StackPanel();
            root.Children.Add(SectionLabel("启动与通知"));
            Border startCard = Glass(null, 0, 15);
            StackPanel start = new StackPanel();
            start.Children.Add(ToggleRow("开机启动", "登录 Windows 后自动在托盘运行。",
                _host.GetAutoStart(), delegate(bool on)
                {
                    _host.SetAutoStart(on);
                    ShowPage(SettingsPage.General, false);
                }));
            start.Children.Add(IndentedDivider());
            start.Children.Add(ToggleRow("启动时自动扫描", "每次启动时检查开始菜单，自动发现新安装的 AI 应用。",
                _host.Config.General.AutoScan, delegate(bool on)
                {
                    _host.Config.General.AutoScan = on;
                    _host.NotifyConfigChanged();
                }));
            start.Children.Add(IndentedDivider());
            start.Children.Add(ToggleRow("桌面通知", "在托盘弹出扫描结果与状态提示。",
                _host.Config.General.Notifications, delegate(bool on)
                {
                    _host.Config.General.Notifications = on;
                    _host.NotifyConfigChanged();
                }));
            startCard.Child = start;
            root.Children.Add(startCard);

            root.Children.Add(SectionLabel("运行状态"));
            Border statusCard = Glass(null, 0, 15);
            StackPanel status = new StackPanel();
            Grid hookRow = new Grid();
            hookRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hookRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel hookLeft = new StackPanel();
            hookLeft.Children.Add(Ui.Text("全局按键钩子", 12.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi));
            string hookText = _host.IsHookInstalled ? "已生效 · 空闲时不占用 CPU" : ("未生效 · " + (_host.HookError ?? "未知错误"));
            TextBlock hookDesc = Muted(hookText, 11.5);
            hookDesc.Foreground = new SolidColorBrush(_host.IsHookInstalled ? _p.TextTertiary : _p.Danger);
            hookDesc.Margin = new Thickness(0, 3, 0, 0);
            hookLeft.Children.Add(hookDesc);
            hookRow.Children.Add(hookLeft);
            Border hookTag = Ui.Tag(_p, _host.IsHookInstalled ? "正常" : "异常", _host.IsHookInstalled ? _p.Success : _p.Danger);
            hookTag.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(hookTag, 1);
            hookRow.Children.Add(hookTag);
            status.Children.Add(Pad(hookRow, 16, 13, 16, 13));
            status.Children.Add(IndentedDivider());

            StackPanel scanRow = new StackPanel();
            scanRow.Children.Add(Ui.Text("智能体扫描", 12.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi));
            TextBlock scanDesc = Muted(_host.IsScanning ? "正在扫描…" : (string.IsNullOrEmpty(_host.ScanMessage) ? "尚未扫描" : _host.ScanMessage), 11.5);
            scanDesc.Foreground = new SolidColorBrush(_p.TextSecondary);
            scanDesc.Margin = new Thickness(0, 3, 0, 0);
            scanRow.Children.Add(scanDesc);
            status.Children.Add(Pad(scanRow, 16, 12, 16, 12));
            statusCard.Child = status;
            root.Children.Add(statusCard);

            root.Children.Add(SectionLabel("配置与数据"));
            Border dataCard = Glass(null, 0, 15);
            StackPanel data = new StackPanel();
            data.Children.Add(PathRow("配置目录", AppPaths.BaseDir, "打开", delegate { _host.OpenConfigFolder(); }));
            data.Children.Add(IndentedDivider());
            data.Children.Add(PathRow("日志目录", AppPaths.LogsDir, "查看", delegate { _host.OpenLogsFolder(); }));
            dataCard.Child = data;
            root.Children.Add(dataCard);

            root.Children.Add(SectionLabel("关于"));
            Border aboutCard = Glass(null, 0, 15);
            Grid about = new Grid();
            about.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            about.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            about.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            FrameworkElement logo = Ui.AppLogoElement(46);
            logo.VerticalAlignment = VerticalAlignment.Top;
            logo.Margin = new Thickness(0, 2, 14, 0);
            about.Children.Add(logo);
            StackPanel aboutText = new StackPanel();
            aboutText.Children.Add(Ui.Text(Brand.DisplayName, 15, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay));
            TextBlock ver = Ui.Text("v" + _host.Version + " · .NET Framework 4.8 · 本地优先，在线词库按需联网", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            ver.Margin = new Thickness(0, 3, 0, 0);
            aboutText.Children.Add(ver);
            TextBlock aboutDesc = Muted("用户侧的 AI 操作轮：轮盘召唤智能体，提示词广场管理并插入提示词。", 11.5);
            aboutDesc.Foreground = new SolidColorBrush(_p.TextSecondary);
            aboutDesc.Margin = new Thickness(0, 8, 0, 0);
            aboutText.Children.Add(aboutDesc);
            Grid.SetColumn(aboutText, 1);
            about.Children.Add(aboutText);
            ModernButton exit = SmallButton("退出应用", false, delegate { _host.ExitApp(); });
            exit.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(exit, 2);
            about.Children.Add(exit);
            Border aboutWrap = new Border();
            aboutWrap.Padding = new Thickness(18, 16, 16, 16);
            aboutWrap.Child = about;
            aboutCard.Child = aboutWrap;
            root.Children.Add(aboutCard);

            TextBlock footer = Muted("我的提示词与配置保存在本地；在线词库只存在于内存。", 11.5);
            footer.Foreground = new SolidColorBrush(_p.TextSecondary);
            footer.Margin = new Thickness(4, 10, 0, 0);
            root.Children.Add(footer);
            return root;
        }

        private FrameworkElement PathRow(string title, string path, string buttonText, Action action)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel left = new StackPanel();
            left.Children.Add(Ui.Text(title, 12.5, _p.TextPrimary, FontWeights.SemiBold, Ui.FontUi));
            TextBlock p = Ui.Text(path, 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            p.Margin = new Thickness(0, 3, 0, 0);
            p.TextTrimming = TextTrimming.CharacterEllipsis;
            p.MaxWidth = 480;
            p.HorizontalAlignment = HorizontalAlignment.Left;
            left.Children.Add(p);
            g.Children.Add(left);
            ModernButton open = SmallButton(buttonText, false, action);
            open.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(open, 1);
            g.Children.Add(open);
            Border row = new Border();
            row.Padding = new Thickness(16, 12, 16, 12);
            row.Child = g;
            return row;
        }

        // ------------------------------------------------------------------
        // Learning overlay
        // ------------------------------------------------------------------

        private Border BuildLearnOverlay()
        {
            Border overlay = new Border();
            overlay.CornerRadius = new CornerRadius(21);
            overlay.Background = new SolidColorBrush(Color.FromArgb(_p.IsDark ? (byte)180 : (byte)120, 4, 6, 10));
            overlay.Visibility = Visibility.Collapsed;
            overlay.Opacity = 0;
            overlay.IsHitTestVisible = true;

            Grid center = new Grid();
            Border card = new Border();
            card.Width = 430;
            card.CornerRadius = new CornerRadius(20);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = new SolidColorBrush(Ui.Alpha(_p.Accent, 90));
            card.Background = new SolidColorBrush(_p.IsDark
                ? Color.FromArgb(250, 24, 26, 36)
                : Color.FromArgb(252, 252, 252, 255));
            Ui.SetShadow(card, Colors.Black, 34, 6, _p.IsDark ? 0.5 : 0.22);
            card.Padding = new Thickness(28, 26, 28, 22);
            card.HorizontalAlignment = HorizontalAlignment.Center;
            card.VerticalAlignment = VerticalAlignment.Center;
            card.RenderTransformOrigin = new Point(0.5, 0.5);
            card.RenderTransform = new ScaleTransform(0.96, 0.96);

            StackPanel content = new StackPanel();
            Border key = new Border();
            key.Width = 64;
            key.Height = 64;
            key.CornerRadius = new CornerRadius(16);
            key.Background = new SolidColorBrush(Ui.Alpha(_p.Accent, 28));
            key.BorderBrush = new SolidColorBrush(Ui.Alpha(_p.Accent, 90));
            key.BorderThickness = new Thickness(1);
            key.HorizontalAlignment = HorizontalAlignment.Center;
            TextBlock keyGlyph = Ui.Text("", 25, _p.Accent, FontWeights.Normal, Ui.FontIcon);
            keyGlyph.HorizontalAlignment = HorizontalAlignment.Center;
            keyGlyph.VerticalAlignment = VerticalAlignment.Center;
            key.Child = keyGlyph;
            content.Children.Add(key);
            _overlayTitle = Ui.Text("请按下新的快捷键", 16, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            _overlayTitle.HorizontalAlignment = HorizontalAlignment.Center;
            _overlayTitle.Margin = new Thickness(0, 16, 0, 0);
            content.Children.Add(_overlayTitle);
            _overlayHint = Muted("支持组合键 · 按 Esc 取消", 11.5);
            _overlayHint.HorizontalAlignment = HorizontalAlignment.Center;
            _overlayHint.TextAlignment = TextAlignment.Center;
            _overlayHint.Foreground = new SolidColorBrush(_p.TextSecondary);
            _overlayHint.Margin = new Thickness(0, 6, 0, 0);
            content.Children.Add(_overlayHint);
            _overlayKey = Ui.Text("", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _overlayKey.HorizontalAlignment = HorizontalAlignment.Center;
            _overlayKey.Margin = new Thickness(0, 14, 0, 0);
            content.Children.Add(_overlayKey);
            Border cancel = TextLink("取消录制", _p.TextSecondary, delegate
            {
                _host.CancelLearnBinding();
                _learning = false;
                HideLearnOverlay();
                ShowPage(SettingsPage.Bindings, false);
            });
            cancel.HorizontalAlignment = HorizontalAlignment.Center;
            cancel.Margin = new Thickness(0, 10, 0, 0);
            content.Children.Add(cancel);
            card.Child = content;
            center.Children.Add(card);
            overlay.Child = center;
            _overlayCard = card;
            overlay.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.OriginalSource == overlay && _learning)
                {
                    _host.CancelLearnBinding();
                    _learning = false;
                    HideLearnOverlay();
                }
            };
            return overlay;
        }

        private void ShowLearnOverlay(bool alternate)
        {
            if (_overlay == null) return;
            _overlayTitle.Text = _learningPrompt
                ? "请按下打开提示词面板的快捷键"
                : (alternate ? "请按下新的备用快捷键" : "请按下新的主快捷键");
            _overlayHint.Text = _learningPrompt
                ? "建议使用不常用的组合键 · Esc 取消"
                : "支持任意组合键 · 单独按修饰键无效 · Esc 取消";
            _overlayKey.Text = "按下后将立即保存";
            _overlay.Visibility = Visibility.Visible;
            _overlay.Opacity = 0;
            DoubleAnimation fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150));
            fade.EasingFunction = Ui.EaseOut;
            _overlay.BeginAnimation(OpacityProperty, fade);
            if (_overlayCard != null)
            {
                ScaleTransform st = _overlayCard.RenderTransform as ScaleTransform;
                if (st != null)
                {
                    st.BeginAnimation(ScaleTransform.ScaleXProperty,
                        new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = Ui.EaseOutBack });
                    st.BeginAnimation(ScaleTransform.ScaleYProperty,
                        new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = Ui.EaseOutBack });
                }
            }
        }

        private void HideLearnOverlay()
        {
            if (_overlay == null || _overlay.Visibility != Visibility.Visible) return;
            DoubleAnimation fade = new DoubleAnimation(_overlay.Opacity, 0, TimeSpan.FromMilliseconds(130));
            fade.EasingFunction = Ui.EaseIn;
            fade.Completed += delegate { if (_overlay != null) _overlay.Visibility = Visibility.Collapsed; };
            _overlay.BeginAnimation(OpacityProperty, fade);
        }

        // ------------------------------------------------------------------
        // Debounced save
        // ------------------------------------------------------------------

        private void QueueSave()
        {
            if (_saveTimer == null)
            {
                _saveTimer = new DispatcherTimer();
                _saveTimer.Interval = TimeSpan.FromMilliseconds(280);
                _saveTimer.Tick += delegate
                {
                    _saveTimer.Stop();
                    if (!_disposed) _host.NotifyConfigChanged();
                };
            }
            _saveTimer.Stop();
            _saveTimer.Start();
        }
    }
}
