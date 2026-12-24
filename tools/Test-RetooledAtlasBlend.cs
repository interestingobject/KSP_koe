using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using UnityEngine;
using Random = System.Random;

internal static class TestRetooledAtlasBlend
{
    private struct Sample
    {
        internal Color32 A, B, C, D;
        internal int X, Y;
        internal double U, V;
    }

    private static double sink;

    // Reviewed Retooled CBTextureAtlasSO.GetPixelCBTextureAtlasPoint loop.
    private static CBTextureAtlasSO.CBTextureAtlasPoint Original(Sample s)
    {
        var positions = new[] { new Vector2(s.X, s.Y), new Vector2(s.X + 1, s.Y),
            new Vector2(s.X, s.Y + 1), new Vector2(s.X + 1, s.Y + 1) };
        var colors = new[] { s.A, s.B, s.C, s.D };
        var result = new CBTextureAtlasSO.CBTextureAtlasPoint();
        for (int i = 0; i < colors.Length; i++)
        {
            colors[i].r = unchecked((byte)(Mathf.RoundToInt(colors[i].r / 10f) * 10));
            if (!result.TextureAtlasIndices.Contains(colors[i].r)) result.TextureAtlasIndices.Add(colors[i].r);
            colors[i].b = unchecked((byte)(Mathf.RoundToInt(colors[i].b / 10f) * 10));
            if (!result.TextureAtlasIndices.Contains(colors[i].b)) result.TextureAtlasIndices.Add(colors[i].b);
        }
        float total = 0f;
        foreach (int index in result.TextureAtlasIndices)
        {
            float weight = 0f;
            for (int i = 0; i < colors.Length; i++)
            {
                float x = 1f - Mathf.Abs((float)s.U - positions[i].x);
                float y = 1f - Mathf.Abs((float)s.V - positions[i].y);
                if (index == colors[i].r) weight += colors[i].g * x * y;
                if (index == colors[i].b) weight += (255f - colors[i].g) * x * y;
            }
            result.TextureAtlasStrengths.Add(weight);
            total += weight;
        }
        for (int i = 0; i < result.TextureAtlasStrengths.Count; i++) result.TextureAtlasStrengths[i] /= total;
        return result;
    }

    private static CBTextureAtlasSO.CBTextureAtlasPoint Candidate(Sample s)
    {
        return AtlasBlend.Blend(s.A, s.B, s.C, s.D, s.X, s.X + 1, s.Y, s.Y + 1, s.U, s.V);
    }

    private static Color32 Color(Random random, bool terrain)
    {
        return new Color32((byte)(terrain ? random.Next(26) * 10 : random.Next(256)),
            (byte)random.Next(256), (byte)(terrain ? random.Next(26) * 10 : random.Next(256)), 255);
    }

    private static void Check(Sample sample)
    {
        var old = Original(sample);
        var next = Candidate(sample);
        if (old.TextureAtlasIndices.Count != next.TextureAtlasIndices.Count)
            throw new InvalidDataException("Atlas material count differs");
        for (int i = 0; i < old.TextureAtlasIndices.Count; i++)
            if (old.TextureAtlasIndices[i] != next.TextureAtlasIndices[i] ||
                BitConverter.ToInt32(BitConverter.GetBytes(old.TextureAtlasStrengths[i]), 0) !=
                BitConverter.ToInt32(BitConverter.GetBytes(next.TextureAtlasStrengths[i]), 0))
                throw new InvalidDataException("Atlas material or weight differs");
    }

    private static double Measure(Sample[] samples, bool candidate)
    {
        var start = Stopwatch.GetTimestamp();
        double sum = 0;
        foreach (var sample in samples)
        {
            var result = candidate ? Candidate(sample) : Original(sample);
            sum += result.TextureAtlasStrengths[0];
        }
        sink = sum;
        return (Stopwatch.GetTimestamp() - start) * 1000000d / Stopwatch.Frequency;
    }

    private static int Main(string[] args)
    {
        for (int i = 0; i < 256; i++)
            if (AtlasBlend.Quantize((byte)i) != unchecked((byte)(Mathf.RoundToInt(i / 10f) * 10)))
                throw new InvalidDataException("Atlas quantization differs");
        var random = new Random(831095);
        var samples = new Sample[4096];
        for (int i = 0; i < 100000; i++)
        {
            bool terrain = i % 2 == 0;
            var sample = new Sample { A = Color(random, terrain), B = Color(random, terrain),
                C = Color(random, terrain), D = Color(random, terrain), X = random.Next(4096), Y = random.Next(2048) };
            sample.U = sample.X + (i % 7 == 0 ? 0d : i % 11 == 0 ? 1d : random.NextDouble());
            sample.V = sample.Y + (i % 13 == 0 ? 0d : i % 17 == 0 ? 1d : random.NextDouble());
            Check(sample);
            if (i < samples.Length) samples[i] = sample;
        }
        Console.WriteLine("ATLAS_PASS 256 quantizations and 100000 bit-identical material blends");
        Measure(samples, false); Measure(samples, true);
        var original = new double[50]; var faster = new double[50];
        for (int i = 0; i < original.Length; i++)
        {
            if (i % 2 == 0) { original[i] = Measure(samples, false); faster[i] = Measure(samples, true); }
            else { faster[i] = Measure(samples, true); original[i] = Measure(samples, false); }
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "pair,{0},{1:F3},{2:F3}", i, original[i], faster[i]));
        }
        Array.Sort(original); Array.Sort(faster);
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "median {0:F3} -> {1:F3} us", (original[24] + original[25]) / 2, (faster[24] + faster[25]) / 2));
        GC.KeepAlive(sink);
        return 0;
    }
}
