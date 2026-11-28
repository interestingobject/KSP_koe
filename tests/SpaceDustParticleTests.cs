using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using KoeSpaceDustParticles;

static class SpaceDustParticleTests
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

        foreach (string directory in new[] { "KSP_x64_Data/Managed", "GameData/000_Harmony", "GameData/SpaceDust/Plugins" })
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
            Console.WriteLine("SpaceDust particles: " + checks + " checks passed");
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
        string path = Path.Combine(game, "GameData/SpaceDust/Plugins/SpaceDust.dll");
        Check(Hash(path) == Bootstrap.ReviewedHash, "Reviewed SpaceDust build is installed");
        Assembly assembly = Assembly.Load(File.ReadAllBytes(path));
        Type field = assembly.GetType("SpaceDust.ParticleField", true);
        MethodInfo target = Bootstrap.Prepare(field);
        List<CodeInstruction> original = PatchProcessor.GetOriginalInstructions(target);
        List<CodeInstruction> rewritten = Bootstrap.Rewrite(PatchProcessor.GetOriginalInstructions(target)).ToList();
        Check(rewritten.Count == original.Count, "Rewrite keeps every instruction");
        int differences = 0;
        for (int i = 0; i < original.Count; i++)
        {
            if (original[i].opcode != rewritten[i].opcode)
                differences++;
        }

        Check(differences == 1, "Only the list construction changes");
        Check(rewritten.Count(c => c.operand as MethodInfo == AccessTools.Method(typeof(Bootstrap), "Rent")) == 1, "The list comes from Rent");
        List<ParticleSystem.Particle> first = Bootstrap.Rent();
        first.Add(new ParticleSystem.Particle());
        List<ParticleSystem.Particle> second = Bootstrap.Rent();
        Check(ReferenceEquals(first, second) && second.Count == 0, "Rent returns the same list, emptied");
    }
}
