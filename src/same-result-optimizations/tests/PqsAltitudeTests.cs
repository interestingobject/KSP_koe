using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KoePqsAltitude;

static class PqsAltitudeTests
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

        foreach (string directory in new[] { "KSP_x64_Data/Managed", "GameData/000_Harmony" })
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
            Console.WriteLine("PQS altitude: " + checks + " IL checks passed; value equality is audited in game (KOE_PQS_ALTITUDE_AUDIT=1)");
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
        MethodInfo target = Bootstrap.Target();
        List<CodeInstruction> original = PatchProcessor.GetOriginalInstructions(target);
        Check(Bootstrap.Check(original) == null, "Stock PQSAltitude only samples the surface once and writes nothing");
        List<CodeInstruction> broken = PatchProcessor.GetOriginalInstructions(target);
        broken.Insert(broken.Count - 1, new CodeInstruction(OpCodes.Stsfld, AccessTools.Field(typeof(Bootstrap), "Computed")));
        Check(Bootstrap.Check(broken) != null, "A field write is refused");
        broken = PatchProcessor.GetOriginalInstructions(target);
        broken.Insert(0, new CodeInstruction(OpCodes.Ldsfld, AccessTools.Field(typeof(Bootstrap), "Computed")));
        Check(Bootstrap.Check(broken) != null, "An extra field read is refused");
        broken = PatchProcessor.GetOriginalInstructions(target);
        int height = broken.FindIndex(c => c.operand is MethodInfo && ((MethodInfo)c.operand).Name == "GetSurfaceHeight");
        broken.Insert(height, broken[height].Clone());
        Check(Bootstrap.Check(broken) != null, "A second surface sample is refused");
    }
}
