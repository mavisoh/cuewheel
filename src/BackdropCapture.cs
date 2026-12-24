using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

namespace CopilotRadial
{
    internal enum GlassWarpProfile
    {
        CircleMap,
        Physical,
        Fisheye
    }

    internal sealed class GlassWarp
    {
        public GlassWarpProfile Profile;
        public double RadiusRatio;
        public double BandRatio;
        public double AmountRatio;
        public double Aberration;
        public double Power = 1.0;

        public bool Enabled
        {
            get { return AmountRatio > 0.0001 && AmountRatio < 4.0 && BandRatio > 0.001; }
        }
    }

    internal sealed class GlassRecipe
    {
        public double Downscale;
        public double Brightness;
        public double Saturation;
        public double Contrast;
        public double BlurScale;
        public double HubBlurScale;
        public GlassWarp Outer;
        public GlassWarp Hub;
    }

    internal static class BackdropCapture
    {
        internal static GlassRecipe RecipeFor(Palette palette, RingMetrics metrics)
        {
            GlassRecipe r = new GlassRecipe();
            r.Downscale = palette.LiquidGlass ? 0.30 : 0.40;
            r.Brightness = palette.BlurBrightness;
            r.Saturation = palette.BlurSaturation;
            r.Contrast = palette.LiquidGlass ? 1.14 : 1.0;
            r.BlurScale = 1.0;
            r.HubBlurScale = 0.0;
            double outerRadius = metrics.Side > 0 ? metrics.BandOuter / metrics.Side : 0.44;
            double hubRadius = metrics.Side > 0 ? metrics.Hub / metrics.Side : 0.20;
            if (!palette.LiquidGlass) return r;

            if (palette.GlassKind == "lens")
            {
                // sohumsuthar/liquid-glass: a 9.4%-of-width bezel with
                // ray-traced displacement and a Fresnel-faded rim.
                r.Downscale = 0.60;
                r.BlurScale = 0.32;
                r.Contrast = 1.02;
                r.Outer = MakeWarp(GlassWarpProfile.Physical, outerRadius, 0.218, 0.050, 0.0);
                r.Hub = MakeWarp(GlassWarpProfile.Physical, hubRadius, 0.220, 0.020, 0.0);
            }
            else if (palette.GlassKind == "iris")
            {
                // rdev/liquid-glass-react (standard): a broad fisheye
                // displacement, heavy backdrop blur, RGB channel split.
                r.Downscale = 0.40;
                r.BlurScale = 2.20;
                r.HubBlurScale = 0.55;
                r.Contrast = 1.06;
                r.Outer = MakeWarp(GlassWarpProfile.Fisheye, outerRadius, 1.02, 0.150, 0.100);
                r.Outer.Power = 0.72;
                // No hub warp. Applied to the shared backdrop, its displaced
                // band forms a bright ring exactly at the hub radius; the hub
                // clip slices that ring into visible sawteeth on a split
                // background. The hub keeps the outer glass blur and gets its
                // shape from the feathered edge instead.
            }
            else if (palette.GlassKind == "native")
            {
                // LiquidGlassForPC's Liquid stage: a very wide RefractionHeight
                // with a strong edge displacement. The displacement is kept below
                // the disc radius; the reference's 64px amount is calibrated for
                // a 60px dock and folds the image when scaled to a large disc,
                // which shows up as caustic sawteeth on high-contrast windows.
                r.Downscale = 0.50;
                r.BlurScale = 0.32;
                r.Contrast = 1.0;
                r.Outer = MakeWarp(GlassWarpProfile.CircleMap, outerRadius, 1.067, 0.300, 0.0);
                // See the iris note: the hub lens ring is clipped at the hub
                // boundary, so it is left out of the shared backdrop.
            }
            else if (palette.GlassKind == "frost")
            {
                // LiquidGlassForPC's Acrylic stage: the same rounded lens,
                // behind 30px-class blur and a milky tint.
                r.Downscale = 0.24;
                r.BlurScale = 2.60;
                r.Contrast = 1.02;
                r.Outer = MakeWarp(GlassWarpProfile.CircleMap, outerRadius, 0.55, 0.200, 0.0);
                r.Hub = null;
            }
            return r;
        }

        private static GlassWarp MakeWarp(GlassWarpProfile profile, double radiusRatio,
            double bandRatio, double amountRatio, double aberration)
        {
            GlassWarp w = new GlassWarp();
            w.Profile = profile;
            w.RadiusRatio = radiusRatio;
            w.BandRatio = bandRatio;
            w.AmountRatio = amountRatio;
            w.Aberration = aberration;
            return w;
        }

