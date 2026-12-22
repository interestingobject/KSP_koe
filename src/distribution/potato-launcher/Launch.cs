using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using Koe.Potato;
using Microsoft.Win32.SafeHandles;

namespace Koe.PotatoLauncher
{
    internal static class Launch
    {
        private const string Mod = "GameData/KerbalOverEngineering";
        private const string Data = "KSP_x64_Data";
        private const string UnityHash = "E661981F033E2F1D32DB6E44D43C0E0C1783B4CB3115CAF393E7722673473317";
        private static readonly string[] StockFolders = { "Squad", "000_Harmony", "KerbalOverEngineering" };
        private static string LauncherData => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PluginData", "PotatoLauncher");

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                string game, profile, options;
                int parent = 0;
                if (args.Length == 0 || (args.Length == 1 && args[0] == "--launch"))
                {
                    var installation = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                    if (installation.Name != "KerbalOverEngineering" || installation.Parent.Name != "GameData")
                        throw new InvalidOperationException("Run the launcher from GameData/KerbalOverEngineering.");
                    game = installation.Parent.Parent.FullName;
                    options = FindOptions(game);
                    profile = ReadProfile(options);
                    if (args.Length == 0)
                    {
                        Application.EnableVisualStyles();
                        Application.SetCompatibleTextRenderingDefault(false);
                        using (var picker = new ProfilePicker(game, profile))
                        {
                            if (picker.ShowDialog() != DialogResult.OK) return 0;
                            profile = picker.SelectedProfile;
                        }
                    }
                }
                else if (args.Length == 4)
                {
                    game = Path.GetFullPath(args[0]);
                    profile = args[1];
                    options = Path.GetFullPath(args[2]);
                    parent = int.Parse(args[3], CultureInfo.InvariantCulture);
                }
                else throw new ArgumentException("Invalid Potato launch arguments.");
                WaitForGame(parent);
                if (!ProfilePicker.Profiles.Contains(profile))
                    throw new ArgumentException("Unknown Potato Mode profile.");
                return RunWithRecovery(game, profile, options);
            }
            catch (Exception error)
            {
                MessageBoxW(IntPtr.Zero, error.GetBaseException().Message, "Kerbal OverEngineering", 0x10);
                return 1;
            }
        }

        private static int RunWithRecovery(string game, string profile, string options)
        {
            if (profile != "Off")
            {
                try { CheckCompatibility(game); }
                catch (Exception error)
                {
                    RecordRecovery(game, profile, "Off", error.GetBaseException().Message);
                    profile = "Off";
                }
            }

            while (profile != "Off")
            {
                string fallback = ProfilePicker.Profiles[Array.IndexOf(ProfilePicker.Profiles, profile) - 1];
                string failure;
                try
                {
                    WaitForGame(0);
                    string staged = Prepare(game, profile, options);
                    SaveOptions(options, game, profile);
                    string failurePath = Path.Combine(staged, "KOE-failure-" + Guid.NewGuid().ToString("N") + ".txt");
                    using (var child = StartPlayer(staged, game, profile, failurePath))
                    {
                        child.WaitForExit();
                        if (File.Exists(failurePath))
                        {
                            failure = File.ReadAllText(failurePath);
                            File.Delete(failurePath);
                        }
                        else
                        {
                            if (child.ExitCode == 0) return 0;
                            failure = "KSP exited with code " + child.ExitCode;
                        }
                    }
                }
                catch (Exception error) { failure = error.GetBaseException().Message; }

                RecordRecovery(game, profile, fallback, failure);
                SaveOptions(options, game, fallback);
                profile = fallback;
            }

            WaitForGame(0);
            SaveOptions(options, game, "Off");
            using (StartPlayer(game, game, "Off")) { }
            return 0;
        }

        private static void RecordRecovery(string game, string failed, string fallback, string reason)
        {
            try
            {
                string folder = Path.Combine(game, "KOE-cache");
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, "potato-recovery.log"),
                    DateTime.UtcNow.ToString("o") + " " + failed + " -> " + fallback + ": " + reason + Environment.NewLine);
            }
            catch (IOException error) { Trace.TraceWarning(error.Message); }
            catch (UnauthorizedAccessException error) { Trace.TraceWarning(error.Message); }
        }

        private static string FindOptions(string game)
        {
            string lane = Path.Combine(game, "KOE-cache", "stock");
            string active = Path.Combine(lane, "active.txt");
            if (File.Exists(active))
            {
                string digest = File.ReadAllText(active).Trim();
                if (digest.Length == 64 && digest.All(Uri.IsHexDigit))
                {
                    string cached = Path.Combine(lane, digest.Substring(0, 16), "PluginData", "options.cfg");
                    if (File.Exists(cached)) return cached;
                }
            }
            return Path.Combine(game, Mod, "PluginData", "options.cfg");
        }

        private static string ReadProfile(string options)
        {
            if (!File.Exists(options)) return "Off";
            foreach (string line in File.ReadLines(options))
            {
                var fields = line.Split(new[] { '=' }, 2);
                if (fields.Length != 2 || fields[0].Trim() != "potato-mode") continue;
                string profile = fields[1].Trim();
                if (ProfilePicker.Profiles.Contains(profile)) return profile;
            }
            return "Off";
        }

        private static void WaitForGame(int parent)
        {
            try
            {
                if (parent > 0)
                {
                    using (var running = Process.GetProcessById(parent))
                    {
                        if (!string.Equals(running.ProcessName, "KSP_x64", StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("The selected process is not Kerbal Space Program.");
                        running.WaitForExit();
                    }
                }
            }
            catch (ArgumentException) { }
            foreach (var other in Process.GetProcessesByName("KSP_x64"))
            {
                using (other)
                    if (!other.HasExited)
                        throw new InvalidOperationException("Close the other Kerbal Space Program instance first.");
            }
        }

        internal static void CheckCompatibility(string game)
        {
            string unity = Path.Combine(game, "UnityPlayer.dll");
            if (Digest(unity) != UnityHash)
                throw new InvalidOperationException("This Potato profile requires Windows KSP 1.12.5.3190.");

            var installed = Directory.EnumerateDirectories(Path.Combine(game, "GameData"))
                .Select(Path.GetFileName);
            if (installed.Any(folder => !StockFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)))
                throw new InvalidOperationException("This Potato profile needs a stock GameData folder with KOE and Harmony.");
            var looseAssemblies = Directory.EnumerateFiles(Path.Combine(game, "GameData"), "*.dll").ToArray();
            if (looseAssemblies.Any(file => !Path.GetFileName(file).StartsWith("ModuleManager.", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Remove the additional GameData plugins to use this stock Potato profile.");
            if (Directory.EnumerateFiles(Path.Combine(game, "GameData"), "*.cfg").Any())
                throw new InvalidOperationException("Potato Mode requires an unmodified stock GameData folder.");
            if (!File.Exists(Path.Combine(game, "GameData", "000_Harmony", "0Harmony.dll")))
                throw new InvalidOperationException("Install HarmonyKSP before using Potato Mode.");
        }

        private static string Prepare(string game, string profile, string options)
        {
            var profilePath = Path.Combine(LauncherData, profile);
            var manifest = Path.Combine(profilePath, "files.tsv");
            var looseAssemblies = Directory.EnumerateFiles(Path.Combine(game, "GameData"), "*.dll").ToArray();
            var staged = Path.Combine(game, "KOE-cache", "player", profile + "-" + Digest(manifest).Substring(0, 12));
            Directory.CreateDirectory(staged);
            using (new FileStream(Path.Combine(staged, "preparing.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None))
            {
                foreach (string folder in new[] { Data, "MonoBleedingEdge", "Resources", "Internals" })
                    Snapshot(Path.Combine(game, folder), Path.Combine(staged, folder));
                foreach (string file in new[] { "UnityPlayer.dll", "UnityCrashHandler64.exe", "buildID64.txt", "Physics.cfg" })
                    LinkFile(Path.Combine(game, file), Path.Combine(staged, file));
                foreach (string file in new[] { "settings.cfg", "PartDatabase.cfg" })
                {
                    string source = Path.Combine(game, file);
                    if (File.Exists(source)) File.Copy(source, Path.Combine(staged, file), true);
                }
                foreach (string folder in new[] { "saves", "Ships", "Screenshots" })
                {
                    string userPath = Path.Combine(game, folder);
                    Directory.CreateDirectory(userPath);
                    Junction(Path.Combine(staged, folder), userPath);
                }
                foreach (string folder in StockFolders)
                {
                    string source = Path.Combine(game, "GameData", folder);
                    string destination = Path.Combine(staged, "GameData", folder);
                    if (!Directory.Exists(source)) continue;
                    if (folder == "KerbalOverEngineering") CopyTree(source, destination);
                    else Junction(destination, source);
                }
                foreach (string plugin in looseAssemblies)
                    LinkFile(plugin, Path.Combine(staged, "GameData", Path.GetFileName(plugin)));
                bool native = profile != "V512R2048";
                if (native) CacheAssets(game, staged, profilePath, manifest);
                SaveOptions(options, staged, profile);
                string originalPlayer = Path.Combine(game, "KSP_x64.exe");
                string targetPlayer = Path.Combine(staged, "KSP_x64.exe");
                File.Copy(native ? Path.Combine(LauncherData, "Player.exe") : originalPlayer, targetPlayer, true);
                if (native) PlayerIcon.Copy(originalPlayer, targetPlayer);
            }
            return staged;
        }

        private static void CacheAssets(string game, string staged, string profilePath, string manifest)
        {
            string boot = Path.Combine(staged, "KOE-Boot");
            string cache = Path.Combine(staged, "KOE-cache", "potato");
            Directory.CreateDirectory(boot);
            Directory.CreateDirectory(cache);
            foreach (string line in File.ReadLines(manifest))
            {
                string[] fields = line.Split('\t');
                if (fields.Length != 4) throw new InvalidDataException("Invalid Potato Mode profile manifest.");
                string target = Inside(staged, fields[1]);
                string data = Inside(Path.GetDirectoryName(profilePath), fields[3]);
                switch (fields[0])
                {
                    case "archive":
                        ArchiveRecipe.Prepare(Inside(game, fields[2]), data, target);
                        break;
                    case "shaders":
                        ShaderBank.Prepare(Path.Combine(game, Data), data, target);
                        break;
                    case "copy":
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        File.Copy(data, target, true);
                        break;
                    default:
                        throw new InvalidDataException("Unknown Potato cache operation.");
                }
            }
            StockDormantAtlasArchive.Prepare(Path.Combine(game, Data, "sharedassets0.assets"),
                Path.Combine(cache, "stock-1125-dormant-font-atlases.assets"),
                Path.Combine(cache, "stock-1125-compact-atlases.a8"));
        }

        private static void SaveOptions(string options, string staged, string profile)
        {
            var settings = (File.Exists(options) ? File.ReadAllLines(options) : new[] { "portraits = true", "firefly-effects = true" })
                .Where(line => line.Split('=')[0].Trim() != "potato-mode").ToList();
            settings.Add("potato-mode = " + profile);
            string root = Path.Combine(staged, Mod, "PluginData", "options.cfg");
            WriteOptions(root, settings);
            string lane = Path.Combine(staged, "KOE-cache", "stock");
            string active = Path.Combine(lane, "active.txt");
            if (!File.Exists(active)) return;
            string digest = File.ReadAllText(active).Trim();
            if (digest.Length != 64 || digest.Any(c => !Uri.IsHexDigit(c)))
                return; // The runtime router will repair a stale marker during the next boot.
            string cached = Path.Combine(lane, digest.Substring(0, 16), "PluginData", "options.cfg");
            if (File.Exists(cached)) WriteOptions(cached, settings);
        }

        private static void WriteOptions(string path, System.Collections.Generic.List<string> settings)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temporary, settings);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { File.Delete(temporary); }
        }

        private static Process StartPlayer(string directory, string original, string profile, string failurePath = null)
        {
            bool staged = !string.Equals(directory, original, StringComparison.OrdinalIgnoreCase);
            var start = new ProcessStartInfo(Path.Combine(directory, "KSP_x64.exe"),
                staged && profile != "V512R2048" ? "-job-worker-count 1" : "")
            {
                WorkingDirectory = directory,
                UseShellExecute = false
            };
            // A launcher invoked from a staged player inherits that player's environment.
            // Remove its native boot flags before applying the next profile.
            foreach (string name in start.EnvironmentVariables.Keys.Cast<string>().ToArray())
            {
                if (name.StartsWith("KOE_POTATO_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("KOE_LEGENDARY_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("SOE_CACHE_", StringComparison.OrdinalIgnoreCase) ||
                    name == "KOE_PLAYER_ORIGINAL_ROOT" || name == "KOE_PREBOOT_SHADER_MODULE" ||
                    name == "SOE_NATIVE_TEXTURE_CACHE_LIBRARY" || name == "SOE_ORBIT_TEXTURE_RETRIM" ||
                    name == "GC_FORCE_UNMAP_ON_GCOLLECT" || name == "GC_FREE_SPACE_DIVISOR")
                    start.EnvironmentVariables.Remove(name);
            }
            if (staged)
            {
                SetPlayerEnvironment(start, directory, original, profile);
                start.EnvironmentVariables["KOE_POTATO_FAILURE"] = failurePath;
            }
            var child = Process.Start(start);
            if (child == null) throw new InvalidOperationException("Kerbal Space Program could not start.");
            return child;
        }

        private static void SetPlayerEnvironment(ProcessStartInfo start, string directory, string original, string profile)
        {
            string boot = Path.Combine(directory, "KOE-Boot");
            var environment = start.EnvironmentVariables;
            environment["KOE_PLAYER_ORIGINAL_ROOT"] = original;
            environment["KOE_POTATO_PROFILE"] = profile;
            if (profile == "V512R2048") return;
            environment["GC_FORCE_UNMAP_ON_GCOLLECT"] = "1";
            environment["GC_FREE_SPACE_DIVISOR"] = "24";
            environment["KOE_POTATO_RETIRE_HOME_TERRAIN"] = "1";
            environment["KOE_POTATO_PACK_PRELAUNCH"] = "1";
            environment["KOE_POTATO_PACK_FLIGHT_BACKUP"] = "1";
            environment["KOE_POTATO_FLIGHT_SCRATCH"] = "1";
            environment["KOE_POTATO_FLIGHT_UNITY_SWEEP"] = "1";
            environment["KOE_POTATO_NATIVE_SHADER_BANK"] = Path.Combine(boot, "ShaderWorld.raw");
            environment["KOE_POTATO_ANIMATION_BANK"] = Path.Combine(boot, "AnimationCurves.raw");
            environment["KOE_POTATO_SHADER_WORLD_BOOTSTRAP"] = "r137";
            if (profile != "V128R1024") return;
            string runtime = Path.Combine(directory, Mod, "PluginData", "Runtimes", "1.12.5-Legendary");
            string digest = Digest(Path.Combine(runtime, "files.tsv")).ToLowerInvariant();
            string plugin = Path.Combine("PluginData", "Potato", "KoeEpicShaderWorld.dll");
            string shaderModule = Path.Combine(directory, "KOE-cache", "stock", digest.Substring(0, 16), plugin);
            Directory.CreateDirectory(Path.GetDirectoryName(shaderModule));
            File.Copy(Path.Combine(runtime, plugin + ".koefile"), shaderModule, true);
            environment["KOE_PREBOOT_SHADER_MODULE"] = shaderModule;
            environment["SOE_NATIVE_TEXTURE_CACHE_LIBRARY"] = Path.Combine(boot, "SoeTextureCacheD3D11.dll");
            environment["KOE_LEGENDARY_LATE_ROOT"] = Path.Combine(directory, "KOE-cache");
            environment["KOE_LEGENDARY_LATE_CATALOG"] = Path.Combine(boot, "cold-textures.tsv");
            environment["KOE_LEGENDARY_DEPTH24"] = "0";
            environment["KOE_LEGENDARY_NATIVE_MESH"] = "0";
            foreach (string feature in new[] {
                "SOE_CACHE_BOOT_ASSETS", "SOE_CACHE_PREPARE_AT_MENU", "SOE_CACHE_REHOME_FONTS",
                "SOE_CACHE_TRIM_DRIVER", "SOE_CACHE_TRIM_FIRST_FLIGHT", "SOE_CACHE_RETRIM_TEXTURES",
                "SOE_ORBIT_TEXTURE_RETRIM", "KOE_POTATO_GPU_ONLY_AFTER_DRAW",
                "KOE_LEGENDARY_PREBOOT_SHADERS", "KOE_LEGENDARY_SMALL_SCENE_CACHE",
                "KOE_LEGENDARY_EARLY_MESH", "KOE_LEGENDARY_VERTEX_BANK",
                "KOE_LEGENDARY_DENSE_VERTEX_BANK", "KOE_LEGENDARY_INDEX_BANK",
                "KOE_LEGENDARY_TEXTURE_RAM_BANK", "KOE_LEGENDARY_SHADER_OBJECT_BANK",
                "KOE_LEGENDARY_SHADER_PARAMETERS", "KOE_LEGENDARY_SWEEP_BANK"
            }) environment[feature] = "1";
        }

        private static string Inside(string root, string relative)
        {
            if (Path.IsPathRooted(relative))
                throw new InvalidDataException("Absolute paths are not allowed in a Potato profile.");
            string full = Path.GetFullPath(Path.Combine(root, relative));
            if (!full.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("A Potato recipe path leaves its cache.");
            return full;
        }

        private static void Snapshot(string source, string destination)
        {
            if (!Directory.Exists(source)) return;
            Directory.CreateDirectory(destination);
            foreach (string file in Directory.EnumerateFiles(source))
                LinkFile(file, Path.Combine(destination, Path.GetFileName(file)));
            foreach (string folder in Directory.EnumerateDirectories(source))
                Snapshot(folder, Path.Combine(destination, Path.GetFileName(folder)));
        }

        private static void CopyTree(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (string file in Directory.EnumerateFiles(source))
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
            foreach (string folder in Directory.EnumerateDirectories(source))
                CopyTree(folder, Path.Combine(destination, Path.GetFileName(folder)));
        }

        private static void LinkFile(string source, string target)
        {
            if (!File.Exists(target) && !CreateHardLinkW(target, source, IntPtr.Zero))
                throw new IOException("Could not link the stock file " + Path.GetFileName(source) +
                    " (" + Marshal.GetLastWin32Error() + ").");
        }

        private static void Junction(string link, string target)
        {
            if (Directory.Exists(link))
            {
                if ((File.GetAttributes(link) & FileAttributes.ReparsePoint) == 0)
                    throw new IOException("A cached user folder is not a junction: " + link);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(link));
            Directory.CreateDirectory(link);
            try
            {
                using (SafeFileHandle handle = CreateFileW(link, 0x40000000, 0, IntPtr.Zero,
                    3, 0x02200000, IntPtr.Zero))
                using (var buffer = new MemoryStream())
                using (var data = new BinaryWriter(buffer, Encoding.Unicode))
                {
                    byte[] substitute = Encoding.Unicode.GetBytes("\\??\\" + target);
                    byte[] display = Encoding.Unicode.GetBytes(target);
                    data.Write(0xa0000003u);
                    data.Write((ushort)(substitute.Length + display.Length + 12));
                    data.Write((ushort)0);
                    data.Write((ushort)0);
                    data.Write((ushort)substitute.Length);
                    data.Write((ushort)(substitute.Length + 2));
                    data.Write((ushort)display.Length);
                    data.Write(substitute);
                    data.Write((ushort)0);
                    data.Write(display);
                    data.Write((ushort)0);
                    byte[] request = buffer.ToArray();
                    if (handle.IsInvalid || !DeviceIoControl(handle, 0x000900a4, request,
                        request.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
                        throw new IOException("Could not link the user's " + Path.GetFileName(target) +
                            " folder (" + Marshal.GetLastWin32Error() + ").");
                }
            }
            catch
            {
                Directory.Delete(link);
                throw;
            }
        }

        private static string Digest(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool CreateHardLinkW(string file, string existing, IntPtr reserved);

        [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string file, uint access, uint share,
            IntPtr attributes, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32", ExactSpelling = true, SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle file, uint code, byte[] input,
            int inputSize, IntPtr output, int outputSize, out uint returned, IntPtr overlapped);

        [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int MessageBoxW(IntPtr window, string text, string title, uint flags);
    }
}
