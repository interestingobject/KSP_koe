using System;
#if !KOE_RETOOLED
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using UnityEngine;
#endif

namespace Soe.Menu
{
#if !KOE_RETOOLED
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class CollisionBodyCacheStartup : MonoBehaviour
    {
        private bool subscribed;

        private IEnumerator Start()
        {
            yield return null;
            subscribed = CollisionBodyCache.Install();
            if (subscribed)
            {
                GameEvents.onGameSceneLoadRequested.Add(SceneRequested);
                DontDestroyOnLoad(gameObject);
            }
            else StartupOptions.Disarm(this);
        }

        private void SceneRequested(GameScenes scene) { CollisionBodyCache.Release(scene); }

        private void OnDestroy()
        {
            if (!subscribed) return;
            GameEvents.onGameSceneLoadRequested.Remove(SceneRequested);
            CollisionBodyCache.Release(GameScenes.MAINMENU);
        }
    }
#endif

    internal static class CollisionBodyCache
    {
#if KOE_RETOOLED
        internal static string UnavailableReason { get { return "Requires the KSP 1.12.5 collision manager."; } }
        internal static string RunningStatus { get { return null; } }
#else
        private const string Owner = "koe.experimental.collision-body-cache";
        private const string UpdateContract = "B05ACB86018737B6B5A963C6491C4B41548A83386EB217B8E6962EA92CE3BD79";
        private const string CollectContract = "E4EBF8C6D0D4881BA86AD35D001B04EEBA64F5B131AF49328004F7507512D4CE";

        private struct Slot
        {
            internal Collider Collider;
            internal Rigidbody Body;
        }

        private static Slot[] slots;
        private static Collider lastFirst;
        private static Rigidbody lastFirstBody;
        private static MethodInfo target, collect, bodyGetter, ignore;
        private static string unavailable;
        private static int mainThread;
        private static bool installed, active, processed, ownershipChecked, availabilityChecked;

        internal static string UnavailableReason
        {
            get
            {
                if (!availabilityChecked) CheckTargets();
                return unavailable;
            }
        }
        internal static string RunningStatus
        {
            get { return installed && unavailable == null ? processed ? "Ran on this flight." : "Waiting for a collision refresh." : null; }
        }

        private static bool ForeignOwner(MethodInfo method)
        {
            var patches = Harmony.GetPatchInfo(method);
            return patches != null && patches.Owners.Any(owner => owner != Owner);
        }

        private static string CheckAvailability()
        {
            if (!StartupOptions.Enabled("physics")) return "Enable Physics & Aerodynamics and restart KSP.";
            if (!MethodContract.Matches(target, UpdateContract) || !MethodContract.Matches(collect, CollectContract) || bodyGetter == null || ignore == null)
                return "Requires the reviewed stock collision refresh.";
            if (new[] { target, collect, bodyGetter, ignore }.Any(ForeignOwner))
                return "Another plugin modifies the stock collision refresh.";
            return null;
        }

        private static void CheckTargets()
        {
            target = AccessTools.DeclaredMethod(typeof(CollisionManager), "UpdatePartCollisionIgnores");
            collect = AccessTools.DeclaredMethod(typeof(CollisionManager), "GetAllVesselColliders");
            bodyGetter = AccessTools.PropertyGetter(typeof(Collider), "attachedRigidbody");
            ignore = AccessTools.DeclaredMethod(typeof(Physics), "IgnoreCollision", new[] { typeof(Collider), typeof(Collider), typeof(bool) });
            unavailable = CheckAvailability();
            availabilityChecked = true;
        }

        internal static bool Install()
        {
            if (!StartupOptions.Enabled(StartupOptions.CollisionBodyCache)) return false;
            CheckTargets();
            if (unavailable != null) return false;
            var harmony = new Harmony(Owner);
            try
            {
                mainThread = Thread.CurrentThread.ManagedThreadId;
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(CollisionBodyCache), nameof(Begin)),
                    transpiler: new HarmonyMethod(typeof(CollisionBodyCache), nameof(ReplaceReads)),
                    finalizer: new HarmonyMethod(typeof(CollisionBodyCache), nameof(End)));
                installed = true;
                return true;
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                unavailable = "Collision body cache could not start. See KSP.log.";
                Debug.LogWarning("[KOE Collision Bodies] " + error.GetBaseException());
                return false;
            }
        }

        private static void Begin()
        {
            if (Thread.CurrentThread.ManagedThreadId != mainThread) return;
            if (active)
            {
                active = false;
                Clear();
                return;
            }
            var vessel = FlightGlobals.ActiveVessel;
            if (unavailable != null || vessel == null || vessel.parts.Count < 160) return;
            if (!ownershipChecked)
            {
                unavailable = CheckAvailability();
                ownershipChecked = true;
                if (unavailable != null) return;
            }
            int capacity = vessel.parts.Count >= 768 ? 4096 : 2048;
            if (slots == null || slots.Length < capacity) slots = new Slot[capacity];
            active = true;
        }

        private static Exception End(Exception __exception)
        {
            if (Thread.CurrentThread.ManagedThreadId != mainThread || !active) return __exception;
            active = false;
            if (__exception == null && !processed && !ReferenceEquals(lastFirst, null))
            {
                processed = true;
                Debug.Log("[KOE Collision Bodies] Collider body cache completed.");
            }
            Clear();
            return __exception;
        }

        private static void Clear()
        {
            lastFirst = null;
            lastFirstBody = null;
            if (slots != null) Array.Clear(slots, 0, slots.Length);
        }

        internal static void Release(GameScenes scene)
        {
            active = processed = ownershipChecked = false;
            Clear();
            slots = null;
            if (scene == GameScenes.FLIGHT) unavailable = CheckAvailability();
        }

        private static Rigidbody ReadFirst(Collider collider)
        {
            if (!active || ReferenceEquals(collider, null)) return collider.attachedRigidbody;
            if (ReferenceEquals(lastFirst, collider)) return lastFirstBody;
            lastFirst = collider;
            lastFirstBody = Lookup(collider);
            return lastFirstBody;
        }

        private static Rigidbody ReadSecond(Collider collider)
        {
            return !active || ReferenceEquals(collider, null) ? collider.attachedRigidbody : Lookup(collider);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Rigidbody Lookup(Collider collider)
        {
            uint hash = unchecked((uint)collider.GetHashCode() * 0x9e3779b9u);
            ref Slot slot = ref slots[(int)(hash ^ (hash >> 16)) & (slots.Length - 1)];
            if (ReferenceEquals(slot.Collider, collider)) return slot.Body;
            Rigidbody body = collider.attachedRigidbody;
            slot = new Slot { Collider = collider, Body = body };
            return body;
        }

        private static IEnumerable<CodeInstruction> ReplaceReads(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var reads = code.Where(instruction => instruction.Calls(bodyGetter)).ToArray();
            if (reads.Length != 2) throw new InvalidOperationException("Unexpected collider body access order.");
            reads[0].opcode = reads[1].opcode = OpCodes.Call;
            reads[0].operand = AccessTools.DeclaredMethod(typeof(CollisionBodyCache), nameof(ReadFirst));
            reads[1].operand = AccessTools.DeclaredMethod(typeof(CollisionBodyCache), nameof(ReadSecond));
            return code;
        }
#endif
    }
}