        public static BitmapSource Capture(Nat.RECT rect, GlassRecipe recipe)
        {
            return Capture(rect, recipe.Downscale, recipe.Brightness, recipe.Saturation,
                recipe.Contrast, recipe.BlurScale, recipe.HubBlurScale, recipe.Outer, recipe.Hub);
        }

        public static BitmapSource Capture(Nat.RECT rect, double downscale, double brightness, double saturation,
            double contrast, double blurScale, double hubBlurScale, GlassWarp outer, GlassWarp hub)
        {
            if (rect.Width <= 0 || rect.Height <= 0) return null;
            if (blurScale < 0.1) blurScale = 1.0;
            try
            {
                int w = rect.Width;
                int h = rect.Height;
                using (Bitmap full = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(full))
                    {
                        g.CopyFromScreen(rect.Left, rect.Top, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
                    }

                    int sw = Math.Max(16, (int)(w * downscale));
                    int sh = Math.Max(16, (int)(h * downscale));
                    using (Bitmap small = new Bitmap(sw, sh, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics g = Graphics.FromImage(small))
                        {
                            g.CompositingMode = CompositingMode.SourceCopy;
                            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.DrawImage(full, new Rectangle(0, 0, sw, sh));
                        }

                        Rectangle lockRect = new Rectangle(0, 0, sw, sh);
                        BitmapData bd = small.LockBits(lockRect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                        try
                        {
                            int stride = bd.Stride;
                            byte[] pixels = new byte[stride * sh];
                            System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, pixels, 0, pixels.Length);
                            return ProcessPixels(pixels, sw, sh, stride, brightness, saturation,
                                contrast, blurScale, hubBlurScale, outer, hub);
                        }
                        finally
                        {
                            small.UnlockBits(bd);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("屏幕背景捕获失败: " + ex.Message);
                return null;
            }
        }

        // Also used by the offscreen theme lab so the material can be inspected
        // without opening the wheel over the real desktop.
        internal static BitmapSource Process(BitmapSource input, GlassRecipe recipe)
        {
            return Process(input, recipe.Downscale, recipe.Brightness, recipe.Saturation,
                recipe.Contrast, recipe.BlurScale, recipe.HubBlurScale, recipe.Outer, recipe.Hub);
        }

        internal static BitmapSource Process(BitmapSource input, double downscale, double brightness,
            double saturation, double contrast, double blurScale, double hubBlurScale,
            GlassWarp outer, GlassWarp hub)
        {
            if (input == null) return null;
            if (blurScale < 0.1) blurScale = 1.0;
            int sw = Math.Max(16, (int)Math.Round(input.PixelWidth * downscale));
            int sh = Math.Max(16, (int)Math.Round(input.PixelHeight * downscale));
            double sx = (double)sw / input.PixelWidth;
            double sy = (double)sh / input.PixelHeight;
            TransformedBitmap scaled = new TransformedBitmap(input, new ScaleTransform(sx, sy));
            scaled.Freeze();
            int stride = sw * 4;
            byte[] pixels = new byte[stride * sh];
            scaled.CopyPixels(pixels, stride, 0);
            return ProcessPixels(pixels, sw, sh, stride, brightness, saturation, contrast, blurScale,
                hubBlurScale, outer, hub);
        }

        private static BitmapSource ProcessPixels(byte[] pixels, int w, int h, int stride,
            double brightness, double saturation, double contrast, double blurScale, double hubBlurScale,
            GlassWarp outer, GlassWarp hub)
        {
            byte[] a = pixels;
            byte[] b = new byte[a.Length];
            bool separateHubBlur = hub != null && hub.Enabled && hubBlurScale > 0.05
                && Math.Abs(hubBlurScale - blurScale) > 0.02;
            byte[] rawForHub = separateHubBlur ? (byte[])a.Clone() : null;

            int radius = Math.Max(2, (int)Math.Round(w * 0.024 * blurScale));
            BoxBlurHorizontal(a, b, w, h, stride, radius);
            BoxBlurVertical(b, a, w, h, stride, radius);
            BoxBlurHorizontal(a, b, w, h, stride, radius);
            BoxBlurVertical(b, a, w, h, stride, radius);
            BoxBlurHorizontal(a, b, w, h, stride, radius);
            BoxBlurVertical(b, a, w, h, stride, radius);

            Adjust(a, w, h, stride, brightness, saturation, contrast);

            byte[] result = (byte[])a.Clone();
            if (outer != null && outer.Enabled)
                ApplyWarp(a, result, w, h, stride, outer, false);
            if (hub != null && hub.Enabled)
            {
                byte[] hubSource = a;
                if (separateHubBlur)
                {
                    hubSource = rawForHub;
                    byte[] hubTmp = new byte[hubSource.Length];
                    int hubRadius = Math.Max(2, (int)Math.Round(w * 0.024 * hubBlurScale));
                    BoxBlurHorizontal(hubSource, hubTmp, w, h, stride, hubRadius);
                    BoxBlurVertical(hubTmp, hubSource, w, h, stride, hubRadius);
                    BoxBlurHorizontal(hubSource, hubTmp, w, h, stride, hubRadius);
                    BoxBlurVertical(hubTmp, hubSource, w, h, stride, hubRadius);
                    BoxBlurHorizontal(hubSource, hubTmp, w, h, stride, hubRadius);
                    BoxBlurVertical(hubTmp, hubSource, w, h, stride, hubRadius);
                    Adjust(hubSource, w, h, stride, brightness, saturation, contrast);
                }
                ApplyWarp(hubSource, result, w, h, stride, hub, true);
            }

            BitmapSource src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, result, stride);
            src.Freeze();
            return src;
        }

        // Bends the blurred desktop inward near the rim. The three profiles map
        // to the three reference materials:
        //   Physical — ray-traced squircle bezel with Fresnel fade (sohum)
        //   Fisheye  — broad displacement falling off from the rim (rdev)
        //   CircleMap— thick edge lens using 1 - sqrt(1 - t^2) (LiquidGlassForPC)
        private static void ApplyWarp(byte[] src, byte[] dst, int w, int h, int stride,
            GlassWarp warp, bool clampBandToRadius)
        {
            double radius = Math.Max(1.0, warp.RadiusRatio * w);
            double bezel = Math.Max(1.0, radius * warp.BandRatio);
            if (clampBandToRadius && bezel > radius) bezel = radius;
            double amount = warp.AmountRatio * w;
            double aberration = amount * warp.Aberration;
            double cx = w * 0.5;
            double cy = h * 0.5;
            // Ease the displacement to zero at the very edge of the warp
            // circle. Without this, the pixel just inside the silhouette is
            // shifted by the full amount while the pixel just outside is not,
            // so the two sides of the clip sample different parts of the
            // backdrop. On a high-contrast split that seam is a hard ring that
            // reads as sawteeth no amount of path antialiasing can hide.
            double edgeTaper = Math.Max(1.5, radius * 0.020);
            double[] lut = BuildProfile(warp, bezel);

            for (int y = 0; y < h; y++)
            {
                int row = y * stride;
                for (int x = 0; x < w; x++)
                {
                    double dx = x + 0.5 - cx;
                    double dy = y + 0.5 - cy;
                    double dist = Math.Sqrt(dx * dx + dy * dy);
                    double inside = radius - dist;
                    if (inside <= 0.0 || inside >= bezel) continue;

                    double curve;
                    if (warp.Profile == GlassWarpProfile.Physical)
                    {
                        double u = inside / bezel;
                        double pos = u * (lut.Length - 1);
                        int i0 = (int)pos;
                        if (i0 < 0) i0 = 0;
                        if (i0 >= lut.Length - 1) i0 = lut.Length - 2;
                        double frac = pos - i0;
                        curve = lut[i0] + (lut[i0 + 1] - lut[i0]) * frac;
                    }
                    else if (warp.Profile == GlassWarpProfile.Fisheye)
                    {
                        double u = inside / bezel;
                        if (u < 0) u = 0;
                        if (u > 1) u = 1;
                        curve = Math.Pow(1.0 - u, warp.Power);
                    }
                    else
                    {
                        double t = 1.0 - inside / bezel;
                        if (t < 0) t = 0;
                        if (t > 1) t = 1;
                        curve = 1.0 - Math.Sqrt(Math.Max(0.0, 1.0 - t * t));
                    }

                    double edgeFade = inside < edgeTaper ? inside / edgeTaper : 1.0;
                    edgeFade = edgeFade * edgeFade * (3.0 - 2.0 * edgeFade);
                    double shift = -curve * amount * edgeFade;
                    double inv = dist > 0.0001 ? 1.0 / dist : 0.0;
                    double nx = dx * inv;
                    double ny = dy * inv;
                    double sx = x + nx * shift;
                    double sy = y + ny * shift;

                    int i = row + x * 4;
                    byte sb, sg, sr;
                    SampleBilinear(src, w, h, stride, sx, sy, out sb, out sg, out sr);
                    // The reference fades dispersion with the same circle-map
                    // curve as the displacement, so the split lives on the rim
                    // instead of fringing the whole interior.
                    double dispersion = aberration * curve * edgeFade;
                    if (dispersion > 0.04)
                    {
                        byte rb, rg, rr;
                        byte bb, bg, br;
                        SampleBilinear(src, w, h, stride, sx + nx * dispersion, sy + ny * dispersion,
                            out rb, out rg, out rr);
                        SampleBilinear(src, w, h, stride, sx - nx * dispersion, sy - ny * dispersion,
                            out bb, out bg, out br);
                        sr = rr;
                        sb = bb;
                    }
                    dst[i] = sb;
                    dst[i + 1] = sg;
                    dst[i + 2] = sr;
                    dst[i + 3] = 255;
                }
            }
        }

        private static double[] BuildProfile(GlassWarp warp, double bezel)
        {
            if (warp.Profile != GlassWarpProfile.Physical)
                return new double[2];

            // Physically based squircle bezel from sohumsuthar/liquid-glass:
            // f(x) = (1 - (1 - x)^4)^(1/4), Snell refraction through BK7, and
            // displacement faded by Fresnel transmittance at the grazing rim.
            const int samples = 512;
            double[] raw = new double[samples + 1];
            double peak = 0.0;
            const double n = 1.5168;
            const double baseT = 0.35;
            for (int i = 0; i <= samples; i++)
            {
                double x = (double)i / samples;
                double f = Math.Pow(Math.Max(0.0, 1.0 - Math.Pow(1.0 - x, 4)), 0.25);
                double slope = Derivative(x);
                double thetaS = Math.Atan(slope);
                double sinR = Math.Sin(thetaS) / n;
                if (sinR >= 1.0) sinR = 1.0;
                double thetaR = Math.Asin(sinR);
                double thickness = baseT + f;
                double d = thickness * Math.Tan(thetaS - thetaR);
                d *= 1.0 - Fresnel(thetaS, n);
                raw[i] = d;
                if (d > peak) peak = d;
            }
            if (peak < 0.00001) peak = 1.0;
            for (int i = 0; i <= samples; i++) raw[i] /= peak;
            return raw;
        }

        private static double Derivative(double x)
        {
            const double h = 0.0001;
            double a = Math.Max(0.0, x - h);
            double b = Math.Min(1.0, x + h);
            double fa = Math.Pow(Math.Max(0.0, 1.0 - Math.Pow(1.0 - a, 4)), 0.25);
            double fb = Math.Pow(Math.Max(0.0, 1.0 - Math.Pow(1.0 - b, 4)), 0.25);
            return (fb - fa) / Math.Max(0.000001, b - a);
        }

        private static double Fresnel(double theta, double n)
        {
            double ci = Math.Cos(theta);
            double st = Math.Sin(theta) / n;
            if (st >= 1.0) return 1.0;
            double ct = Math.Sqrt(1.0 - st * st);
            double rs = (ci - n * ct) / (ci + n * ct);
            double rp = (n * ci - ct) / (n * ci + ct);
            return 0.5 * (rs * rs + rp * rp);
        }

        private static void SampleBilinear(byte[] src, int w, int h, int stride, double x, double y,
            out byte b, out byte g, out byte r)
        {
            if (x < 0) x = 0;
            if (y < 0) y = 0;
            if (x > w - 1.001) x = w - 1.001;
            if (y > h - 1.001) y = h - 1.001;
            int x0 = (int)x;
            int y0 = (int)y;
            int x1 = Math.Min(x0 + 1, w - 1);
            int y1 = Math.Min(y0 + 1, h - 1);
            double tx = x - x0;
            double ty = y - y0;
            int i00 = y0 * stride + x0 * 4;
            int i10 = y0 * stride + x1 * 4;
            int i01 = y1 * stride + x0 * 4;
            int i11 = y1 * stride + x1 * 4;
            b = Bilerp(src[i00], src[i10], src[i01], src[i11], tx, ty);
            g = Bilerp(src[i00 + 1], src[i10 + 1], src[i01 + 1], src[i11 + 1], tx, ty);
            r = Bilerp(src[i00 + 2], src[i10 + 2], src[i01 + 2], src[i11 + 2], tx, ty);
        }

        private static byte Bilerp(byte c00, byte c10, byte c01, byte c11, double tx, double ty)
        {
            double top = c00 + (c10 - c00) * tx;
            double bottom = c01 + (c11 - c01) * tx;
            return Clamp(top + (bottom - top) * ty);
        }

        private static void BoxBlurHorizontal(byte[] src, byte[] dst, int w, int h, int stride, int radius)
        {
            int span = radius * 2 + 1;
            for (int y = 0; y < h; y++)
            {
                int row = y * stride;
                int r = 0, g = 0, b = 0, a = 0;
                for (int i = -radius; i <= radius; i++)
                {
                    int x = i < 0 ? 0 : (i >= w ? w - 1 : i);
                    int p = row + x * 4;
                    b += src[p];
                    g += src[p + 1];
                    r += src[p + 2];
                    a += src[p + 3];
                }
                for (int x = 0; x < w; x++)
                {
                    int p = row + x * 4;
                    dst[p] = (byte)(b / span);
                    dst[p + 1] = (byte)(g / span);
                    dst[p + 2] = (byte)(r / span);
                    dst[p + 3] = (byte)(a / span);

                    int xOut = x - radius;
                    int xIn = x + radius + 1;
                    if (xOut < 0) xOut = 0;
                    if (xIn >= w) xIn = w - 1;
                    int po = row + xOut * 4;
                    int pi = row + xIn * 4;
                    b += src[pi] - src[po];
                    g += src[pi + 1] - src[po + 1];
                    r += src[pi + 2] - src[po + 2];
                    a += src[pi + 3] - src[po + 3];
                }
            }
        }

        private static void BoxBlurVertical(byte[] src, byte[] dst, int w, int h, int stride, int radius)
        {
            int span = radius * 2 + 1;
            for (int x = 0; x < w; x++)
            {
                int col = x * 4;
                int r = 0, g = 0, b = 0, a = 0;
                for (int i = -radius; i <= radius; i++)
                {
                    int y = i < 0 ? 0 : (i >= h ? h - 1 : i);
                    int p = y * stride + col;
                    b += src[p];
                    g += src[p + 1];
                    r += src[p + 2];
                    a += src[p + 3];
                }
                for (int y = 0; y < h; y++)
                {
                    int p = y * stride + col;
                    dst[p] = (byte)(b / span);
                    dst[p + 1] = (byte)(g / span);
                    dst[p + 2] = (byte)(r / span);
                    dst[p + 3] = (byte)(a / span);

                    int yOut = y - radius;
                    int yIn = y + radius + 1;
                    if (yOut < 0) yOut = 0;
                    if (yIn >= h) yIn = h - 1;
                    int po = yOut * stride + col;
                    int pi = yIn * stride + col;
                    b += src[pi] - src[po];
                    g += src[pi + 1] - src[po + 1];
                    r += src[pi + 2] - src[po + 2];
                    a += src[pi + 3] - src[po + 3];
                }
            }
        }

        private static void Adjust(byte[] pixels, int w, int h, int stride, double brightness,
            double saturation, double contrast)
        {
            if (contrast < 0.1) contrast = 1.0;
            for (int y = 0; y < h; y++)
            {
                int row = y * stride;
                for (int x = 0; x < w; x++)
                {
                    int p = row + x * 4;
                    double b = pixels[p];
                    double g = pixels[p + 1];
                    double r = pixels[p + 2];
                    double lum = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                    r = lum + (r - lum) * saturation;
                    g = lum + (g - lum) * saturation;
                    b = lum + (b - lum) * saturation;
                    r = 127.5 + (r - 127.5) * contrast;
                    g = 127.5 + (g - 127.5) * contrast;
                    b = 127.5 + (b - 127.5) * contrast;
                    r *= brightness;
                    g *= brightness;
                    b *= brightness;
                    pixels[p] = Clamp(b);
                    pixels[p + 1] = Clamp(g);
                    pixels[p + 2] = Clamp(r);
                    pixels[p + 3] = 255;
                }
            }
        }

        private static byte Clamp(double v)
        {
            if (v < 0) return 0;
            if (v > 255) return 255;
            return (byte)Math.Round(v);
        }
    }
}
