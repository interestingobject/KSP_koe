using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KoePersistentThrustQueries;

static class PersistentThrustQueryTests
{
    static string game;
    static int checks;

    static void Check(bool value, string message)
    {
        checks++;
        if (!value)
            throw new Exception(message);
    }

    static Assembly Resolve(object sender, ResolveEventArgs args)
    {
        string name = new AssemblyName(args.Name).Name;
        foreach (Assembly loaded in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (loaded.GetName().Name == name)
                return loaded;
        }

        foreach (string directory in new[] { "KSP_x64_Data/Managed", "GameData/000_Harmony", "GameData/PersistentThrust/Plugin", "GameData/KerbalOverEngineering/Plugins" })
        {
            string path = Path.Combine(game, Path.Combine(directory, name + ".dll"));
            if (File.Exists(path))
                return Assembly.Load(File.ReadAllBytes(path));
        }

        return null;
    }

    static int Main(string[] args)
    {
        game = args[0];
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        try
        {
            Run();
            Console.WriteLine("PersistentThrust queries: " + checks + " checks passed");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    static bool SameFloat(float left, float right)
    {
        return BitConverter.ToInt32(BitConverter.GetBytes(left), 0) == BitConverter.ToInt32(BitConverter.GetBytes(right), 0);
    }

    static bool SameDouble(double left, double right)
    {
        return BitConverter.DoubleToInt64Bits(left) == BitConverter.DoubleToInt64Bits(right);
    }

    static string Outcome(Func<object> call)
    {
        try
        {
            object value = call();
            if (value is float)
                return "float:" + BitConverter.ToInt32(BitConverter.GetBytes((float)value), 0);
            if (value is double)
                return "double:" + BitConverter.DoubleToInt64Bits((double)value);
            return "value:" + (value == null ? "null" : value.ToString());
        }
        catch (Exception error)
        {
            return "throw:" + error.GetType().FullName;
        }
    }

    static void Run()
    {
        string path = Path.Combine(game, "GameData/PersistentThrust/Plugin/PersistentThrust.dll");
        Check(Bootstrap.IsReviewedHash(Hash(path)), "Reviewed PersistentThrust build is installed");
        Assembly assembly = Assembly.Load(File.ReadAllBytes(path));
        Type engine = assembly.GetType("PersistentThrust.PersistentEngine", true);
        Type utilities = assembly.GetType("PersistentThrust.Utils", true);
        Bootstrap.FormatMethod(utilities);
        List<MethodInfo> targets = Bootstrap.Targets(engine);
        int sites = 0;
        foreach (MethodInfo target in targets)
        {
            List<CodeInstruction> original = PatchProcessor.GetOriginalInstructions(target);
            int before = Bootstrap.CountSites(original);
            sites += before;
            List<CodeInstruction> rewritten = Bootstrap.Rewrite(PatchProcessor.GetOriginalInstructions(target)).ToList();
            Check(rewritten.Count == original.Count, "Rewrite keeps the instruction count: " + target.Name);
            Check(Bootstrap.CountSites(rewritten) == 0, "Every UniLinq call site is replaced: " + target.Name);
            for (int i = 0; i < original.Count; i++)
                Check(original[i].labels.Count == rewritten[i].labels.Count, "Branch targets are unchanged: " + target.Name);
        }

        Check(sites > 0, "PersistentEngine has UniLinq call sites");
        Console.WriteLine("Installed PersistentThrust: " + sites + " call sites in " + targets.Count + " methods");

        var random = new Random(1234);
        Func<float, float> identity = x => x;
        Func<float, double> widen = x => (double)x * 1.000001;
        Func<float, bool> positive = x => x > 0f;
        for (int round = 0; round < 2000; round++)
        {
            int length = random.Next(0, 24);
            var values = new float[length];
            for (int i = 0; i < length; i++)
            {
                double magnitude = Math.Pow(10, random.Next(-8, 9));
                values[i] = (float)((random.NextDouble() * 2 - 1) * magnitude);
                if (random.Next(50) == 0)
                    values[i] = float.NaN;
                if (random.Next(50) == 0)
                    values[i] = random.Next(2) == 0 ? float.PositiveInfinity : float.NegativeInfinity;
            }

            var list = new List<float>(values);
            var queue = new Queue<float>(values);
            foreach (IEnumerable<float> source in new IEnumerable<float>[] { values, list, queue, values.Select(x => x) })
            {
                IEnumerable<float> s = source;
                Check(Outcome(() => Queries.SumF(s, identity)) == Outcome(() => UniLinq.Enumerable.Sum(s, identity)), "Sum float");
                Check(Outcome(() => Queries.SumD(s, widen)) == Outcome(() => UniLinq.Enumerable.Sum(s, widen)), "Sum double");
                Check(Outcome(() => Queries.AverageSelectF(s, identity)) == Outcome(() => UniLinq.Enumerable.Average(s, identity)), "Average selector");
                Check(Outcome(() => Queries.MaxF(s)) == Outcome(() => UniLinq.Enumerable.Max(s)), "Max");
                Check(Outcome(() => Queries.AverageF(s)) == Outcome(() => UniLinq.Enumerable.Average(s)), "Average");
                Check(Outcome(() => Queries.CountN(s)) == Outcome(() => UniLinq.Enumerable.Count(s)), "Count");
                Check(Outcome(() => Queries.AnyWhere(s, positive)) == Outcome(() => UniLinq.Enumerable.Any(s, positive)), "Any predicate");
                Check(Outcome(() => Queries.Any(s)) == Outcome(() => UniLinq.Enumerable.Any(s)), "Any");
                Check(Outcome(() => Queries.FirstWhere(s, positive)) == Outcome(() => UniLinq.Enumerable.FirstOrDefault(s, positive)), "FirstOrDefault predicate");
                Check(Outcome(() => Queries.First(s)) == Outcome(() => UniLinq.Enumerable.FirstOrDefault(s)), "FirstOrDefault");
            }

            var groups = new List<List<float>>();
            int groupCount = random.Next(0, 6);
            for (int g = 0; g < groupCount; g++)
                groups.Add(values.Take(random.Next(0, length + 1)).ToList());
            Func<List<float>, IEnumerable<float>> inner = x => x;
            Check(Outcome(() => Queries.SelectManyAny(groups, inner)) == Outcome(() => UniLinq.Enumerable.Any(UniLinq.Enumerable.SelectMany(groups, inner))), "SelectMany Any");
            Check(Outcome(() => Queries.SelectManyFirst(groups, inner)) == Outcome(() => UniLinq.Enumerable.FirstOrDefault(UniLinq.Enumerable.SelectMany(groups, inner))), "SelectMany FirstOrDefault");
        }

        Func<float, float> missingSelector = null;
        Func<float, bool> missingPredicate = null;
        float[] none = null;
        Check(Outcome(() => Queries.SumF(none, identity)) == Outcome(() => UniLinq.Enumerable.Sum(none, identity)), "Null source keeps the UniLinq exception");
        Check(Outcome(() => Queries.SumF(new float[1], missingSelector)) == Outcome(() => UniLinq.Enumerable.Sum(new float[1], missingSelector)), "Null selector keeps the UniLinq exception");
        Check(Outcome(() => Queries.AnyWhere(new float[1], missingPredicate)) == Outcome(() => UniLinq.Enumerable.Any(new float[1], missingPredicate)), "Null predicate keeps the UniLinq exception");
        var withNull = new List<List<float>> { new List<float>(), null };
        Func<List<float>, IEnumerable<float>> passThrough = x => x;
        Check(Outcome(() => Queries.SelectManyAny(withNull, passThrough)) == Outcome(() => UniLinq.Enumerable.Any(UniLinq.Enumerable.SelectMany(withNull, passThrough))), "Null inner sequence keeps the exception type");
    }

    static string Hash(string path)
    {
        using (var sha = System.Security.Cryptography.SHA256.Create())
        using (var stream = File.OpenRead(path))
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }
}
