using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.Localization;
using Soe.Menu;
using UnityEngine;

namespace Koe.Retooled
{
    internal static class RetooledStableContract
    {
        private static readonly Lazy<bool> Portable = new Lazy<bool>(() =>
            (Application.platform == RuntimePlatform.OSXPlayer || Application.platform == RuntimePlatform.LinuxPlayer) &&
            RetooledRuntime.IsStableDistribution(typeof(Versioning).Assembly));

        internal static bool PortableSupported { get { return Portable.Value; } }

        // Normalized IL captured from the stable 1.13.0 (11134) gameplay
        // assembly, reconstructed and verified against the official release.
        private static readonly Dictionary<string, string> Reviewed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "ConfigNode:Load(System.String,System.Boolean)", "465D914E2F462F0B472D441D978207CACB994E09C34375F48E20053450B40805" },
            { "ConfigNode:.ctor(System.String)", "2D01CEBD6504F19EC79D8DD093D84697D57F06BE2F04DEB67CCA6FC77B5BEA97" },
            { "ConfigNode+Value:.ctor(System.String,System.String)", "5C6273F86441ABE46BB83297FBC1568451D836939A8316F5F1CC16C9F4454ED5" },
            { "ConfigNode+ValueList:.ctor()", "2254DC378F8632CD4776B2EC4E9A94CCF7DCE17AC35476A4B47BB43C1FD7E33D" },
            { "ConfigNode+ValueList:Add(ConfigNode+Value)", "AD94EB40124B0C7F5CAEF6569B9A5F1C41324D08B22976025B6326946C0C309C" },
            { "ConfigNode+ConfigNodeList:.ctor()", "F62E384631CB43AA63B48C4F9B999C77C3A38883CBA4DCB220784A44C00E8FC9" },
            { "ConfigNode+ConfigNodeList:Add(ConfigNode)", "E5AE65668DE1D67F21A3F845EF9C4B93F9F7A6618C601473B2936E4FB1EF187E" },
            { "KSP.Localization.Localizer:TranslateBranch(ConfigNode)", "0D6C9069D9C333B117BF97831088E4DC6391B7B9319ED23B4C7DC494B7C8CB46" },
            { "KSP.UI.UIMasterController:OnSceneChange(GameScenes)", "E65C8568EF17A2BC1121292B79A5B1FDF55E0D8C7C7CB51A00BC01288EA86C2E" },
            { "ModulePartVariants:OnAwake()", "DB6CD589EE9AE765427562D39851E9949B38DC64FEFBD46216CE44F7831FC5C1" },
            { "Part:OnDestroy()", "6F0FDD95E859FDCFA8E058DE00A157A32C66FA35819AE05AA7D479B83719F5D8" },
            { "PQSMod_QuadMeshColliders:OnQuadDestroy(PQ)", "EBD75FE02D35947E4FC3DFFDDF9971A64736E92B39A3933F5EF98788F401F214" },
            { "MapView:Awake()", "2274E9099DCF1C201C488CE89192B7505C36A048835BC9479912A72C5FCBFFCE" },
            { "MapView:OnDestroy()", "523C281B2E4A6589B7EBE35236D26507F2E1736CB0D6C80D5E443D60F6C0EE4F" },
            { "AlarmClockScenario:OnDestroy()", "5B5941C51BE0ABB2303580B521E416FB4EB528B31E7283D2CD69B36438C6BC18" },
            { "ModuleInventoryPart:OnStart(PartModule+StartState)", "A2EAECBA7C09C607DB5F524168A59F218A186FABAB7C8EEC0C0D8C3E12B623AF" },
            { "FlightIntegrator:OnDestroy()", "CFC08E80FBD44DA4E61C469011697250FA50530E899A1747CF284B9CDD02E183" },
            { "OcclusionCone:Setup(OcclusionData,System.Double,System.Double,System.Double)", "A3EF0B34E325480F775D02A8127EEEA24FE1EC4F3DC3D8924923FBBFFD2ACF6A" },
            { "Kerbal:HideHeadAfterPortrait()", "3438A3C9154F97BD980299549AAC377A6C610EEA98372D782667FC20D5627280" },
            { "Kerbal:CameraOverlayUpdate()", "873C9480B966BEA3C665264B51EEBE0C44E0AA4F43F3BF3D13A23C52764CA6C6" },
            { "KSP.Retooled.Fixes.Textures.BundlePipeline:Start(System.Collections.Generic.IEnumerable`1[[KSP.Retooled.Fixes.Textures.BundlePipeline+Item, Assembly-CSharp, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null]])", "6E4A755B1DC8331CEA705C97C70F72BAED5241234E89B6A612837765FBE9FD74" },
        };

        internal static bool Available(Assembly assembly)
        {
            return RetooledRuntime.IsReviewedAssembly(assembly) || PortableSupported;
        }

        internal static bool Allows(MethodBase method)
        {
            if (method == null) return false;
            if (RetooledRuntime.IsReviewedAssembly(method.DeclaringType.Assembly)) return true;
            if (!PortableSupported) return false;
            string key = method.DeclaringType.FullName + ":" + method.Name + "(" +
                string.Join(",", method.GetParameters().Select(parameter => parameter.ParameterType.FullName)) + ")";
            string expected;
            bool matches = Reviewed.TryGetValue(key, out expected) && MethodContract.Matches(method, expected);
            Debug.Log("[KOE Retooled Unix Contract] " + (matches ? "Matched " : "Skipped ") + key);
            return matches;
        }

        internal static bool AllowsSaveReader(MethodInfo loader)
        {
            if (!Allows(loader)) return false;
            if (RetooledRuntime.IsReviewedAssembly(typeof(ConfigNode).Assembly)) return true;
            return Allows(AccessTools.DeclaredConstructor(typeof(ConfigNode), new[] { typeof(string) })) &&
                Allows(AccessTools.DeclaredConstructor(typeof(ConfigNode.Value), new[] { typeof(string), typeof(string) })) &&
                Allows(AccessTools.DeclaredConstructor(typeof(ConfigNode.ValueList), Type.EmptyTypes)) &&
                Allows(AccessTools.DeclaredConstructor(typeof(ConfigNode.ConfigNodeList), Type.EmptyTypes)) &&
                Allows(AccessTools.DeclaredMethod(typeof(ConfigNode.ValueList), "Add", new[] { typeof(ConfigNode.Value) })) &&
                Allows(AccessTools.DeclaredMethod(typeof(ConfigNode.ConfigNodeList), "Add", new[] { typeof(ConfigNode) })) &&
                Allows(AccessTools.DeclaredMethod(typeof(Localizer), "TranslateBranch", new[] { typeof(ConfigNode) }));
        }
    }
}
