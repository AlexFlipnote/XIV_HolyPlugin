using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace HoliestFluffiness;

// One output device and one mixer for every sound the plugin plays. Files are decoded once into the
// mixer's format and cached, so a sound costs a buffer copy instead of a thread, a decoder and a
// device each. The device only runs while something is playing: with no inputs left the mixer
// reports end of stream, playback stops, and nothing wakes until the next sound.
internal static class SoundEngine
{
    private static IPluginLog? log;

    // The Label{.ext,.ext} syntax groups every format under one file-picker entry
    internal const string FileFilter =
        "Sound files (.wav/mp3/ogg/flac){.wav,.mp3,.ogg,.flac},All files{.*}";

    private static readonly WaveFormat MixFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

    private static readonly object gate = new();
    private static bool shutDown;
    private static MixingSampleProvider? mixer;
    private static DirectSoundOut? output;

    // Decoded samples by path, invalidated when the file changes on disk
    private sealed record Decoded(float[] Samples, DateTime WriteTimeUtc);
    private static readonly Dictionary<string, Decoded> cache = new(StringComparer.OrdinalIgnoreCase);
    private static long cachedFloats;
    private const long MaxCachedFloats = 8 * 1024 * 1024; // 32 MB of float samples

    // A multi-hit crit can trigger the same sound many times in one frame; stacking identical copies
    // only makes it louder, so repeats inside this window are dropped
    private const long RepeatWindowMs = 50;
    private static readonly Dictionary<string, long> lastPlayed = new(StringComparer.OrdinalIgnoreCase);

    // Bundled sounds live next to the plugin dll; set once at load so callers only name the file
    private static string baseDir = "";

    internal static void Initialize(IPluginLog pluginLog, string pluginDir)
    {
        log     = pluginLog;
        baseDir = pluginDir;
    }

    // A user-picked file wins; otherwise the bundled default, relative to the plugin folder
    internal static string Resolve(string configPath, string defaultRelative) =>
        string.IsNullOrEmpty(configPath) ? Path.Combine(baseDir, defaultRelative) : configPath;

    internal static void PlayConfigured(string configPath, string defaultRelative, float volume) =>
        Play(Resolve(configPath, defaultRelative), volume);

    internal static void Play(string path, float volume)
    {
        if (string.IsNullOrEmpty(path)) return;

        var now = Environment.TickCount64;
        lock (gate)
        {
            if (lastPlayed.TryGetValue(path, out var last) && now - last < RepeatWindowMs) return;
            lastPlayed[path] = now;
        }

        // File checks and decoding stay off the game thread
        Task.Run(() =>
        {
            try
            {
                var samples = Load(path);
                if (samples == null) return;
                var input = new VolumeSampleProvider(new BufferSampleProvider(samples))
                {
                    // VolumeSampleProvider amplifies above 1.0, which lets quiet files be boosted
                    Volume = Math.Clamp(volume, 0f, 10f),
                };
                Start(input);
            }
            catch (Exception ex) { log?.Warning(ex, $"[HF] SoundEngine: failed to play '{path}'"); }
        });
    }

    // Plugin unload: the device runs its own thread, which must not outlive the assembly
    internal static void Shutdown()
    {
        DirectSoundOut? old;
        lock (gate)
        {
            shutDown = true;
            old    = output;
            output = null;
            mixer  = null;
            cache.Clear();
            lastPlayed.Clear();
            cachedFloats = 0;
        }
        // Outside the lock: the device's stop callback takes it
        old?.Dispose();
    }

    private static void Start(ISampleProvider input)
    {
        lock (gate)
        {
            // A sound queued just before unload must not open a device nobody will close
            if (shutDown) return;
            if (mixer == null || output == null)
            {
                mixer  = new MixingSampleProvider(MixFormat) { ReadFully = false };
                output = new DirectSoundOut();
                output.Init(mixer);
                output.PlaybackStopped += OnStopped;
            }
            mixer.AddMixerInput(input);
            // Stopped on its own after the last sound; Play picks the mixer back up
            if (output.PlaybackState != PlaybackState.Playing) output.Play();
        }
    }

    // A sound added while the device was draining its last buffer would otherwise wait for the next one
    private static void OnStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception != null) log?.Warning(e.Exception, "[HF] SoundEngine: playback stopped with an error");
        lock (gate)
        {
            if (mixer == null || output == null || !ReferenceEquals(sender, output)) return;
            foreach (var _ in mixer.MixerInputs)
            {
                output.Play();
                break;
            }
        }
    }

    private static float[]? Load(string path)
    {
        if (!File.Exists(path)) return null;
        var written = File.GetLastWriteTimeUtc(path);

        lock (gate)
            if (cache.TryGetValue(path, out var hit) && hit.WriteTimeUtc == written) return hit.Samples;

        var samples = Decode(path);
        lock (gate)
        {
            if (cache.Remove(path, out var old)) cachedFloats -= old.Samples.Length;
            if (cachedFloats + samples.Length > MaxCachedFloats)
            {
                // Rarely more than a handful of files; dropping the lot keeps this simple and bounded
                cache.Clear();
                cachedFloats = 0;
            }
            if (samples.Length <= MaxCachedFloats)
            {
                cache[path] = new Decoded(samples, written);
                cachedFloats += samples.Length;
            }
        }
        return samples;
    }

    private static float[] Decode(string path)
    {
        // Media Foundation has no Vorbis decoder, so .ogg goes through NVorbis instead
        using WaveStream reader = Path.GetExtension(path).Equals(".ogg", StringComparison.OrdinalIgnoreCase)
            ? new VorbisWaveReader(path)
            : new MediaFoundationReader(path);

        ISampleProvider source = reader.ToSampleProvider();
        if (source.WaveFormat.Channels == 1) source = new MonoToStereoSampleProvider(source);
        else if (source.WaveFormat.Channels > 2) source = new MultiplexingSampleProvider([source], 2);
        if (source.WaveFormat.SampleRate != MixFormat.SampleRate)
            source = new WdlResamplingSampleProvider(source, MixFormat.SampleRate);

        var all    = new List<float>(MixFormat.SampleRate * 2 * 2);
        var buffer = new float[MixFormat.SampleRate * 2];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            for (var i = 0; i < read; i++) all.Add(buffer[i]);
        return [.. all];
    }

    // Plays a decoded buffer once; each play gets its own position over the shared array
    private sealed class BufferSampleProvider(float[] samples) : ISampleProvider
    {
        private int position;
        public WaveFormat WaveFormat => MixFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            var n = Math.Min(count, samples.Length - position);
            if (n <= 0) return 0;
            Array.Copy(samples, position, buffer, offset, n);
            position += n;
            return n;
        }
    }
}
