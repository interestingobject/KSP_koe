using System;
using System.Collections;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockLegendaryPcmStream : MonoBehaviour
{
    private const string Owner = "koe.legendary.pcm";
    private static string stockSounds;
    private static readonly PropertyInfo Result = AccessTools.DeclaredProperty(typeof(DatabaseLoader<AudioClip>), "obj");
    private static readonly PropertyInfo Success = AccessTools.DeclaredProperty(typeof(DatabaseLoader<AudioClip>), "successful");
    private Harmony harmony;

    private sealed class Pcm
    {
        private readonly MemoryMappedFile file;
        private readonly MemoryMappedViewAccessor view;
        private readonly long dataOffset;
        private readonly int bytes;
        private readonly bool floating;
        private readonly int totalSamples;
        private int position;
        private long callbacks;

        public readonly int Frames;
        public readonly int Channels;
        public readonly int Frequency;
        public long Callbacks => Interlocked.Read(ref callbacks);
        public long FullDecodeBytes => (long)totalSamples * sizeof(float);

        public Pcm(string path)
        {
            long dataBytes = 0;
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length < 44 || reader.ReadUInt32() != 0x46464952)
                    throw new InvalidDataException("Expected a RIFF file");
                reader.ReadUInt32();
                if (reader.ReadUInt32() != 0x45564157) throw new InvalidDataException("Expected a WAVE file");
                int block = 0;
                while (stream.Position <= stream.Length - 8)
                {
                    uint kind = reader.ReadUInt32();
                    uint length = reader.ReadUInt32();
                    long start = stream.Position;
                    if (length > stream.Length - start) throw new InvalidDataException("Truncated WAV chunk");
                    if (kind == 0x20746d66 && length >= 16)
                    {
                        int format = reader.ReadUInt16();
                        Channels = reader.ReadUInt16();
                        Frequency = checked((int)reader.ReadUInt32());
                        reader.ReadUInt32();
                        block = reader.ReadUInt16();
                        int bits = reader.ReadUInt16();
                        floating = format == 3 && bits == 32;
                        if (!floating && (format != 1 || (bits != 16 && bits != 24)))
                            throw new InvalidDataException("Unsupported WAV coding");
                        bytes = bits / 8;
                    }
                    else if (kind == 0x61746164 && dataBytes == 0)
                    {
                        dataOffset = start;
                        dataBytes = length;
                    }
                    if (block != 0 && dataBytes != 0) break;
                    stream.Position = start + length + (length & 1);
                }
                if ((Channels != 1 && Channels != 2) || Frequency < 8000 || Frequency > 96000 ||
                    bytes == 0 || block != bytes * Channels || dataBytes % block != 0 || dataBytes == 0)
                    throw new InvalidDataException("Invalid PCM format");
                Frames = checked((int)(dataBytes / block));
                totalSamples = checked(Frames * Channels);
            }
            file = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            try { view = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read); }
            catch { file.Dispose(); throw; }
        }

        public unsafe void Read(float[] buffer)
        {
            Interlocked.Increment(ref callbacks);
            var handle = view.SafeMemoryMappedViewHandle;
            byte* mapped = null;
            var start = Volatile.Read(ref position);
            var count = Math.Min(buffer.Length, totalSamples - start);
            try
            {
                handle.AcquirePointer(ref mapped);
                byte* input = mapped + view.PointerOffset + dataOffset + (long)start * bytes;
                if (floating)
                {
                    for (int i = 0; i < count; ++i, input += 4) buffer[i] = *(float*)input;
                }
                else if (bytes == 2)
                {
                    for (int i = 0; i < count; ++i, input += 2)
                        buffer[i] = (short)(input[0] | input[1] << 8) * (1f / 32768);
                }
                else
                {
                    for (int i = 0; i < count; ++i, input += 3)
                    {
                        int sample = (input[0] | input[1] << 8 | input[2] << 16) << 8 >> 8;
                        buffer[i] = sample * (1f / 8388608);
                    }
                }
            }
            finally { if (mapped != null) handle.ReleasePointer(); }
            if (count < buffer.Length) Array.Clear(buffer, count, buffer.Length - count);
            Interlocked.CompareExchange(ref position, start + count, start);
        }

        public void Seek(int frame) => Volatile.Write(ref position, Math.Max(0, Math.Min(frame, Frames)) * Channels);
    }

    private void Awake()
    {
        if (Environment.GetEnvironmentVariable("KOE_LEGENDARY_PREBOOT_SHADERS") != "1" ||
            typeof(GameDatabase).Module.ModuleVersionId != new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba"))
        {
            Destroy(this);
            return;
        }
        stockSounds = Path.GetFullPath(Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "Squad")) +
            Path.DirectorySeparatorChar;
        var target = AccessTools.DeclaredMethod(typeof(DatabaseLoaderAudio), "Load");
        if (target == null || Result == null || Success == null || target.ReturnType != typeof(IEnumerator))
            throw new InvalidOperationException("The legacy stock audio loader differs from the lab fixture");
        harmony = new Harmony(Owner);
        harmony.Patch(target, prefix: new HarmonyMethod(typeof(StockLegendaryPcmStream), nameof(Load)));
        DontDestroyOnLoad(gameObject);
    }

    public static bool Load(DatabaseLoaderAudio __instance, UrlDir.UrlFile __0, FileInfo __1, ref IEnumerator __result)
    {
        string path = __1.FullName;
        bool waves = __1.Extension.Equals(".wav", StringComparison.OrdinalIgnoreCase) && __1.Length >= 256 * 1024 &&
            (path.StartsWith(Path.Combine(stockSounds, "Sounds") + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase) ||
             path.StartsWith(Path.Combine(stockSounds, "Alarms", "Sounds") + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase));
        if (!waves) return true;
        AudioClip clip;
        try
        {
            var source = new Pcm(path);
            clip = AudioClip.Create(__0.url, source.Frames, source.Channels, source.Frequency, true, source.Read, source.Seek);
            if (clip == null) return true;
        }
        catch (InvalidDataException) { return true; }
        catch (IOException) { return true; }
        catch (NotSupportedException) { return true; }
        __result = Publish(__instance, clip);
        return false;
    }

    private static IEnumerator Publish(DatabaseLoaderAudio loader, AudioClip clip)
    {
        Result.SetValue(loader, clip, null);
        Success.SetValue(loader, true, null);
        yield break;
    }

    private void OnDestroy()
    {
        if (harmony == null) return;
        harmony.UnpatchAll(Owner);
    }
}
