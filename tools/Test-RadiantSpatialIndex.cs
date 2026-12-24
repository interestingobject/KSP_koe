using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Soe.Menu;

internal static class RadiantSpatialIndexTest
{
    private sealed class Fixture
    {
        internal RadiantSpatialIndex.Projection[] Parts;
        internal bool Body;
        internal double[] Expected, Reference;
        internal int[] Visible;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    private static double Coverage(RadiantSpatialIndex.Projection target, RadiantSpatialIndex.Projection source, bool body)
    {
        double left = (double)(-source.X) + target.Left, right = (double)(-source.X) + target.Right;
        double negX = 0.0 - (double)source.ExtentX;
#if KOE_RETOOLED_STABLE_FAR
        double bottom = (double)(-source.Y) + target.Bottom, top = (double)(-source.Y) + target.Top;
        double negY = 0.0 - (double)source.ExtentY;
        double area = (right - left) * (top - bottom);
        if (right < negX || left > source.ExtentX || top < negY || bottom > source.ExtentY || area == 0.0) return 0.0;
        double x = Math.Max(0.0, Math.Min(source.ExtentX, right) - Math.Max(negX, left));
        double y = Math.Max(0.0, Math.Min(source.ExtentY, top) - Math.Max(negY, bottom));
        return x * y / area;
#else
        if ((!(right >= negX) || !(left <= (double)source.ExtentX)) && (!body || right < negX || left > (double)source.ExtentX)) return 0.0;
        double bottom = (double)(-source.Y) + target.Bottom, top = (double)(-source.Y) + target.Top;
        double negY = 0.0 - (double)source.ExtentY;
        if ((!(top >= negY) || !(bottom <= (double)source.ExtentY)) && (!body || top < negY || bottom > (double)source.ExtentY)) return 0.0;
        double area = (right - left) * (top - bottom);
        if (area == 0.0) return 0.0;
        double x = Math.Min(source.ExtentX, right) - Math.Max(body && source.ExtentX == 0f ? 0.0 : negX, left);
        double y = Math.Min(source.ExtentY, top) - Math.Max(body && source.ExtentY == 0f ? 0.0 : negY, bottom);
        if (x < 0) x = 0;
        if (y < 0) y = 0;
        return x * y / area;
#endif
    }

    private static void Original(Fixture fixture)
    {
        int visible = 0;
        for (int i = 0; i < fixture.Parts.Length; i++)
        {
            double area = 1.0;
            for (int j = 0; j < visible; j++)
            {
                double value = Coverage(fixture.Parts[i], fixture.Parts[fixture.Visible[j]], fixture.Body);
                if (!double.IsNaN(value)) area -= value;
#if KOE_RETOOLED_STABLE_FAR
                if (!(area > .001)) { area = 0.0; break; }
#else
                if (area < .001) { area = 0.0; break; }
#endif
            }
            fixture.Reference[i] = area;
            if (!(area <= 0.0)) fixture.Visible[visible++] = i;
        }
    }

    private static void Candidate(RadiantSpatialIndex graph, Fixture fixture)
    {
        graph.Resize(fixture.Parts.Length);
        for (int i = 0; i < fixture.Parts.Length; i++) graph.Set(i, fixture.Parts[i]);
        Require(graph.Evaluate(fixture.Body), "Valid geometry rejected");
    }

    private static void Exact(double left, double right, string message)
    {
        Require(BitConverter.DoubleToInt64Bits(left) == BitConverter.DoubleToInt64Bits(right), message);
    }

    private static Fixture Read(string path)
    {
        using (var reader = new BinaryReader(File.OpenRead(path)))
        {
            int count = reader.ReadInt32();
            var fixture = new Fixture { Body = reader.ReadBoolean(), Parts = new RadiantSpatialIndex.Projection[count],
                Expected = new double[count], Reference = new double[count], Visible = new int[count] };
            reader.ReadDouble();
            for (int i = count - 1; i >= 0; i--)
                fixture.Parts[i] = new RadiantSpatialIndex.Projection
                {
                    Left = reader.ReadSingle(), Bottom = reader.ReadSingle(), Right = reader.ReadSingle(), Top = reader.ReadSingle(),
                    X = reader.ReadSingle(), Y = reader.ReadSingle(), ExtentX = reader.ReadSingle(), ExtentY = reader.ReadSingle()
                };
            for (int i = count - 1; i >= 0; i--) fixture.Expected[i] = reader.ReadDouble();
            Require(reader.BaseStream.Position == reader.BaseStream.Length, "Unexpected trailing input");
            return fixture;
        }
    }

