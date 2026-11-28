using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;

namespace KoeSpaceDustParticles
{
    // AI-generated comment: SpaceDust ParticleField.GenerateParticles(int) creates a new List<Particle> on every
    // call (every 0.2 s per field from Update, and once from CreateField). Both callers copy the elements out
    // (ListExtension.SetRange and ToArray) and drop the list. GenerateParticles now clears and fills one reused list
    // instead: the same elements in the same order from the same Random calls. The rewrite is refused unless those
    // two methods are the only callers and no field of that list type is written in ParticleField.
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class Bootstrap : MonoBehaviour
    {
        const string Id = "KerbalOverEngineering.SpaceDust.ParticleListReuse";
        internal const string ReviewedHash = "4da39e339bcf6b12400a88d1278c55bc750d0eb0f704708678cef2d2d5c6fd6f";
        static readonly List<ParticleSystem.Particle> reused = new List<ParticleSystem.Particle>();
        static readonly ConstructorInfo listConstructor = typeof(List<ParticleSystem.Particle>).GetConstructor(Type.EmptyTypes);
        public static long Calls;

        public void Awake()
        {
            if (!KerbalOverEngineering.Options.Settings.Enabled("SpaceDust.ParticleListReuse"))
            {
                Destroy(this);
                return;
            }

            var harmony = new Harmony(Id);
            try
            {
                Type field = AccessTools.TypeByName("SpaceDust.ParticleField");
                if (field == null)
                    throw new NotSupportedException("SpaceDust is not installed");
                if (Hash(field.Assembly.Location) != ReviewedHash)
                    throw new NotSupportedException("SpaceDust.dll has not been reviewed for this build");
                MethodInfo target = Prepare(field);
                if (Harmony.GetPatchInfo(target) != null)
                    throw new NotSupportedException("GenerateParticles is already patched");
                harmony.Patch(target, null, null, new HarmonyMethod(typeof(Bootstrap), "Rewrite"));
                Debug.Log("[KOE SpaceDustParticles] Generated particles reuse one list");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Id);
                Debug.LogError("[KOE SpaceDustParticles] Disabled: " + error.Message);
            }

            Destroy(this);
        }

        static string Hash(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        internal static MethodInfo Prepare(Type field)
        {
            MethodInfo generate = AccessTools.DeclaredMethod(field, "GenerateParticles");
            if (generate == null || generate.ReturnType != typeof(List<ParticleSystem.Particle>))
                throw new NotSupportedException("GenerateParticles signature changed");
            int constructors = 0;
            foreach (CodeInstruction instruction in PatchProcessor.GetOriginalInstructions(generate))
            {
                if (instruction.opcode == OpCodes.Newobj && instruction.operand as ConstructorInfo == listConstructor)
                    constructors++;
                if (instruction.opcode == OpCodes.Stfld || instruction.opcode == OpCodes.Stsfld)
                    throw new NotSupportedException("GenerateParticles writes a field");
            }

            if (constructors != 1)
                throw new NotSupportedException("Expected one new List<Particle> in GenerateParticles, found " + constructors);
            CheckCallers(field, generate);
            return generate;
        }

        // AI-generated comment: Only Update and CreateField may call GenerateParticles, and no method of
        // ParticleField may store a List<Particle> in a field, so the returned list is never kept.
        internal static void CheckCallers(Type field, MethodInfo generate)
        {
            int callers = 0;
            BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (MethodInfo method in field.GetMethods(all))
            {
                if (method.GetMethodBody() == null)
                    continue;
                foreach (CodeInstruction instruction in PatchProcessor.GetOriginalInstructions(method))
                {
                    var stored = instruction.operand as FieldInfo;
                    if ((instruction.opcode == OpCodes.Stfld || instruction.opcode == OpCodes.Stsfld)
                        && stored != null
                        && stored.FieldType == typeof(List<ParticleSystem.Particle>))
                        throw new NotSupportedException(method.Name + " stores a List<Particle> in a field");
                    if (instruction.operand as MethodInfo != generate)
                        continue;
                    if (method.Name != "Update" && method.Name != "CreateField")
                        throw new NotSupportedException("Unexpected GenerateParticles caller " + method.Name);
                    callers++;
                }
            }

            if (callers != 2)
                throw new NotSupportedException("Expected two GenerateParticles calls, found " + callers);
        }

        public static List<ParticleSystem.Particle> Rent()
        {
            Calls++;
            reused.Clear();
            return reused;
        }

        public static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> source)
        {
            MethodInfo rent = AccessTools.Method(typeof(Bootstrap), "Rent");
            int replaced = 0;
            var code = new List<CodeInstruction>(source);
            foreach (CodeInstruction instruction in code)
            {
                if (instruction.opcode == OpCodes.Newobj && instruction.operand as ConstructorInfo == listConstructor)
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = rent;
                    replaced++;
                }
            }

            if (replaced != 1)
                throw new NotSupportedException("Expected one list construction to replace, found " + replaced);
            return code;
        }
    }
}
