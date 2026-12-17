#if !KOE_RETOOLED
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class PotatoLauncherSettings : MonoBehaviour
    {
        private const string Owner = "koe.potato-player-preferences";
        private static readonly HashSet<string> ProfileKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "QUALITY_PRESET", "ANTI_ALIASING", "LIGHT_QUALITY", "SHADOWS_QUALITY", "TEXTURE_QUALITY",
            "CELESTIAL_BODIES_CAST_SHADOWS", "PLANET_SCATTER", "SURFACE_FX", "AERO_FX_QUALITY",
            "REFLECTION_PROBE_REFRESH_MODE", "REFLECTION_PROBE_TEXTURE_RESOLUTION", "TERRAIN_SHADER_QUALITY"
        };
        private static string original;
        private static string staged;
        private Harmony harmony;

        private void Awake()
        {
            string root = Environment.GetEnvironmentVariable("KOE_PLAYER_ORIGINAL_ROOT");
            if (string.IsNullOrEmpty(root)) return;
            original = Path.GetFullPath(root);
            staged = Path.GetFullPath(KSPUtil.ApplicationRootPath);
            string player = Path.Combine(original, "KOE-cache", "player") + Path.DirectorySeparatorChar;
            if (!staged.StartsWith(player, StringComparison.OrdinalIgnoreCase))
            {
                original = null;
                return;
            }
            var save = AccessTools.DeclaredMethod(typeof(GameSettings), nameof(GameSettings.SaveSettings));
            if (save == null) return;
            harmony = new Harmony(Owner);
            harmony.Patch(save, postfix: new HarmonyMethod(typeof(PotatoLauncherSettings), nameof(SyncGameSettings))
            {
                priority = HarmonyLib.Priority.Last
            });
            DontDestroyOnLoad(gameObject);
        }

        private void OnApplicationQuit()
        {
            if (harmony == null) return;
            SyncGameSettings();
            SyncKoeSettings(StartupOptions.OptionsPath);
        }

        private void OnDestroy()
        {
            harmony?.UnpatchAll(Owner);
        }

        internal static void SyncKoeSettings(string settings)
        {
            if (string.IsNullOrEmpty(original) || !File.Exists(settings)) return;
            try
            {
                string config = File.ReadAllText(settings);
                string destination = Path.Combine(original, "GameData", "KerbalOverEngineering", "PluginData", "options.cfg");
                WriteIfChanged(destination, config);
                string cache = Path.Combine(original, "KOE-cache", "stock");
                string marker = Path.Combine(cache, "active.txt");
                if (!File.Exists(marker)) return;
                string digest = File.ReadAllText(marker).Trim();
                if (digest.Length != 64 || digest.Any(c => !Uri.IsHexDigit(c))) return;
                string runtime = Path.Combine(cache, digest.Substring(0, 16), "PluginData", "options.cfg");
                if (File.Exists(runtime)) WriteIfChanged(runtime, config);
            }
            catch (Exception error)
            {
                Debug.LogWarning("[KOE Potato Mode] Could not sync KOE preferences: " + error.GetBaseException().Message);
            }
        }

        private static void SyncGameSettings()
        {
            if (string.IsNullOrEmpty(original)) return;
            string destination = Path.Combine(original, "settings.cfg");
            string source = Path.Combine(staged, "settings.cfg");
            if (!File.Exists(source)) return;
            try
            {
                string[] before = File.Exists(destination) ? File.ReadAllLines(destination) : Array.Empty<string>();
                string[] after = File.ReadAllLines(source);
                WriteIfChanged(destination, string.Join(Environment.NewLine, Merge(before, after)) + Environment.NewLine);
            }
            catch (Exception error)
            {
                Debug.LogWarning("[KOE Potato Mode] Could not sync KSP preferences: " + error.GetBaseException().Message);
            }
        }

        internal static IEnumerable<string> Merge(string[] originalLines, string[] playerLines)
        {
            var untouched = new Dictionary<string, string>(StringComparer.Ordinal);
            var terrain = new List<string>();
            for (int i = 0; i < originalLines.Length; ++i)
            {
                string key = Key(originalLines[i]);
                if (ProfileKeys.Contains(key)) untouched[key] = originalLines[i];
                else if (IsTerrain(originalLines[i]))
                {
                    int end = AfterTerrain(originalLines, i);
                    for (; i < end; ++i) terrain.Add(originalLines[i]);
                    --i;
                }
            }
            var emitted = new HashSet<string>(StringComparer.Ordinal);
            bool terrainRestored = false;
            for (int i = 0; i < playerLines.Length; ++i)
            {
                string line = playerLines[i];
                if (IsTerrain(line))
                {
                    i = AfterTerrain(playerLines, i) - 1;
                    if (!terrainRestored)
                    {
                        foreach (string saved in terrain) yield return saved;
                        terrainRestored = true;
                    }
                    continue;
                }
                string key = Key(line);
                if (!ProfileKeys.Contains(key)) yield return line;
                else if (emitted.Add(key) && untouched.TryGetValue(key, out string saved)) yield return saved;
            }
            foreach (var pair in untouched)
                if (!emitted.Contains(pair.Key)) yield return pair.Value;
            if (!terrainRestored)
                foreach (string saved in terrain) yield return saved;
        }

        private static string Key(string line)
        {
            int delimiter = line.IndexOf('=');
            return delimiter < 0 ? "" : line.Substring(0, delimiter).Trim();
        }

        private static bool IsTerrain(string line)
        {
            return line.Trim() == "TERRAIN";
        }

        private static int AfterTerrain(string[] lines, int start)
        {
            int depth = 0;
            bool opened = false;
            for (int i = start + 1; i < lines.Length; ++i)
            {
                string line = lines[i].Trim();
                if (line == "{")
                {
                    opened = true;
                    ++depth;
                }
                else if (line == "}" && opened && --depth == 0) return i + 1;
                else if (!opened && line.Length != 0) return start + 1;
            }
            return start + 1;
        }

        private static void WriteIfChanged(string filename, string contents)
        {
            if (File.Exists(filename) && File.ReadAllText(filename) == contents) return;
            string pending = filename + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(pending, contents);
                if (File.Exists(filename)) File.Replace(pending, filename, null);
                else File.Move(pending, filename);
            }
            finally
            {
                File.Delete(pending);
            }
        }
    }
}
#endif