    private static void EdgeCases(RadiantSpatialIndex graph)
    {
        var random = new System.Random(397812);
        var largeSizes = new[] { 353, 961, 2000, 961 };
        for (int iteration = 0; iteration < 600 + largeSizes.Length; iteration++)
        {
            int count = iteration < 600 ? 1 + random.Next(200) : largeSizes[iteration - 600];
            var fixture = new Fixture { Parts = new RadiantSpatialIndex.Projection[count], Reference = new double[count], Visible = new int[count], Body = (iteration & 1) != 0 };
            float scale = (float)Math.Pow(10, random.Next(-20, 21));
            for (int i = 0; i < count; i++)
            {
                float x = random.Next(-32, 33) * scale, y = random.Next(-32, 33) * scale;
                float w = random.Next(0, 9) * scale, h = random.Next(0, 9) * scale;
                float left = x - w, right = x + w, bottom = y - h, top = y + h;
                float ex = (right - left) * .5f, ey = (top - bottom) * .5f;
                fixture.Parts[i] = new RadiantSpatialIndex.Projection { Left = left, Right = right, Bottom = bottom, Top = top,
                    X = left + ex, Y = bottom + ey, ExtentX = ex, ExtentY = ey };
            }
            Original(fixture); Candidate(graph, fixture);
            for (int i = 0; i < count; i++) Exact(graph.Result(i), fixture.Reference[i], "Synthetic edge mismatch");
        }
        graph.Resize(1);
        graph.Set(0, new RadiantSpatialIndex.Projection { Left = float.NaN });
        Require(!graph.Evaluate(false), "Non-finite projection accepted");
        graph.Set(0, new RadiantSpatialIndex.Projection { Left = 0, Right = 1, ExtentX = -1 });
        Require(!graph.Evaluate(true), "Negative extent accepted");
        Console.WriteLine("RADIANT_EDGES_PASS 604 resized random fixtures, up to 2000 parts, zero widths, both directions and invalid input fallback");
    }

    private static double Measure(Action action)
    {
        long start = Stopwatch.GetTimestamp();
        action();
        return (Stopwatch.GetTimestamp() - start) * 1000000.0 / Stopwatch.Frequency;
    }

    private static double Median(List<double> values)
    {
        values.Sort(); return (values[24] + values[25]) / 2;
    }

    private static int Main(string[] args)
    {
        string directory = Environment.GetEnvironmentVariable("KOE_RADIANT_FIXTURES");
        Require(!string.IsNullOrEmpty(directory), "KOE_RADIANT_FIXTURES is missing");
        var inputs = Directory.GetFiles(directory, "radiant-*.bin").OrderBy(x => x).Select(Read).ToArray();
        Require(inputs.Length > 0, "No recorded inputs");
        var graph = new RadiantSpatialIndex();
        EdgeCases(graph);
        foreach (var fixture in inputs)
        {
            Original(fixture); Candidate(graph, fixture);
            for (int i = 0; i < fixture.Parts.Length; i++)
            {
                Exact(fixture.Reference[i], fixture.Expected[i], "Recorded reference differs from KSP");
                Exact(graph.Result(i), fixture.Expected[i], "Recorded graph differs from KSP");
            }
        }
        Console.WriteLine("RADIANT_RECORDED_PASS samples=" + inputs.Length + " projections=" + inputs.Sum(x => x.Parts.Length));
        Action original = () => { foreach (var input in inputs) Original(input); };
        Action candidate = () => { foreach (var input in inputs) Candidate(graph, input); };
        for (int i = 0; i < 3; i++) { original(); candidate(); }
        var before = new List<double>(); var after = new List<double>();
        using (var writer = File.CreateText(Path.Combine(directory, "radiant-production-pairs.csv")))
        {
            writer.WriteLine("pair,old_us_per_snapshot,new_us_per_snapshot");
            for (int pair = 0; pair < 50; pair++)
            {
                double a, b;
                if (pair % 2 == 0) { a = Measure(original); b = Measure(candidate); }
                else { b = Measure(candidate); a = Measure(original); }
                a /= inputs.Length; b /= inputs.Length;
                before.Add(a); after.Add(b);
                writer.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0},{1:F3},{2:F3}", pair, a, b));
            }
        }
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "RADIANT_MEDIAN_US {0:F2} -> {1:F2} x{2:F2}", Median(before), Median(after), Median(before) / Median(after)));
        return 0;
    }
}
