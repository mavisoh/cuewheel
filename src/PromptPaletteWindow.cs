using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CopilotRadial
{
    /// <summary>
    /// Spotlight-style prompt picker. It opens above the active application,
    /// searches the merged local/community prompt library and pastes the chosen
    /// prompt back into whatever input field had focus before it opened.
    /// </summary>
    internal sealed class PromptPaletteWindow : Window
    {
        private readonly PromptLibrary _library;
        private readonly PromptConfig _config;
        private readonly Palette _p;
        private readonly bool _reduceMotion;
        private readonly Action<Action<bool, string>> _ensureOnline;
        private HwndSource _source;
        private int _blurSuppressUntil;
        private bool _onlineLoading;
        private TextBlock _manageLink;
        private int _targetLeftPx;
        private int _targetTopPx;

        private Border _panel;
        private TranslateTransform _panelShift;
        private ScaleTransform _panelScale;
        private TextBox _search;
        private TextBlock _placeholder;
        private WrapPanel _scopeRow;
        private Border _categoryChip;
        private TextBlock _categoryText;
        private SolidColorBrush _categoryBg;
        private SolidColorBrush _categoryBorderBrush;
        private Popup _categoryPopup;
        private ScrollViewer _resultScroll;
        private StackPanel _resultStack;
        private TextBlock _countText;
        private TextBlock _statusText;
        private TextBlock _previewTitle;
        private WrapPanel _previewMeta;
        private TextBlock _previewBody;
        private TextBlock _previewChars;
        private TextBlock _previewEmpty;
        private ScrollViewer _previewScroll;

        private readonly List<PromptItem> _results = new List<PromptItem>();
        private readonly List<Border> _rows = new List<Border>();
        private readonly List<Border> _bars = new List<Border>();
        private int _selected = -1;
        private int _rowBuildGeneration;
        private int _rowBuildNext;
        private string _scope = "all";
        private string _category = "";
        private string _sourceFilter = "";
        private bool _closing;
        private bool _ready;
        private bool _imeComposing;
        private bool _dirty = true;
        private int _hideGeneration;
        private DispatcherTimer _statusTimer;
        private DispatcherTimer _searchTimer;
        private DispatcherTimer _readyTimer;
        private DispatcherTimer _entranceTimer;
        private DispatcherTimer _releaseTimer;
        private IntPtr _outsideHook;
        private Nat.LowLevelMouseProc _outsideProc;

        public event Action<PromptItem, bool> Chosen;
        public event Action ManageRequested;
        public event Action DiscoverRequested;

        public bool IsPaletteOpen
        {
            get { return IsVisible && !_closing; }
        }

        public PromptPaletteWindow(PromptLibrary library, PromptConfig config, Palette p, bool reduceMotion,
            Action<Action<bool, string>> ensureOnline)
        {
            _library = library;
            _config = config;
            _p = AppSkin.Console(p);
            _reduceMotion = reduceMotion;
            _ensureOnline = ensureOnline;

            Title = Brand.PromptWindowTitle;
            WindowStyle = WindowStyle.None;
            // An opaque, DWM-rounded window avoids the large per-summon
            // surface churn of a layered (AllowsTransparency) window while
            // keeping the same rounded, borderless look as Settings/Plaza.
            AllowsTransparency = false;
            Background = Ui.Lin(_p.WindowTop, _p.WindowBottom, 90);
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = true;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = Ui.FontUi;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            Width = 812;
            Height = 608;
            Content = BuildContent();
            PreviewKeyDown += OnPreviewKeyDown;
            SourceInitialized += OnSourceInitialized;
            Activated += delegate
            {
                // Activation is the real readiness signal. The short timer is
                // only a fallback for hosts that do not raise Activated.
                if (IsVisible) _ready = true;
            };
            Deactivated += delegate { CloseOnBlurIfNeeded(); };
            Closed += OnClosed;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                _source = HwndSource.FromHwnd(hwnd);
                if (_source != null) _source.AddHook(WndProc);
                int pref = Nat.DWMWCP_ROUND;
                Nat.DwmSetWindowAttribute(hwnd, Nat.DWMWA_WINDOW_CORNER_PREFERENCE,
                    ref pref, sizeof(int));
                int dark = _p.IsDark ? 1 : 0;
                Nat.DwmSetWindowAttribute(hwnd, Nat.DWMWA_USE_IMMERSIVE_DARK_MODE,
                    ref dark, sizeof(int));
            }
            catch { }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // WPF's Deactivated event is normally enough, but some host
            // windows and click-through transitions only produce WM_ACTIVATE.
            // Keep both paths; the guard makes the second one a no-op.
            if (msg == 0x0006 /* WM_ACTIVATE */ && (wParam.ToInt32() & 0xFFFF) == 0 /* WA_INACTIVE */)
                CloseOnBlurIfNeeded();
            return IntPtr.Zero;
        }

        private void CloseOnBlurIfNeeded()
        {
            if (!IsVisible || !_ready || _closing) return;
            if (!_config.CloseOnBlur) return;
            if (Environment.TickCount < _blurSuppressUntil) return;
            if (_categoryPopup != null && _categoryPopup.IsOpen) return;
            DismissAnimated();
        }

        public void ShowPalette()
        {
            _hideGeneration++;
            _closing = false;
            _ready = false;
            _blurSuppressUntil = Environment.TickCount + 220;
            if (_releaseTimer != null) _releaseTimer.Stop();
            PlaceNearCursor();

            // Window.Opacity on an opaque AllowsTransparency=false window is
            // composited as a black, unpainted surface. Fade the inner panel
            // instead: the window background is already the same gradient, so
            // the shell appears immediately and only the content fades in.
            _panel.BeginAnimation(UIElement.OpacityProperty, null);
            _panelScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _panelScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _panelShift.BeginAnimation(TranslateTransform.YProperty, null);
            if (!_reduceMotion)
            {
                _panelScale.ScaleX = 0.97;
                _panelScale.ScaleY = 0.97;
                _panelShift.Y = -14;
                _panel.Opacity = 0;
                Ui.AnimateDouble(_panelScale, ScaleTransform.ScaleXProperty, 1, 150, Ui.EaseOutExpo);
                Ui.AnimateDouble(_panelScale, ScaleTransform.ScaleYProperty, 1, 150, Ui.EaseOutExpo);
                Ui.AnimateDouble(_panelShift, TranslateTransform.YProperty, 0, 170, Ui.EaseOutExpo);
                Ui.FadeIn(_panel, 120, 1);
            }
            else
            {
                _panelScale.ScaleX = 1;
                _panelScale.ScaleY = 1;
                _panelShift.Y = 0;
                _panel.Opacity = 1;
            }

            // Build the result rows before the window is mapped, so the first
            // painted frame already contains the list. This makes the visible
            // latency feel much shorter than opening an empty window and
            // filling it on the next dispatcher pass.
            string sourceBefore = _sourceFilter;
            BuildScopeChips();
            if (!string.Equals(sourceBefore, _sourceFilter, StringComparison.OrdinalIgnoreCase))
                _dirty = true;
            if (_dirty || _results.Count == 0) RefreshResults();
            Perf.Mark("palette prepared");

            if (!IsVisible) Show();
            ApplyPhysicalPlacement();
            Perf.Mark("palette show returned");
            if (Perf.TimingLog)
            {
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(this).Handle;
                    Nat.RECT rect;
                    Nat.GetWindowRect(hwnd, out rect);
                    Log.Info("PERF palette dpi: visual=" +
                        VisualTreeHelper.GetDpi(this).DpiScaleX.ToString("F2") +
                        " window=" + Nat.GetDpiForWindow(hwnd) +
                        " left=" + Left.ToString("F1") +
                        " width=" + ActualWidth.ToString("F1") +
                        " target=" + _targetLeftPx + "," + _targetTopPx +
                        " actual=" + rect.Left + "," + rect.Top);
                }
                catch { }
            }
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (IsVisible && !_closing) ApplyPhysicalPlacement();
            }), DispatcherPriority.Loaded);

            // SetForegroundWindow from a background hotkey is often refused;
            // attach to the foreground thread so the search box really gets
            // keyboard focus (and so Deactivated can fire when focus leaves).
            try { Nat.ForceForeground(new WindowInteropHelper(this).Handle); }
            catch { }
            try { Activate(); } catch { }
            _search.Focus();
            Keyboard.Focus(_search);
            if (_search.Text.Length > 0) _search.SelectAll();
            InstallOutsideClickHook();
            EnsureOnlineIfNeeded();

            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (!IsVisible || _closing) return;
                if (!IsActive) Activate();
                _search.Focus();
                Keyboard.Focus(_search);
            }), DispatcherPriority.Input);

            if (_readyTimer == null)
            {
                _readyTimer = new DispatcherTimer();
                _readyTimer.Interval = TimeSpan.FromMilliseconds(150);
                _readyTimer.Tick += delegate
                {
                    _readyTimer.Stop();
                    if (IsVisible) _ready = true;
                };
            }
            _readyTimer.Stop();
            _readyTimer.Start();

            if (_entranceTimer == null)
            {
                _entranceTimer = new DispatcherTimer();
                _entranceTimer.Interval = TimeSpan.FromMilliseconds(260);
                _entranceTimer.Tick += delegate
                {
                    _entranceTimer.Stop();
                    if (!IsVisible || _closing) return;
                    // Stop the one-shot entrance clocks and hold the final
                    // values. Leaving them alive keeps WPF animation timing
                    // resources around for every summon.
                    _panelScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    _panelScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    _panelShift.BeginAnimation(TranslateTransform.YProperty, null);
                    _panel.BeginAnimation(UIElement.OpacityProperty, null);
                    _panelScale.ScaleX = 1;
                    _panelScale.ScaleY = 1;
                    _panelShift.Y = 0;
                    _panel.Opacity = 1;
                };
            }
            _entranceTimer.Stop();
            _entranceTimer.Start();
        }

        /// <summary>Hide immediately and reset for the next summon.</summary>
        public void DismissNow()
        {
            _hideGeneration++;
            if (!IsVisible)
            {
                _closing = false;
                _ready = false;
                return;
            }
            _closing = true;
            FinishHide();
        }

        /// <summary>Hide with the normal fade. Used by Esc and the hotkey toggle.</summary>
        public void Dismiss()
        {
            DismissAnimated();
        }

        private void DismissAnimated()
        {
            if (!IsVisible || _closing) return;
            _closing = true;
            int generation = ++_hideGeneration;
            RemoveOutsideClickHook();
            if (_readyTimer != null) _readyTimer.Stop();
            if (_reduceMotion)
            {
                FinishHide();
                return;
            }
            _panel.BeginAnimation(UIElement.OpacityProperty, null);
            DoubleAnimation fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(70));
            fade.EasingFunction = Ui.EaseIn;
            fade.Completed += delegate
            {
                if (generation != _hideGeneration) return;
                _panel.BeginAnimation(UIElement.OpacityProperty, null);
                FinishHide();
            };
            _panel.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private void FinishHide()
        {
            RemoveOutsideClickHook();
            if (_readyTimer != null) _readyTimer.Stop();
            if (_entranceTimer != null) _entranceTimer.Stop();
            if (_panel != null)
            {
                _panel.BeginAnimation(UIElement.OpacityProperty, null);
                _panel.Opacity = 1;
            }
            try { Hide(); } catch { }
            _closing = false;
            _ready = false;
            ResetForNextOpen();

            // Keep the window for fast re-summons, but release its native
            // composition resources once the user has been idle for a while.
            // Without this, repeated show/hide cycles make WPF accumulate
            // private surfaces over a long tray session.
            if (_releaseTimer == null)
            {
                _releaseTimer = new DispatcherTimer();
                _releaseTimer.Interval = TimeSpan.FromSeconds(20);
                _releaseTimer.Tick += delegate
                {
                    _releaseTimer.Stop();
                    if (!IsVisible && !_closing)
                    {
                        Log.Info("提示词面板闲置释放");
                        CloseNow();
                        Perf.Mark("palette released");
                    }
                };
            }
            _releaseTimer.Stop();
            _releaseTimer.Start();
        }

        private void ResetForNextOpen()
        {
            // Keep the result rows and the last query alive while hidden.
            // Rebuilding an identical WPF visual tree on every summon is what
            // used to make private memory climb by several MB per open; a
            // soft reset keeps memory flat and makes reopen effectively free.
            // The next open selects the previous query so typing replaces it.
            if (_categoryPopup != null) _categoryPopup.IsOpen = false;
            if (_statusTimer != null) _statusTimer.Stop();
            if (_searchTimer != null) _searchTimer.Stop();
            if (_statusText != null) _statusText.Text = "";
            _imeComposing = false;
        }

        /// <summary>Really close the window. Used only when the app exits.</summary>
        public void CloseNow()
        {
            _closing = true;
            RemoveOutsideClickHook();
            if (_readyTimer != null) _readyTimer.Stop();
            if (_entranceTimer != null) _entranceTimer.Stop();
            if (_releaseTimer != null) _releaseTimer.Stop();
            try { Close(); }
            catch { }
        }

        public void RefreshFromLibrary()
        {
            if (_closing || _search == null) return;
            if (!IsVisible)
            {
                _dirty = true;
                return;
            }
            BuildScopeChips();
            RefreshResults();
        }

        private void EnsureOnlineIfNeeded()
        {
            if (!_library.IsOnlineMode || _library.OnlineCount > 0) return;
            if (_ensureOnline == null || _onlineLoading) return;
            _onlineLoading = true;
            ShowStatus("正在加载在线词库…");
            _ensureOnline(delegate(bool ok, string message)
            {
                _onlineLoading = false;
                if (_closing) return;
                if (!IsVisible)
                {
                    _dirty = true;
                    return;
                }
                if (!ok && !string.IsNullOrEmpty(message)) ShowStatus(message);
                else if (ok) ShowStatus("在线词库已就绪");
                RefreshResults();
            });
        }

        // WPF's Deactivated event is not raised in every foreground-stealing
        // path. A lightweight low-level mouse hook gives us a deterministic
        // "clicked outside" signal without swallowing the click. It is only
        // installed while the panel is visible and close-on-blur is enabled.
        private void InstallOutsideClickHook()
        {
            if (!_config.CloseOnBlur || _outsideHook != IntPtr.Zero) return;
            try
            {
                if (_outsideProc == null) _outsideProc = new Nat.LowLevelMouseProc(OutsideClickProc);
                _outsideHook = Nat.SetWindowsHookEx(Nat.WH_MOUSE_LL, _outsideProc,
                    Nat.GetModuleHandle(null), 0);
            }
            catch { _outsideHook = IntPtr.Zero; }
        }

        private void RemoveOutsideClickHook()
        {
            if (_outsideHook == IntPtr.Zero) return;
            try { Nat.UnhookWindowsHookEx(_outsideHook); } catch { }
            _outsideHook = IntPtr.Zero;
        }

        private IntPtr OutsideClickProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && IsVisible && !_closing)
            {
                int msg = wParam.ToInt32();
                if (msg == Nat.WM_LBUTTONDOWN || msg == Nat.WM_RBUTTONDOWN ||
                    msg == Nat.WM_MBUTTONDOWN || msg == Nat.WM_XBUTTONDOWN)
                {
                    if (Environment.TickCount >= _blurSuppressUntil)
                    {
                        try
                        {
                            Nat.MSLLHOOKSTRUCT data = (Nat.MSLLHOOKSTRUCT)Marshal.PtrToStructure(
                                lParam, typeof(Nat.MSLLHOOKSTRUCT));
                            if (!IsPointInsideWindow(data.pt) &&
                                !IsPointInsideCategoryPopup(data.pt))
                            {
                                Dispatcher.BeginInvoke(new Action(delegate
                                {
                                    if (IsVisible && !_closing) DismissAnimated();
                                }), DispatcherPriority.Input);
                            }
                        }
                        catch { }
                    }
                }
            }
            return Nat.CallNextHookEx(_outsideHook, nCode, wParam, lParam);
        }

        private bool IsPointInsideWindow(Nat.POINT point)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return false;
                Nat.RECT rect;
                if (!Nat.GetWindowRect(hwnd, out rect)) return false;
                return point.X >= rect.Left && point.X < rect.Right &&
                       point.Y >= rect.Top && point.Y < rect.Bottom;
            }
            catch { return false; }
        }

        private bool IsPointInsideCategoryPopup(Nat.POINT point)
        {
            if (_categoryPopup == null || !_categoryPopup.IsOpen || _categoryPopup.Child == null)
                return false;
            try
            {
                HwndSource source = PresentationSource.FromVisual(_categoryPopup.Child) as HwndSource;
                if (source == null || source.Handle == IntPtr.Zero) return false;
                Nat.RECT rect;
                if (!Nat.GetWindowRect(source.Handle, out rect)) return false;
                return point.X >= rect.Left && point.X < rect.Right &&
                       point.Y >= rect.Top && point.Y < rect.Bottom;
            }
            catch { return false; }
        }

        private void OnClosed(object sender, EventArgs e)
        {
            _closing = true;
            RemoveOutsideClickHook();
            if (_source != null)
            {
                try { _source.RemoveHook(WndProc); } catch { }
                _source = null;
            }
            if (_statusTimer != null) { _statusTimer.Stop(); _statusTimer = null; }
            if (_searchTimer != null) { _searchTimer.Stop(); _searchTimer = null; }
            if (_readyTimer != null) { _readyTimer.Stop(); _readyTimer = null; }
            if (_entranceTimer != null) { _entranceTimer.Stop(); _entranceTimer = null; }
            if (_releaseTimer != null) { _releaseTimer.Stop(); _releaseTimer = null; }
            if (_categoryPopup != null) _categoryPopup.IsOpen = false;
        }

        // ------------------------------------------------------------------
        // Layout
        // ------------------------------------------------------------------

        private FrameworkElement BuildContent()
        {
            _panel = new Border();
            _panel.Margin = new Thickness(0);
            _panel.CornerRadius = new CornerRadius(0);
            _panel.BorderThickness = new Thickness(0);
            _panel.Background = Ui.Lin(
                Color.FromArgb(255, _p.WindowTop.R, _p.WindowTop.G, _p.WindowTop.B),
                Color.FromArgb(255, _p.WindowBottom.R, _p.WindowBottom.G, _p.WindowBottom.B), 90);
            _panelShift = new TranslateTransform(0, 0);
            _panelScale = new ScaleTransform(1, 1);
            _panel.RenderTransform = new TransformGroup { Children = { _panelScale, _panelShift } };
            _panel.RenderTransformOrigin = new Point(0.5, 0);

            Grid shell = new Grid();

            Ellipse glowA = new Ellipse();
            glowA.Width = 520;
            glowA.Height = 520;
            glowA.HorizontalAlignment = HorizontalAlignment.Right;
            glowA.VerticalAlignment = VerticalAlignment.Top;
            glowA.Margin = new Thickness(0, -230, -150, 0);
            glowA.IsHitTestVisible = false;
            glowA.Fill = GlowBrush(_p.WindowGlowA, _p.IsDark ? (byte)34 : (byte)52);
            shell.Children.Add(glowA);

            Ellipse glowB = new Ellipse();
            glowB.Width = 460;
            glowB.Height = 460;
            glowB.HorizontalAlignment = HorizontalAlignment.Left;
            glowB.VerticalAlignment = VerticalAlignment.Bottom;
            glowB.Margin = new Thickness(-190, 0, 0, -240);
            glowB.IsHitTestVisible = false;
            glowB.Fill = GlowBrush(_p.WindowGlowB, _p.IsDark ? (byte)26 : (byte)38);
            shell.Children.Add(glowB);

            Grid content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            shell.Children.Add(content);

            content.Children.Add(BuildHeader());

            FrameworkElement chips = BuildChipRow();
            Grid.SetRow(chips, 1);
            content.Children.Add(chips);

            Border divider = new Border();
            divider.Height = 1;
            divider.Background = new SolidColorBrush(_p.Divider);
            Grid.SetRow(divider, 2);
            divider.VerticalAlignment = VerticalAlignment.Top;
            content.Children.Add(divider);

            FrameworkElement body = BuildBody();
            Grid.SetRow(body, 2);
            content.Children.Add(body);

            FrameworkElement footer = BuildFooter();
            Grid.SetRow(footer, 3);
            content.Children.Add(footer);

            _panel.Child = shell;
            return _panel;
        }

        private FrameworkElement BuildHeader()
        {
            Grid header = new Grid();
            header.Margin = new Thickness(24, 20, 20, 13);
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock icon = Ui.Text("", 18, _p.TextTertiary, FontWeights.Normal, Ui.FontIcon);
            icon.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(icon);

            Grid searchHost = new Grid();
            searchHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _search = new TextBox();
            _search.Background = Brushes.Transparent;
            _search.BorderThickness = new Thickness(0);
            _search.Foreground = new SolidColorBrush(_p.TextPrimary);
            _search.CaretBrush = new SolidColorBrush(_p.Accent);
            _search.SelectionBrush = new SolidColorBrush(Ui.Alpha(_p.Accent, 90));
            _search.FontFamily = Ui.FontDisplay;
            _search.FontSize = 20;
            _search.Padding = new Thickness(0);
            _search.Height = 40;
            _search.VerticalContentAlignment = VerticalAlignment.Center;
            _search.SpellCheck.IsEnabled = false;
            // Track IME composition so Enter and arrow keys first go to the
            // Chinese input method instead of inserting a partially composed
            // query or moving the result selection.
            TextCompositionManager.AddTextInputStartHandler(_search,
                delegate(object s, TextCompositionEventArgs ce) { _imeComposing = true; });
            TextCompositionManager.AddTextInputUpdateHandler(_search,
                delegate(object s, TextCompositionEventArgs ce) { _imeComposing = true; });
            TextCompositionManager.AddTextInputHandler(_search,
                delegate(object s, TextCompositionEventArgs ce) { _imeComposing = false; });
            _search.GotKeyboardFocus += delegate { _imeComposing = false; };
            _search.LostKeyboardFocus += delegate { _imeComposing = false; };
            _search.TextChanged += delegate
            {
                _placeholder.Visibility = string.IsNullOrEmpty(_search.Text) ? Visibility.Visible : Visibility.Collapsed;
                _dirty = true;
                if (_searchTimer == null)
                {
                    _searchTimer = new DispatcherTimer();
                    _searchTimer.Interval = TimeSpan.FromMilliseconds(80);
                    _searchTimer.Tick += delegate
                    {
                        _searchTimer.Stop();
                        RefreshResults();
                    };
                }
                _searchTimer.Stop();
                _searchTimer.Start();
            };
            searchHost.Children.Add(_search);

            _placeholder = Ui.Text("搜索提示词，输入 :短码 或 #分类", 17, _p.TextTertiary, FontWeights.Normal, Ui.FontDisplay);
            _placeholder.VerticalAlignment = VerticalAlignment.Center;
            _placeholder.Margin = new Thickness(1, 0, 0, 1);
            _placeholder.IsHitTestVisible = false;
            // Some flows raise TextChanged once while the template is applied,
            // before the field is known to be empty; make the idle state explicit.
            _placeholder.Visibility = Visibility.Visible;
            searchHost.Children.Add(_placeholder);

            Grid.SetColumn(searchHost, 1);
            header.Children.Add(searchHost);

            Border esc = Ui.Keycap(_p, "Esc");
            esc.VerticalAlignment = VerticalAlignment.Center;
            esc.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(esc, 2);
            header.Children.Add(esc);
            return header;
        }

        private FrameworkElement BuildChipRow()
        {
            Grid row = new Grid();
            row.Margin = new Thickness(23, 0, 20, 14);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _scopeRow = new WrapPanel();
            _scopeRow.Orientation = Orientation.Horizontal;
            row.Children.Add(_scopeRow);
            BuildScopeChips();

            BuildCategoryChip();
            Grid.SetColumn(_categoryChip, 1);
            row.Children.Add(_categoryChip);
            return row;
        }

        private void BuildScopeChips()
        {
            if (_scopeRow == null) return;
            _scopeRow.Children.Clear();

            List<PromptSourceConfig> enabled = new List<PromptSourceConfig>();
            if (!_library.IsOffMode && _config.Sources != null)
            {
                for (int i = 0; i < _config.Sources.Count; i++)
                {
                    PromptSourceConfig src = _config.Sources[i];
                    if (src != null && src.Enabled) enabled.Add(src);
                }
            }
            bool valid = string.IsNullOrEmpty(_sourceFilter);
            for (int i = 0; i < enabled.Count; i++)
            {
                if (string.Equals(enabled[i].Id, _sourceFilter, StringComparison.OrdinalIgnoreCase))
                {
                    valid = true;
                    break;
                }
            }
            if (!valid)
            {
                _sourceFilter = "";
                if (string.Equals(_scope, "community", StringComparison.OrdinalIgnoreCase))
                    _scope = "all";
            }

            _scopeRow.Children.Add(ScopeChip("all", "全部", ""));
            _scopeRow.Children.Add(ScopeChip("favorite", "收藏", ""));
            _scopeRow.Children.Add(ScopeChip("mine", "我的", ""));
            for (int i = 0; i < enabled.Count; i++)
                _scopeRow.Children.Add(ScopeChip("community", enabled[i].Name, enabled[i].Id));
        }

        private Border ScopeChip(string scope, string label, string source)
        {
            bool selected = string.Equals(_scope, scope, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(_sourceFilter ?? "", source ?? "", StringComparison.OrdinalIgnoreCase);
            Border chip = new Border();
            chip.Height = 32;
            chip.CornerRadius = new CornerRadius(8);
            chip.Padding = new Thickness(12, 0, 12, 0);
            chip.Margin = new Thickness(0, 0, 6, 0);
            chip.Cursor = Cursors.Hand;
            chip.Background = new SolidColorBrush(selected
                ? AppSkin.Ink(_p)
                : Colors.Transparent);
            chip.BorderThickness = new Thickness(1);
            chip.BorderBrush = new SolidColorBrush(Colors.Transparent);
            TextBlock text = Ui.Text(label, 12,
                selected ? AppSkin.OnInk(_p) : _p.TextSecondary,
                selected ? FontWeights.Medium : FontWeights.Normal, Ui.FontUi);
            text.VerticalAlignment = VerticalAlignment.Center;
            chip.Child = text;
            SolidColorBrush bg = (SolidColorBrush)chip.Background;
            chip.MouseEnter += delegate
            {
                if (!selected) Ui.AnimateColor(bg, _p.SurfaceHover, 100);
            };
            chip.MouseLeave += delegate
            {
                if (!selected) Ui.AnimateColor(bg, Colors.Transparent, 140);
            };
            chip.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (string.Equals(_scope, scope, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(_sourceFilter ?? "", source ?? "", StringComparison.OrdinalIgnoreCase)) return;
                long clickStart = Stopwatch.GetTimestamp();
                _scope = scope;
                _sourceFilter = source ?? "";
                BuildScopeChips();
                RefreshResults();
                _search.Focus();
                if (Perf.TimingLog)
                    Log.Info("PERF scope click: " + Perf.MsSince(clickStart).ToString("F1") + " ms");
            };
            return chip;
        }

        private void BuildCategoryChip()
        {
            _categoryChip = new Border();
            _categoryChip.Height = 32;
            _categoryChip.CornerRadius = new CornerRadius(8);
            _categoryChip.Padding = new Thickness(12, 0, 11, 0);
            _categoryChip.Cursor = Cursors.Hand;
            _categoryChip.BorderThickness = new Thickness(1);
            _categoryBg = new SolidColorBrush(Colors.Transparent);
            _categoryBorderBrush = new SolidColorBrush(_p.CardBorder);
            _categoryChip.Background = _categoryBg;
            _categoryChip.BorderBrush = _categoryBorderBrush;

            StackPanel inner = new StackPanel();
            inner.Orientation = Orientation.Horizontal;
            TextBlock glyph = Ui.Text("", 12, string.IsNullOrEmpty(_category) ? _p.TextSecondary : _p.Accent,
                FontWeights.Normal, Ui.FontIcon);
            glyph.VerticalAlignment = VerticalAlignment.Center;
            glyph.Margin = new Thickness(0, 0, 7, 0);
            inner.Children.Add(glyph);
            _categoryText = Ui.Text(string.IsNullOrEmpty(_category) ? "全部分类" : _category, 12,
                string.IsNullOrEmpty(_category) ? _p.TextSecondary : _p.Accent, FontWeights.Medium, Ui.FontUi);
            _categoryText.VerticalAlignment = VerticalAlignment.Center;
            inner.Children.Add(_categoryText);
            TextBlock chevron = Ui.Text("", 9, _p.TextSecondary, FontWeights.Normal, Ui.FontIcon);
            chevron.VerticalAlignment = VerticalAlignment.Center;
            chevron.Margin = new Thickness(8, 1, 0, 0);
            inner.Children.Add(chevron);
            _categoryChip.Child = inner;

            _categoryChip.MouseEnter += delegate { Ui.AnimateColor(_categoryBg, _p.SurfaceHover, 100); };
            _categoryChip.MouseLeave += delegate
            {
                Ui.AnimateColor(_categoryBg, string.IsNullOrEmpty(_category)
                    ? Colors.Transparent : _p.AccentSoft, 140);
            };
            _categoryChip.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                OpenCategoryPopup();
            };
            UpdateCategoryChip();
        }

        private void UpdateCategoryChip()
        {
            if (_categoryChip == null || _categoryText == null) return;
            bool active = !string.IsNullOrEmpty(_category);
            _categoryText.Text = active ? _category : "全部分类";
            _categoryText.Foreground = new SolidColorBrush(active ? _p.Accent : _p.TextSecondary);
            _categoryBg.BeginAnimation(SolidColorBrush.ColorProperty, null);
            _categoryBg.Color = active ? _p.AccentSoft : Colors.Transparent;
            _categoryBorderBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            _categoryBorderBrush.Color = active
                ? Ui.Alpha(_p.Accent, _p.IsDark ? (byte)80 : (byte)55)
                : _p.CardBorder;
        }

        private void OpenCategoryPopup()
        {
            _blurSuppressUntil = Environment.TickCount + 650;
            List<PromptCategoryCount> categories = _library.Categories(_scope, _sourceFilter);
            if (_categoryPopup == null)
            {
                _categoryPopup = new Popup();
                _categoryPopup.StaysOpen = false;
                _categoryPopup.AllowsTransparency = true;
                _categoryPopup.PopupAnimation = PopupAnimation.Fade;
                _categoryPopup.Placement = PlacementMode.Bottom;
                _categoryPopup.VerticalOffset = 6;
            }
            _categoryPopup.PlacementTarget = _categoryChip;

            Border card = new Border();
            card.Width = 220;
            card.MaxHeight = 340;
            card.CornerRadius = new CornerRadius(12);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = new SolidColorBrush(_p.CardBorder);
            card.Background = new SolidColorBrush(_p.CardTop);
            Ui.SetShadow(card, Colors.Black, 28, 8, _p.IsDark ? 0.46 : 0.16);
            card.Padding = new Thickness(5);

            ScrollViewer scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroll.MaxHeight = 318;
            StackPanel list = new StackPanel();
            list.Children.Add(CategoryOption("全部分类", ""));
            for (int i = 0; i < categories.Count; i++)
                list.Children.Add(CategoryOption(categories[i].Name, categories[i].Name));
            scroll.Content = list;
            card.Child = scroll;

            _categoryPopup.Child = card;
            _categoryPopup.IsOpen = true;
        }

        private FrameworkElement CategoryOption(string label, string value)
        {
            bool selected = string.IsNullOrEmpty(value)
                ? string.IsNullOrEmpty(_category)
                : string.Equals(_category, value, StringComparison.OrdinalIgnoreCase);
            Border row = new Border();
            row.CornerRadius = new CornerRadius(8);
            row.Padding = new Thickness(11, 8, 11, 8);
            row.Margin = new Thickness(1, 1, 1, 1);
            row.Cursor = Cursors.Hand;
            SolidColorBrush bg = new SolidColorBrush(selected ? _p.AccentSoft : Colors.Transparent);
            row.Background = bg;
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock t = Ui.Text(label, 13.5, selected ? _p.Accent : _p.TextPrimary,
                selected ? FontWeights.Medium : FontWeights.Normal, Ui.FontUi);
            t.VerticalAlignment = VerticalAlignment.Center;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            g.Children.Add(t);
            if (selected)
            {
                TextBlock check = Ui.Text("", 10, _p.Accent, FontWeights.Normal, Ui.FontIcon);
                check.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(check, 1);
                g.Children.Add(check);
            }
            row.Child = g;
            row.MouseEnter += delegate { if (!selected) Ui.AnimateColor(bg, _p.SurfaceHover, 90); };
            row.MouseLeave += delegate { if (!selected) Ui.AnimateColor(bg, Colors.Transparent, 140); };
            row.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (_categoryPopup != null) _categoryPopup.IsOpen = false;
                _category = value ?? "";
                UpdateCategoryChip();
                RefreshResults();
                _search.Focus();
            };
            return row;
        }

        private FrameworkElement BuildBody()
        {
            Grid body = new Grid();
            body.Margin = new Thickness(0, 1, 0, 0);
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(328) });

            _resultScroll = new ScrollViewer();
            _resultScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _resultScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _resultScroll.Padding = new Thickness(16, 10, 10, 10);
            _resultScroll.Focusable = false;
            _resultStack = new StackPanel();
            _resultScroll.Content = _resultStack;
            body.Children.Add(_resultScroll);

            Border divider = new Border();
            divider.Width = 1;
            divider.Background = new SolidColorBrush(_p.Divider);
            divider.Margin = new Thickness(0, 12, 0, 12);
            Grid.SetColumn(divider, 1);
            body.Children.Add(divider);

            FrameworkElement preview = BuildPreview();
            Grid.SetColumn(preview, 2);
            body.Children.Add(preview);
            return body;
        }

        private FrameworkElement BuildPreview()
        {
            Grid preview = new Grid();
            preview.Margin = new Thickness(20, 16, 20, 14);
            preview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            preview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            preview.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            preview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _previewTitle = Ui.Text("", 20, _p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            _previewTitle.TextWrapping = TextWrapping.Wrap;
            _previewTitle.LineHeight = 28;
            preview.Children.Add(_previewTitle);

            _previewMeta = new WrapPanel();
            _previewMeta.Margin = new Thickness(0, 12, 0, 0);
            Grid.SetRow(_previewMeta, 1);
            preview.Children.Add(_previewMeta);

            _previewScroll = new ScrollViewer();
            _previewScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _previewScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _previewScroll.Margin = new Thickness(0, 15, 0, 0);
            _previewScroll.Focusable = false;
            Grid.SetRow(_previewScroll, 2);
            preview.Children.Add(_previewScroll);

            Grid bodyHost = new Grid();
            _previewBody = Ui.Text("", 13, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _previewBody.TextWrapping = TextWrapping.Wrap;
            _previewBody.LineHeight = 21.5;
            TextOptions.SetTextFormattingMode(_previewBody, TextFormattingMode.Ideal);
            bodyHost.Children.Add(_previewBody);

            _previewEmpty = Ui.Text("在左侧选择一个提示词\n\nEnter 插入到刚才的输入框\nCtrl + Enter 仅复制内容", 12.5,
                _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _previewEmpty.TextWrapping = TextWrapping.Wrap;
            _previewEmpty.LineHeight = 22;
            bodyHost.Children.Add(_previewEmpty);
            _previewScroll.Content = bodyHost;

            _previewChars = Ui.Text("", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _previewChars.HorizontalAlignment = HorizontalAlignment.Right;
            _previewChars.Margin = new Thickness(0, 9, 0, 0);
            Grid.SetRow(_previewChars, 3);
            preview.Children.Add(_previewChars);
            return preview;
        }

        private FrameworkElement BuildFooter()
        {
            Grid footer = new Grid();
            footer.Margin = new Thickness(22, 10, 20, 13);
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel();
            left.Orientation = Orientation.Horizontal;
            left.VerticalAlignment = VerticalAlignment.Center;
            _countText = Ui.Text("", 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _countText.VerticalAlignment = VerticalAlignment.Center;
            left.Children.Add(_countText);
            _statusText = Ui.Text("", 11.5, _p.Success, FontWeights.Medium, Ui.FontUi);
            _statusText.VerticalAlignment = VerticalAlignment.Center;
            _statusText.Margin = new Thickness(10, 0, 0, 0);
            left.Children.Add(_statusText);
            _manageLink = Ui.Text("管理词库", 11.5, _p.TextSecondary, FontWeights.Medium, Ui.FontUi);
            _manageLink.VerticalAlignment = VerticalAlignment.Center;
            _manageLink.Margin = new Thickness(14, 0, 0, 0);
            _manageLink.Cursor = Cursors.Hand;
            _manageLink.MouseLeftButtonUp += delegate
            {
                Action handler = ManageRequested;
                DismissNow();
                if (handler != null) handler();
            };
            left.Children.Add(_manageLink);
            TextBlock discoverLink = Ui.Text("发现", 11.5, _p.TextSecondary, FontWeights.Medium, Ui.FontUi);
            discoverLink.VerticalAlignment = VerticalAlignment.Center;
            discoverLink.Margin = new Thickness(14, 0, 0, 0);
            discoverLink.Cursor = Cursors.Hand;
            discoverLink.MouseLeftButtonUp += delegate
            {
                Action handler = DiscoverRequested;
                DismissNow();
                if (handler != null) handler();
            };
            left.Children.Add(discoverLink);
            footer.Children.Add(left);

            StackPanel hints = new StackPanel();
            hints.Orientation = Orientation.Horizontal;
            hints.VerticalAlignment = VerticalAlignment.Center;
            hints.Children.Add(FooterHint("↑↓", "选择"));
            hints.Children.Add(FooterHint("Enter", "插入"));
            hints.Children.Add(FooterHint("Ctrl+Enter", "复制"));
            hints.Children.Add(FooterHint("Esc", "关闭"));
            Grid.SetColumn(hints, 1);
            footer.Children.Add(hints);
            return footer;
        }

        private FrameworkElement FooterHint(string key, string label)
        {
            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            sp.Margin = new Thickness(9, 0, 0, 0);
            Border cap = Ui.Keycap(_p, key);
            cap.Height = 22;
            cap.Padding = new Thickness(7, 2, 7, 3);
            cap.Margin = new Thickness(0, 0, 4, 0);
            TextBlock capText = cap.Child as TextBlock;
            if (capText != null) capText.FontSize = 10.5;
            sp.Children.Add(cap);
            TextBlock t = Ui.Text(label, 11.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            t.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(t);
            return sp;
        }

        // ------------------------------------------------------------------
        // Results
        // ------------------------------------------------------------------

        private void RefreshResults()
        {
            long perfStart = Stopwatch.GetTimestamp();
            string keepId = (_selected >= 0 && _selected < _results.Count) ? _results[_selected].Id : null;
            _results.Clear();
            _results.AddRange(_library.Search(_search.Text, _scope, _category, _sourceFilter, 50));
            _selected = -1;
            if (keepId != null)
            {
                for (int i = 0; i < _results.Count; i++)
                {
                    if (string.Equals(_results[i].Id, keepId, StringComparison.OrdinalIgnoreCase))
                    {
                        _selected = i;
                        break;
                    }
                }
            }
            if (_selected < 0 && _results.Count > 0) _selected = 0;

            _resultStack.Children.Clear();
            _rows.Clear();
            _bars.Clear();
            int buildGeneration = ++_rowBuildGeneration;
            _rowBuildNext = 0;

            if (_results.Count == 0)
            {
                _resultStack.Children.Add(BuildEmptyState());
                UpdatePreview(null);
            }
            else
            {
                // Build the first screenful immediately, then fill the rest
                // in small background chunks. Rebuilding all 50 rows in one
                // dispatcher turn blocked mouse input for ~50 ms whenever a
                // scope/source chip was clicked.
                int first = Math.Min(_results.Count, 12);
                for (; _rowBuildNext < first; _rowBuildNext++)
                    _resultStack.Children.Add(BuildRow(_results[_rowBuildNext], _rowBuildNext));
                Select(_selected, false);
                if (_rowBuildNext < _results.Count)
                {
                    Dispatcher.BeginInvoke(new Action(delegate { BuildRowChunk(buildGeneration); }),
                        DispatcherPriority.Background);
                }
            }

            string pool;
            if (_library.IsOnlineMode)
                pool = "在线词库 " + _library.OnlineCount + " 条 · 不占用本地";
            else if (_library.IsOffMode)
                pool = "仅我的 " + _library.LocalCount + " 条";
            else
                pool = "词库共 " + _library.TotalCount + " 条";
            _countText.Text = _results.Count == 0
                ? "0 条结果 · " + pool
                : (_results.Count >= 50 ? "显示前 50 条 · " + pool
                    : _results.Count + " 条结果 · " + pool);
            if (_resultScroll != null) _resultScroll.ScrollToTop();
            _dirty = false;
            if (Perf.TimingLog)
                Log.Info("PERF prompt refresh: " + Perf.MsSince(perfStart).ToString("F1") +
                    " ms · " + _results.Count + " rows");
        }

        private void BuildRowChunk(int generation)
        {
            if (generation != _rowBuildGeneration) return;
            if (_closing || !IsVisible || _resultStack == null)
            {
                _dirty = true;
                return;
            }
            int end = Math.Min(_results.Count, _rowBuildNext + 10);
            for (; _rowBuildNext < end; _rowBuildNext++)
                _resultStack.Children.Add(BuildRow(_results[_rowBuildNext], _rowBuildNext));
            if (_selected >= 0 && _selected < _results.Count)
                Select(_selected, false);
            if (_rowBuildNext < _results.Count)
            {
                Dispatcher.BeginInvoke(new Action(delegate { BuildRowChunk(generation); }),
                    DispatcherPriority.Background);
            }
        }

        private FrameworkElement BuildEmptyState()
        {
            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(16, 54, 16, 0);
            TextBlock icon = Ui.Text("", 24, _p.TextTertiary, FontWeights.Normal, Ui.FontIcon);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(icon);
            string heading;
            string hintText;
            if (_library.IsOnlineMode && _onlineLoading)
            {
                heading = "正在加载在线词库…";
                hintText = "首次加载约 5 MB，不会写入本地磁盘。";
            }
            else if (_scope == "community" && _library.IsOffMode)
            {
                heading = "社区词库已关闭";
                hintText = "在设置 → 提示词中切换为本地或在线模式。";
            }
            else if (_scope == "community" && _library.IsOnlineMode && _library.OnlineCount == 0)
            {
                heading = "在线词库未加载";
                hintText = "检查网络后在提示词广场刷新，或切换为本地模式。";
            }
            else if (_scope == "favorite")
            {
                heading = "还没有收藏提示词";
                hintText = "在词条右侧点星标，它会出现在这里。";
            }
            else
            {
                heading = "没有找到匹配的提示词";
                hintText = _library.IsOnlineMode
                    ? "换个关键词，或打开提示词广场浏览在线词库。"
                    : "换个关键词，或在设置中同步社区词库。";
            }
            TextBlock title = Ui.Text(heading, 15, _p.TextPrimary, FontWeights.Medium, Ui.FontUi);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.Margin = new Thickness(0, 12, 0, 0);
            sp.Children.Add(title);
            TextBlock hint = Ui.Text(hintText, 12.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            hint.TextAlignment = TextAlignment.Center;
            hint.TextWrapping = TextWrapping.Wrap;
            hint.MaxWidth = 320;
            hint.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(hint);
            return sp;
        }

        private Border BuildRow(PromptItem item, int index)
        {
            Border row = new Border();
            row.CornerRadius = new CornerRadius(10);
            row.Margin = new Thickness(0, 1, 0, 1);
            row.Padding = new Thickness(6, 10, 10, 10);
            row.Cursor = Cursors.Hand;
            row.Background = new SolidColorBrush(Colors.Transparent);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border bar = new Border();
            bar.Width = 2;
            bar.Height = 30;
            bar.CornerRadius = new CornerRadius(1);
            bar.VerticalAlignment = VerticalAlignment.Center;
            bar.Margin = new Thickness(1, 0, 11, 0);
            bar.Background = new SolidColorBrush(Colors.Transparent);
            g.Children.Add(bar);

            StackPanel text = new StackPanel();
            text.VerticalAlignment = VerticalAlignment.Center;
            Grid titleRow = new Grid();
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock title = Ui.Text(item.Title ?? "未命名提示词", 14.5, _p.TextPrimary,
                FontWeights.Medium, Ui.FontUi);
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
            text.Children.Add(titleRow);

            TextBlock preview = Ui.Text(item.Preview, 12.5, _p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            preview.TextTrimming = TextTrimming.CharacterEllipsis;
            preview.Margin = new Thickness(0, 5, 0, 0);
            text.Children.Add(preview);
            Grid.SetColumn(text, 1);
            g.Children.Add(text);

            StackPanel right = new StackPanel();
            right.Orientation = Orientation.Horizontal;
            right.VerticalAlignment = VerticalAlignment.Center;
            right.Margin = new Thickness(8, 0, 0, 0);

            Color sourceColor = item.IsLocal ? _p.Accent : _p.Accent2;
            StackPanel source = new StackPanel();
            source.Orientation = Orientation.Horizontal;
            source.VerticalAlignment = VerticalAlignment.Center;
            Ellipse sourceDot = new Ellipse();
            sourceDot.Width = 5;
            sourceDot.Height = 5;
            sourceDot.Fill = new SolidColorBrush(sourceColor);
            sourceDot.VerticalAlignment = VerticalAlignment.Center;
            sourceDot.Margin = new Thickness(0, 0, 5, 0);
            source.Children.Add(sourceDot);
            TextBlock sourceText = Ui.Text(item.SourceLabel, 11.5, _p.TextSecondary, FontWeights.Medium, Ui.FontUi);
            sourceText.VerticalAlignment = VerticalAlignment.Center;
            source.Children.Add(sourceText);
            right.Children.Add(source);

            Border star = new Border();
            star.Width = 30;
            star.Height = 30;
            star.CornerRadius = new CornerRadius(8);
            star.Margin = new Thickness(8, 0, 0, 0);
            star.Cursor = Cursors.Hand;
            SolidColorBrush starBg = new SolidColorBrush(Colors.Transparent);
            star.Background = starBg;
            string starText = item.Transient ? ((char)0xE710).ToString() : item.FavoriteGlyph;
            TextBlock starGlyph = Ui.Text(starText, item.Transient ? 13.5 : 12.5,
                item.Transient ? _p.Accent : (item.Favorite ? _p.Accent : _p.TextSecondary),
                FontWeights.Normal, Ui.FontIcon);
            starGlyph.HorizontalAlignment = HorizontalAlignment.Center;
            starGlyph.VerticalAlignment = VerticalAlignment.Center;
            star.Child = starGlyph;
            star.ToolTip = item.Transient ? "加入我的提示词" : (item.Favorite ? "取消收藏" : "收藏");
            star.MouseEnter += delegate { Ui.AnimateColor(starBg, _p.SurfaceHover, 100); };
            star.MouseLeave += delegate { Ui.AnimateColor(starBg, Colors.Transparent, 140); };
            star.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (item.Transient)
                {
                    bool created;
                    _library.CopyToLocal(item, true, out created);
                    ShowStatus(created ? "已加入我的提示词" : "已在我的提示词中");
                }
                else
                {
                    _library.ToggleFavorite(item);
                }
                RefreshResults();
                _search.Focus();
            };
            right.Children.Add(star);

            Grid.SetColumn(right, 2);
            g.Children.Add(right);
            row.Child = g;

            row.MouseEnter += delegate
            {
                if (_selected != index) Select(index, false);
            };
            row.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Select(index, false);
                ChooseSelected(false);
            };

            _rows.Add(row);
            _bars.Add(bar);
            return row;
        }

        private void Select(int index, bool scroll)
        {
            if (index < 0 || index >= _results.Count) return;
            _selected = index;
            for (int i = 0; i < _rows.Count; i++)
            {
                bool on = i == index;
                SolidColorBrush brush = (SolidColorBrush)_rows[i].Background;
                if (brush != null && !brush.IsFrozen)
                    brush.Color = on ? _p.AccentSoft : Colors.Transparent;
                SolidColorBrush barBrush = i < _bars.Count ? (SolidColorBrush)_bars[i].Background : null;
                if (barBrush != null && !barBrush.IsFrozen)
                    barBrush.Color = on ? _p.Accent : Colors.Transparent;
            }
            UpdatePreview(_results[index]);
            if (scroll && index < _rows.Count)
            {
                try { _rows[index].BringIntoView(new Rect(0, 0, 1, 1)); }
                catch { }
            }
        }

        private void UpdatePreview(PromptItem item)
        {
            if (item == null)
            {
                _previewTitle.Text = "";
                _previewMeta.Children.Clear();
                _previewBody.Text = "";
                _previewBody.Visibility = Visibility.Collapsed;
                _previewEmpty.Visibility = Visibility.Visible;
                _previewChars.Text = "";
                if (_previewScroll != null) _previewScroll.ScrollToTop();
                return;
            }

            _previewTitle.Text = item.Title ?? "未命名提示词";
            _previewMeta.Children.Clear();
            Color categoryColor = item.IsLocal ? _p.Accent : _p.Accent2;
            _previewMeta.Children.Add(TagWithMargin(_pText(item.Category, "通用"), categoryColor));
            _previewMeta.Children.Add(TagWithMargin(item.Transient ? "在线 · 不保存" : item.SourceLabel,
                item.IsLocal ? _p.Accent2 : _p.Accent));
            if (!item.IsLocal && !string.IsNullOrEmpty(item.LanguageLabel))
                _previewMeta.Children.Add(TagWithMargin(item.LanguageLabel, _p.TextSecondary));
            if (!string.IsNullOrEmpty(item.Trigger))
                _previewMeta.Children.Add(TagWithMargin(":" + item.Trigger, _p.Warning));
            if (!string.IsNullOrEmpty(item.OriginLabel))
                _previewMeta.Children.Add(TagWithMargin(item.OriginLabel, _p.TextSecondary));
            if (item.UseCount > 0)
                _previewMeta.Children.Add(TagWithMargin("使用 " + item.UseCount + " 次", _p.TextSecondary));

            string body = item.Body ?? "";
            string description = item.Description ?? "";
            _previewBody.Text = string.IsNullOrEmpty(description)
                ? body : description + "\n\n" + body;
            _previewBody.Visibility = Visibility.Visible;
            _previewEmpty.Visibility = Visibility.Collapsed;
            _previewChars.Text = body.Length + " 字";
            if (_previewScroll != null) _previewScroll.ScrollToTop();
        }

        private static string _pText(string value, string fallback)
        {
            return string.IsNullOrEmpty(value) ? fallback : value;
        }

        private Border TagWithMargin(string text, Color color)
        {
            Border tag = Ui.Tag(_p, text, color);
            tag.Margin = new Thickness(0, 0, 5, 5);
            return tag;
        }

        private void MoveSelection(int delta)
        {
            if (_results.Count == 0) return;
            int next = _selected + delta;
            if (next < 0) next = 0;
            if (next >= _results.Count) next = _results.Count - 1;
            Select(next, true);
        }

        private void CycleScope(int direction)
        {
            List<KeyValuePair<string, string>> scopes = new List<KeyValuePair<string, string>>();
            scopes.Add(new KeyValuePair<string, string>("all", ""));
            scopes.Add(new KeyValuePair<string, string>("favorite", ""));
            scopes.Add(new KeyValuePair<string, string>("mine", ""));
            if (!_library.IsOffMode && _config.Sources != null)
            {
                for (int i = 0; i < _config.Sources.Count; i++)
                {
                    PromptSourceConfig src = _config.Sources[i];
                    if (src != null && src.Enabled)
                        scopes.Add(new KeyValuePair<string, string>("community", src.Id));
                }
            }
            int index = 0;
            for (int i = 0; i < scopes.Count; i++)
            {
                if (string.Equals(scopes[i].Key, _scope, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(scopes[i].Value ?? "", _sourceFilter ?? "", StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            }
            index = (index + direction + scopes.Count) % scopes.Count;
            _scope = scopes[index].Key;
            _sourceFilter = scopes[index].Value ?? "";
            BuildScopeChips();
            RefreshResults();
            _search.Focus();
        }

        private void ChooseSelected(bool copyOnly)
        {
            if (_selected < 0 || _selected >= _results.Count) return;
            PromptItem item = _results[_selected];
            if (copyOnly)
            {
                if (TryCopyToClipboard(item.Body))
                    ShowStatus("已复制到剪贴板");
                return;
            }

            _library.MarkUsed(item);
            Action<PromptItem, bool> handler = Chosen;
            DismissNow();
            if (handler != null)
                handler(item, false);
            else if (TryCopyToClipboard(item.Body))
                ShowStatus("已复制到剪贴板");
        }

        private void ShowStatus(string text)
        {
            if (_statusText == null) return;
            _statusText.Text = text ?? "";
            if (_statusTimer == null)
            {
                _statusTimer = new DispatcherTimer();
                _statusTimer.Interval = TimeSpan.FromMilliseconds(1500);
                _statusTimer.Tick += delegate
                {
                    _statusTimer.Stop();
                    if (_statusText != null) _statusText.Text = "";
                };
            }
            _statusTimer.Stop();
            _statusTimer.Start();
        }

        private static bool TryCopyToClipboard(string text)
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

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            // While the IME is composing, Enter/arrows/Tab belong to the input
            // method (candidate selection). Escape still closes the palette.
            if (_imeComposing && e.Key != Key.Escape) return;

            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (_categoryPopup != null && _categoryPopup.IsOpen)
                {
                    _categoryPopup.IsOpen = false;
                    return;
                }
                DismissAnimated();
                return;
            }
            if (e.Key == Key.Down) { e.Handled = true; MoveSelection(1); return; }
            if (e.Key == Key.Up) { e.Handled = true; MoveSelection(-1); return; }
            if (e.Key == Key.PageDown) { e.Handled = true; MoveSelection(7); return; }
            if (e.Key == Key.PageUp) { e.Handled = true; MoveSelection(-7); return; }
            if (e.Key == Key.Home) { e.Handled = true; Select(0, true); return; }
            if (e.Key == Key.End) { e.Handled = true; Select(_results.Count - 1, true); return; }
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                bool copyOnly = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                ChooseSelected(copyOnly);
                return;
            }
            if (e.Key == Key.Tab)
            {
                e.Handled = true;
                CycleScope((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1);
                return;
            }
        }

        private void ApplyAdaptiveSize(double workWidth, double workHeight)
        {
            double w = Math.Min(980, Math.Max(680, workWidth * 0.52));
            double h = Math.Min(720, Math.Max(480, workHeight * 0.64));
            if (w > workWidth - 24) w = Math.Max(460, workWidth - 24);
            if (h > workHeight - 24) h = Math.Max(400, workHeight - 24);
            Width = w;
            Height = h;
        }

        private void PlaceNearCursor()
        {
            MonitorInfoEx mon = null;
            Nat.POINT cursor;
            if (Nat.GetCursorPos(out cursor))
                mon = Nat.GetMonitorAt(cursor);

            if (mon == null)
            {
                Rect work = SystemParameters.WorkArea;
                ApplyAdaptiveSize(work.Width, work.Height);
                Left = work.Left + (work.Width - Width) / 2;
                Top = work.Top + Math.Max(36, work.Height * 0.11);
                _targetLeftPx = (int)Math.Round(Left);
                _targetTopPx = (int)Math.Round(Top);
                return;
            }

            double dpi = mon.DpiX / 96.0;
            double workW = (mon.Work.Right - mon.Work.Left) / dpi;
            double workH = (mon.Work.Bottom - mon.Work.Top) / dpi;
            double workL = mon.Work.Left / dpi;
            double workT = mon.Work.Top / dpi;
            ApplyAdaptiveSize(workW, workH);
            Left = workL + Math.Max(8, (workW - Width) / 2);
            Top = workT + Math.Max(24, Math.Min(110, workH * 0.12));
            if (Top + Height > workT + workH - 8)
                Top = Math.Max(workT + 8, workT + workH - Height - 8);

            // WPF's Left/Top are interpreted in the window's current DPI
            // context, which is not necessarily the monitor the palette is
            // moving to. Keep a physical target and re-apply it after Show so
            // a palette opened on a 150%/175% monitor stays centered under the
            // cursor instead of drifting toward the primary display.
            _targetLeftPx = (int)Math.Round(Left * dpi);
            _targetTopPx = (int)Math.Round(Top * dpi);
        }

        private void ApplyPhysicalPlacement()
        {
            if (!IsVisible) return;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            Nat.SetWindowPos(hwnd, IntPtr.Zero, _targetLeftPx, _targetTopPx, 0, 0,
                Nat.SWP_NOSIZE | Nat.SWP_NOZORDER | Nat.SWP_NOACTIVATE | Nat.SWP_SHOWWINDOW);
        }

        private RadialGradientBrush GlowBrush(Color color, byte alpha)
        {
            RadialGradientBrush b = new RadialGradientBrush();
            b.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, color.R, color.G, color.B), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(alpha / 3), color.R, color.G, color.B), 0.55));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1));
            b.Freeze();
            return b;
        }
    }

    /// <summary>
    /// Puts the prompt on the clipboard, gives focus back to the window that
    /// was active before the palette, then sends Ctrl+V. The previous clipboard
    /// content is restored shortly afterwards when KeepClipboard is enabled.
    /// </summary>
    internal static class PromptInserter
    {
        public static void Insert(string text, IntPtr target, bool keepClipboard, Action<string> done)
        {
            if (string.IsNullOrEmpty(text))
            {
                if (done != null) done("提示词内容为空");
                return;
            }

            ClipboardSnapshot snapshot = keepClipboard ? ClipboardSnapshot.Capture() : null;
            if (!SetClipboard(text))
            {
                if (done != null) done("剪贴板正被其它程序占用，请重试");
                return;
            }
            if (target == IntPtr.Zero)
            {
                if (done != null) done("已复制到剪贴板");
                return;
            }

            DispatcherTimer focusTimer = new DispatcherTimer();
            focusTimer.Interval = TimeSpan.FromMilliseconds(55);
            focusTimer.Tick += delegate
            {
                focusTimer.Stop();
                Nat.ForceForeground(target);
                DispatcherTimer pasteTimer = new DispatcherTimer();
                pasteTimer.Interval = TimeSpan.FromMilliseconds(85);
                pasteTimer.Tick += delegate
                {
                    pasteTimer.Stop();
                    Nat.SendPasteChord();
                    if (snapshot != null)
                    {
                        DispatcherTimer restore = new DispatcherTimer();
                        restore.Interval = TimeSpan.FromMilliseconds(340);
                        restore.Tick += delegate
                        {
                            restore.Stop();
                            snapshot.Restore();
                        };
                        restore.Start();
                    }
                    if (done != null) done(null);
                };
                pasteTimer.Start();
            };
            focusTimer.Start();
        }

        private static bool SetClipboard(string text)
        {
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
    }

    internal sealed class ClipboardSnapshot
    {
        private string _text;
        private System.Windows.Media.Imaging.BitmapSource _image;
        private string[] _files;

        public static ClipboardSnapshot Capture()
        {
            try
            {
                ClipboardSnapshot s = new ClipboardSnapshot();
                if (Clipboard.ContainsText())
                {
                    s._text = Clipboard.GetText();
                    return s;
                }
                if (Clipboard.ContainsImage())
                {
                    System.Windows.Media.Imaging.BitmapSource image = Clipboard.GetImage();
                    if (image != null)
                    {
                        if (image.CanFreeze) image.Freeze();
                        s._image = image;
                        return s;
                    }
                }
                if (Clipboard.ContainsFileDropList())
                {
                    StringCollection files = Clipboard.GetFileDropList();
                    if (files != null && files.Count > 0)
                    {
                        s._files = new string[files.Count];
                        files.CopyTo(s._files, 0);
                        return s;
                    }
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        public void Restore()
        {
            try
            {
                if (_text != null) Clipboard.SetText(_text);
                else if (_image != null) Clipboard.SetImage(_image);
                else if (_files != null && _files.Length > 0)
                {
                    StringCollection files = new StringCollection();
                    files.AddRange(_files);
                    Clipboard.SetFileDropList(files);
                }
            }
            catch
            {
            }
        }
    }
}
