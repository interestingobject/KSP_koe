#if !KOE_RETOOLED
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class PotatoAudioBacking : MonoBehaviour
    {
        private static readonly Guid Stock = new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba");
        private readonly List<AudioClip> builder = new List<AudioClip>();
        private readonly List<AudioClip> ambience = new List<AudioClip>();
        private bool subscribed;
        private GameScenes requested;
        private Coroutine retirement;

        private void Awake()
        {
            if (!StartupOptions.PotatoModeEnabled || typeof(GameSettings).Assembly.ManifestModule.ModuleVersionId != Stock)
            {
                Destroy(this);
                return;
            }

            try
            {
                var matching = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
                foreach (var clip in Resources.FindObjectsOfTypeAll<AudioClip>())
                {
                    if (clip == null || clip.loadType != AudioClipLoadType.DecompressOnLoad ||
                        clip.channels != 2 || !MatchesStockClip(clip))
                        continue;
                    bool prepared = StartupOptions.ActivePotatoProfile == PotatoProfile.V256R1024 &&
                                    !clip.preloadAudioData && clip.loadState == AudioDataLoadState.Unloaded;
                    if (clip.loadState != AudioDataLoadState.Loaded && !prepared)
                        continue;
                    matching[clip.name] = matching.ContainsKey(clip.name) ? null : clip;
                    if (prepared) Debug.Log("[KOE Potato Mode] Startup audio remains deferred: " + clip.name);
                }

                foreach (var pair in matching)
                {
                    var clip = pair.Value;
                    if (clip == null) continue;
                    var group = pair.Key.StartsWith("Mus_KSP_MissionBuilder", StringComparison.Ordinal) ? builder : ambience;
                    group.Add(clip);
                    Retire(clip);
                }
                if (builder.Count == 0 && ambience.Count == 0)
                {
                    Destroy(this);
                    return;
                }
                DontDestroyOnLoad(gameObject);
                requested = HighLogic.LoadedScene;
                GameEvents.onGameSceneLoadRequested.Add(SceneSwitch);
                GameEvents.onLevelWasLoadedGUIReady.Add(SceneReady);
                subscribed = true;
            }
            catch (Exception error)
            {
                Restore(builder);
                Restore(ambience);
                Debug.LogWarning("[KOE Potato Mode] Early audio release interrupted: " + error.Message);
                Destroy(this);
            }
        }

        private static bool MatchesStockClip(AudioClip clip)
        {
            float seconds;
            int frequency;
            switch (clip.name)
            {
                case "Mus_KSP_MissionBuilder01_Final": seconds = 96f; frequency = 44100; break;
                case "Mus_KSP_MissionBuilder02_Final": seconds = 138.667f; frequency = 44100; break;
                case "Mus_KSP_MissionBuilder03_Final": seconds = 157.709f; frequency = 44100; break;
                case "KSP_SpaceCenterAmbienceDay": seconds = 62.186f; frequency = 48000; break;
                case "KSP_SpaceCenterAmbienceNight": seconds = 89.346f; frequency = 48000; break;
                default: return false;
            }
            return clip.frequency == frequency && Mathf.Abs(clip.length - seconds) < 0.02f;
        }

        private void SceneSwitch(GameScenes scene)
        {
            requested = scene;
            if (retirement != null)
            {
                StopCoroutine(retirement);
                retirement = null;
            }
            if (scene == GameScenes.SPACECENTER)
                Restore(ambience);
            if (scene == GameScenes.MISSIONBUILDER)
                Restore(builder);
        }

        private static void Restore(List<AudioClip> clips)
        {
            foreach (var clip in clips)
                if (clip != null && clip.loadState == AudioDataLoadState.Unloaded)
                    clip.LoadAudioData();
        }

        private void SceneReady(GameScenes scene)
        {
            if (scene != requested) return;
            if (retirement != null) StopCoroutine(retirement);
            retirement = StartCoroutine(RetireAfterTransition(scene));
        }

        private IEnumerator RetireAfterTransition(GameScenes scene)
        {
            yield return new WaitForSecondsRealtime(1);
            retirement = null;
            if (scene != requested || scene != HighLogic.LoadedScene) yield break;

            var playing = new HashSet<AudioClip>();
            foreach (var source in Resources.FindObjectsOfTypeAll<AudioSource>())
                if (source != null && source.isPlaying && source.clip != null)
                    playing.Add(source.clip);

            if (scene != GameScenes.SPACECENTER)
                foreach (var clip in ambience)
                    if (!playing.Contains(clip)) Retire(clip);
            if (scene != GameScenes.MISSIONBUILDER)
                foreach (var clip in builder)
                    if (!playing.Contains(clip)) Retire(clip);
        }

        private static void Retire(AudioClip clip)
        {
            if (clip != null && clip.loadState == AudioDataLoadState.Loaded && clip.UnloadAudioData())
                Debug.Log("[KOE Potato Mode] Deferred audio backing: " + clip.name);
        }

        private void OnDestroy()
        {
            if (!subscribed) return;
            GameEvents.onGameSceneLoadRequested.Remove(SceneSwitch);
            GameEvents.onLevelWasLoadedGUIReady.Remove(SceneReady);
        }
    }
}
#endif
