using System;
#if !KOE_RETOOLED
using Soe.Menu;
#endif
using UnityEngine;
using Waterfall;

namespace WaterfallWork
{
#if !KOE_WATERFALL_COMPAT
    [KSPAddon(KSPAddon.Startup.Flight, false)]
#endif
    public sealed class MaterialBatchRuntime : MonoBehaviour
    {
        private const string LogPrefix = "[SOE Waterfall Material Batch] ";
#if KOE_RETOOLED
        internal static readonly bool EffectsEnabled = Koe.Retooled.RetooledOptions.Enabled("waterfall-effects");
#else
        internal static readonly bool EffectsEnabled = StartupOptions.Enabled(StartupOptions.WaterfallEffects);
#endif
        private static MaterialBatchBridge bridge;
        [ThreadStatic] private static Pending current;
#if !KOE_WATERFALL_COMPAT
        private static bool unavailable;
        private Pending lifetime;
#endif

        internal static void BindNativeBridge()
        {
            if (bridge == null) bridge = new MaterialBatchBridge();
        }

#if KOE_RETOOLED
        internal static void ReleaseNativeBridge()
        {
            if (bridge == null) return;
            bridge.Dispose();
            bridge = null;
        }
#endif

#if KOE_WATERFALL_COMPAT
        internal static void BindSceneLifecycle()
        {
            var host = new GameObject("KOE Waterfall");
            DontDestroyOnLoad(host);
            var runtime = host.AddComponent<MaterialBatchRuntime>();
            GameEvents.onGameSceneLoadRequested.Add(runtime.SceneRequested);
            Application.quitting += runtime.Quit;
        }

        private void SceneRequested(GameScenes scene)
        {
            CloseBatch();
            if (scene == GameScenes.FLIGHT)
            {
                current = new Pending(bridge, false);
                Debug.Log(LogPrefix + "activated");
            }
        }

        private static void CloseBatch()
        {
            var state = current;
            current = null;
            if (state == null) return;
            state.Flush();
            Report(state);
        }

        private void Quit()
        {
            GameEvents.onGameSceneLoadRequested.Remove(SceneRequested);
            Application.quitting -= Quit;
            CloseBatch();
            bridge.Dispose();
            bridge = null;
        }
#else
        private void Awake()
        {
            if (!EffectsEnabled || unavailable) return;
            try
            {
                BindNativeBridge();
                bool nativeSingleton = Environment.GetEnvironmentVariable("WATERFALL_MATERIAL_BATCH_SINGLETON") == "1";
                lifetime = new Pending(bridge, nativeSingleton);
                current = lifetime;
                Debug.Log(LogPrefix + "activated native_singleton=" + nativeSingleton);
            }
            catch (Exception error)
            {
                unavailable = true;
                Debug.LogError(LogPrefix + error.Message);
            }
        }

        private void OnDestroy()
        {
            var state = lifetime;
            if (state == null) return;
            lifetime = null;
            state.Flush();
            if (ReferenceEquals(current, state)) current = null;
            Report(state);
        }

        private void OnApplicationQuit()
        {
            OnDestroy();
            if (bridge == null) return;
            bridge.Dispose();
            bridge = null;
        }
#endif

        private static void Report(Pending state)
        {
            Debug.LogFormat(LogPrefix + "writes={0} batches={1} single_writes={2} max_batch={3} native_single_writes={4}",
                            state.WritesBatched, state.Batches, state.Singles, state.LargestBatch, state.NativeSingles);
        }

        public static void BeginEffect()
        {
            var state = current;
            if (state == null) return;
            if (state.Depth != 0) state.Flush();
            state.Depth++;
            state.AllowBatch = false;
        }

        public static void EndEffect()
        {
            var state = current;
            if (state == null) return;
            try
            {
                state.Flush();
            }
            finally
            {
                state.Depth--;
                state.AllowBatch = false;
            }
        }

        public static void UpdateIntegrator(EffectIntegrator integrator)
        {
            var state = current;
            if (state != null && state.Depth == 1)
            {
                // The built-in float integrator reads cached controller values. Other integrators
                // retain the original ordering and observe writes already committed to Material.
                state.AllowBatch = integrator != null && integrator.GetType() == typeof(EffectFloatIntegrator);
                if (!state.AllowBatch) state.Flush();
            }
            integrator.Update();
        }

        public static void SetRendererEnabled(Renderer renderer, bool enabled)
        {
            var state = current;
            if (state == null)
            {
                renderer.enabled = enabled;
                return;
            }
            state.Flush();
            bool previous = state.AllowBatch;
            state.AllowBatch = false;
            try { renderer.enabled = enabled; }
            finally { state.AllowBatch = previous; }
        }

        public static void SetFloat(Material material, int property, float value)
        {
            var state = current;
            if (state == null || !state.AllowBatch || material == null)
            {
                if (state != null) state.Flush();
                material.SetFloat(property, value);
                return;
            }
            state.Append(material, property, value);
        }

        private sealed unsafe class Pending
        {
            private const int Capacity = 32;
            private readonly NativeMaterialWrite[] rows = new NativeMaterialWrite[Capacity];
            private readonly Material[] roots = new Material[Capacity];
            private readonly MaterialBatchBridge bridge;
            private readonly bool useNativeSingleton;
            internal int Depth, WritesBatched, Batches, Singles, LargestBatch, NativeSingles;
            internal bool AllowBatch;
            private int count;

            internal Pending(MaterialBatchBridge binding, bool useNativeSingleton)
            {
                bridge = binding;
                this.useNativeSingleton = useNativeSingleton;
            }

            internal void Append(Material material, int property, float value)
            {
                if (count == Capacity) Flush();
                roots[count] = material;
                rows[count] = new NativeMaterialWrite { Property = property, Value = value };
                count++;
            }

            internal void Flush()
            {
                int length = count;
                if (length == 0) return;
                count = 0;
                if (length == 1 && !useNativeSingleton)
                {
                    var material = roots[0];
                    roots[0] = null;
                    material.SetFloat(rows[0].Property, rows[0].Value);
                    Singles++;
                    return;
                }
                try
                {
                    if (WriteNative(length))
                    {
                        if (length == 1)
                        {
                            Singles++;
                            NativeSingles++;
                        }
                        else
                        {
                            WritesBatched += length;
                            Batches++;
                            LargestBatch = Math.Max(LargestBatch, length);
                        }
                    }
                    else
                    {
                        for (int i = 0; i < length; i++)
                            roots[i].SetFloat(rows[i].Property, rows[i].Value);
                        Singles += length;
                    }
                }
                finally
                {
                    Array.Clear(roots, 0, length);
                }
            }

            private bool WriteNative(int length)
            {
                Material previous = null;
                IntPtr target = IntPtr.Zero;
                for (int i = 0; i < length; i++)
                {
                    var material = roots[i];
                    if (!ReferenceEquals(material, previous))
                    {
                        target = bridge.MakeWrite(material, rows[i].Property, rows[i].Value).Target;
                        if (target == IntPtr.Zero) return false;
                        previous = material;
                    }
                    rows[i].Target = target;
                }
                fixed (NativeMaterialWrite* entries = rows) return bridge.Write(entries, length);
            }
        }
    }
}
