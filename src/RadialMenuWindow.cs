using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace CopilotRadial
{
    internal sealed class RadialMenuWindow : Window
    {
        private Grid _root;
        private Canvas _canvas;
        private Canvas _itemsLayer;
        private Canvas _hubLayer;
        private Path _ringGlass;
        private Path _ringTint;
        private Path _ringNoise;
        private Path _rim;
        private Path _rimOutline;
        private Grid _contentHost;
        private ScaleTransform _contentHostScale;
        private Canvas _discBg;
        private string _entranceStyle = "stagger";
        private double _discOpacity = 1.0;

        private HubView _hub;
        private List<RingItem> _items = new List<RingItem>();
        private List<AgentConfig> _agents = new List<AgentConfig>();
        private AgentConfig _defaultAgent;
        private Palette _palette;
        private RingMetrics _metrics;
        private Nat.RECT _screenRect;
        private MonitorInfoEx _monitor;
        private double _dpi;
        private int _selected = -1;
        private Point _initialCursor;
        private bool _cursorMoved;
        private bool _visible;
        private bool _closing;
        private bool _showBuilt;
        private bool _rendering;
        private bool _showing;
        private bool _closeWhileShowing;
        private int _frameLog;
        private bool _reduceMotion;
        private bool _blur;
        private bool _noise;
        private bool _showLabels;
        private double _lastTs;
        private double _showTs;
        private double _deadZone;
        private double _cancelRadius;
        private Spring _open = new Spring();
        private Spring _hubHover = new Spring();
        private BitmapSource _backdrop;
        private Color _ambientColor = Colors.Transparent;
        private Action _onClosed;
        private bool _closeNotified;

        private bool IsGlassKind(string kind)
        {
            return _palette != null && _palette.LiquidGlass && _palette.GlassKind == kind;
        }

        private bool LensGlass { get { return IsGlassKind("lens"); } }
        private bool IrisGlass { get { return IsGlassKind("iris"); } }
        private bool NativeGlass { get { return IsGlassKind("native"); } }
        private bool FrostGlass { get { return IsGlassKind("frost"); } }

        public RadialMenuWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Focusable = false;
            IsHitTestVisible = false;
            Width = 1;
            Height = 1;
            Left = 0;
            Top = 0;
            SourceInitialized += OnSourceInitialized;
        }

        public bool IsRingOpen { get { return _visible && !_closing; } }
        public event Action RingClosed;

        /// <summary>
        /// Create the layered HWND and warm WPF's first composition pass while
        /// the window is still invisible. The first real Show() otherwise pays
        /// for HwndSource and DWM surface creation, which can delay the
        /// entrance by several hundred milliseconds and make the first summon
        /// after a cold start look as if no animation ran.
        /// </summary>
        public void Prewarm(Palette palette, List<AgentConfig> agents, AgentConfig defaultAgent,
            bool reduceMotion, bool blur, bool noise, bool showLabels, double ringScale,
            double innerGap, double iconScale, string entranceStyle, double wheelTransparency)
        {
            if (_visible || _showing || IsVisible) return;
            long start = Stopwatch.GetTimestamp();
            try
            {
                Opacity = 0;
                Width = 1;
                Height = 1;
                Left = -32000;
                Top = -32000;
                new WindowInteropHelper(this).EnsureHandle();

                // Cold geometry/brush/effect creation is the other half of the
                // first-summon stall (the HWND accounts for the rest). Build a
                // representative tree and rasterize it offscreen once while the
                // window is hidden, so the first real entrance can start on the
                // next frame instead of 150+ ms later.
                double workW = 1280;
                double workH = 720;
                try
                {
                    Nat.POINT cursor;
                    if (Nat.GetCursorPos(out cursor))
                    {
                        MonitorInfoEx mon = Nat.GetMonitorAt(cursor);
                        if (mon != null)
                        {
                            double dpi = mon.DpiX / 96.0;
                            if (dpi <= 0) dpi = 1.0;
                            workW = (mon.Work.Right - mon.Work.Left) / dpi;
                            workH = (mon.Work.Bottom - mon.Work.Top) / dpi;
                        }
                    }
                }
                catch { }

                _palette = palette;
                _agents = agents == null ? new List<AgentConfig>() : agents;
                _defaultAgent = defaultAgent;
                _reduceMotion = reduceMotion;
                _blur = blur;
                _noise = noise;
                _showLabels = showLabels;
                _entranceStyle = NormalizeEntranceStyle(entranceStyle);
                if (wheelTransparency < 0) wheelTransparency = 0;
                if (wheelTransparency > 0.75) wheelTransparency = 0.75;
                _discOpacity = 1.0 - wheelTransparency;
                _metrics = RingMetrics.For(workW, workH, ringScale, innerGap, iconScale, _agents.Count);
                _backdrop = null;
                _ambientColor = Colors.Transparent;
                _selected = -1;
                BuildContent();
                double side = _metrics.Side;
                if (side > 1)
                {
                    int px = (int)Math.Ceiling(side);
                    _root.Measure(new Size(side, side));
                    _root.Arrange(new Rect(0, 0, side, side));
                    _root.UpdateLayout();
                    RenderTargetBitmap rtb = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(_root);
                }
                Content = null;
                _root = null;
                _canvas = null;
                _itemsLayer = null;
                _hubLayer = null;
                _rim = null;
                _rimOutline = null;
                _hub = null;
                _items.Clear();
                _backdrop = null;
                if (Perf.TimingLog)
                    Log.Info("PERF ring prewarm: " + Perf.MsSince(start).ToString("F1") + " ms");
            }
            catch (Exception ex)
            {
                Log.Warn("轮盘预热失败: " + ex.Message);
                try { Hide(); } catch { }
            }
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                int ex = Nat.GetWindowLongPtr(hwnd, Nat.GWL_EXSTYLE).ToInt32();
                ex |= Nat.WS_EX_TRANSPARENT | Nat.WS_EX_NOACTIVATE | Nat.WS_EX_TOOLWINDOW;
                Nat.SetWindowLongPtr(hwnd, Nat.GWL_EXSTYLE, new IntPtr(ex));
            }
            catch (Exception ex)
            {
                Log.Warn("轮盘窗口样式设置失败: " + ex.Message);
            }
        }

        public void ShowAt(Nat.POINT cursor, Palette palette, List<AgentConfig> agents, AgentConfig defaultAgent,
            bool reduceMotion, bool blur, bool noise, bool showLabels, double ringScale,
            double innerGap, double iconScale, string entranceStyle, double wheelTransparency, Action onClosed)
        {
            if (_visible) FinishHide(false);
            _palette = palette;
            _agents = agents == null ? new List<AgentConfig>() : agents;
            _defaultAgent = defaultAgent;
            _reduceMotion = reduceMotion;
            _blur = blur;
            _noise = noise;
            _showLabels = showLabels;
            _entranceStyle = NormalizeEntranceStyle(entranceStyle);
            if (wheelTransparency < 0) wheelTransparency = 0;
            if (wheelTransparency > 0.75) wheelTransparency = 0.75;
            _discOpacity = 1.0 - wheelTransparency;
            _onClosed = onClosed;
            _closeNotified = false;
            _selected = -1;
            _cursorMoved = false;

            _monitor = Nat.GetMonitorAt(cursor);
            if (_monitor == null) return;
            _dpi = _monitor.DpiX / 96.0;
            double workW = _monitor.Work.Width / _dpi;
            double workH = _monitor.Work.Height / _dpi;
            _metrics = RingMetrics.For(workW, workH, ringScale, innerGap, iconScale, _agents.Count);
            _deadZone = _metrics.Hub + _metrics.Card * 0.22;
            _cancelRadius = _metrics.BandOuter + _metrics.Card * 0.16;

            int sidePx = (int)Math.Round(_metrics.Side * _dpi);
            int left = cursor.X - sidePx / 2;
            int top = cursor.Y - sidePx / 2;
            int minLeft = _monitor.Work.Left + 4;
            int minTop = _monitor.Work.Top + 4;
            int maxLeft = _monitor.Work.Right - sidePx - 4;
            int maxTop = _monitor.Work.Bottom - sidePx - 4;
            if (maxLeft < minLeft) maxLeft = minLeft;
            if (maxTop < minTop) maxTop = minTop;
            left = Math.Max(minLeft, Math.Min(left, maxLeft));
            top = Math.Max(minTop, Math.Min(top, maxTop));
            _screenRect = new Nat.RECT();
            _screenRect.Left = left;
            _screenRect.Top = top;
            _screenRect.Right = left + sidePx;
            _screenRect.Bottom = top + sidePx;

            _initialCursor = new Point((cursor.X - left) / _dpi, (cursor.Y - top) / _dpi);

            _backdrop = null;
            _ambientColor = Colors.Transparent;
            if (_blur)
            {
                try
                {
                    GlassRecipe recipe = BackdropCapture.RecipeFor(palette, _metrics);
                    _backdrop = BackdropCapture.Capture(_screenRect, recipe);
                    if (palette.LiquidGlass) _ambientColor = DominantColor(_backdrop);
                }
                catch (Exception ex)
                {
                    Log.Warn("轮盘背景捕获失败: " + ex.Message);
                }
            }

            _showing = true;
            _closeWhileShowing = false;
            try
            {
                // Let WPF own the window geometry. Once WPF is per-monitor
                // DPI aware, a native SetWindowPos in physical pixels gets
                // rescaled again by WM_DPICHANGED, which made the ring both
                // larger than intended and offset from the cursor.
                long showStart = Stopwatch.GetTimestamp();
                Width = _metrics.Side;
                Height = _metrics.Side;
                Left = left / _dpi;
                Top = top / _dpi;
                // Build the whole visual tree before the window is mapped.
                // Showing first and filling it afterwards can leave the first
                // composed frame empty or carry a stale DWM surface after the
                // app has been idle, which showed up as a missing or repeated
                // entrance animation.
                Opacity = 0;
                double buildMs = Perf.MsSince(showStart);
                BuildContent();
                if (_root != null) _root.Opacity = _reduceMotion ? 1 : 0;
                double builtMs = Perf.MsSince(showStart);
                bool wasShown = IsVisible;
                if (!IsVisible) Show();
                double shownMs = Perf.MsSince(showStart);
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                Nat.SetWindowPos(hwnd, Nat.HWND_TOPMOST, 0, 0, 0, 0,
                    Nat.SWP_NOMOVE | Nat.SWP_NOSIZE | Nat.SWP_NOACTIVATE | Nat.SWP_SHOWWINDOW);
                UpdateLayout();
                if (Perf.TimingLog)
                {
                    try
                    {
                        Log.Info("PERF ring dpi: visual=" +
                            VisualTreeHelper.GetDpi(this).DpiScaleX.ToString("F2") +
                            " window=" + Nat.GetDpiForWindow(hwnd) +
                            " sidePx=" + sidePx +
                            " width=" + ActualWidth.ToString("F1"));
                        Log.Info("PERF ring show: wasVisible=" + wasShown +
                            " build=" + buildMs.ToString("F1") +
                            " content=" + (builtMs - buildMs).ToString("F1") +
                            " show=" + (shownMs - builtMs).ToString("F1") +
                            " layout=" + (Perf.MsSince(showStart) - shownMs).ToString("F1") +
                            " total=" + Perf.MsSince(showStart).ToString("F1") +
                            " items=" + _items.Count);
                    }
                    catch { }
                }
                if (_reduceMotion)
                {
                    for (int i = 0; i < _items.Count; i++) _items[i].Entrance.Snap(1);
                    if (_hub != null) _hub.Apply(0);
                }
                Opacity = 1;
                _visible = true;
                _showBuilt = true;
                _closing = false;
                _open.Snap(_reduceMotion ? 1 : 0);
                _open.Target = 1;
                _hubHover.Snap(0);
                _hubHover.Target = 0;
                _showTs = Stopwatch.GetTimestamp();
                _lastTs = _showTs;
                _frameLog = 0;
                if (_root != null) _root.Opacity = _reduceMotion ? 1 : 0;
                if (!_rendering)
                {
                    CompositionTarget.Rendering += OnFrame;
                    _rendering = true;
                }
                _showing = false;
                if (_closeWhileShowing)
                {
                    _closeWhileShowing = false;
                    BeginClose();
                }
            }
            catch (Exception ex)
            {
                _showing = false;
                _closeWhileShowing = false;
                Log.Error("显示轮盘失败", ex);
                FinishHide(false);
            }
        }

        public AgentConfig CommitSelection()
        {
            AgentConfig result = null;
            if (_selected >= 0 && _selected < _agents.Count) result = _agents[_selected];
            BeginClose();
            return result;
        }

        public void CancelSelection()
        {
            BeginClose();
        }

        public void CloseImmediately()
        {
            FinishHide(true);
        }

        private static string NormalizeEntranceStyle(string style)
        {
            if (style == "fade" || style == "spring") return style;
            return "stagger";
        }

        private void BeginClose()
        {
            if (_showing)
            {
                // Show() pumps messages. On the first (cold) summon the key can
                // be released while the window is still being created; closing
                // here would tear down the tree that ShowAt is still building
                // and could leave an orphaned window or skip the animation.
                // Defer until ShowAt has finished setting up the frame.
                _closeWhileShowing = true;
                return;
            }
            if (!_visible)
            {
                FinishHide(true);
                return;
            }
            _closing = true;
            _open.Target = 0;
            _open.Stiffness = _reduceMotion ? 800 : 520;
            _open.Damping = _reduceMotion ? 60 : 44;
            if (_reduceMotion)
            {
                FinishHide(true);
            }
        }

        private void FinishHide(bool notify)
        {
            if (_rendering)
            {
                CompositionTarget.Rendering -= OnFrame;
                _rendering = false;
            }
            _visible = false;
            _showBuilt = false;
            _closing = false;
            try { Hide(); }
            catch { }
            Content = null;
            _root = null;
            _canvas = null;
            _itemsLayer = null;
            _hubLayer = null;
            _rim = null;
            _rimOutline = null;
            _hub = null;
            _items.Clear();
            _backdrop = null;
            if (notify && !_closeNotified)
            {
                _closeNotified = true;
                try { Action a = RingClosed; if (a != null) a(); } catch { }
                try { if (_onClosed != null) _onClosed(); } catch { }
            }
        }

        private void BuildContent()
        {
            double side = _metrics.Side;
            _root = new Grid();
            _root.Width = side;
            _root.Height = side;
            _root.ClipToBounds = false;
            _root.Opacity = 0;
            _root.Background = Brushes.Transparent;

            _contentHostScale = new ScaleTransform(1, 1);
            _contentHost = new Grid();
            _contentHost.Width = side;
            _contentHost.Height = side;
            _contentHost.RenderTransform = _contentHostScale;
            _contentHost.RenderTransformOrigin = new Point(0.5, 0.5);
            _root.Children.Add(_contentHost);

            Point center = new Point(side / 2, side / 2);

            // The glass and its shadow are static for the whole show. Render
            // them once at extra resolution and present that as an image; WPF's
            // single-pixel path antialiasing otherwise leaves visible stair
            // steps around the silhouette on high-contrast wallpapers.
            Grid glassHost = new Grid();
            glassHost.Width = side;
            glassHost.Height = side;
            AddDiscShadow(glassHost, center, side);

            _discBg = new Canvas();
            _discBg.Width = side;
            _discBg.Height = side;
            _discBg.Opacity = _discOpacity;

            Geometry discGeo = new EllipseGeometry(center, _metrics.BandOuter, _metrics.BandOuter);

            ImageBrush backdropBrush = MakeBackdropBrush(side);
            _ringGlass = new Path();
            _ringGlass.Data = discGeo;
            if (backdropBrush != null) _ringGlass.Fill = backdropBrush;
            else _ringGlass.Fill = _palette.LiquidGlass
                ? MakeLiquidFallback()
                : Ui.Lin(_palette.RingTintTop, _palette.RingTintBottom, 90);
            _discBg.Children.Add(_ringGlass);

            _ringTint = new Path();
            _ringTint.Data = discGeo;
            _ringTint.Fill = _palette.LiquidGlass
                ? MakeLiquidTint()
                : Ui.Lin(_palette.RingTintTop, _palette.RingTintBottom, 90);
            _discBg.Children.Add(_ringTint);

            Path sheen = new Path();
            sheen.Data = discGeo;
            RadialGradientBrush shb = new RadialGradientBrush();
            shb.Center = new Point(0.42, _palette.LiquidGlass ? -0.02 : 0.02);
            shb.GradientOrigin = shb.Center;
            byte sheenAlpha = _palette.LiquidGlass
                ? (LensGlass ? (_palette.IsDark ? (byte)10 : (byte)16)
                    : IrisGlass ? (_palette.IsDark ? (byte)3 : (byte)6)
                    : NativeGlass ? (byte)0
                    : FrostGlass ? (_palette.IsDark ? (byte)22 : (byte)40)
                    : (_palette.IsDark ? (byte)32 : (byte)60))
                : (_palette.IsDark ? (byte)20 : (byte)42);
            shb.GradientStops.Add(new GradientStop(Color.FromArgb(sheenAlpha, 255, 255, 255), 0));
            shb.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.48));
            shb.Freeze();
            sheen.Fill = shb;
            _discBg.Children.Add(sheen);

            if (NativeGlass || IrisGlass)
            {
                Path softEdge = new Path();
                softEdge.Data = discGeo;
                softEdge.Fill = MakeSoftGlassEdgeBrush(NativeGlass, _metrics.BandOuter);
                softEdge.IsHitTestVisible = false;
                _discBg.Children.Add(softEdge);
            }

            if (_palette.LiquidGlass)
            {
                if (!LensGlass && !IrisGlass && !NativeGlass)
                {
                    // A diagonal light ramp across the whole pane sells the curvature:
                    // warm-lit upper left, shaded lower right, like a real glass slab.
                    byte curveTop = FrostGlass ? (_palette.IsDark ? (byte)18 : (byte)36)
                        : (_palette.IsDark ? (byte)26 : (byte)46);
                    byte curveBottom = FrostGlass ? (_palette.IsDark ? (byte)46 : (byte)26)
                        : (_palette.IsDark ? (byte)38 : (byte)20);
                    Path curve = new Path();
                    curve.Data = discGeo;
                    LinearGradientBrush cb = new LinearGradientBrush();
                    cb.StartPoint = new Point(0.10, 0);
                    cb.EndPoint = new Point(0.90, 1);
                    cb.GradientStops.Add(new GradientStop(Color.FromArgb(curveTop, 255, 255, 255), 0));
                    cb.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.34));
                    cb.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.68));
                    cb.GradientStops.Add(new GradientStop(Color.FromArgb(curveBottom, 5, 10, 18), 1));
                    cb.Freeze();
                    curve.Fill = cb;
                    curve.IsHitTestVisible = false;
                    _discBg.Children.Add(curve);

                    if (!FrostGlass) AddLiquidBloom(_discBg, discGeo, center, side);
                    AddLiquidHighlights(_discBg, center, side, FrostGlass ? 0.65 : 1.0);
                }
                else if (LensGlass)
                {
                    // sohum keeps the interior almost clean: two quiet shoulders
                    // at the top and bottom of the slab instead of a diagonal sheen.
                    AddSohumShoulder(_discBg, discGeo, side);
                }
            }

            if (!LensGlass && !IrisGlass && !NativeGlass)
            {
                Path bottom = new Path();
                bottom.Data = discGeo;
                LinearGradientBrush bb = new LinearGradientBrush();
                bb.StartPoint = new Point(0.5, 0);
                bb.EndPoint = new Point(0.5, 1);
                double vignetteStart = _palette.LiquidGlass
                    ? (FrostGlass ? 0.42 : 0.54)
                    : 0.60;
                bb.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), vignetteStart));
                Color shade;
                if (_palette.LiquidGlass)
                {
                    byte shadeAlpha = FrostGlass ? (_palette.IsDark ? (byte)86 : (byte)38)
                        : (_palette.IsDark ? (byte)54 : (byte)16);
                    shade = Color.FromArgb(shadeAlpha, 7, 12, 20);
                }
                else
                {
                    shade = Color.FromArgb(_palette.IsDark ? (byte)34 : (byte)8, 0, 0, 0);
                }
                bb.GradientStops.Add(new GradientStop(shade, 1));
                bb.Freeze();
                bottom.Fill = bb;
                _discBg.Children.Add(bottom);
            }

            if (_palette.LiquidGlass && !LensGlass && !IrisGlass && !NativeGlass)
            {
                // A darkened band just inside the outer wall gives the glass depth:
                // the bright rim then reads as a lit cut edge, not a painted outline.
                byte wallAlpha = FrostGlass ? (_palette.IsDark ? (byte)100 : (byte)48)
                    : (_palette.IsDark ? (byte)72 : (byte)30);
                Path innerWall = new Path();
                innerWall.Data = discGeo;
                RadialGradientBrush iw = new RadialGradientBrush();
                iw.GradientStops.Add(new GradientStop(Color.FromArgb(0, 5, 10, 18), 0));
                iw.GradientStops.Add(new GradientStop(Color.FromArgb(0, 5, 10, 18), 0.86));
                iw.GradientStops.Add(new GradientStop(Color.FromArgb(wallAlpha, 5, 10, 18), 0.973));
                iw.GradientStops.Add(new GradientStop(
                    Color.FromArgb((byte)(wallAlpha * 0.42), 5, 10, 18), 0.995));
                iw.GradientStops.Add(new GradientStop(Color.FromArgb(0, 5, 10, 18), 1));
                iw.Freeze();
                innerWall.Fill = iw;
                innerWall.IsHitTestVisible = false;
                _discBg.Children.Add(innerWall);
            }

            if (FrostGlass)
            {
                // Acrylic haze: a neutral milkiness that mutes the desktop far
                // more than the clear liquid themes.
                Path haze = new Path();
                haze.Data = discGeo;
                LinearGradientBrush hb = new LinearGradientBrush();
                hb.StartPoint = new Point(0.18, 0);
                hb.EndPoint = new Point(0.82, 1);
                hb.GradientStops.Add(new GradientStop(Color.FromArgb(34, 255, 255, 255), 0));
                hb.GradientStops.Add(new GradientStop(Color.FromArgb(18, 248, 251, 255), 0.52));
                hb.GradientStops.Add(new GradientStop(Color.FromArgb(10, 240, 246, 252), 1));
                hb.Freeze();
                haze.Fill = hb;
                haze.IsHitTestVisible = false;
                _discBg.Children.Add(haze);
            }

            if (_palette.LiquidGlass && !LensGlass && !IrisGlass && !NativeGlass)
                AddLiquidBevel(_discBg, center, _metrics.BandOuter, side,
                    FrostGlass ? 1.20 : 1.0,
                    FrostGlass ? 0.55 : 1.0);

            _rim = null;
            if (!NativeGlass && !IrisGlass)
            {
                _rim = new Path();
                _rim.Data = new EllipseGeometry(center, _metrics.BandOuter - 0.6, _metrics.BandOuter - 0.6);
                if (_palette.LiquidGlass)
                {
                    _rim.Stroke = LensGlass ? MakeLensRimBrush() : MakeLiquidRimBrush();
                    _rim.StrokeThickness = LensGlass ? 1.0
                        : FrostGlass ? 1.4 : 1.5;
                }
                else
                {
                    _rim.Stroke = MakeRimBrush();
                    _rim.StrokeThickness = 1.15;
                }
                _discBg.Children.Add(_rim);
            }

            if (!NativeGlass && !IrisGlass)
            {
                _rimOutline = new Path();
                double outlineRadius = _metrics.BandOuter - 0.9;
                _rimOutline.Data = new EllipseGeometry(center, outlineRadius, outlineRadius);
                if (LensGlass)
                    _rimOutline.Stroke = MakeLensSideRimBrush();
                else
                    _rimOutline.Stroke = new SolidColorBrush(_palette.LiquidGlass
                        ? (_palette.IsDark ? Color.FromArgb(42, 255, 255, 255) : Color.FromArgb(55, 8, 14, 24))
                        : (_palette.IsDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(20, 28, 32, 44)));
                _rimOutline.StrokeThickness = 1;
                _discBg.Children.Add(_rimOutline);
            }

            if (_palette.LiquidGlass && !LensGlass && !IrisGlass && !NativeGlass)
            {
                // A soft, wide inner edge reads as light bending through the glass
                // instead of a hard painted outline.
                Path lens = new Path();
                double lensInset = 5.5;
                lens.Data = new EllipseGeometry(center, _metrics.BandOuter - lensInset, _metrics.BandOuter - lensInset);
                LinearGradientBrush lb = new LinearGradientBrush();
                lb.StartPoint = new Point(0.5, 0);
                lb.EndPoint = new Point(0.5, 1);
                byte lineTop = _palette.IsDark ? (byte)26 : (byte)46;
                byte lineBottom = _palette.IsDark ? (byte)18 : (byte)28;
                lb.GradientStops.Add(new GradientStop(Color.FromArgb(lineTop, 255, 255, 255), 0));
                lb.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.34));
                lb.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.68));
                lb.GradientStops.Add(new GradientStop(Color.FromArgb(lineBottom, 255, 255, 255), 1));
                lb.Freeze();
                lens.Stroke = lb;
                lens.StrokeThickness = 2.4;
                lens.IsHitTestVisible = false;
                _discBg.Children.Add(lens);
            }

            if (_noise && !IrisGlass && !NativeGlass)
            {
                _ringNoise = new Path();
                _ringNoise.Data = discGeo;
                byte noiseAlpha = LensGlass ? (byte)7 : FrostGlass ? (byte)22
                    : (_palette.IsDark ? (byte)14 : (byte)9);
                _ringNoise.Fill = Ui.NoiseBrush(_palette.Noise, noiseAlpha);
                _ringNoise.Opacity = FrostGlass ? 0.58 : LensGlass ? 0.25 : 0.4;
                _discBg.Children.Add(_ringNoise);
            }

            glassHost.Children.Add(_discBg);
            double glassPad = side * 0.035;
            Canvas glassLayer = new Canvas();
            glassLayer.Width = side;
            glassLayer.Height = side;
            Image glassImage = MakeSupersampledImage(glassHost, side, side, 2.0, glassPad);
            if (NativeGlass || IrisGlass)
                ApplyDiscFeather(glassImage, glassPad + side / 2, glassPad + side / 2,
                    _metrics.BandOuter, 3.0, side + glassPad * 2);
            Canvas.SetLeft(glassImage, -glassPad);
            Canvas.SetTop(glassImage, -glassPad);
            glassLayer.Children.Add(glassImage);
            _contentHost.Children.Add(glassLayer);

            _canvas = new Canvas();
            _canvas.Width = side;
            _canvas.Height = side;
            _canvas.ClipToBounds = false;
            _contentHost.Children.Add(_canvas);

            _itemsLayer = new Canvas();
            _itemsLayer.Width = side;
            _itemsLayer.Height = side;
            _canvas.Children.Add(_itemsLayer);
            BuildItems(center);

            _hubLayer = new Canvas();
            _hubLayer.Width = side;
            _hubLayer.Height = side;
            _canvas.Children.Add(_hubLayer);
            _hub = new HubView(_palette, _metrics, _defaultAgent, _agents.Count > 0,
                _palette.LiquidGlass && BackdropLumaAt(center.X, center.Y, side) > (_palette.IsDark ? 0.80 : 0.26),
                MakeHubBackdrop(center, side));
            _hub.SetBackgroundOpacity(_discOpacity);
            Canvas.SetLeft(_hub.Root, center.X - _metrics.Hub);
            Canvas.SetTop(_hub.Root, center.Y - _metrics.Hub);
            _hubLayer.Children.Add(_hub.Root);
            Content = _root;
        }

        private static void ApplyDiscFeather(Image image, double centerX, double centerY,
            double radius, double featherPx, double imageSize)
        {
            if (image == null || radius <= 0 || imageSize <= 0) return;
            double inner = Math.Max(0.0, 1.0 - Math.Max(1.0, featherPx) / Math.Max(1.0, radius));
            RadialGradientBrush mask = new RadialGradientBrush();
            mask.Center = new Point(centerX / imageSize, centerY / imageSize);
            mask.GradientOrigin = mask.Center;
            mask.RadiusX = radius / imageSize;
            mask.RadiusY = radius / imageSize;
            mask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0));
            mask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), inner));
            mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0));
            mask.Freeze();
            image.OpacityMask = mask;
        }

        internal static Image MakeSupersampledImage(FrameworkElement visual, double width, double height,
            double scale, double pad)
        {
            visual.Width = width;
            visual.Height = height;
            visual.RenderTransform = new TranslateTransform(pad, pad);
            visual.Measure(new Size(width, height));
            visual.Arrange(new Rect(0, 0, width, height));
            visual.UpdateLayout();
            int pw = Math.Max(1, (int)Math.Ceiling((width + pad * 2) * scale));
            int ph = Math.Max(1, (int)Math.Ceiling((height + pad * 2) * scale));
            RenderTargetBitmap rtb = new RenderTargetBitmap(pw, ph,
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();
            Image image = new Image();
            image.Source = rtb;
            image.Width = width + pad * 2;
            image.Height = height + pad * 2;
            image.Stretch = Stretch.Fill;
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            image.IsHitTestVisible = false;
            return image;
        }

        private void AddDiscShadow(Grid host, Point center, double side)
        {
            // Liquid glass is defined by refraction and its own edge material.
            // A separate painted shadow can read as a second disc on a light
            // taskbar, and its gradient gets clipped by the square window.
            if (_palette.LiquidGlass) return;
            AddShadowEllipse(host, side, 0.985, 0.016, _palette.IsDark ? (byte)92 : (byte)36);
        }

        private void AddOuterShadowEllipse(Grid host, double side, byte peakAlpha)
        {
            // Also keep this inside the square window: an outer shadow that
            // reaches the window edge is cut off in a straight line.
            double diameter = side * 0.985;
            double discRatio = _metrics.BandOuter / (diameter * 0.5);
            if (discRatio > 0.95) discRatio = 0.95;
            double startAt = discRatio + 0.004;
            double peakAt = discRatio + 0.020;
            double a1 = Math.Min(0.985, discRatio + 0.055);
            double a2 = Math.Min(0.993, discRatio + 0.100);
            double a3 = Math.Min(0.998, discRatio + 0.160);

            Ellipse e = new Ellipse();
            e.Width = diameter;
            e.Height = diameter;
            RadialGradientBrush b = new RadialGradientBrush();
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), startAt));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(peakAlpha, 0, 0, 0), peakAt));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(peakAlpha * 0.68), 0, 0, 0), a1));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(peakAlpha * 0.34), 0, 0, 0), a2));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(peakAlpha * 0.12), 0, 0, 0), a3));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
            b.Freeze();
            e.Fill = b;
            e.OpacityMask = MakeShadowMask();
            e.HorizontalAlignment = HorizontalAlignment.Center;
            e.VerticalAlignment = VerticalAlignment.Center;
            e.RenderTransform = new TranslateTransform(0, side * 0.030);
            e.IsHitTestVisible = false;
            host.Children.Add(e);
        }

        private static Brush MakeShadowMask()
        {
            // Light comes from above: keep the shadow under the glass instead
            // of drawing an even ring around it. On pale wallpapers an even
            // ring reads as a grey halo, and its clipped outer edge as a
            // square. Fading the top of the ellipse leaves only a soft cast
            // shadow at the bottom.
            LinearGradientBrush m = new LinearGradientBrush();
            m.StartPoint = new Point(0.5, 0);
            m.EndPoint = new Point(0.5, 1);
            m.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
            m.GradientStops.Add(new GradientStop(Color.FromArgb(36, 255, 255, 255), 0.28));
            m.GradientStops.Add(new GradientStop(Color.FromArgb(150, 255, 255, 255), 0.62));
            m.GradientStops.Add(new GradientStop(Color.FromArgb(225, 255, 255, 255), 0.86));
            m.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 1));
            m.Freeze();
            return m;
        }

        private void AddShadowEllipse(Grid host, double side, double sizeRatio, double yOffsetRatio, byte peakAlpha)
        {
            double diameter = side * sizeRatio;
            double discRatio = _metrics.BandOuter / (diameter * 0.5);
            if (discRatio > 0.95) discRatio = 0.95;
            // Start the falloff inside the rim so the offset shadow never leaves an
            // unshadowed bright gap along the lower edge (visible on white pages).
            double startAt = Math.Max(0.0, discRatio - 0.065);
            double peakAt = Math.Min(0.975, discRatio - 0.020);
            double a1 = Math.Min(0.985, discRatio + 0.020);
            double a2 = Math.Min(0.992, discRatio + 0.055);
            double a3 = Math.Min(0.996, discRatio + 0.110);
            double a4 = Math.Min(0.999, discRatio + 0.180);

            Ellipse e = new Ellipse();
            e.Width = diameter;
            e.Height = diameter;
            RadialGradientBrush b = new RadialGradientBrush();
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), startAt));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(peakAlpha, 0, 0, 0), peakAt));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(peakAlpha * 0.72), 0, 0, 0), a1));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(peakAlpha * 0.42), 0, 0, 0), a2));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(peakAlpha * 0.18), 0, 0, 0), a3));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(peakAlpha * 0.05), 0, 0, 0), a4));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
            b.Freeze();
            e.Fill = b;
            e.OpacityMask = MakeShadowMask();
            e.HorizontalAlignment = HorizontalAlignment.Center;
            e.VerticalAlignment = VerticalAlignment.Center;
            e.RenderTransform = new TranslateTransform(0, side * yOffsetRatio);
            e.IsHitTestVisible = false;
            host.Children.Add(e);
        }

        private void BuildItems(Point center)
        {
            _items.Clear();
            int n = _agents.Count;
            for (int i = 0; i < n; i++)
            {
                AgentConfig agent = _agents[i];
                Point p = _metrics.PointAt(i, n);
                double angle = -Math.PI / 2 + i * Math.PI * 2 / n;
                double ambient = _palette.LiquidGlass
                    ? BackdropLumaAt(p.X, p.Y + _metrics.ItemHeight * 0.26, _metrics.Side)
                    : 0.5;
                RingItem item = new RingItem(_palette, _metrics, agent, p, angle, _showLabels, _entranceStyle, ambient);
                Canvas.SetLeft(item.Root, p.X - _metrics.Card / 2);
                Canvas.SetTop(item.Root, p.Y - _metrics.ItemHeight / 2);
                _itemsLayer.Children.Add(item.Root);
                _items.Add(item);
            }
        }

        private BitmapSource MakeHubBackdrop(Point center, double side)
        {
            if (_backdrop == null || !_palette.LiquidGlass || side <= 0) return null;
            try
            {
                double x0 = center.X - _metrics.Hub;
                double y0 = center.Y - _metrics.Hub;
                int ix = (int)Math.Round(x0 / side * _backdrop.PixelWidth);
                int iy = (int)Math.Round(y0 / side * _backdrop.PixelHeight);
                int iw = (int)Math.Round(_metrics.Hub * 2 / side * _backdrop.PixelWidth);
                int ih = (int)Math.Round(_metrics.Hub * 2 / side * _backdrop.PixelHeight);
                if (ix < 0) { iw += ix; ix = 0; }
                if (iy < 0) { ih += iy; iy = 0; }
                if (ix + iw > _backdrop.PixelWidth) iw = _backdrop.PixelWidth - ix;
                if (iy + ih > _backdrop.PixelHeight) ih = _backdrop.PixelHeight - iy;
                if (iw < 2 || ih < 2) return null;
                CroppedBitmap crop = new CroppedBitmap(_backdrop, new Int32Rect(ix, iy, iw, ih));
                crop.Freeze();
                return crop;
            }
            catch
            {
                return null;
            }
        }

        private ImageBrush MakeBackdropBrush(double side)
        {
            if (_backdrop == null) return null;
            ImageBrush ib = new ImageBrush(_backdrop);
            ib.Stretch = Stretch.Fill;
            ib.ViewboxUnits = BrushMappingMode.Absolute;
            ib.Viewbox = new Rect(0, 0, _backdrop.PixelWidth, _backdrop.PixelHeight);
            ib.ViewportUnits = BrushMappingMode.Absolute;
            ib.Viewport = new Rect(0, 0, side, side);
            ib.Freeze();
            return ib;
        }

        private static Color DominantColor(BitmapSource src)
        {
            if (src == null || src.PixelWidth < 2 || src.PixelHeight < 2) return Colors.Transparent;
            try
            {
                int w = src.PixelWidth;
                int h = src.PixelHeight;
                byte[] px = new byte[w * h * 4];
                src.CopyPixels(px, w * 4, 0);
                double sumR = 0, sumG = 0, sumB = 0, sumW = 0;
                int step = Math.Max(1, px.Length / 24000) * 4;
                for (int i = 0; i + 3 < px.Length; i += step)
                {
                    double b = px[i];
                    double g = px[i + 1];
                    double r = px[i + 2];
                    double max = Math.Max(r, Math.Max(g, b));
                    double min = Math.Min(r, Math.Min(g, b));
                    if (max < 24) continue;
                    double sat = (max - min) / max;
                    double lum = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
                    double weight = 0.16 + sat * 0.84;
                    if (lum > 0.96) weight *= 0.15;
                    if (lum < 0.06) weight *= 0.3;
                    sumR += r * weight;
                    sumG += g * weight;
                    sumB += b * weight;
                    sumW += weight;
                }
                if (sumW < 0.01) return Colors.Transparent;
                return Color.FromRgb(
                    (byte)Math.Max(0, Math.Min(255, sumR / sumW)),
                    (byte)Math.Max(0, Math.Min(255, sumG / sumW)),
                    (byte)Math.Max(0, Math.Min(255, sumB / sumW)));
            }
            catch
            {
                return Colors.Transparent;
            }
        }

        private double BackdropLumaAt(double x, double y, double side)
        {
            if (_backdrop == null || side <= 0) return _palette.IsDark ? 0.25 : 0.72;
            try
            {
                int pw = _backdrop.PixelWidth;
                int ph = _backdrop.PixelHeight;
                int cx = (int)Math.Round(x / side * (pw - 1));
                int cy = (int)Math.Round(y / side * (ph - 1));
                if (cx < 0) cx = 0;
                if (cy < 0) cy = 0;
                if (cx >= pw) cx = pw - 1;
                if (cy >= ph) cy = ph - 1;
                int radius = Math.Max(1, pw / 48);
                int x0 = Math.Max(0, cx - radius);
                int y0 = Math.Max(0, cy - radius);
                int x1 = Math.Min(pw - 1, cx + radius);
                int y1 = Math.Min(ph - 1, cy + radius);
                int w = x1 - x0 + 1;
                int h = y1 - y0 + 1;
                byte[] px = new byte[w * h * 4];
                _backdrop.CopyPixels(new Int32Rect(x0, y0, w, h), px, w * 4, 0);
                double sum = 0;
                for (int i = 0; i + 3 < px.Length; i += 4)
                    sum += (0.2126 * px[i + 2] + 0.7152 * px[i + 1] + 0.0722 * px[i]) / 255.0;
                return sum / (w * h);
            }
            catch
            {
                return _palette.IsDark ? 0.25 : 0.72;
            }
        }

        private Brush MakeLiquidFallback()
        {
            Color top = _palette.IsDark
                ? Color.FromArgb(214, 22, 30, 42)
                : Color.FromArgb(228, 247, 251, 255);
            Color bottom = _palette.IsDark
                ? Color.FromArgb(208, 12, 17, 25)
                : Color.FromArgb(220, 234, 243, 252);
            return Ui.Lin(top, bottom, 90);
        }

        private Brush MakeLiquidTint()
        {
            LinearGradientBrush b = new LinearGradientBrush();
            b.StartPoint = new Point(0.14, 0);
            b.EndPoint = new Point(0.86, 1);
            byte midWhite = IrisGlass || NativeGlass ? (byte)4
                : (_palette.IsDark ? (byte)12 : (byte)8);
            b.GradientStops.Add(new GradientStop(_palette.RingTintTop, 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(midWhite, 255, 255, 255), 0.54));
            b.GradientStops.Add(new GradientStop(_palette.RingTintBottom, 1));
            b.Freeze();
            return b;
        }

        private Brush MakeLiquidRimBrush()
        {
            LinearGradientBrush b = new LinearGradientBrush();
            b.StartPoint = new Point(0.16, 0);
            b.EndPoint = new Point(0.84, 1);
            b.GradientStops.Add(new GradientStop(Ui.Alpha(_palette.RingEdge, (byte)238), 0));
            b.GradientStops.Add(new GradientStop(Ui.Alpha(_palette.RingEdge, (byte)92), 0.20));
            b.GradientStops.Add(new GradientStop(Ui.Alpha(_palette.RingEdge, (byte)18), 0.48));
            b.GradientStops.Add(new GradientStop(Ui.Alpha(_palette.RingEdge, (byte)58), 0.74));
            b.GradientStops.Add(new GradientStop(Ui.Alpha(_palette.RingEdge, (byte)156), 1));
            b.Freeze();
            return b;
        }

        private static Brush MakeLensRimBrush()
        {
            // sohumsuthar's measured rim: bright top/bottom hairlines and
            // comparatively dark side flanks, rather than an even outline.
            LinearGradientBrush b = new LinearGradientBrush();
            b.StartPoint = new Point(0.5, 0);
            b.EndPoint = new Point(0.5, 1);
            b.GradientStops.Add(new GradientStop(Color.FromArgb(235, 255, 255, 255), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(118, 255, 255, 255), 0.10));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(28, 255, 255, 255), 0.42));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(22, 255, 255, 255), 0.58));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(142, 255, 255, 255), 0.90));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(210, 255, 255, 255), 1));
            b.Freeze();
            return b;
        }

        private static Brush MakeStandardRimBrush()
        {
            // rdev's standard border: one 1.5px white ring whose diagonal
            // gradient has two specular bands, drawn twice with screen/overlay.
            LinearGradientBrush b = new LinearGradientBrush();
            b.StartPoint = new Point(0.08, 0);
            b.EndPoint = new Point(0.92, 1);
            b.GradientStops.Add(new GradientStop(Color.FromArgb(96, 255, 255, 255), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0.18));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(148, 255, 255, 255), 0.34));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(74, 255, 255, 255), 0.52));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(190, 255, 255, 255), 0.68));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0.84));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(118, 255, 255, 255), 1));
            b.Freeze();
            return b;
        }

        private static Geometry MakeRingGeometry(Point center, double outerRadius, double thickness)
        {
            double inner = Math.Max(0.5, outerRadius - thickness);
            CombinedGeometry ring = new CombinedGeometry(GeometryCombineMode.Exclude,
                new EllipseGeometry(center, outerRadius, outerRadius),
                new EllipseGeometry(center, inner, inner));
            ring.Freeze();
            return ring;
        }

        private static Brush MakeSoftGlassEdgeBrush(bool native, double radius)
        {
            // A two-tone, wide edge instead of a hairline: a faint dark band
            // just inside a soft white highlight. The dark side keeps the disc
            // readable over white, the light side over black, and both fade
            // into the image's feathered alpha instead of ending in a hard
            // rasterized line. Widths are absolute DIPs (clamped to the disc)
            // so a small hub and the large outer disc get the same visible
            // edge instead of the hub collapsing back to a 1px line.
            if (radius < 6) radius = 6;
            double darkStart = Math.Min(10.0, radius * 0.080);
            double darkPeak = Math.Min(5.2, radius * 0.042);
            double lightStart = Math.Min(5.0, radius * 0.040);
            double lightPeak = Math.Min(2.6, radius * 0.022);
            byte dark = native ? (byte)36 : (byte)32;
            byte light = native ? (byte)72 : (byte)88;
            RadialGradientBrush b = new RadialGradientBrush();
            b.Center = new Point(0.5, 0.5);
            b.GradientOrigin = new Point(0.5, 0.5);
            b.RadiusX = 0.5;
            b.RadiusY = 0.5;
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255),
                Math.Max(0.0, 1.0 - darkStart / radius)));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(dark, 0, 0, 0),
                1.0 - darkPeak / radius));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(light * 0.25), 255, 255, 255),
                1.0 - lightStart / radius));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(light, 255, 255, 255),
                1.0 - lightPeak / radius));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0));
            b.Freeze();
            return b;
        }

        private static Brush MakeNativeRimBrush()
        {
            // LiquidGlassForPC draws no decorative border; the edge exists only
            // because the lens pulls the backdrop into the body. Keep a barely
            // there highlight so the disc still has a clean cut line.
            LinearGradientBrush b = new LinearGradientBrush();
            b.StartPoint = new Point(0.5, 0);
            b.EndPoint = new Point(0.5, 1);
            b.GradientStops.Add(new GradientStop(Color.FromArgb(120, 255, 255, 255), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(76, 255, 255, 255), 0.12));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(36, 255, 255, 255), 0.42));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(32, 255, 255, 255), 0.72));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(100, 255, 255, 255), 1));
            b.Freeze();
            return b;
        }

        private static Brush MakeLensSideRimBrush()
        {
            // The measured rim is lit on a fixed vertical axis: top and bottom
            // are bright hairlines, while the left and right flanks go dark.
            LinearGradientBrush b = new LinearGradientBrush();
            b.StartPoint = new Point(0, 0.5);
            b.EndPoint = new Point(1, 0.5);
            b.GradientStops.Add(new GradientStop(Color.FromArgb(88, 0, 0, 0), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.055));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.945));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(88, 0, 0, 0), 1));
            b.Freeze();
            return b;
        }

        private static void AddSohumShoulder(Canvas target, Geometry discGeo, double side)
        {
            // The measured inset shoulder: one pixel under the hairline the
            // lift is already small, and it is gone by roughly 16px.
            double fade = Math.Min(0.12, 16.0 / Math.Max(1.0, side));
            Path shoulder = new Path();
            shoulder.Data = discGeo;
            LinearGradientBrush b = new LinearGradientBrush();
            b.StartPoint = new Point(0.5, 0);
            b.EndPoint = new Point(0.5, 1);
            b.GradientStops.Add(new GradientStop(Color.FromArgb(74, 255, 255, 255), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), fade));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0 - fade));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(64, 255, 255, 255), 1));
            b.Freeze();
            shoulder.Fill = b;
            shoulder.IsHitTestVisible = false;
            target.Children.Add(shoulder);
        }

        private void AddLiquidBloom(Canvas target, Geometry discGeo, Point center, double side)
        {
            Path bloom = new Path();
            bloom.Data = discGeo;
            RadialGradientBrush b = new RadialGradientBrush();
            b.Center = new Point(0.5, 0.80);
            b.GradientOrigin = b.Center;
            byte alpha = IrisGlass ? (byte)(_palette.IsDark ? 66 : 38)
                : (byte)(_palette.IsDark ? 46 : 26);
            Color glow = _palette.Glow;
            if (_palette.LiquidGlass && _ambientColor.A > 0)
                glow = Palette.Mix(glow, _ambientColor, 0.62);
            if (IrisGlass) glow = Palette.Mix(glow, _palette.Accent2, 0.55);
            b.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, glow.R, glow.G, glow.B), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, glow.R, glow.G, glow.B), 0.64));
            b.Freeze();
            bloom.Fill = b;
            bloom.IsHitTestVisible = false;
            target.Children.Add(bloom);
        }

        private static byte ScaleAlpha(double alpha, double scale, double max)
        {
            double v = alpha * scale;
            if (v < 0) v = 0;
            if (v > max) v = max;
            return (byte)Math.Round(v);
        }

        private void AddLiquidHighlights(Canvas target, Point center, double side, double scale)
        {
            if (scale < 0.05) scale = 0.05;
            Canvas clip = new Canvas();
            clip.Width = side;
            clip.Height = side;
            clip.IsHitTestVisible = false;
            clip.Clip = new EllipseGeometry(center, _metrics.BandOuter, _metrics.BandOuter);

            EllipseGeometry wide = new EllipseGeometry(
                new Point(center.X - side * 0.09, center.Y - side * 0.255),
                side * 0.27, side * 0.115);
            Path broad = new Path();
            broad.Data = wide;
            RadialGradientBrush broadBrush = new RadialGradientBrush();
            broadBrush.Center = new Point(0.42, 0.36);
            broadBrush.GradientOrigin = broadBrush.Center;
            broadBrush.GradientStops.Add(new GradientStop(
                Color.FromArgb(ScaleAlpha(_palette.IsDark ? 54 : 98, scale, 255), 255, 255, 255), 0));
            broadBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.72));
            broadBrush.Freeze();
            broad.Fill = broadBrush;
            broad.RenderTransform = new RotateTransform(-24,
                center.X - side * 0.09, center.Y - side * 0.255);
            broad.IsHitTestVisible = false;
            clip.Children.Add(broad);

            Path pin = new Path();
            pin.Data = new EllipseGeometry(
                new Point(center.X - side * 0.25, center.Y + side * 0.055),
                side * 0.085, side * 0.034);
            RadialGradientBrush pinBrush = new RadialGradientBrush();
            pinBrush.GradientStops.Add(new GradientStop(
                Color.FromArgb(ScaleAlpha(_palette.IsDark ? 32 : 58, scale, 255), 255, 255, 255), 0));
            pinBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.7));
            pinBrush.Freeze();
            pin.Fill = pinBrush;
            pin.RenderTransform = new RotateTransform(-20,
                center.X - side * 0.25, center.Y + side * 0.055);
            pin.IsHitTestVisible = false;
            clip.Children.Add(pin);

            Path bounce = new Path();
            bounce.Data = new EllipseGeometry(
                new Point(center.X + side * 0.24, center.Y + side * 0.265),
                side * 0.15, side * 0.06);
            RadialGradientBrush bounceBrush = new RadialGradientBrush();
            bounceBrush.GradientStops.Add(new GradientStop(
                Color.FromArgb(ScaleAlpha(_palette.IsDark ? 20 : 30, scale, 255), 255, 255, 255), 0));
            bounceBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.7));
            bounceBrush.Freeze();
            bounce.Fill = bounceBrush;
            bounce.RenderTransform = new RotateTransform(-16,
                center.X + side * 0.24, center.Y + side * 0.265);
            bounce.IsHitTestVisible = false;
            clip.Children.Add(bounce);

            target.Children.Add(clip);
        }

        private void AddLiquidBevel(Canvas target, Point center, double outer, double side,
            double thicknessScale, double alphaScale)
        {
            double thickness = Math.Max(2.5, Math.Max(8, side * 0.023) * thicknessScale);
            CombinedGeometry ring = new CombinedGeometry(GeometryCombineMode.Exclude,
                new EllipseGeometry(center, Math.Max(1, outer - 0.4), Math.Max(1, outer - 0.4)),
                new EllipseGeometry(center, Math.Max(1, outer - thickness), Math.Max(1, outer - thickness)));
            Path bevel = new Path();
            bevel.Data = ring;
            LinearGradientBrush b = new LinearGradientBrush();
            b.StartPoint = new Point(0.14, 0);
            b.EndPoint = new Point(0.86, 1);
            b.GradientStops.Add(new GradientStop(
                Color.FromArgb(ScaleAlpha(_palette.IsDark ? 62 : 104, alphaScale, 255), 255, 255, 255), 0));
            b.GradientStops.Add(new GradientStop(
                Color.FromArgb(ScaleAlpha(_palette.IsDark ? 10 : 18, alphaScale, 255), 255, 255, 255), 0.34));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.60));
            b.GradientStops.Add(new GradientStop(
                Color.FromArgb(ScaleAlpha(_palette.IsDark ? 18 : 30, alphaScale, 255), 255, 255, 255), 0.82));
            b.GradientStops.Add(new GradientStop(
                Color.FromArgb(ScaleAlpha(_palette.IsDark ? 74 : 118, alphaScale, 255), 255, 255, 255), 1));
            b.Freeze();
            bevel.Fill = b;
            bevel.IsHitTestVisible = false;
            target.Children.Add(bevel);
        }

        private Brush MakeRimBrush()
        {
            LinearGradientBrush b = new LinearGradientBrush();
            b.StartPoint = new Point(0.5, 0);
            b.EndPoint = new Point(0.5, 1);
            double strength = _palette.LiquidGlass
                ? (_palette.IsDark ? 0.64 : 0.74)
                : (_palette.IsDark ? 0.82 : 0.9);
            b.GradientStops.Add(new GradientStop(Ui.Alpha(_palette.RingEdge, (byte)(210 * strength)), 0));
            b.GradientStops.Add(new GradientStop(Ui.Alpha(_palette.RingEdge, (byte)(62 * strength)), 0.26));
            b.GradientStops.Add(new GradientStop(Ui.Alpha(_palette.RingEdge, (byte)(24 * strength)), 0.58));
            b.GradientStops.Add(new GradientStop(Ui.Alpha(_palette.RingEdge, (byte)(40 * strength)), 0.82));
            double bottomAlpha = _palette.LiquidGlass
                ? (_palette.IsDark ? 86 : 30)
                : (_palette.IsDark ? 150 : 44);
            b.GradientStops.Add(new GradientStop(Ui.Alpha(_palette.RingEdge, (byte)(bottomAlpha * strength)), 1));
            b.Freeze();
            return b;
        }

        private void OnFrame(object sender, EventArgs e)
        {
            if (!_visible || !_showBuilt || _root == null) return;
            double now = Stopwatch.GetTimestamp();
            double dt = (now - _lastTs) / Stopwatch.Frequency;
            _lastTs = now;
            if (dt <= 0) return;
            if (dt > 0.05) dt = 0.05;
            double elapsed = (now - _showTs) / Stopwatch.Frequency;

            if (Perf.TimingLog && _frameLog < 8)
            {
                _frameLog++;
                Log.Info("PERF ring frame " + _frameLog +
                    ": t=" + (elapsed * 1000.0).ToString("F0") +
                    " ms dt=" + (dt * 1000.0).ToString("F0") +
                    " ms open=" + _open.Value.ToString("F3") +
                    " beforeOpacity=" + _root.Opacity.ToString("F3"));
            }

            if (!_closing) UpdateSelection();

            _open.Target = _closing ? 0 : 1;
            _open.Step(dt);
            _contentHostScale.ScaleX = 0.92 + 0.08 * _open.Value;
            _contentHostScale.ScaleY = 0.92 + 0.08 * _open.Value;
            _root.Opacity = _open.Value;

            _hubHover.Target = _selected >= 0 ? 1 : 0;
            _hubHover.Step(dt);

            for (int i = 0; i < _items.Count; i++)
            {
                RingItem c = _items[i];
                double delay = (_reduceMotion || _entranceStyle != "stagger") ? 0 : i * 0.028;
                if (_closing) c.Entrance.Target = c.Entrance.Value;
                else c.Entrance.Target = (elapsed >= delay) ? 1 : 0;
                c.Hover.Target = (_selected == i) ? 1 : 0;
                c.Entrance.Step(dt);
                c.Hover.Step(dt);
                c.Apply(_open.Value);
            }

            if (_hub != null) _hub.Apply(_hubHover.Value);

            if (_closing && _open.Value < 0.02)
            {
                FinishHide(true);
            }
        }

        private void UpdateSelection()
        {
            if (_agents.Count == 0)
            {
                _selected = -1;
                return;
            }
            Nat.POINT pt;
            if (!Nat.GetCursorPos(out pt)) return;
            Point p = new Point((pt.X - _screenRect.Left) / _dpi, (pt.Y - _screenRect.Top) / _dpi);
            if (!_cursorMoved)
            {
                double mdx = p.X - _initialCursor.X;
                double mdy = p.Y - _initialCursor.Y;
                if (mdx * mdx + mdy * mdy < 36) return;
                _cursorMoved = true;
            }
            double dx = p.X - _metrics.CenterX;
            double dy = p.Y - _metrics.CenterY;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            int next = -1;
            if (dist > _deadZone && dist < _cancelRadius)
                next = _metrics.NearestIndex(p, _agents.Count);
            if (next == _selected) return;
            _selected = next;
            if (_hub != null)
            {
                if (_selected >= 0 && _selected < _agents.Count)
                    _hub.SetHoverAgent(_agents[_selected]);
                else
                    _hub.ClearHoverAgent();
            }
        }

        private sealed class RingItem
        {
            public Grid Root;
            public TextBlock Label;
            public ScaleTransform Scale;
            public TranslateTransform Translate;
            public Spring Hover = new Spring(0);
            public Spring Entrance = new Spring(0);
            public double OutX;
            public double OutY;
            public AgentConfig Agent;

            private FrameworkElement _icon;
            private DropShadowEffect _shadow;
            private double _shadowMax;
            private double _shadowBlur;
            private double _shadowDepth;
            private bool _shadowAttached;
            private double _idleShadow;
            private double _labelBase;
            private double _entranceOffset = 7.0;
            private double _entranceScaleFrom = 0.90;

            public RingItem(Palette p, RingMetrics m, AgentConfig agent, Point pos, double angle, bool showLabels,
                string entranceStyle, double ambientLuma)
            {
                Agent = agent;
                OutX = Math.Cos(angle);
                OutY = Math.Sin(angle);
                if (entranceStyle == "spring")
                {
                    Entrance.Stiffness = 560;
                    Entrance.Damping = 18;
                    _entranceOffset = -54.0;
                    _entranceScaleFrom = 0.62;
                }
                else if (entranceStyle == "fade")
                {
                    Entrance.Stiffness = 260;
                    Entrance.Damping = 34;
                    _entranceOffset = 0.0;
                    _entranceScaleFrom = 0.94;
                }
                double height = m.ItemHeight;
                double iconSize = showLabels ? m.IconSize : m.IconSize * 1.16;

                Root = new Grid();
                Root.Width = m.Card;
                Root.Height = height;
                Root.ClipToBounds = false;
                Root.Opacity = 0;
                Scale = new ScaleTransform(1, 1);
                Translate = new TranslateTransform(0, 0);
                TransformGroup tg = new TransformGroup();
                tg.Children.Add(Scale);
                tg.Children.Add(Translate);
                Root.RenderTransform = tg;
                Root.RenderTransformOrigin = new Point(0.5, 0.5);
                RenderOptions.SetBitmapScalingMode(Root, BitmapScalingMode.HighQuality);

                StackPanel content = new StackPanel();
                content.Orientation = Orientation.Vertical;
                content.HorizontalAlignment = HorizontalAlignment.Center;
                content.VerticalAlignment = VerticalAlignment.Center;

                _icon = Ui.AgentIcon(agent, iconSize, p);
                _icon.HorizontalAlignment = HorizontalAlignment.Center;
                _icon.VerticalAlignment = VerticalAlignment.Center;
                _icon.Opacity = 0.94;
                _shadowBlur = iconSize * 0.85;
                _shadowDepth = iconSize * 0.20;
                _shadowMax = p.IsDark ? 0.82 : 0.50;
                _idleShadow = p.LiquidGlass ? (p.IsDark ? 0.32 : 0.20) : 0;
                _shadow = new DropShadowEffect();
                _shadow.Color = Color.FromRgb(10, 13, 20);
                _shadow.Direction = 270;
                _shadow.RenderingBias = RenderingBias.Performance;
                _shadow.BlurRadius = _shadowBlur;
                _shadow.ShadowDepth = _shadowDepth;
                _shadow.Opacity = 0;
                content.Children.Add(_icon);

                if (showLabels)
                {
                    // Light glass carries dark ink like an Apple Music pill; dark
                    // glass carries white ink like Control Center. Only extreme
                    // local backdrops flip the choice, so the wheel stays coherent.
                    bool darkInk = p.LiquidGlass && (p.IsDark ? ambientLuma > 0.80 : ambientLuma > 0.26);
                    Color labelColor = !p.LiquidGlass
                        ? p.TextPrimary
                        : (darkInk ? p.RingTextInkPrimary : p.RingTextPrimary);
                    Label = Ui.Text(agent.CardName, m.LabelFont, labelColor,
                        p.LiquidGlass ? FontWeights.SemiBold : FontWeights.Medium, Ui.FontUi);
                    Label.TextAlignment = TextAlignment.Center;
                    Label.TextTrimming = TextTrimming.CharacterEllipsis;
                    Label.TextWrapping = TextWrapping.NoWrap;
                    Label.MaxWidth = m.Card * 0.94;
                    Label.Margin = new Thickness(0, Math.Max(2, m.Card * 0.025), 0, 0);
                    Label.Opacity = p.LiquidGlass ? 0.92 : 0.72;
                    _labelBase = Label.Opacity;
                    TextOptions.SetTextRenderingMode(Label, TextRenderingMode.Grayscale);
                    if (p.LiquidGlass && !darkInk)
                    {
                        DropShadowEffect labelShadow = new DropShadowEffect();
                        labelShadow.Color = Color.FromRgb(6, 10, 16);
                        labelShadow.BlurRadius = 5;
                        labelShadow.ShadowDepth = 1;
                        labelShadow.Direction = 270;
                        labelShadow.Opacity = p.IsDark ? 0.62 : 0.42;
                        labelShadow.RenderingBias = RenderingBias.Performance;
                        Label.Effect = labelShadow;
                    }
                    content.Children.Add(Label);
                }

                Root.Children.Add(content);
            }

            public void Apply(double open)
            {
                double e = Entrance.Value;
                if (e < 0) e = 0;
                if (e > 1.2) e = 1.2;
                double h = Hover.Value;
                if (h < 0) h = 0;
                if (h > 1.15) h = 1.15;
                double hh = Math.Min(1.0, h);

                double scale = (_entranceScaleFrom + (1 - _entranceScaleFrom) * e) * (1 + 0.14 * hh);
                Scale.ScaleX = scale;
                Scale.ScaleY = scale;
                Translate.X = OutX * (7.5 * hh) + OutX * (_entranceOffset * (1 - e));
                Translate.Y = OutY * (7.5 * hh) + OutY * (_entranceOffset * (1 - e));
                Root.Opacity = e < 0 ? 0 : e;
                if (Root.Opacity > 1) Root.Opacity = 1;
                _icon.Opacity = 0.94 + 0.06 * hh;
                if (Label != null) Label.Opacity = _labelBase + (1 - _labelBase) * hh;

                bool wantShadow = hh > 0.02 || _idleShadow > 0;
                if (wantShadow != _shadowAttached)
                {
                    _shadowAttached = wantShadow;
                    _icon.Effect = wantShadow ? _shadow : null;
                }
                if (wantShadow)
                {
                    _shadow.Opacity = Math.Max(_shadowMax * hh, _idleShadow);
                    _shadow.BlurRadius = _shadowBlur * (0.82 + 0.30 * hh);
                    _shadow.ShadowDepth = _shadowDepth * (0.75 + 0.45 * hh);
                }
            }
        }

        private sealed class HubView
        {
            public Grid Root;
            private readonly Palette _p;
            private readonly RingMetrics _m;
            private Grid _bg;
            private Canvas _bgHost;
            private Grid _neutralState;
            private Grid _hoverState;
            private Border _accentRing;
            private ScaleTransform _hoverScale;
            private ScaleTransform _neutralScale;
            private AgentConfig _hoverAgent;
            private readonly bool _darkInk;

            public HubView(Palette p, RingMetrics m, AgentConfig defaultAgent, bool hasAgents, bool darkInk,
                BitmapSource backdrop)
            {
                _p = p;
                _m = m;
                _darkInk = darkInk;
                bool lensStyle = p.LiquidGlass && p.GlassKind == "lens";
                bool irisStyle = p.LiquidGlass && p.GlassKind == "iris";
                bool nativeStyle = p.LiquidGlass && p.GlassKind == "native";
                bool frostStyle = p.LiquidGlass && p.GlassKind == "frost";
                double size = m.Hub * 2;
                Root = new Grid();
                Root.Width = size;
                Root.Height = size;
                Root.ClipToBounds = false;

                _bg = new Grid();
                _bg.Width = size;
                _bg.Height = size;

                if (!p.LiquidGlass)
                {
                    Ellipse shadow = new Ellipse();
                    shadow.Width = size * 1.10;
                    shadow.Height = size * 1.10;
                    RadialGradientBrush sb = new RadialGradientBrush();
                    sb.GradientStops.Add(new GradientStop(Color.FromArgb(p.IsDark ? (byte)110 : (byte)52, 0, 0, 0), 0));
                    sb.GradientStops.Add(new GradientStop(Color.FromArgb(p.IsDark ? (byte)82 : (byte)38, 0, 0, 0), 0.62));
                    sb.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
                    sb.Freeze();
                    shadow.Fill = sb;
                    shadow.RenderTransform = new TranslateTransform(0, m.Hub * 0.035);
                    shadow.HorizontalAlignment = HorizontalAlignment.Center;
                    shadow.VerticalAlignment = VerticalAlignment.Center;
                    shadow.IsHitTestVisible = false;
                    _bg.Children.Add(shadow);
                }

                Point center = new Point(size / 2, size / 2);
                Geometry hubGeo = new EllipseGeometry(center, m.Hub - 1, m.Hub - 1);

                Path fill = new Path();
                fill.Data = hubGeo;
                if (p.LiquidGlass && backdrop != null)
                {
                    ImageBrush hb = new ImageBrush(backdrop);
                    hb.Stretch = Stretch.Fill;
                    hb.Freeze();
                    fill.Fill = hb;
                    _bg.Children.Add(fill);
                    Path tint = new Path();
                    tint.Data = hubGeo;
                    tint.Fill = Ui.Lin(p.HubTintTop, p.HubTintBottom, 90);
                    tint.IsHitTestVisible = false;
                    _bg.Children.Add(tint);
                }
                else
                {
                    fill.Fill = Ui.Lin(p.HubTintTop, p.HubTintBottom, 90);
                    _bg.Children.Add(fill);
                }

                Path sheen = new Path();
                sheen.Data = hubGeo;
                RadialGradientBrush shb = new RadialGradientBrush();
                shb.Center = new Point(0.40, p.LiquidGlass ? 0.01 : 0.06);
                shb.GradientOrigin = shb.Center;
                int hubSheen = p.LiquidGlass
                    ? (lensStyle ? (p.IsDark ? 8 : 14)
                        : irisStyle ? 2
                        : nativeStyle ? 0
                        : frostStyle ? (p.IsDark ? 18 : 34)
                        : (p.IsDark ? 26 : 52))
                    : (p.IsDark ? 16 : 56);
                shb.GradientStops.Add(new GradientStop(Color.FromArgb((byte)hubSheen, 255, 255, 255), 0));
                shb.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.56));
                shb.Freeze();
                sheen.Fill = shb;
                _bg.Children.Add(sheen);

                if (p.LiquidGlass && !irisStyle && !nativeStyle)
                {
                    Canvas glareHost = new Canvas();
                    glareHost.Width = size;
                    glareHost.Height = size;
                    glareHost.IsHitTestVisible = false;
                    glareHost.Clip = hubGeo;
                    Path glare = new Path();
                    glare.Data = new EllipseGeometry(
                        new Point(size * 0.36, size * 0.29), size * 0.30, size * 0.12);
                    RadialGradientBrush gb = new RadialGradientBrush();
                    double glareScale = lensStyle ? 0.20 : frostStyle ? 0.60 : 1.0;
                    gb.GradientStops.Add(new GradientStop(
                        Color.FromArgb(ScaleAlpha(p.IsDark ? 36 : 66, glareScale, 255), 255, 255, 255), 0));
                    gb.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.7));
                    gb.Freeze();
                    glare.Fill = gb;
                    glare.RenderTransform = new RotateTransform(-24, size * 0.36, size * 0.29);
                    glareHost.Children.Add(glare);
                    _bg.Children.Add(glareHost);

                    double bevelScale = lensStyle ? 0.24 : frostStyle ? 0.60 : 1.0;
                    double bevelAlpha = lensStyle ? 0.24 : frostStyle ? 0.75 : 1.0;
                    double bevelThickness = Math.Max(2.5, Math.Max(5, size * 0.075) * bevelScale);
                    CombinedGeometry bevelRing = new CombinedGeometry(GeometryCombineMode.Exclude,
                        new EllipseGeometry(center, m.Hub - 1.2, m.Hub - 1.2),
                        new EllipseGeometry(center, Math.Max(1, m.Hub - bevelThickness), Math.Max(1, m.Hub - bevelThickness)));
                    Path bevel = new Path();
                    bevel.Data = bevelRing;
                    LinearGradientBrush bg = new LinearGradientBrush();
                    bg.StartPoint = new Point(0.15, 0);
                    bg.EndPoint = new Point(0.85, 1);
                    bg.GradientStops.Add(new GradientStop(
                        Color.FromArgb(ScaleAlpha(p.IsDark ? 48 : 82, bevelAlpha, 255), 255, 255, 255), 0));
                    bg.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.46));
                    bg.GradientStops.Add(new GradientStop(
                        Color.FromArgb(ScaleAlpha(p.IsDark ? 16 : 28, bevelAlpha, 255), 255, 255, 255), 0.78));
                    bg.GradientStops.Add(new GradientStop(
                        Color.FromArgb(ScaleAlpha(p.IsDark ? 58 : 96, bevelAlpha, 255), 255, 255, 255), 1));
                    bg.Freeze();
                    bevel.Fill = bg;
                    bevel.IsHitTestVisible = false;
                    _bg.Children.Add(bevel);

                    if (frostStyle)
                    {
                        Path hubNoise = new Path();
                        hubNoise.Data = hubGeo;
                        hubNoise.Fill = Ui.NoiseBrush(p.Noise, 16);
                        hubNoise.Opacity = 0.55;
                        hubNoise.IsHitTestVisible = false;
                        _bg.Children.Add(hubNoise);
                    }
                }

                if (!irisStyle && !nativeStyle)
                {
                    Path rim = new Path();
                    rim.Data = hubGeo;
                    if (lensStyle)
                    {
                        rim.Stroke = MakeLensRimBrush();
                        rim.StrokeThickness = 0.9;
                    }
                    else
                    {
                        LinearGradientBrush rb = new LinearGradientBrush();
                        rb.StartPoint = p.LiquidGlass ? new Point(0.16, 0) : new Point(0.5, 0);
                        rb.EndPoint = p.LiquidGlass ? new Point(0.84, 1) : new Point(0.5, 1);
                        rb.GradientStops.Add(new GradientStop(Ui.Alpha(p.RingEdge, p.IsDark ? (byte)140 : (byte)235), 0));
                        rb.GradientStops.Add(new GradientStop(Ui.Alpha(p.RingEdge, p.IsDark ? (byte)30 : (byte)84), 0.42));
                        rb.GradientStops.Add(new GradientStop(Ui.Alpha(p.RingEdge, p.IsDark ? (byte)20 : (byte)46), 0.74));
                        rb.GradientStops.Add(new GradientStop(Ui.Alpha(p.RingEdge, p.IsDark ? (byte)86 : (byte)140), 1));
                        rb.Freeze();
                        rim.Stroke = rb;
                        rim.StrokeThickness = p.LiquidGlass ? 1.5 : 1.2;
                    }
                    _bg.Children.Add(rim);
                }

                if (lensStyle)
                {
                    Path side = new Path();
                    side.Data = new EllipseGeometry(center, m.Hub - 1.4, m.Hub - 1.4);
                    side.Stroke = MakeLensSideRimBrush();
                    side.StrokeThickness = 1;
                    side.IsHitTestVisible = false;
                    _bg.Children.Add(side);
                }

                if (irisStyle || nativeStyle)
                {
                    // Same feathered two-tone edge as the outer disc, so the
                    // hub stays visible on any backdrop without a pixel-grid
                    // hairline and without a painted shadow.
                    Path softRim = new Path();
                    softRim.Data = hubGeo;
                    softRim.Fill = MakeSoftGlassEdgeBrush(nativeStyle, m.Hub - 1.0);
                    softRim.IsHitTestVisible = false;
                    _bg.Children.Add(softRim);
                }

                double hubPad = size * 0.10;
                _bgHost = new Canvas();
                _bgHost.Width = size;
                _bgHost.Height = size;
                _bgHost.IsHitTestVisible = false;
                Image bgImage = MakeSupersampledImage(_bg, size, size, 2.0, hubPad);
                if (irisStyle || nativeStyle)
                    ApplyDiscFeather(bgImage, hubPad + size / 2, hubPad + size / 2,
                        m.Hub - 1.0, 3.0, size + hubPad * 2);
                Canvas.SetLeft(bgImage, -hubPad);
                Canvas.SetTop(bgImage, -hubPad);
                _bgHost.Children.Add(bgImage);
                Root.Children.Add(_bgHost);

                _accentRing = new Border();
                _accentRing.Width = size - 2;
                _accentRing.Height = size - 2;
                _accentRing.CornerRadius = new CornerRadius(size / 2);
                _accentRing.BorderThickness = new Thickness(1.25);
                _accentRing.BorderBrush = new SolidColorBrush(Ui.Alpha(p.Accent, 185));
                _accentRing.Opacity = 0;
                _accentRing.IsHitTestVisible = false;
                Root.Children.Add(_accentRing);

                _neutralState = BuildNeutralState(defaultAgent, hasAgents);
                _neutralState.HorizontalAlignment = HorizontalAlignment.Center;
                _neutralState.VerticalAlignment = VerticalAlignment.Center;
                _neutralScale = new ScaleTransform(1, 1);
                _neutralState.RenderTransform = _neutralScale;
                _neutralState.RenderTransformOrigin = new Point(0.5, 0.5);
                Root.Children.Add(_neutralState);

                _hoverState = new Grid();
                _hoverState.HorizontalAlignment = HorizontalAlignment.Center;
                _hoverState.VerticalAlignment = VerticalAlignment.Center;
                _hoverScale = new ScaleTransform(0.96, 0.96);
                _hoverState.RenderTransform = _hoverScale;
                _hoverState.RenderTransformOrigin = new Point(0.5, 0.5);
                _hoverState.Opacity = 0;
                Root.Children.Add(_hoverState);
            }

            public void SetBackgroundOpacity(double opacity)
            {
                if (_bgHost != null) _bgHost.Opacity = opacity;
            }

            private Grid BuildNeutralState(AgentConfig defaultAgent, bool hasAgents)
            {
                Grid grid = new Grid();
                StackPanel sp = new StackPanel();
                sp.Orientation = Orientation.Vertical;
                sp.HorizontalAlignment = HorizontalAlignment.Center;
                sp.VerticalAlignment = VerticalAlignment.Center;

                Ellipse dot = new Ellipse();
                dot.Width = Math.Max(4, _m.Hub * 0.048);
                dot.Height = dot.Width;
                dot.Fill = new SolidColorBrush(Ui.Alpha(_p.Accent, 200));
                dot.HorizontalAlignment = HorizontalAlignment.Center;
                dot.Margin = new Thickness(0, 0, 0, Math.Max(7, _m.Hub * 0.075));
                sp.Children.Add(dot);

                string main = hasAgents ? "松开取消" : "暂无智能体";
                string sub = hasAgents ? "移到选项上打开" : "在设置中添加";

                Color mainColor = !_p.LiquidGlass
                    ? _p.TextPrimary
                    : (_darkInk ? _p.RingTextInkPrimary : _p.RingTextPrimary);
                Color subColor = !_p.LiquidGlass
                    ? _p.TextSecondary
                    : (_darkInk ? _p.RingTextInkSecondary : _p.RingTextSecondary);
                TextBlock title = Ui.Text(main, _m.HubFont, mainColor, FontWeights.SemiBold, Ui.FontDisplay);
                title.TextAlignment = TextAlignment.Center;
                TextOptions.SetTextRenderingMode(title, TextRenderingMode.Grayscale);
                if (_p.LiquidGlass && !_darkInk)
                {
                    DropShadowEffect ts = new DropShadowEffect();
                    ts.Color = Color.FromRgb(6, 10, 16);
                    ts.BlurRadius = 7;
                    ts.ShadowDepth = 1;
                    ts.Direction = 270;
                    ts.Opacity = 0.55;
                    ts.RenderingBias = RenderingBias.Performance;
                    title.Effect = ts;
                }
                sp.Children.Add(title);

                TextBlock hint = Ui.Gray(Ui.Text(sub, _m.HubMetaFont, subColor, FontWeights.Normal, Ui.FontUi));
                hint.TextAlignment = TextAlignment.Center;
                hint.Margin = new Thickness(0, Math.Max(4, _m.Hub * 0.045), 0, 0);
                if (_p.LiquidGlass && !_darkInk)
                {
                    DropShadowEffect hs = new DropShadowEffect();
                    hs.Color = Color.FromRgb(6, 10, 16);
                    hs.BlurRadius = 5;
                    hs.ShadowDepth = 1;
                    hs.Direction = 270;
                    hs.Opacity = 0.45;
                    hs.RenderingBias = RenderingBias.Performance;
                    hint.Effect = hs;
                }
                sp.Children.Add(hint);

                grid.Children.Add(sp);
                return grid;
            }

            public void SetHoverAgent(AgentConfig agent)
            {
                if (agent == null) { ClearHoverAgent(); return; }
                if (_hoverAgent != null && _hoverAgent.Id == agent.Id) return;
                _hoverAgent = agent;
                _hoverState.Children.Clear();
                StackPanel sp = new StackPanel();
                sp.Orientation = Orientation.Vertical;
                sp.HorizontalAlignment = HorizontalAlignment.Center;
                sp.VerticalAlignment = VerticalAlignment.Center;

                FrameworkElement icon = Ui.AgentIcon(agent, _m.HubIconSize, _p);
                icon.HorizontalAlignment = HorizontalAlignment.Center;
                sp.Children.Add(icon);

                Color nameColor = !_p.LiquidGlass
                    ? _p.TextPrimary
                    : (_darkInk ? _p.RingTextInkPrimary : _p.RingTextPrimary);
                TextBlock name = Ui.Text(agent.Name, _m.HubFont * 0.90, nameColor, FontWeights.SemiBold, Ui.FontDisplay);
                name.TextAlignment = TextAlignment.Center;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.TextWrapping = TextWrapping.NoWrap;
                name.MaxWidth = _m.Hub * 1.55;
                name.Margin = new Thickness(0, Math.Max(5, _m.Hub * 0.06), 0, 0);
                TextOptions.SetTextRenderingMode(name, TextRenderingMode.Grayscale);
                if (_p.LiquidGlass && !_darkInk)
                {
                    DropShadowEffect ns = new DropShadowEffect();
                    ns.Color = Color.FromRgb(6, 10, 16);
                    ns.BlurRadius = 7;
                    ns.ShadowDepth = 1;
                    ns.Direction = 270;
                    ns.Opacity = 0.55;
                    ns.RenderingBias = RenderingBias.Performance;
                    name.Effect = ns;
                }
                sp.Children.Add(name);

                Color hintColor = _p.LiquidGlass && _darkInk ? _p.RingTextInkSecondary : _p.Accent;
                TextBlock hint = Ui.Gray(Ui.Text("松开打开", _m.HubMetaFont, hintColor, FontWeights.SemiBold, Ui.FontUi));
                hint.TextAlignment = TextAlignment.Center;
                hint.Margin = new Thickness(0, Math.Max(3, _m.Hub * 0.035), 0, 0);
                if (_p.LiquidGlass && !_darkInk)
                {
                    DropShadowEffect hs = new DropShadowEffect();
                    hs.Color = Color.FromRgb(6, 10, 16);
                    hs.BlurRadius = 5;
                    hs.ShadowDepth = 1;
                    hs.Direction = 270;
                    hs.Opacity = 0.45;
                    hs.RenderingBias = RenderingBias.Performance;
                    hint.Effect = hs;
                }
                sp.Children.Add(hint);

                _hoverState.Children.Add(sp);
                _hoverScale.ScaleX = 0.96;
                _hoverScale.ScaleY = 0.96;
            }

            public void ClearHoverAgent()
            {
                _hoverAgent = null;
            }

            public void Apply(double hover)
            {
                if (hover < 0) hover = 0;
                if (hover > 1.1) hover = 1.1;
                _neutralState.Opacity = 1 - hover;
                _hoverState.Opacity = hover;
                _neutralScale.ScaleX = 1 - 0.018 * hover;
                _neutralScale.ScaleY = 1 - 0.018 * hover;
                double hs = 0.96 + 0.04 * hover;
                _hoverScale.ScaleX = hs;
                _hoverScale.ScaleY = hs;
                _accentRing.Opacity = 0.14 + 0.66 * hover;
            }
        }
    }
}
