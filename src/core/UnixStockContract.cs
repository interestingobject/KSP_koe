using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.Localization;
using Soe.Menu;
using UnityEngine;

namespace Koe.UnixManaged
{
    internal static class UnixStockContract
    {
        internal const string OwnerSuffix = ".Unix";
        private static readonly Guid ReviewedWindows = new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba");

        internal static bool ShouldApply
        {
            get
            {
                return (Application.platform == RuntimePlatform.OSXPlayer || Application.platform == RuntimePlatform.LinuxPlayer) &&
                    Versioning.version_major == 1 && Versioning.version_minor == 12 && Versioning.Revision == 5 &&
                    typeof(ConfigNode).Module.ModuleVersionId != ReviewedWindows;
            }
        }

        // Fingerprints captured from the reviewed 1.12.5.3190 stock assembly.
        // Metadata tokens are normalized by MethodContract, so a separately built
        // player may qualify when its actual managed implementation is identical.
        private static readonly Dictionary<string, string> Reviewed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "ConfigNode:Load(System.String,System.Boolean)", "C4578B1E61251FE235858F881C4EF7AB556C5C3647E8A655D9AC0588FF8B70D8" },
            { "ConfigNode:.ctor(System.String)", "1E93F688D2027F0F55BAF457FBFC4C1F59BD5D646333EB7F831A088B6AB2F1E0" },
            { "ConfigNode+Value:.ctor(System.String,System.String)", "5C6273F86441ABE46BB83297FBC1568451D836939A8316F5F1CC16C9F4454ED5" },
            { "ConfigNode+ValueList:Add(ConfigNode+Value)", "0728E4943F2A0B69B218B62EBB5D1A89B15738425320109DF6AEA2D6D992CA61" },
            { "ConfigNode+ValueList:.ctor()", "2254DC378F8632CD4776B2EC4E9A94CCF7DCE17AC35476A4B47BB43C1FD7E33D" },
            { "ConfigNode+ConfigNodeList:Add(ConfigNode)", "E5AE65668DE1D67F21A3F845EF9C4B93F9F7A6618C601473B2936E4FB1EF187E" },
            { "ConfigNode+ConfigNodeList:.ctor()", "F62E384631CB43AA63B48C4F9B999C77C3A38883CBA4DCB220784A44C00E8FC9" },
            { "KSP.Localization.Localizer:TranslateBranch(ConfigNode)", "61571A2D41B225C5E141DDD10F2A85186426B035E5674B6B12428C7F49603D7D" },
            { "KSP.UI.UIMasterController:OnSceneChange(GameScenes)", "0230D5C3995BBE1CB9C85B734FE2E3A4A9FD62797484F8F544F2BFD15F7DF13E" },
            { "ModulePartVariants:OnAwake()", "45EE6DD01326F30621B0F5A9FF55A19D353D52F334BEA081F7F40AE48FD9DE75" },
            { "Part:OnDestroy()", "DA980006469C04A45299E3B0A9780F27880D25CFE38080E72086BDE3FB9121CD" },
            { "FlightVesselOverlays:OnDestroy()", "5B05BB08E738B2CB4338EDAFF83C8BC392FD84CB2C5575D27A5293B15D34AB85" },
            { "PQSMod_QuadMeshColliders:OnQuadDestroy(PQ)", "6C629B4347F558EFD0C5969C612E88332D40243F1940DEAE691889BDED84209D" },
            { "MapView:Awake()", "15D1237C38DFF2BEFDE36F61AA97F94C5C1A9683A58B92EBAD584A7DE8A87194" },
            { "MapView:OnDestroy()", "D7292FC252AB2CD76D8D54C6757CCEDFC86336D0AF4AE9E824D07BCAFE8D40AD" },
            { "CrewHatchController:get_CrewHatchTooltip()", "86CF39AAFE71A52E1FC446C336E0D3F3AF8FBAAF72B0C86A6950F1169A70D094" },
            { "CrewHatchController:OnDestroy()", "8B312EBB8F790BD6CC8F9621BD15AC6BA909FA3A0D1F19A0F5EAA4FC54B81B4E" },
            { "AlarmClockScenario:OnDestroy()", "5B5941C51BE0ABB2303580B521E416FB4EB528B31E7283D2CD69B36438C6BC18" },
            { "ModuleInventoryPart:OnStart(PartModule+StartState)", "AF75D7C332B0DB85624BB7E8F953A54C75468F7F30B97815B8CAF67F01467B11" },
            { "FlightIntegrator:OnDestroy()", "D698F5FBDDCB62C7953F32BEB9C17ED38423400A0694BDCEDE024B638BEECEFC" },
            { "VesselAutopilotUI:OnDestroy()", "2CD024C8230D227EFDFC67284127325C8496E18393EA10A2F0AE5BCD661A40E8" },
            { "VesselAutopilotUI:onGameParametersChanged()", "828763E3ED539F173F2B175E4DFF3F734CF7ED748A594E58BF06B5D7897B8FDD" },
            { "KSP.UI.Screens.Flight.NavBallToggle:OnMapExited()", "97DB3B928B60C6010071ED63767DB46CD388F1968F590BD9A91BF317ABED32B6" },
            { "KSP.UI.Screens.Flight.NavBallToggle:OnDestroy()", "18DC4C6937E545DEE1DAADA81224EE697FA41D0913B35378BE7BD5570A4C93D1" },
            { "RunwayCollisionHandler:OnSectionLoaded(DestructibleBuilding)", "E3500666DCAC38FEE2E30CE026E3E4FD8D01E62791A8CE455E5677931A4CA218" },
            { "RunwayCollisionHandler:OnDestroy()", "BA8230B5DAB1D7EF611BE4A5431A9692CBEB96AB5D1A88366BB28139C3AFD11B" },
            { "AlarmTypeManeuver:OnManeuverNodeChanged(Vessel,PatchedConicSolver)", "2B63CA1E5F62D08C10359C961210B2814071A3F8DB0135618FF9A870991F1033" }
        };

        internal static bool Matches(MethodBase method)
        {
            if (method == null) return false;
            string key = method.DeclaringType.FullName + ":" + method.Name + "(" +
                string.Join(",", method.GetParameters().Select(p => p.ParameterType.FullName)) + ")";
            string fingerprint;
            bool matches = Reviewed.TryGetValue(key, out fingerprint) && MethodContract.Matches(method, fingerprint);
            Debug.Log("[KOE Unix Contract] " + (matches ? "Matched " : "Skipped ") + key);
            return matches;
        }

        internal static bool SaveReaderMatches(MethodInfo loader)
        {
            return Matches(loader) &&
                Matches(AccessTools.DeclaredConstructor(typeof(ConfigNode), new[] { typeof(string) })) &&
                Matches(AccessTools.DeclaredConstructor(typeof(ConfigNode.Value), new[] { typeof(string), typeof(string) })) &&
                Matches(AccessTools.DeclaredConstructor(typeof(ConfigNode.ValueList), Type.EmptyTypes)) &&
                Matches(AccessTools.DeclaredConstructor(typeof(ConfigNode.ConfigNodeList), Type.EmptyTypes)) &&
                Matches(AccessTools.DeclaredMethod(typeof(ConfigNode.ValueList), "Add", new[] { typeof(ConfigNode.Value) })) &&
                Matches(AccessTools.DeclaredMethod(typeof(ConfigNode.ConfigNodeList), "Add", new[] { typeof(ConfigNode) })) &&
                Matches(AccessTools.DeclaredMethod(typeof(Localizer), "TranslateBranch", new[] { typeof(ConfigNode) }));
        }
    }
}
