using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

// Standalone fixture for the production PartSetPullMath and FuelPullMath.
// It models Retooled's negative transfer route and records each real call.
internal sealed class PartResource
{
    internal int id, flowMode;
    internal object info = new object();
    internal double amount;
    internal Part part;
}

internal sealed class Part
{
    internal double resourceRequestRemainingThreshold = 1e-8;
    internal readonly List<long> Calls = new List<long>();
    internal bool Capture;

    internal double TransferResource(PartResource resource, double amount, Part requester, bool simulate)
    {
        if (!simulate && requester.Capture)
        {
            requester.Calls.Add(resource.id);
            requester.Calls.Add(BitConverter.DoubleToInt64Bits(amount));
        }
        if (resource.flowMode == 0 || resource.flowMode == 2 || amount == 0.0) return 0.0;
        amount = 0.0 - amount;
        if (amount >= resource.amount)
        {
            double moved = resource.amount;
            resource.amount = 0.0;
            return moved;
        }
        resource.amount -= amount;
        return amount;
    }
}

internal static class PartSet
{
    internal sealed class ResourcePrioritySet
    {
        internal readonly List<List<PartResource>> lists = new List<List<PartResource>>();
    }
}

internal static class TestRetooledFuelRouting
{
    private static double sink;

    // Priority/pull branch of stable PartSet.ProcessRequest, with the
    // original transfer order and threshold comparisons retained.
    private static double Original(Part requester, PartSet.ResourcePrioritySet resources, double demand, bool simulate)
    {
        double needed = demand;
        int i = resources.lists.Count;
        while (i-- > 0)
        {
            var group = resources.lists[i];
            double contents = 0.0, previous = needed, moved = 0.0;
            int j = group.Count;
            while (j-- > 0) contents += group[j].amount;
            if (contents == 0.0) continue;
            bool partial = contents > needed;
            if (partial)
            {
                double fraction = (0.0 - needed) / contents;
                j = group.Count;
                while (j-- > 0)
                {
                    var resource = group[j];
                    moved += resource.part.TransferResource(resource, fraction * resource.amount, requester, simulate);
                }
                needed -= moved;
            }
            bool check = true;
            if (!partial || needed == previous)
            {
                moved = 0.0;
                check = false;
                j = group.Count;
                while (j-- > 0)
                {
                    var resource = group[j];
                    moved += resource.part.TransferResource(resource, 0.0 - demand, requester, simulate);
                    double next = needed - moved;
                    if (next <= requester.resourceRequestRemainingThreshold) return demand - next;
                }
                needed -= moved;
            }
            if (check && needed <= requester.resourceRequestRemainingThreshold) return demand - needed;
        }
        return demand - needed;
    }

    private static PartSet.ResourcePrioritySet Fixture(Random random, int groups, int size)
    {
        var set = new PartSet.ResourcePrioritySet();
        int id = 0;
        for (int i = 0; i < groups; i++)
        {
            var group = new List<PartResource>();
            for (int j = 0; j < size; j++)
                group.Add(new PartResource { id = id++, part = new Part(), flowMode = random.Next(4),
                    amount = random.Next(5) == 0 ? 0.0 : random.NextDouble() * 5000 });
            set.lists.Add(group);
        }
        return set;
    }

    private static bool Same(double a, double b) { return BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b); }

    private static void Check(PartSet.ResourcePrioritySet set, double demand, bool simulate)
    {
        var requester = new Part { Capture = true };
        var entries = set.lists.ConvertAll(group => group.ToArray());
        var before = entries.ConvertAll(group => Array.ConvertAll(group, item => item.amount));
        double expected = Original(requester, set, demand, simulate);
        var after = entries.ConvertAll(group => Array.ConvertAll(group, item => item.amount));
        var calls = requester.Calls.ToArray();
        for (int i = 0; i < entries.Count; i++)
            for (int j = 0; j < entries[i].Length; j++) entries[i][j].amount = before[i][j];
        requester.Calls.Clear();
        double actual = PartSetPullMath.ProcessPriority(requester, set, demand, simulate, simulate);
        if (!Same(expected, actual) || calls.Length != requester.Calls.Count) throw new InvalidDataException("Fuel result or call count differs");
        for (int i = 0; i < calls.Length; i++) if (calls[i] != requester.Calls[i]) throw new InvalidDataException("Transfer arguments differ");
        for (int i = 0; i < entries.Count; i++)
            for (int j = 0; j < entries[i].Length; j++)
                if (!Same(entries[i][j].amount, after[i][j])) throw new InvalidDataException("Fuel balance differs");
    }

    private static double Measure(PartSet.ResourcePrioritySet set, bool candidate, bool simulate)
    {
        var requester = new Part();
        var entries = set.lists.ConvertAll(group => group.ToArray());
        var before = entries.ConvertAll(group => Array.ConvertAll(group, item => item.amount));
        double sum = 0;
        long elapsed = 0;
        for (int i = 0; i < 60; i++)
        {
            for (int j = 0; j < entries.Count; j++)
                for (int k = 0; k < entries[j].Length; k++) entries[j][k].amount = before[j][k];
            long start = Stopwatch.GetTimestamp();
            sum += candidate ? PartSetPullMath.ProcessPriority(requester, set, 14000 + i, simulate, simulate)
                : Original(requester, set, 14000 + i, simulate);
            elapsed += Stopwatch.GetTimestamp() - start;
        }
        sink = sum;
        return elapsed * 1e6 / Stopwatch.Frequency / 60;
    }

    private static int Main()
    {
        var random = new Random(35272);
        for (int i = 0; i < 100000; i++)
            Check(Fixture(random, random.Next(1, 12), random.Next(0, 24)), 0.001 + random.NextDouble() * 50000, i % 2 == 0);
        Console.WriteLine("FUEL_PASS 100000 exact real/simulated requests and real transfer-call traces");
        foreach (bool simulate in new[] { false, true })
        {
            var set = Fixture(random, 10, 40);
            Measure(set, false, simulate); Measure(set, true, simulate);
            var a = new double[50]; var b = new double[50];
            for (int i = 0; i < a.Length; i++)
            {
                if (i % 2 == 0) { a[i] = Measure(set, false, simulate); b[i] = Measure(set, true, simulate); }
                else { b[i] = Measure(set, true, simulate); a[i] = Measure(set, false, simulate); }
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2:F3},{3:F3}", simulate, i, a[i], b[i]));
            }
            Array.Sort(a); Array.Sort(b);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "simulated={0} median {1:F3}->{2:F3}us", simulate, (a[24] + a[25]) / 2, (b[24] + b[25]) / 2));
        }
        GC.KeepAlive(sink);
        return 0;
    }
}
