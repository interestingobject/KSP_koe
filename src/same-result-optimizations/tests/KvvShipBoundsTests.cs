using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KoeKvvShipBounds;

static class KvvShipBoundsTests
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

        foreach (string directory in new[] { "KSP_x64_Data/Managed", "GameData/000_Harmony", "GameData/KronalVesselViewer/Plugins" })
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
            Console.WriteLine("KVV ship bounds: " + checks + " checks passed");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    sealed class FakeShip : IShipconstruct
    {
        readonly List<Part> parts;
        public FakeShip(List<Part> parts)
        {
            this.parts = parts;
        }

        public List<Part> Parts
        {
            get
            {
                return parts;
            }
        }

        public string shipName { get { return ""; } set { } }
        public string shipDescription { get { return ""; } set { } }
        public uint persistentId { get { return 0; } set { } }
        public EditorFacility shipFacility { get { return EditorFacility.VAB; } set { } }
        public bool shipPartsUnlocked { get { return true; } set { } }
        public UnityEngine.Vector3 shipSize { get { return UnityEngine.Vector3.zero; } set { } }
        public string missionFlag { get { return ""; } set { } }
    }

    static void Run()
    {
        string path = Path.Combine(game, "GameData/KronalVesselViewer/Plugins/KronalUtils.dll");
        Check(Hash(path) == Bootstrap.ReviewedHash, "Reviewed KronalUtils build is installed");
        Assembly assembly = Assembly.Load(File.ReadAllBytes(path));
        Type type = assembly.GetType("KronalUtils.KVrVesselShot", true);
        MethodInfo target = Bootstrap.Prepare(type);
        Check(target.Name == "UpdateShipBounds", "UpdateShipBounds is the patch target");
        MethodInfo calc = AccessTools.DeclaredMethod(type, "CalcShipBounds");
        FieldInfo bounds = AccessTools.Field(type, "shipBounds");
        List<CodeInstruction> update = PatchProcessor.GetOriginalInstructions(target);
        int calcAt = update.FindIndex(c => c.operand as MethodInfo == calc);
        Check(calcAt > 0 && update[calcAt + 1].opcode == OpCodes.Stfld && update[calcAt + 1].operand as FieldInfo == bounds,
            "CalcShipBounds' result is stored directly into shipBounds, so a throw leaves it unchanged");
        List<CodeInstruction> broken = PatchProcessor.GetOriginalInstructions(calc);
        broken.Insert(0, new CodeInstruction(OpCodes.Stsfld, AccessTools.Field(typeof(Bootstrap), "Skipped")));
        bool refused = false;
        try { Bootstrap.CheckCalc(broken); } catch (NotSupportedException) { refused = true; }
        Check(refused, "CalcShipBounds writing a field is refused");
        Check(!Bootstrap.RootPartMissing(null), "No ship: original path");
        Check(!Bootstrap.RootPartMissing(new FakeShip(new List<Part>())), "Empty ship: original path (editor bounds)");
        Check(Bootstrap.RootPartMissing(new FakeShip(new List<Part> { null })), "Missing root part: skipped");
    }
}
