using System;
using System.Windows;

namespace CopilotRadial
{
    internal sealed class RingMetrics
    {
        public double Side;
        public double CenterX;
        public double CenterY;
        public double Orbit;
        public double Card;
        public double CardRadius;
        public double ItemHeight;
        public double Hub;
        public double BandOuter;
        public double BandInner;
        public double Margin;
        public double LabelFont;
        public double HubFont;
        public double HubMetaFont;
        public double HintFont;
        public double IconSize;
        public double HubIconSize;

        public static RingMetrics For(double workWidth, double workHeight, double scale,
            double innerGap, double iconScale, int count)
        {
            RingMetrics m = new RingMetrics();
            if (innerGap <= 0) innerGap = 1.0;
            if (innerGap < 0.60) innerGap = 0.60;
            if (innerGap > 1.40) innerGap = 1.40;
            if (iconScale <= 0) iconScale = 1.0;
            if (iconScale < 0.80) iconScale = 0.80;
            if (iconScale > 1.25) iconScale = 1.25;

            double minDim = Math.Min(workWidth, workHeight);
            // The upper bound grows a little on very large logical desktops;
            // otherwise a 4K/5K screen at 100% gets the same compact ring as a
            // 1080p display.
            double maxOrbit = Math.Min(360, Math.Max(300, minDim * 0.18));
            double baseOrbit = Clamp(minDim * 0.158 * scale, 108, maxOrbit);

            // Keep the hub and item sizes anchored to the base composition, then
            // move the orbit by the requested amount of inner breathing room.
            double card = Clamp(baseOrbit * 0.47, 70, 140);
            double hub = Clamp(baseOrbit * 0.50, 68, 150);
            double baseGap = Math.Max(22.0, baseOrbit - hub - card * 0.25);
            double orbit = hub + card * 0.25 + baseGap * innerGap;
            double margin = Clamp(orbit * 0.13, 36, 52);
            double side = 2 * (orbit + card * 0.5 + 13 + margin);

            // If the requested composition is too large for the work area, shrink
            // it as a whole so the proportions and the custom gap are preserved.
            double fitOrbit = orbit;
            double fitCard = card;
            double fitHub = hub;
            double fit = 1.0;
            for (int i = 0; i < 20; i++)
            {
                double o = fitOrbit * fit;
                double c = fitCard * fit;
                double h = fitHub * fit;
                double mg = Clamp(o * 0.13, 36, 52);
                double s = 2 * (o + c * 0.5 + 13 + mg);
                orbit = o;
                card = c;
                hub = h;
                margin = mg;
                side = s;
                if (s <= minDim - 18 && s <= workWidth - 18 && s <= workHeight - 18) break;
                fit *= 0.94;
            }

            m.Orbit = orbit;
            m.Card = card;
            m.CardRadius = m.Card * 0.24;
            m.ItemHeight = m.Card;
            m.Hub = hub;
            m.BandOuter = orbit + m.Card * 0.5 + 13;
            m.BandInner = m.Hub + m.Card * 0.18;
            m.Margin = margin;
            m.Side = 2 * (m.BandOuter + m.Margin);
            m.CenterX = m.Side / 2;
            m.CenterY = m.Side / 2;
            m.LabelFont = Clamp(m.Card * 0.148, 11, 18);
            m.HubFont = Clamp(m.Hub * 0.225, 15, 28);
            m.HubMetaFont = Clamp(m.Hub * 0.122, 10, 15);
            m.HintFont = Clamp(orbit * 0.046, 11, 13.5);
            m.IconSize = m.Card * 0.50 * iconScale;
            m.HubIconSize = m.Hub * 0.42;
            return m;
        }

        public Point PointAt(int index, int count)
        {
            if (count <= 0) return new Point(CenterX, CenterY);
            double angle = -Math.PI / 2 + index * (Math.PI * 2 / count);
            return new Point(CenterX + Math.Cos(angle) * Orbit, CenterY + Math.Sin(angle) * Orbit);
        }

        public double AngleAt(Point p)
        {
            double dx = p.X - CenterX;
            double dy = p.Y - CenterY;
            double angle = Math.Atan2(dy, dx) * 180.0 / Math.PI;
            angle = angle + 90.0;
            while (angle < 0) angle += 360;
            while (angle >= 360) angle -= 360;
            return angle;
        }

        public int NearestIndex(Point p, int count)
        {
            if (count <= 0) return -1;
            double angle = AngleAt(p);
            double sector = 360.0 / count;
            int idx = (int)Math.Round(angle / sector);
            idx = idx % count;
            if (idx < 0) idx += count;
            return idx;
        }

        private static double Clamp(double v, double min, double max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
