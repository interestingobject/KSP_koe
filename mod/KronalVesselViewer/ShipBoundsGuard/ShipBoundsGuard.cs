using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;

namespace KoeKvvShipBounds
{
    // AI-generated comment: KVVContinued recomputes the editor ship bounds on every part attach and removal. While
    // ShipConstruction loads a craft or restores an undo step, Parts[0] can already be destroyed; CalcShipBounds
    // then throws a NullReferenceException before UpdateShipBounds writes shipBounds, and EventData.Fire logs it
    // with a stack trace once per part. UpdateShipBounds now returns early in exactly that case, so shipBounds keeps
    // the value the exception would have left; every other call runs unchanged.
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class Bootstrap : MonoBehaviour
    {
        const string Id = "KerbalOverEngineering.KronalVesselViewer.ShipBoundsGuard";
        internal const string ReviewedHash = "351a11cd7b618cf4771ee27f76a0c3fcbd10c138c356ca25646d5de7b0049db6";
        static MethodInfo shipGetter;
        public static long Skipped;

        public void Awake()
        {
            if (!KerbalOverEngineering.Options.Settings.Enabled("KronalVesselViewer.ShipBoundsGuard"))
            {
                Destroy(this);
                return;
            }

            var harmony = new Harmony(Id);
            try
            {
                Type type = AccessTools.TypeByName("KronalUtils.KVrVesselShot");
                if (type == null)
                    throw new NotSupportedException("KronalVesselViewer is not installed");
                if (Hash(type.Assembly.Location) != ReviewedHash)
                    throw new NotSupportedException("KronalUtils.dll has not been reviewed for this build");
                MethodInfo target = Prepare(type);
                if (Harmony.GetPatchInfo(target) != null)
                    throw new NotSupportedException("UpdateShipBounds is already patched");
                harmony.Patch(target, new HarmonyMethod(typeof(Bootstrap), "Before"));
                Application.quitting += Report;
                Debug.Log("[KOE KvvShipBounds] Ship bounds keep their value instead of throwing on a destroyed root part");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Id);
                Debug.LogError("[KOE KvvShipBounds] Disabled: " + error.Message);
            }

            Destroy(this);
        }

        static string Hash(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        static void Report()
        {
            Debug.Log("[KOE KvvShipBounds] skipped=" + Skipped);
        }

        // AI-generated comment: UpdateShipBounds must still be: return unless the scene is the editor; if Ship is
        // set and has parts, shipBounds = CalcShipBounds(); else use the editor bounds; then expand by 1.
        // CalcShipBounds must still start from Ship.Parts[0].transform before it writes anything.
        internal static MethodInfo Prepare(Type type)
        {
            MethodInfo update = AccessTools.DeclaredMethod(type, "UpdateShipBounds", Type.EmptyTypes);
            MethodInfo calc = AccessTools.DeclaredMethod(type, "CalcShipBounds", Type.EmptyTypes);
            PropertyInfo ship = AccessTools.DeclaredProperty(type, "Ship");
            FieldInfo bounds = AccessTools.Field(type, "shipBounds");
            if (update == null || calc == null || ship == null || bounds == null || bounds.FieldType != typeof(Bounds))
                throw new NotSupportedException("KVrVesselShot members changed");
            shipGetter = ship.GetGetMethod(true);
            if (shipGetter == null || shipGetter.IsStatic || !typeof(IShipconstruct).IsAssignableFrom(shipGetter.ReturnType))
                throw new NotSupportedException("KVrVesselShot.Ship changed");
            CheckShipGetter(PatchProcessor.GetOriginalInstructions(shipGetter));
            CheckUpdate(PatchProcessor.GetOriginalInstructions(update), calc, bounds);
            CheckCalc(PatchProcessor.GetOriginalInstructions(calc));
            return update;
        }

        internal static void CheckShipGetter(List<CodeInstruction> code)
        {
            foreach (CodeInstruction instruction in code)
            {
                var field = instruction.operand as FieldInfo;
                if (field != null && !(field.DeclaringType == typeof(EditorLogic) && (field.Name == "fetch" || field.Name == "ship")))
                    throw new NotSupportedException("KVrVesselShot.Ship reads " + field.Name);
                if (instruction.opcode == OpCodes.Stfld || instruction.opcode == OpCodes.Stsfld)
                    throw new NotSupportedException("KVrVesselShot.Ship writes a field");
                var method = instruction.operand as MethodInfo;
                if (method != null && !(method.DeclaringType == typeof(UnityEngine.Object) && method.Name == "op_Implicit"))
                    throw new NotSupportedException("KVrVesselShot.Ship calls " + method.Name);
            }
        }

        internal static void CheckUpdate(List<CodeInstruction> code, MethodInfo calc, FieldInfo bounds)
        {
            int calcCalls = 0;
            int writes = 0;
            int firstWrite = -1;
            int calcAt = -1;
            for (int i = 0; i < code.Count; i++)
            {
                var method = code[i].operand as MethodInfo;
                if (method == calc)
                {
                    calcCalls++;
                    calcAt = i;
                }

                if ((code[i].opcode == OpCodes.Stfld || code[i].opcode == OpCodes.Stsfld))
                {
                    if (code[i].operand as FieldInfo != bounds)
                        throw new NotSupportedException("UpdateShipBounds writes another field");
                    writes++;
                    if (firstWrite < 0)
                        firstWrite = i;
                }
            }

            if (calcCalls != 1 || writes != 2 || calcAt < 0 || code[calcAt + 1].opcode != OpCodes.Stfld)
                throw new NotSupportedException("UpdateShipBounds layout changed");
        }

        internal static void CheckCalc(List<CodeInstruction> code)
        {
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].opcode == OpCodes.Stfld || code[i].opcode == OpCodes.Stsfld)
                    throw new NotSupportedException("CalcShipBounds writes a field");
            }

            int item = code.FindIndex(c => c.operand is MethodInfo && ((MethodInfo)c.operand).Name == "get_Item");
            if (item < 1
                || code[item - 1].opcode != OpCodes.Ldc_I4_0
                || item + 1 >= code.Count
                || !(code[item + 1].operand is MethodInfo)
                || ((MethodInfo)code[item + 1].operand).Name != "get_transform")
                throw new NotSupportedException("CalcShipBounds no longer starts from Parts[0].transform");
        }

        // AI-generated comment: The same conditions under which the original reaches CalcShipBounds, plus a
        // destroyed or missing Parts[0], which makes Parts[0].transform throw before shipBounds is written.
        internal static bool RootPartMissing(IShipconstruct ship)
        {
            if (ship == null)
                return false;
            List<Part> parts = ship.Parts;
            return parts.Count > 0 && parts[0] == null;
        }

        static bool Before(object __instance)
        {
            if (HighLogic.LoadedScene != GameScenes.EDITOR)
                return true;
            var ship = (IShipconstruct)shipGetter.Invoke(__instance, null);
            if (!RootPartMissing(ship))
                return true;
            Skipped++;
            return false;
        }
    }
}
