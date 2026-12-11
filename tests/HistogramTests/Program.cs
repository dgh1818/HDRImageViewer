using System;
using HDRImageViewerCS;

static class Program
{
    static void Main()
    {
        var counts = new float[HistogramGeometry.Bins * 2 * 3];
        int edge = HistogramGeometry.Bins - 1;
        // Deliberately different peaks on either side, with equal adjacent bins.
        counts[4] = 100;
        counts[edge] = 10;
        counts[edge + 1] = 10;
        counts[edge + 30] = 20;
        var curve = HistogramGeometry.Curve(counts, 0, 192, 103, 100);
        if (curve[edge].Y != curve[edge + 1].Y)
            throw new Exception("Equal counts on either side of reference white must have equal height.");
        if (!(curve[edge].X < 96 && curve[edge + 1].X > 96))
            throw new Exception("The two boundary bins must be drawn on opposite sides of the divider.");
        if (Math.Abs(curve[edge].Y - 93) > 1e-6)
            throw new Exception("The chart must use one shared peak rather than rescaling the HDR side.");
        Console.WriteLine("PASS: shared scale and continuous bin-centre geometry at reference white");
    }
}
