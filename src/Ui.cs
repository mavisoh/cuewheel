using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace CopilotRadial
{
    internal static class Ui
    {
        public static readonly FontFamily FontDisplay = new FontFamily("Segoe UI Variable Display, Noto Sans SC, Microsoft YaHei UI");
        public static readonly FontFamily FontUi = new FontFamily("Segoe UI Variable Text, Noto Sans SC, Microsoft YaHei UI");
        public static readonly FontFamily FontIcon = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        public static readonly CubicEase EaseOut = MakeEase(EasingMode.EaseOut);
        public static readonly CubicEase EaseIn = MakeEase(EasingMode.EaseIn);
        public static readonly QuarticEase EaseOutQuart = MakeQuart();
        public static readonly ExponentialEase EaseOutExpo = MakeExpo();
        public static readonly BackEase EaseOutBack = MakeBack();

        private static readonly Dictionary<string, BitmapImage> IconCache = new Dictionary<string, BitmapImage>();
        private static readonly Dictionary<string, IconProfile> ProfileCache = new Dictionary<string, IconProfile>();
        private static BitmapImage _appLogo;
        private static bool _iconRounding = true;
        private static double _iconCorner = 0.24;

        /// <summary>
        /// Work area of the monitor under the cursor, in DIPs. Using the
        /// primary monitor's SystemParameters.WorkArea makes windows open on
        /// the wrong display and breaks the adaptive sizing on mixed-DPI
        /// setups.
        /// </summary>
        public static Rect WorkAreaAtCursor()
        {
            double dpi;
            return WorkAreaAtCursor(out dpi);
        }

        public static Rect WorkAreaAtCursor(out double dpi)
        {
            dpi = 1.0;
            try
            {
                Nat.POINT cursor;
                if (Nat.GetCursorPos(out cursor))
                {
                    MonitorInfoEx mon = Nat.GetMonitorAt(cursor);
                    if (mon != null)
                    {
                        dpi = mon.DpiX / 96.0;
                        if (dpi <= 0) dpi = 1.0;
                        return new Rect(
                            mon.Work.Left / dpi,
                            mon.Work.Top / dpi,
                            (mon.Work.Right - mon.Work.Left) / dpi,
                            (mon.Work.Bottom - mon.Work.Top) / dpi);
                    }
                }
            }
            catch { }
            return SystemParameters.WorkArea;
        }

        public static void ConfigureIconRounding(bool enabled, double corner)
        {
            _iconRounding = enabled;
            if (corner < 0) corner = 0;
            if (corner > 0.50) corner = 0.50;
            _iconCorner = corner;
        }

        private static double IconCornerRadius(double size)
        {
            if (!_iconRounding) return 0;
            return Math.Min(size * 0.5, size * _iconCorner);
        }

        private static CubicEase MakeEase(EasingMode mode)
        {
            CubicEase e = new CubicEase();
            e.EasingMode = mode;
            e.Freeze();
            return e;
        }

        private static QuarticEase MakeQuart()
        {
            QuarticEase e = new QuarticEase();
            e.EasingMode = EasingMode.EaseOut;
            e.Freeze();
            return e;
        }

        private static ExponentialEase MakeExpo()
        {
            ExponentialEase e = new ExponentialEase();
            e.EasingMode = EasingMode.EaseOut;
            e.Exponent = 6;
            e.Freeze();
            return e;
        }

        private static BackEase MakeBack()
        {
            BackEase e = new BackEase();
            e.EasingMode = EasingMode.EaseOut;
            e.Amplitude = 0.28;
            e.Freeze();
            return e;
        }

        public static SolidColorBrush B(Color c)
        {
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public static LinearGradientBrush Lin(Color from, Color to, double angle)
        {
            LinearGradientBrush b = new LinearGradientBrush(from, to, angle);
            b.Freeze();
            return b;
        }

        public static LinearGradientBrush Lin3(Color a, Color b, Color c, double angle)
        {
            LinearGradientBrush br = new LinearGradientBrush();
            br.StartPoint = new Point(0, 0);
            br.EndPoint = new Point(1, 1);
            GradientStop g1 = new GradientStop(a, 0);
            GradientStop g2 = new GradientStop(b, 0.55);
            GradientStop g3 = new GradientStop(c, 1);
            br.GradientStops.Add(g1);
            br.GradientStops.Add(g2);
            br.GradientStops.Add(g3);
            br.Freeze();
            return br;
        }

        public static RadialGradientBrush Radial(Color center, Color edge, double centerX, double centerY)
        {
            RadialGradientBrush b = new RadialGradientBrush(center, edge);
            b.Center = new Point(centerX, centerY);
            b.GradientOrigin = new Point(centerX, centerY);
            b.Freeze();
            return b;
        }

        public static Color Alpha(Color c, byte a)
        {
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        public static TextBlock Text(string text, double size, Color color, FontWeight weight, FontFamily font)
        {
            TextBlock t = new TextBlock();
            t.Text = text;
            t.FontSize = size;
            t.Foreground = B(color);
            t.FontWeight = weight;
            t.FontFamily = font ?? FontUi;
            TextOptions.SetTextFormattingMode(t, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(t, TextRenderingMode.ClearType);
            t.UseLayoutRounding = true;
            return t;
        }

        public static TextBlock Text(string text, double size, Color color)
        {
            return Text(text, size, color, FontWeights.Normal, FontUi);
        }

        public static void Grayscale(TextBlock t)
        {
            if (t != null) TextOptions.SetTextRenderingMode(t, TextRenderingMode.Grayscale);
        }

        public static TextBlock Gray(TextBlock t)
        {
            Grayscale(t);
            return t;
        }

        public static FrameworkElement AppLogoElement(double size)
        {
            BitmapImage bmp = AppLogo(size);
            if (bmp != null)
            {
                Image img = new Image();
                img.Source = bmp;
                img.Width = size;
                img.Height = size;
                img.Stretch = Stretch.Uniform;
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                return img;
            }
            Border b = new Border();
            b.Width = size;
            b.Height = size;
            b.CornerRadius = new CornerRadius(size * 0.24);
            b.Background = Ui.Lin(Color.FromArgb(255, 30, 44, 70), Color.FromArgb(255, 42, 26, 70), 55);
            TextBlock t = Text("AI", size * 0.36, Colors.White, FontWeights.SemiBold, FontDisplay);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
            return b;
        }

        public static TextBlock Label(Palette p, string text)
        {
            return Text(text, 13, p.TextPrimary, FontWeights.Normal, FontUi);
        }

        public static TextBlock Caption(Palette p, string text)
        {
            return Text(text, 12, p.TextSecondary, FontWeights.Normal, FontUi);
        }

        public static TextBlock Tiny(Palette p, string text)
        {
            return Text(text, 11, p.TextSecondary, FontWeights.Normal, FontUi);
        }

        public static StackPanel V()
        {
            return V(0);
        }

        public static StackPanel V(double gap)
        {
            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Vertical;
            if (gap > 0) sp.Margin = new Thickness(0);
            return sp;
        }

        public static StackPanel H()
        {
            return H(0);
        }

        public static StackPanel H(double gap)
        {
            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            return sp;
        }

        public static void AddGap(StackPanel sp, double gap)
        {
            if (gap <= 0) return;
            Border b = new Border();
            b.Height = gap;
            b.Width = 1;
            b.Opacity = 0;
            sp.Children.Add(b);
        }

        public static Border Card(Palette p, UIElement child, double padding, double radius)
        {
            Border b = new Border();
            b.Background = B(p.CardTop);
            b.BorderBrush = B(p.CardBorder);
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(radius);
            b.Padding = new Thickness(padding);
            b.Child = child;
            return b;
        }

        public static Border SectionCard(Palette p, string title, string subtitle, UIElement content)
        {
            StackPanel sp = new StackPanel();
            TextBlock t = Text(title, 15, p.TextPrimary, FontWeights.SemiBold, FontDisplay);
            sp.Children.Add(t);
            if (!string.IsNullOrEmpty(subtitle))
            {
                TextBlock s = Text(subtitle, 12, p.TextSecondary);
                s.Margin = new Thickness(0, 4, 0, 0);
                s.TextWrapping = TextWrapping.Wrap;
                sp.Children.Add(s);
            }
            Border line = new Border();
            line.Height = 1;
            line.Background = B(p.Divider);
            line.Margin = new Thickness(0, 14, 0, 14);
            sp.Children.Add(line);
            sp.Children.Add(content);
            Border card = Card(p, sp, 18, 16);
            return card;
        }

        public static Border Divider(Palette p, double top, double bottom)
        {
            Border b = new Border();
            b.Height = 1;
            b.Background = B(p.Divider);
            b.Margin = new Thickness(0, top, 0, bottom);
            return b;
        }

        public static Border Keycap(Palette p, string text)
        {
            Border b = new Border();
            b.Background = B(p.HintBg);
            b.BorderBrush = B(p.CardBorder);
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(5);
            b.Padding = new Thickness(6, 2, 6, 3);
            b.Margin = new Thickness(0, 0, 5, 0);
            TextBlock t = Text(text, 11, p.TextSecondary, FontWeights.Medium, FontUi);
            b.Child = t;
            return b;
        }

        public static Border Tag(Palette p, string text, Color color)
        {
            Border b = new Border();
            b.Background = B(Alpha(color, p.IsDark ? (byte)24 : (byte)16));
            b.CornerRadius = new CornerRadius(6);
            b.Padding = new Thickness(8, 2, 8, 3);
            TextBlock t = Text(text, 11, color, FontWeights.Medium, FontUi);
            b.Child = t;
            return b;
        }

        public static Border IconGlyphButton(Palette p, string glyph, string tooltip, Action click, double size)
        {
            return IconGlyphButton(p, glyph, tooltip, click, size, true);
        }

        public static Border IconGlyphButton(Palette p, string glyph, string tooltip, Action click, double size, bool enabled)
        {
            Border b = new Border();
            b.Width = size;
            b.Height = size;
            b.CornerRadius = new CornerRadius(8);
            b.Background = new SolidColorBrush(Colors.Transparent);
            TextBlock t = Text(glyph, 13, p.TextSecondary, FontWeights.Normal, FontIcon);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
            if (!string.IsNullOrEmpty(tooltip)) b.ToolTip = tooltip;
            if (!enabled)
            {
                b.Opacity = 0.24;
                b.Cursor = Cursors.Arrow;
                return b;
            }
            b.Cursor = Cursors.Hand;
            b.MouseEnter += delegate { AnimateColor((SolidColorBrush)b.Background, p.SurfaceHover, 120); };
            b.MouseLeave += delegate { AnimateColor((SolidColorBrush)b.Background, Colors.Transparent, 160); };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; if (click != null) click(); };
            return b;
        }

        public static ImageSource LoadIcon(string path, int decodeWidth)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                if (!System.IO.File.Exists(path)) return null;
                string key = path + "|" + decodeWidth + "|" + System.IO.File.GetLastWriteTimeUtc(path).Ticks;
                BitmapImage cached;
                if (IconCache.TryGetValue(key, out cached)) return cached;
                BitmapImage bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
                bmp.EndInit();
                bmp.Freeze();
                IconCache[key] = bmp;
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        public static void ClearIconCache()
        {
            IconCache.Clear();
            ProfileCache.Clear();
        }

        public static FrameworkElement AgentIcon(AgentConfig agent, double size, Palette p)
        {
            ImageSource src = LoadIcon(agent.IconFile, (int)Math.Max(64, size * 2));
            if (src == null)
                return Monogram(agent, size, p);

            IconProfile profile = GetProfile(agent.IconFile, src);
            bool needsPlate = profile.TransparentFraction > 0.38;
            Grid root = new Grid();
            root.Width = size;
            root.Height = size;
            double corner = IconCornerRadius(size);
            if (corner > 0.1)
            {
                RectangleGeometry clip = new RectangleGeometry(new Rect(0, 0, size, size), corner, corner);
                clip.Freeze();
                root.Clip = clip;
            }

            if (needsPlate)
            {
                Border plate = new Border();
                plate.Width = size;
                plate.Height = size;
                plate.CornerRadius = new CornerRadius(corner > 0.1 ? corner : size * 0.24);
                bool lightGlyph = profile.AverageLuminance > 0.55;
                if (lightGlyph)
                {
                    plate.Background = new SolidColorBrush(Color.FromArgb(p.IsDark ? (byte)210 : (byte)235, 24, 27, 36));
                    plate.BorderBrush = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255));
                }
                else
                {
                    plate.Background = new SolidColorBrush(Color.FromArgb(p.IsDark ? (byte)225 : (byte)240, 244, 246, 250));
                    plate.BorderBrush = new SolidColorBrush(Color.FromArgb(p.IsDark ? (byte)60 : (byte)35, 0, 0, 0));
                }
                plate.BorderThickness = new Thickness(1);
                root.Children.Add(plate);
            }

            Image img = new Image();
            img.Source = src;
            img.Stretch = Stretch.Uniform;
            img.Width = size * (needsPlate ? 0.66 : 0.96);
            img.Height = size * (needsPlate ? 0.66 : 0.96);
            img.HorizontalAlignment = HorizontalAlignment.Center;
            img.VerticalAlignment = VerticalAlignment.Center;
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            BitmapSource bitmapSource = src as BitmapSource;
            if (corner > 0.1 && bitmapSource != null &&
                bitmapSource.PixelWidth > 0 && bitmapSource.PixelHeight > 0)
            {
                double box = img.Width;
                double aspect = (double)bitmapSource.PixelWidth / bitmapSource.PixelHeight;
                double drawW = aspect >= 1.0 ? box : box * aspect;
                double drawH = aspect >= 1.0 ? box / aspect : box;
                double r = Math.Min(drawW, drawH) * _iconCorner;
                // Image.Clip is applied in the rendered content's coordinate
                // space, not the letterboxed element bounds; use the content
                // size at the origin so non-square icons keep all four corners.
                RectangleGeometry imgClip = new RectangleGeometry(
                    new Rect(0, 0, drawW, drawH), r, r);
                imgClip.Freeze();
                img.Clip = imgClip;
            }
            root.Children.Add(img);
            return root;
        }

        public static FrameworkElement Monogram(AgentConfig agent, double size, Palette p)
        {
            Color accent = agent.AccentColor;
            Border b = new Border();
            b.Width = size;
            b.Height = size;
            double corner = IconCornerRadius(size);
            b.CornerRadius = new CornerRadius(corner > 0.1 ? corner : size * 0.24);
            b.Background = Lin(Alpha(accent, 235), Alpha(Palette.Mix(accent, Colors.Black, 0.35), 235), 55);
            b.BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
            b.BorderThickness = new Thickness(1);
            string initial = string.IsNullOrEmpty(agent.Name) ? "AI" : agent.Name.Substring(0, 1);
            TextBlock t = Text(initial, size * 0.42, Colors.White, FontWeights.SemiBold, FontDisplay);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
            return b;
        }

        private sealed class IconProfile
        {
            public double TransparentFraction;
            public double AverageLuminance;
        }

        private static IconProfile GetProfile(string path, ImageSource source)
        {
            IconProfile prof;
            if (ProfileCache.TryGetValue(path, out prof)) return prof;
            prof = new IconProfile();
            prof.AverageLuminance = 0.5;
            prof.TransparentFraction = 0;
            try
            {
                BitmapSource bs = source as BitmapSource;
                if (bs != null)
                {
                    FormatConvertedBitmap conv = new FormatConvertedBitmap(bs, PixelFormats.Bgra32, null, 0);
                    int w = Math.Min(conv.PixelWidth, 96);
                    int h = Math.Min(conv.PixelHeight, 96);
                    if (w > 0 && h > 0)
                    {
                        int stride = w * 4;
                        byte[] pixels = new byte[stride * h];
                        conv.CopyPixels(new Int32Rect(0, 0, w, h), pixels, stride, 0);
                        long transparent = 0;
                        long visible = 0;
                        double lum = 0;
                        for (int y = 0; y < h; y++)
                        {
                            for (int x = 0; x < w; x++)
                            {
                                int i = y * stride + x * 4;
                                byte a = pixels[i + 3];
                                if (a < 20) { transparent++; continue; }
                                visible++;
                                double l = (0.2126 * pixels[i + 2] + 0.7152 * pixels[i + 1] + 0.0722 * pixels[i]) / 255.0;
                                lum += l * (a / 255.0);
                            }
                        }
                        long total = (long)w * h;
                        prof.TransparentFraction = total == 0 ? 0 : (double)transparent / total;
                        if (visible > 0) prof.AverageLuminance = lum / visible;
                    }
                }
            }
            catch
            {
            }
            ProfileCache[path] = prof;
            return prof;
        }

        public static BitmapImage AppLogo(double size)
        {
            if (_appLogo == null)
            {
                try
                {
                    Assembly asm = Assembly.GetExecutingAssembly();
                    Stream s = asm.GetManifestResourceStream("app.png");
                    if (s == null)
                    {
                        string file = System.IO.Path.Combine(AppPaths.AssetsDir, "app.png");
                        if (System.IO.File.Exists(file)) s = System.IO.File.OpenRead(file);
                    }
                    if (s != null)
                    {
                        BitmapImage bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.StreamSource = s;
                        bmp.EndInit();
                        bmp.Freeze();
                        _appLogo = bmp;
                        s.Dispose();
                    }
                }
                catch
                {
                }
            }
            return _appLogo;
        }

        public static T FindAncestor<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null)
            {
                T t = d as T;
                if (t != null) return t;
                d = VisualTreeHelper.GetParent(d);
            }
            return null;
        }

        public static void AnimateDouble(DependencyObject target, DependencyProperty prop, double to, int ms, IEasingFunction ease)
        {
            if (target == null) return;
            DoubleAnimation a = new DoubleAnimation();
            a.To = to;
            a.Duration = TimeSpan.FromMilliseconds(ms);
            a.EasingFunction = ease ?? EaseOut;
            a.FillBehavior = FillBehavior.HoldEnd;
            IAnimatable anim = target as IAnimatable;
            if (anim != null) anim.BeginAnimation(prop, a);
        }

        public static void AnimateThickness(DependencyObject target, DependencyProperty prop, Thickness to, int ms, IEasingFunction ease)
        {
            if (target == null) return;
            ThicknessAnimation a = new ThicknessAnimation();
            a.To = to;
            a.Duration = TimeSpan.FromMilliseconds(ms);
            a.EasingFunction = ease ?? EaseOut;
            a.FillBehavior = FillBehavior.HoldEnd;
            IAnimatable anim = target as IAnimatable;
            if (anim != null) anim.BeginAnimation(prop, a);
        }

        public static void AnimateColor(SolidColorBrush brush, Color to, int ms)
        {
            if (brush == null || brush.IsFrozen) return;
            ColorAnimation a = new ColorAnimation();
            a.To = to;
            a.Duration = TimeSpan.FromMilliseconds(ms);
            a.EasingFunction = EaseOut;
            a.FillBehavior = FillBehavior.HoldEnd;
            brush.BeginAnimation(SolidColorBrush.ColorProperty, a);
        }

        public static void FadeIn(UIElement e, int ms, double to)
        {
            AnimateDouble(e, UIElement.OpacityProperty, to, ms, EaseOut);
        }

        public static void FadeOut(UIElement e, int ms)
        {
            AnimateDouble(e, UIElement.OpacityProperty, 0, ms, EaseIn);
        }

        public static ImageBrush NoiseBrush(Color color, byte maxAlpha)
        {
            int size = 96;
            int stride = size * 4;
            byte[] data = new byte[stride * size];
            Random rnd = new Random(20241101);
            for (int i = 0; i < data.Length; i += 4)
            {
                byte a = (byte)rnd.Next(0, maxAlpha + 1);
                data[i] = color.B;
                data[i + 1] = color.G;
                data[i + 2] = color.R;
                data[i + 3] = a;
            }
            BitmapSource bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, data, stride);
            bmp.Freeze();
            ImageBrush brush = new ImageBrush(bmp);
            brush.TileMode = TileMode.Tile;
            brush.Stretch = Stretch.Fill;
            brush.ViewportUnits = BrushMappingMode.Absolute;
            brush.Viewport = new Rect(0, 0, size, size);
            brush.Freeze();
            return brush;
        }

        public static void SetShadow(FrameworkElement e, Color color, double blur, double depth, double opacity)
        {
            DropShadowEffect eff = new DropShadowEffect();
            eff.Color = color;
            eff.BlurRadius = blur;
            eff.ShadowDepth = depth;
            eff.Opacity = opacity;
            eff.Direction = 270;
            e.Effect = eff;
        }
    }

    internal sealed class Spring
    {
        public double Value;
        public double Target;
        public double Velocity;
        public double Stiffness = 300;
        public double Damping = 26;

        public Spring() { }
        public Spring(double value) { Value = value; Target = value; }

        public void Snap(double v)
        {
            Value = v;
            Target = v;
            Velocity = 0;
        }

        public bool Step(double dt)
        {
            if (dt <= 0) return false;
            if (dt > 0.05) dt = 0.05;
            double force = (Target - Value) * Stiffness - Velocity * Damping;
            Velocity += force * dt;
            Value += Velocity * dt;
            if (Math.Abs(Target - Value) < 0.0004 && Math.Abs(Velocity) < 0.0004)
            {
                Value = Target;
                Velocity = 0;
                return false;
            }
            return true;
        }
    }

    internal sealed class ModernButton : Border
    {
        public event Action Click;
        private readonly Palette _p;
        private readonly SolidColorBrush _bg;
        private readonly Color _normal;
        private readonly Color _hover;
        private readonly Color _pressed;
        private readonly ScaleTransform _scale;
        private bool _isHover;
        private bool _isDown;
        private bool _hasFocus;

        public ModernButton(Palette p, string text, bool primary, bool danger = false)
        {
            _p = p;
            Height = 36;
            CornerRadius = new CornerRadius(10);
            Padding = new Thickness(16, 0, 16, 0);
            Cursor = Cursors.Hand;
            Focusable = true;
            BorderThickness = new Thickness(1);
            if (danger)
            {
                _normal = Colors.Transparent;
                _hover = Color.FromArgb(p.IsDark ? (byte)30 : (byte)20, p.Danger.R, p.Danger.G, p.Danger.B);
                _pressed = Color.FromArgb(p.IsDark ? (byte)46 : (byte)32, p.Danger.R, p.Danger.G, p.Danger.B);
                Background = new SolidColorBrush(_normal);
                BorderBrush = new SolidColorBrush(Color.FromArgb(p.IsDark ? (byte)78 : (byte)60, p.Danger.R, p.Danger.G, p.Danger.B));
            }
            else if (primary)
            {
                _normal = AppSkin.Ink(p);
                _hover = AppSkin.InkHover(p);
                _pressed = AppSkin.InkPressed(p);
                Background = new SolidColorBrush(_normal);
                BorderBrush = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
            }
            else
            {
                _normal = Colors.Transparent;
                _hover = p.SurfaceHover;
                _pressed = p.SurfaceStrong;
                Background = new SolidColorBrush(Colors.Transparent);
                BorderBrush = new SolidColorBrush(p.CardBorder);
            }
            _bg = (SolidColorBrush)Background;
            Color fg = danger ? p.Danger : (primary ? AppSkin.OnInk(p) : p.TextPrimary);
            TextBlock t = Ui.Text(text, 12.5, fg, FontWeights.Medium, Ui.FontUi);
            t.VerticalAlignment = VerticalAlignment.Center;
            t.HorizontalAlignment = HorizontalAlignment.Center;
            Child = t;
            _scale = new ScaleTransform(1, 1);
            RenderTransform = _scale;
            RenderTransformOrigin = new Point(0.5, 0.5);
            MouseEnter += delegate
            {
                _isHover = true;
                Ui.AnimateColor(_bg, _hover, 120);
                Color hoverBorder = primary ? Color.FromArgb(0, 0, 0, 0)
                    : (danger ? Color.FromArgb(p.IsDark ? (byte)120 : (byte)96, p.Danger.R, p.Danger.G, p.Danger.B)
                        : p.CardBorderHover);
                Ui.AnimateColor((SolidColorBrush)BorderBrush, hoverBorder, 120);
            };
            MouseLeave += delegate
            {
                _isHover = false;
                _isDown = false;
                Ui.AnimateColor(_bg, _normal, 160);
                Ui.AnimateColor((SolidColorBrush)BorderBrush, _hasFocus ? p.Accent : (primary ? Color.FromArgb(0, 0, 0, 0) : (danger ? Color.FromArgb(p.IsDark ? (byte)78 : (byte)60, p.Danger.R, p.Danger.G, p.Danger.B) : p.CardBorder)), 160);
                Ui.AnimateDouble(_scale, ScaleTransform.ScaleXProperty, 1, 120, Ui.EaseOut);
                Ui.AnimateDouble(_scale, ScaleTransform.ScaleYProperty, 1, 120, Ui.EaseOut);
            };
            GotKeyboardFocus += delegate
            {
                _hasFocus = true;
                Ui.AnimateColor((SolidColorBrush)BorderBrush, p.Accent, 120);
            };
            LostKeyboardFocus += delegate
            {
                _hasFocus = false;
                Ui.AnimateColor((SolidColorBrush)BorderBrush, primary ? Color.FromArgb(0, 0, 0, 0) : (danger ? Color.FromArgb(p.IsDark ? (byte)78 : (byte)60, p.Danger.R, p.Danger.G, p.Danger.B) : p.CardBorder), 160);
            };
            MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; _isDown = true; CaptureMouse(); Ui.AnimateColor(_bg, _pressed, 70); Ui.AnimateDouble(_scale, ScaleTransform.ScaleXProperty, 0.985, 80, Ui.EaseOut); Ui.AnimateDouble(_scale, ScaleTransform.ScaleYProperty, 0.985, 80, Ui.EaseOut); };
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                bool fire = _isDown && IsMouseOver;
                _isDown = false;
                ReleaseMouseCapture();
                Ui.AnimateColor(_bg, _isHover ? _hover : _normal, 120);
                Ui.AnimateDouble(_scale, ScaleTransform.ScaleXProperty, 1, 120, Ui.EaseOut);
                Ui.AnimateDouble(_scale, ScaleTransform.ScaleYProperty, 1, 120, Ui.EaseOut);
                if (fire && Click != null) Click();
            };
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter || e.Key == Key.Space)
                {
                    e.Handled = true;
                    if (Click != null) Click();
                }
            };
        }
    }

    internal sealed class ModernToggle : Grid
    {
        public event Action<bool> Changed;
        private readonly Palette _p;
        private readonly Border _track;
        private readonly Ellipse _thumb;
        private readonly SolidColorBrush _trackBrush;
        private bool _on;

        public ModernToggle(Palette p, bool on)
        {
            _p = p;
            Width = 42;
            Height = 24;
            Cursor = Cursors.Hand;
            Background = Brushes.Transparent;

            _track = new Border();
            _track.Width = 38;
            _track.Height = 22;
            _track.CornerRadius = new CornerRadius(11);
            _track.HorizontalAlignment = HorizontalAlignment.Center;
            _track.VerticalAlignment = VerticalAlignment.Center;
            _trackBrush = new SolidColorBrush(on ? OnColor(p) : Color.FromArgb(p.IsDark ? (byte)56 : (byte)34, p.TextPrimary.R, p.TextPrimary.G, p.TextPrimary.B));
            _track.Background = _trackBrush;
            _track.BorderThickness = new Thickness(1);
            _track.BorderBrush = new SolidColorBrush(Color.FromArgb(p.IsDark ? (byte)30 : (byte)14, 0, 0, 0));
            Children.Add(_track);

            _thumb = new Ellipse();
            _thumb.Width = 16;
            _thumb.Height = 16;
            _thumb.Fill = new SolidColorBrush(Colors.White);
            _thumb.HorizontalAlignment = HorizontalAlignment.Left;
            _thumb.VerticalAlignment = VerticalAlignment.Center;
            _thumb.Margin = new Thickness(on ? 21 : 5, 0, 0, 0);
            Children.Add(_thumb);

            _on = on;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                SetOn(!_on, true);
            };
        }

        public bool IsOn { get { return _on; } }

        private static Color OnColor(Palette p)
        {
            // The light iris accent is tuned for text on dark surfaces; using it
            // as a filled track leaves the white thumb washed out, so deepen the
            // fill while keeping the same hue.
            return p.IsDark ? Palette.Mix(p.Accent, Colors.Black, 0.38) : p.Accent;
        }

        public void SetOn(bool on, bool raise)
        {
            _on = on;
            Ui.AnimateColor(_trackBrush, on ? OnColor(_p) : Color.FromArgb(_p.IsDark ? (byte)56 : (byte)34, _p.TextPrimary.R, _p.TextPrimary.G, _p.TextPrimary.B), 160);
            Ui.AnimateThickness(_thumb, FrameworkElement.MarginProperty, new Thickness(on ? 21 : 5, 0, 0, 0), 180, Ui.EaseOut);
            if (raise && Changed != null) Changed(on);
        }
    }

    internal sealed class ModernSlider : Grid
    {
        public event Action<double> Changed;
        private readonly Palette _p;
        private readonly double _min;
        private readonly double _max;
        private double _value;
        private readonly Border _track;
        private readonly Border _fill;
        private readonly Ellipse _thumb;
        private readonly TextBlock _valueText;
        private readonly Func<double, string> _format;
        private bool _drag;

        public ModernSlider(Palette p, double min, double max, double value, Func<double, string> format)
        {
            _p = p;
            _min = min;
            _max = max;
            _value = Math.Max(min, Math.Min(max, value));
            _format = format;
            Height = 28;
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;

            _track = new Border();
            _track.Height = 4;
            _track.CornerRadius = new CornerRadius(2);
            _track.Background = new SolidColorBrush(Color.FromArgb(p.IsDark ? (byte)45 : (byte)30, p.TextPrimary.R, p.TextPrimary.G, p.TextPrimary.B));
            _track.VerticalAlignment = VerticalAlignment.Center;
            _track.Margin = new Thickness(8, 0, 8, 0);
            Children.Add(_track);

            _fill = new Border();
            _fill.Height = 4;
            _fill.CornerRadius = new CornerRadius(2);
            _fill.Background = new SolidColorBrush(p.Accent);
            _fill.HorizontalAlignment = HorizontalAlignment.Left;
            _fill.VerticalAlignment = VerticalAlignment.Center;
            _fill.Margin = new Thickness(8, 0, 0, 0);
            Children.Add(_fill);

            _thumb = new Ellipse();
            _thumb.Width = 15;
            _thumb.Height = 15;
            _thumb.Fill = new SolidColorBrush(Colors.White);
            _thumb.Stroke = new SolidColorBrush(p.Accent);
            _thumb.StrokeThickness = 2;
            _thumb.HorizontalAlignment = HorizontalAlignment.Left;
            _thumb.VerticalAlignment = VerticalAlignment.Center;
            Children.Add(_thumb);

            _valueText = Ui.Text(format == null ? _value.ToString("0") : format(_value), 12, p.TextSecondary, FontWeights.Medium, Ui.FontUi);
            _valueText.HorizontalAlignment = HorizontalAlignment.Right;
            _valueText.VerticalAlignment = VerticalAlignment.Top;
            _valueText.Margin = new Thickness(0, -6, 4, 0);
            Children.Add(_valueText);

            SizeChanged += delegate { UpdateVisual(); };
            MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { _drag = true; CaptureMouse(); SetFromX(e.GetPosition(this).X, true); e.Handled = true; };
            MouseMove += delegate(object s, MouseEventArgs e) { if (_drag) SetFromX(e.GetPosition(this).X, true); };
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { if (_drag) { _drag = false; ReleaseMouseCapture(); SetFromX(e.GetPosition(this).X, true); } e.Handled = true; };
        }

        public double Value { get { return _value; } }

        public void SetValue(double v, bool raise)
        {
            _value = Math.Max(_min, Math.Min(_max, v));
            UpdateVisual();
            if (raise && Changed != null) Changed(_value);
        }

        private void SetFromX(double x, bool raise)
        {
            double padding = 8;
            double width = Math.Max(1, ActualWidth - padding * 2);
            double t = (x - padding) / width;
            double v = _min + (_max - _min) * t;
            SetValue(v, raise);
        }

        private void UpdateVisual()
        {
            if (ActualWidth <= 0) return;
            double padding = 8;
            double width = Math.Max(1, ActualWidth - padding * 2);
            double t = (_value - _min) / (_max - _min);
            double thumbX = padding + width * t;
            _fill.Width = Math.Max(0, thumbX - padding);
            _thumb.Margin = new Thickness(thumbX - 7.5, 0, 0, 0);
            _valueText.Text = _format == null ? Math.Round(_value).ToString("0") : _format(_value);
        }
    }

    internal sealed class TextField
    {
        public Border Root;
        public TextBox Box;
        private readonly TextBlock _placeholder;
        private readonly SolidColorBrush _border;
        private readonly SolidColorBrush _background;
        private readonly Color _normalBorder;
        private readonly Color _normalBackground;

        public TextField(Palette p, string placeholder, string value, bool multiline)
        {
            Root = new Border();
            _normalBackground = Color.FromArgb(p.IsDark ? (byte)40 : (byte)24, p.TextPrimary.R, p.TextPrimary.G, p.TextPrimary.B);
            _background = new SolidColorBrush(_normalBackground);
            Root.Background = _background;
            _normalBorder = p.Divider;
            _border = new SolidColorBrush(_normalBorder);
            Root.BorderBrush = _border;
            Root.BorderThickness = new Thickness(1);
            Root.CornerRadius = new CornerRadius(9);
            Root.Padding = new Thickness(12, multiline ? 9 : 0, 12, multiline ? 9 : 0);
            Root.MinHeight = multiline ? 74 : 38;

            Grid g = new Grid();
            Box = new TextBox();
            Box.Background = Brushes.Transparent;
            Box.BorderThickness = new Thickness(0);
            Box.Foreground = new SolidColorBrush(p.TextPrimary);
            Box.CaretBrush = new SolidColorBrush(p.Accent);
            Box.SelectionBrush = new SolidColorBrush(Ui.Alpha(p.Accent, 90));
            Box.FontSize = 13.5;
            Box.FontFamily = Ui.FontUi;
            Box.VerticalAlignment = VerticalAlignment.Center;
            Box.Padding = new Thickness(0);
            Box.Text = value ?? "";
            if (multiline)
            {
                Box.AcceptsReturn = true;
                Box.TextWrapping = TextWrapping.Wrap;
                Box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                Box.VerticalContentAlignment = VerticalAlignment.Top;
                Box.Height = 58;
            }
            g.Children.Add(Box);

            _placeholder = Ui.Text(placeholder ?? "", 13.5, p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            _placeholder.VerticalAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center;
            _placeholder.Margin = new Thickness(1, 0, 0, 0);
            _placeholder.IsHitTestVisible = false;
            _placeholder.Visibility = string.IsNullOrEmpty(value) ? Visibility.Visible : Visibility.Collapsed;
            g.Children.Add(_placeholder);

            Box.TextChanged += delegate { _placeholder.Visibility = string.IsNullOrEmpty(Box.Text) ? Visibility.Visible : Visibility.Collapsed; };
            Box.GotFocus += delegate
            {
                Ui.AnimateColor(_border, Ui.Alpha(p.Accent, p.IsDark ? (byte)165 : (byte)205), 140);
                Ui.AnimateColor(_background, Color.FromArgb(p.IsDark ? (byte)52 : (byte)16, p.TextPrimary.R, p.TextPrimary.G, p.TextPrimary.B), 140);
            };
            Box.LostFocus += delegate
            {
                Ui.AnimateColor(_border, _normalBorder, 180);
                Ui.AnimateColor(_background, _normalBackground, 180);
            };
            Root.Child = g;
            Root.MouseLeftButtonDown += delegate { Box.Focus(); };
        }

        public string Text
        {
            get { return Box.Text == null ? "" : Box.Text.Trim(); }
        }
    }
}
