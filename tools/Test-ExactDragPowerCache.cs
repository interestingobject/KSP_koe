using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Soe.Menu;

internal static class TestExactDragPowerCache
{
    private static readonly double[] Exponents = { 1.0, (double)1.01f, (double)1.25f, (double)1.76f, (double)2.5f, (double)3f };
    private static double sink;

    private static void Check(double a, double b)
    {
        double expected = Math.Pow(a, b);
        for (int i = 0; i < 2; i++)
            if (BitConverter.DoubleToInt64Bits(expected) != BitConverter.DoubleToInt64Bits(ExactDragPowerCache.Evaluate(a, b)))
                throw new InvalidDataException("Math.Pow bit mismatch");
    }

    private static void Validate()
    {
        var special = new[] { 0.0, -0.0, double.Epsilon, -double.Epsilon, .001, 1.0, -1.0, 2.0, double.MaxValue, double.MinValue,
            double.NaN, BitConverter.Int64BitsToDouble(unchecked((long)0x7ff8123412341234)), double.PositiveInfinity, double.NegativeInfinity };
        foreach (var a in special) foreach (var b in special) Check(a,b);
        var random = new Random(42739); var bytes = new byte[8];
        for (int i = 0; i < 100000; i++)
        {
            random.NextBytes(bytes);
            double exponent = i % 3 == 0 ? 1.0 : i % 3 == 1 ? Exponents[i % Exponents.Length] : random.NextDouble() * 16 - 8;
            Check(BitConverter.ToDouble(bytes, 0), exponent);
        }
        Exception failure = null;
        var worker = new Thread(() => { try { if (ExactDragPowerCache.HasCache) throw new Exception("Shared cache"); Check(.6,1.2); ExactDragPowerCache.ReleaseThread(); } catch(Exception error) { failure=error; } });
        worker.Start(); worker.Join(); if (failure != null) throw failure;
        ExactDragPowerCache.ReleaseThread(); if (ExactDragPowerCache.HasCache) throw new Exception("Cache retained at scene boundary");
        Console.WriteLine("DRAG_POWER_PASS 100000 raw double inputs, special floating-point values, repeated hits, thread locality, scene cleanup");
    }

    private static double Measure(double[] weights, bool cache)
    {
        double sum = 0;
        long start = Stopwatch.GetTimestamp();
        for (int tick = 0; tick < 12; tick++)
        {
            double exponent = Exponents[tick % Exponents.Length];
            if (cache) foreach (var weight in weights) sum += ExactDragPowerCache.Evaluate(weight, exponent);
            else foreach (var weight in weights) sum += Math.Pow(weight, exponent);
        }
        sink = sum;
        return (Stopwatch.GetTimestamp() - start) * 1000000.0 / Stopwatch.Frequency / 12;
    }

    private static double Median(List<double> values) { values.Sort(); return (values[24] + values[25]) / 2; }

    private static int Main()
    {
        Validate();
        string folder = Environment.GetEnvironmentVariable("KOE_OVERNIGHT_FIXTURES");
        if (string.IsNullOrEmpty(folder)) return 0;
        var fixtures = new Dictionary<string,double[]>();
        foreach (var name in new[]{"01KOE.craft", "01KOE-2.craft"})
            fixtures.Add(name,File.ReadAllText(Path.Combine(folder,name+".weights.json")).Trim().TrimStart('[').TrimEnd(']').Split(',').Select(x=>(double)float.Parse(x,CultureInfo.InvariantCulture)).ToArray());
        var random = new Random(1917);
        fixtures.Add("unique",Enumerable.Range(0,4418).Select(i=>(double)(float)(.01+.98*random.NextDouble())).ToArray());
        using (var writer = File.CreateText(Path.Combine(folder,"drag-power-production-pairs.csv")))
        {
            writer.WriteLine("fixture,pair,original_us,candidate_us");
            foreach (var fixture in fixtures)
            {
                ExactDragPowerCache.ReleaseThread(); Measure(fixture.Value,false); Measure(fixture.Value,true);
                var old = new List<double>(); var candidate = new List<double>();
                for(int i=0;i<50;i++)
                {
                    double a,b;
                    if(i%2==0){a=Measure(fixture.Value,false);b=Measure(fixture.Value,true);}
                    else {b=Measure(fixture.Value,true);a=Measure(fixture.Value,false);}
                    old.Add(a);candidate.Add(b);
                    writer.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2:F3},{3:F3}",fixture.Key,i,a,b));
                }
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0} {1:F2}->{2:F2}us, {3:F2}x",fixture.Key,Median(old),Median(candidate),Median(old)/Median(candidate)));
            }
        }
        GC.KeepAlive(sink);
        return 0;
    }
}
