using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using System.Globalization;
using KoeCryoTanksStatus;

static class CryoTanksStatusTests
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

        foreach (string directory in new[] { "KSP_x64_Data/Managed", "GameData/000_Harmony", "GameData/CryoTanks/Plugins" })
        {
            string path = Path.Combine(game, Path.Combine(directory, name + ".dll"));
            if (File.Exists(path))
                return Assembly.Load(File.ReadAllBytes(path));
        }

        return null;
    }

    static string Hash(string path)
    {
        using (var sha = System.Security.Cryptography.SHA256.Create())
        using (var stream = File.OpenRead(path))
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    static int Main(string[] args)
    {
        game = args[0];
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        try
        {
            Run();
            Console.WriteLine("CryoTanks status: " + checks + " checks passed; localized texts are checked in game");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    static void Run()
    {
        string path = Path.Combine(game, "GameData/CryoTanks/Plugins/SimpleBoiloff.dll");
        Check(Hash(path) == Bootstrap.ReviewedHash, "Reviewed SimpleBoiloff build is installed");
        Assembly assembly = Assembly.Load(File.ReadAllBytes(path));
        Type utilities = assembly.GetType("SimpleBoiloff.BoiloffUtils", true);
        Type tank = assembly.GetType("SimpleBoiloff.ModuleCryoTank", true);
        Bootstrap.CheckFormatRate(PatchProcessor.GetOriginalInstructions(AccessTools.DeclaredMethod(utilities, "FormatRate", new[] { typeof(double) })));
        MethodInfo consume = AccessTools.DeclaredMethod(tank, "ConsumeCharge");
        List<CodeInstruction> original = PatchProcessor.GetOriginalInstructions(consume);
        Bootstrap.CheckConsumeCharge(original);
        List<CodeInstruction> rewritten = Bootstrap.Rewrite(PatchProcessor.GetOriginalInstructions(consume)).ToList();
        Check(rewritten.Count == original.Count, "Rewrite keeps every instruction");
        Check(rewritten.Count(c => c.operand as MethodInfo == AccessTools.Method(typeof(Bootstrap), "NumberText")) == 1, "One number text is routed through the cache");
        Check(rewritten.Count(c => c.operand as MethodInfo == AccessTools.Method(typeof(Bootstrap), "Format")) == 1, "One localized format is routed through the cache");
        Check(rewritten.Count(c => Bootstrap.IsNumberText(c.operand as MethodInfo) || Bootstrap.IsFormat(c.operand as MethodInfo)) == 0, "No original call remains");
        Bootstrap.CurrentLanguage = () => "en-us";
        var random = new Random(77);
        foreach (string name in new[] { "en-US", "de-DE", "fr-FR", "ja-JP" })
        {
            Thread(name);
            for (int i = 0; i < 20000; i++)
            {
                double value = (random.NextDouble() - 0.5) * Math.Pow(10, random.Next(-6, 9));
                if (i % 997 == 0)
                    value = Math.Round(value, 2) + 0.005;
                double copy = value;
                Check(Bootstrap.NumberText(ref copy, "F2") == value.ToString("F2"), "Cached number text equals double.ToString(F2) in " + name);
                Check(Bootstrap.NumberText(ref copy, "F2") == value.ToString("F2"), "Repeated number text equals double.ToString(F2) in " + name);
            }
        }
    }

    static void Thread(string name)
    {
        System.Threading.Thread.CurrentThread.CurrentCulture = new CultureInfo(name);
    }
}
