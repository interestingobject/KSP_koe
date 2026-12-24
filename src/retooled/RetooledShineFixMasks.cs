using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using KSP.Retooled.Fixes.Textures;
using Soe.Menu;
using UnityEngine;

namespace Koe.Retooled
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class RetooledShineFixMasks : MonoBehaviour
    {
        private const string Owner = "koe.retooled.shinefix.dormant-masks";
        private static readonly HashSet<string> Eligible = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly object AdmissionGate = new object();
        private static readonly ConcurrentDictionary<string, Deferred> Pending =
            new ConcurrentDictionary<string, Deferred>(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, byte> CacheFiles =
            new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        private sealed class EnumerationScope
        {
            internal readonly int Route;
            internal EnumerationScope(int route) { Route = route; }
        }
        private static readonly ConditionalWeakTable<object, EnumerationScope> Scopes =
            new ConditionalWeakTable<object, EnumerationScope>();
        private static readonly MethodInfo EnumerateFiles = AccessTools.DeclaredMethod(typeof(UrlDir), "GetFiles",
            new[] { typeof(UrlDir.FileType) });
        private static FieldInfo usedEntries;
        private static MethodInfo textureAdded;
        private static Func<TexturePipeline.Item, FileStream, ConvertedTexture> convert;
        private static int gameThread;
        private static MethodBase loadIterator;
        private static int loaderDeferred, pipelineDeferred;
        private static long deferredBytes;

        private sealed class Deferred
        {
            internal UrlDir.UrlFile File;
            internal TexturePipeline.Item Item;
            internal TextureCache.SourceStamp Stamp;
            internal string Cache;
            internal int Bytes;
        }

        public static int DeferredCount { get { return Pending.Count; } }
        public static long DeferredBytes { get { return Interlocked.Read(ref deferredBytes); } }

        private void Awake()
        {
            var harmony = new Harmony(Owner);
            try
            {
                string root = Path.GetFullPath(Path.Combine(KSPUtil.ApplicationRootPath, "GameData"));
                string shineFix = Path.Combine(root, "000_ShineFixDynamic");
                if (!RetooledOptions.Enabled("texture-route") || !Directory.Exists(shineFix) ||
                    AccessTools.TypeByName("ShineFix.IntegrationFileProbe") == null)
                    return;
                BuildAdmission(root, shineFix);
                if (Eligible.Count == 0) return;
                Debug.Log("[KOE Retooled ShineFix Masks] Reviewed " + Eligible.Count + " absent-integration PNG masks.");

                var pipeline = AccessTools.DeclaredMethod(typeof(GameDatabase), "PipelineTextures");
                var loading = AccessTools.DeclaredMethod(typeof(GameDatabase), "LoadObjects");
                var loader = loading == null ? null : AccessTools.EnumeratorMoveNext(loading);
                var filesIterator = EnumerateFiles == null ? null : AccessTools.EnumeratorMoveNext(EnumerateFiles);
                var lookup = AccessTools.DeclaredMethod(typeof(GameDatabase), "GetTextureInfo", new[] { typeof(string) });
                var exists = AccessTools.DeclaredMethod(typeof(GameDatabase), "ExistsTexture", new[] { typeof(string) });
                textureAdded = AccessTools.DeclaredMethod(typeof(GameDatabase), "TextureAdded");
                var dispose = AccessTools.DeclaredMethod(typeof(TexturePipeline), "Dispose");
                var decoder = AccessTools.DeclaredMethod(typeof(TexturePipeline), "Convert");
                usedEntries = AccessTools.DeclaredField(typeof(TexturePipeline), "usedEntries");
                if (usedEntries == null ||
                    usedEntries.FieldType != typeof(ConcurrentDictionary<string, byte>) ||
                    !Review(EnumerateFiles, "BCDC473DCF7FEB5634F31F1C14BA556985474A0ED49DCF381721253E78CA08E4") ||
                    !Review(filesIterator, "C5D9918F60F825DA4C1F554D13833A8070F7BCE3FCEA4E3F99B7B080511E02FA") ||
                    !Review(pipeline, "0576D8511E0303A28DBD0EEFDA3FBE8BD2474DC2A3221E0F11430F0C922415EA") ||
                    !Review(loader, "B047EB8154E52796DD2FD68FB025FDB5B52BDC7B1AD9E50B7DDD6C8D71427479") ||
                    !Review(lookup, "147937A81BC9BFDD32163D24DA189B6215AA6115EF951FF7D9B22204AEBE52CE") ||
                    !Review(exists, "7EC9986036DF88AF15337CDE398FB8CC8DF28A94C14FBFB5614EADBEFAAA8572") ||
                    !Review(textureAdded, "00E51AEBB185CA9E16DCBD4E5CCC36B422B152A0B556592ABA06A02D73A2092B") ||
                    !Review(dispose, "CD8BBCAA56D41D7B687A343752F535A8C35FA87964385E9A35E9B128BA1DA334") ||
                    !Review(decoder, "F806B7A93530C149372BA91390BFB973A3A58D8DCE677246A44BD1390342EBDC"))
                    return;
                convert = (Func<TexturePipeline.Item, FileStream, ConvertedTexture>)
                    Delegate.CreateDelegate(typeof(Func<TexturePipeline.Item, FileStream, ConvertedTexture>), decoder);
                gameThread = Thread.CurrentThread.ManagedThreadId;
                loadIterator = loader;
                harmony.Patch(filesIterator, transpiler: Hook(nameof(FilterEnumeration)));
                harmony.Patch(lookup, prefix: Hook(nameof(BeforeLookup)));
                harmony.Patch(exists, prefix: Hook(nameof(BeforeLookup)));
                harmony.Patch(dispose, prefix: Hook(nameof(PreserveDeferredCache)));
                Debug.Log("[KOE Retooled ShineFix Masks] Cache-backed deferral enabled.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                Debug.LogWarning("[KOE Retooled ShineFix Masks] " + error);
            }
            finally { Destroy(this); }
        }

        private static HarmonyMethod Hook(string name) { return new HarmonyMethod(typeof(RetooledShineFixMasks), name); }

        private static bool Review(MethodBase method, string contract)
        {
            return MethodContract.Matches(method, contract) && Harmony.GetPatchInfo(method) == null;
        }

        private static void BuildAdmission(string root, string shineFix)
        {
            foreach (string folder in Directory.EnumerateDirectories(shineFix))
            {
                string integrationPath = Path.Combine(folder, "Integration.cfg");
                string opticsPath = Path.Combine(folder, "Optics.cfg");
                string masks = Path.Combine(folder, "Masks");
                if (!File.Exists(integrationPath) || !File.Exists(opticsPath) || !Directory.Exists(masks)) continue;
                var integration = ConfigNode.Load(integrationPath, true);
                var node = integration == null || integration.nodes.Count != 1 ? null :
                    integration.GetNode("SHINEFIX_INTEGRATION");
                if (node == null) continue;
                string id = node.GetValue("id");
                var files = node.GetValues("file");
                if (string.IsNullOrEmpty(id) || files.Length == 0 || !files.All(path => Absent(root, path))) continue;
                var optics = ConfigNode.Load(opticsPath, true);
                if (optics == null || optics.nodes.Count == 0) continue;
                bool exclusivelyOwned = true;
                foreach (ConfigNode profile in optics.nodes)
                {
                    string needs = profile.GetValue("needs");
                    if (profile.name != "SHINEFIX_PROFILE" || needs == null ||
                        !needs.Split(',').Any(part => string.Equals(part.Trim(), id, StringComparison.OrdinalIgnoreCase)))
                    {
                        exclusivelyOwned = false;
                        break;
                    }
                }
                if (!exclusivelyOwned) continue;
                foreach (var group in Directory.EnumerateFiles(masks).GroupBy(Path.GetFileNameWithoutExtension,
                    StringComparer.OrdinalIgnoreCase))
                {
                    var siblings = group.Take(2).ToArray();
                    string path = siblings.Length == 1 ? siblings[0] : null;
                    if (path != null && string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
                        Eligible.Add(Path.GetFullPath(path));
                }
            }
        }

        private static bool Absent(string root, string path)
        {
            if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) ||
                path.Split('/', '\\').Any(part => part == "..")) return false;
            string name = Path.GetFileName(path);
            string directory = Path.Combine(root, Path.GetDirectoryName(path));
            if (name.Length == 0 || directory.IndexOfAny(new[] { '*', '?' }) >= 0) return false;
            return !Directory.Exists(directory) || !Directory.EnumerateFiles(directory, name)
                .Any(file => new FileInfo(file).Length > 0);
        }

        private static IEnumerable<CodeInstruction> FilterEnumeration(IEnumerable<CodeInstruction> source)
        {
            var code = source.ToList();
            var fileType = AccessTools.PropertyGetter(typeof(UrlDir.UrlFile), "fileType");
            int match = code.FindIndex(instruction => instruction.Calls(fileType));
            if (match < 0 || match + 7 >= code.Count ||
                code[match - 1].opcode != OpCodes.Ldloc_3 ||
                code[match + 3].opcode != OpCodes.Bne_Un_S ||
                code[match + 4].opcode != OpCodes.Ldarg_0 ||
                code[match + 4].labels.Count != 0 || code[match + 4].blocks.Count != 0)
                throw new InvalidOperationException("Unexpected URL texture iterator");
            code.InsertRange(match + 4, new[] {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldloc_3),
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(RetooledShineFixMasks), nameof(ShouldDefer))),
                new CodeInstruction(OpCodes.Brtrue, code[match + 3].operand)
            });
            return code;
        }

        private static bool ShouldDefer(object iterator, UrlDir.UrlFile file)
        {
            if (file.fileExtension != "png" || file.parent.name != "Masks" ||
                !Eligible.Contains(Path.GetFullPath(file.fullPath))) return false;
            int route = Scopes.GetValue(iterator, IdentifyScope).Route;
            if (route == 0 || !Admit(file)) return false;
            if (route == 1) Interlocked.Increment(ref loaderDeferred);
            else Interlocked.Increment(ref pipelineDeferred);
            return true;
        }

        private static EnumerationScope IdentifyScope(object iterator)
        {
            var frames = new System.Diagnostics.StackTrace(false).GetFrames();
            if (frames != null)
            {
                foreach (var frame in frames)
                {
                    var caller = frame.GetMethod();
                    if (caller == loadIterator) return new EnumerationScope(1);
                    if (caller != null && caller.DeclaringType == typeof(TexturePipeline) &&
                        caller.Name == "Enumerate") return new EnumerationScope(2);
                }
            }
            return new EnumerationScope(0);
        }

        private static bool Admit(UrlDir.UrlFile file)
        {
            lock (AdmissionGate) return AdmitLocked(file);
        }

        private static bool AdmitLocked(UrlDir.UrlFile file)
        {
            Deferred old;
            if (Pending.TryGetValue(file.url, out old) && ReferenceEquals(old.File, file)) return true;
            if (old != null) Retire(file.url, old);
            try
            {
                string fullPath = new FileInfo(file.fullPath).FullName;
                var item = TexturePipeline.ItemFor(fullPath, file.url + "." + file.fileExtension, file.fileExtension);
                if (item == null || !item.convert) return false;
                string cache = TextureCache.EntryPath(item.relativePath);
                TextureCache.SourceStamp stamp;
                using (var stream = File.OpenRead(fullPath)) stamp = TextureCache.Stamp(stream, fullPath);
                var header = TextureCache.TryReadHeader(cache, stamp, item.kind, (int)item.variant);
                if (header == null) return false;
                int bytes = header.length;
                header.Release();
                var entry = new Deferred { File = file, Item = item, Stamp = stamp, Cache = cache, Bytes = bytes };
                if (Pending.TryAdd(file.url, entry))
                    Interlocked.Add(ref deferredBytes, bytes);
                CacheFiles.TryAdd(Path.GetFileName(cache), 0);
                return true;
            }
            catch (Exception) { return false; }
        }

        private static void PreserveDeferredCache(TexturePipeline __instance)
        {
            var used = (ConcurrentDictionary<string, byte>)usedEntries.GetValue(__instance);
            foreach (string file in CacheFiles.Keys) used.TryAdd(file, 0);
            Debug.Log("[KOE Retooled ShineFix Masks] Pending=" + DeferredCount + " nominal bytes=" + DeferredBytes +
                " loader skips=" + loaderDeferred + " pipeline skips=" + pipelineDeferred);
        }

        private static void BeforeLookup(GameDatabase __instance, string __0)
        {
            if (__0 == null || Thread.CurrentThread.ManagedThreadId != gameThread) return;
            Deferred deferred;
            if (!Pending.TryGetValue(__0, out deferred)) return;
            if (__instance.databaseTexture.Any(entry => entry.name == __0))
            {
                Retire(__0, deferred);
                return;
            }
            ConvertedTexture data = null;
            Texture2D texture = null;
            GameDatabase.TextureInfo info = null;
            try
            {
                var item = deferred.Item;
                data = TextureCache.TryRead(deferred.Cache, deferred.Stamp, item.kind, (int)item.variant);
                if (data == null)
                    using (var stream = File.OpenRead(item.fullPath)) data = convert(item, stream);
                if (data == null) throw new InvalidDataException("Deferred texture conversion failed");
                if (item.readable.HasValue) data.readable = item.readable.Value;
                texture = data.CreateTexture();
                texture.name = __0;
                info = new GameDatabase.TextureInfo(deferred.File, texture,
                    (item.variant & TextureVariant.NormalMap) != 0, data.readable, true) { name = __0 };
                __instance.databaseTexture.Add(info);
                textureAdded.Invoke(__instance, new object[] { info });
                texture = null;
                Retire(__0, deferred);
                Debug.Log("[KOE Retooled ShineFix Masks] Restored " + __0);
            }
            catch (Exception error)
            {
                if (info != null) __instance.databaseTexture.Remove(info);
                if (texture != null) Destroy(texture);
                Debug.LogWarning("[KOE Retooled ShineFix Masks] " + __0 + ": " + error.GetBaseException().Message);
            }
            finally { data?.Release(); }
        }

        private static void Retire(string url, Deferred entry)
        {
            lock (AdmissionGate)
            {
                Deferred current;
                if (Pending.TryGetValue(url, out current) && ReferenceEquals(current, entry) &&
                    Pending.TryRemove(url, out current))
                    Interlocked.Add(ref deferredBytes, -entry.Bytes);
            }
        }

    }
}
