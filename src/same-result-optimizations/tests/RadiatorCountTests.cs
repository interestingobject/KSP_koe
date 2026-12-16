using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KoeRadiatorCount;

static class RadiatorCountTests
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

    static int Main(string[] args)
    {
        game = args[0];
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        try
        {
            Run();
            Console.WriteLine("Radiator count: " + checks + " IL checks passed; counting equality is audited in game (KOE_RADIATOR_COUNT_AUDIT=1)");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    static bool Calls(CodeInstruction instruction, string type, string name)
    {
        var method = instruction.operand as MethodInfo;
        return method != null && method.DeclaringType != null && method.DeclaringType.Name == type && method.Name == name;
    }

    static void Run()
    {
        MethodInfo target = AccessTools.DeclaredMethod(typeof(ModuleActiveRadiator), "FixedUpdate", Type.EmptyTypes);
        Bootstrap.Prepare(target);
        List<CodeInstruction> original = PatchProcessor.GetOriginalInstructions(target);
        int start, end;
        Check(Bootstrap.Locate(original, out start, out end) == null, "Stock counting loop is located");
        Check(start > 0 && end > start, "Loop bounds are ordered");
        Check(original.Skip(start).Take(end - start).Count(c => Calls(c, "Part", "isRadiator")) == 1, "Loop holds the only isRadiator call");
        int isRadiatorCalls = original.Count(c => Calls(c, "Part", "isRadiator"));
        List<Label> startLabels = new List<Label>(original[start].labels);

        List<CodeInstruction> rewritten = Bootstrap.Rewrite(PatchProcessor.GetOriginalInstructions(target)).ToList();
        Check(rewritten.Count == original.Count - (end - start) + 3, "Loop is replaced by three instructions");
        Check(rewritten.Count(c => Calls(c, "Part", "isRadiator")) == isRadiatorCalls - 1, "Only the counting loop's isRadiator call is removed");
        Check(rewritten.Count(c => Calls(c, "Bootstrap", "Count")) == 1, "Rewritten method calls Count once");
        Check(rewritten[start].opcode == OpCodes.Ldarg_0 && rewritten[start + 2].opcode == OpCodes.Stloc_2, "Count result goes to the stock local");
        Check(rewritten[start].labels.Count == startLabels.Count, "Branches into the loop start still land on its replacement");
        Check(rewritten[start + 3].opcode == OpCodes.Ldloc_2 && rewritten[start + 4].opcode == OpCodes.Ldc_I4_0, "Code after the loop is unchanged");
        for (int i = end; i < original.Count; i++)
            Check(original[i].opcode == rewritten[i - (end - start) + 3].opcode, "Instruction after the loop unchanged at " + i);
        for (int i = 0; i < start; i++)
            Check(original[i].opcode == rewritten[i].opcode, "Instruction before the loop unchanged at " + i);

        List<CodeInstruction> broken = PatchProcessor.GetOriginalInstructions(target);
        broken.Insert(start + 4, new CodeInstruction(OpCodes.Stsfld, AccessTools.Field(typeof(Bootstrap), "Counted")));
        Check(Bootstrap.Locate(broken, out start, out end) != null, "A field write inside the loop is refused");
        broken = PatchProcessor.GetOriginalInstructions(target);
        Bootstrap.Locate(broken, out start, out end);
        var inside = new Label();
        broken[start + 4].labels.Add(inside);
        broken.Insert(0, new CodeInstruction(OpCodes.Br, inside));
        Check(Bootstrap.Locate(broken, out start, out end) != null, "A branch into the loop is refused");
    }
}
