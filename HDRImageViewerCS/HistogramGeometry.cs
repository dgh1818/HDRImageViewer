using System;

namespace HDRImageViewerCS
{
    internal struct HistogramPoint
    {
        internal double X, Y;
        internal HistogramPoint(double x, double y) { X = x; Y = y; }
    }

    internal static class HistogramGeometry
    {
        internal const int Bins = 96;
        internal static HistogramPoint[] Curve(float[] counts, int channel, double width, double height, float peak)
        {
            if (counts == null || counts.Length != Bins * 2 * 3 || channel < -1 || channel > 2 || peak <= 0)
                return Array.Empty<HistogramPoint>();
            var points = new HistogramPoint[Bins * 2];
            for (int i = 0; i < points.Length; i++)
            {
                double count = channel < 0
                    ? (counts[i] + counts[Bins * 2 + i] + counts[Bins * 4 + i]) / 3.0
                    : counts[channel * Bins * 2 + i];
                points[i] = new HistogramPoint((i + 0.5) / points.Length * width,
                    height - Math.Max(0, Math.Min(1, count / peak)) * (height - 3));
            }
            return points;
        }
    }
}
