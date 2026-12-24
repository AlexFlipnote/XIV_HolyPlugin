using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace HoliestFluffiness;

// One output device and mixer for every sound. Files are decoded once and cached; the device
// only runs while something plays and stops when the mixer runs out of inputs.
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

    // DirectSoundOut.Play starts its thread and only then marks itself Playing, so a thread that dies at once (device
    // gone, buffer timeout) leaves it Playing with nothing behind it, and every later sound queues up in silence.
    // The device reads the mixer every few ms while it really plays; this long without a read means it is dead.
    private const long StallMs = 1000;
    private static long lastActivityTick;

    // Decoded samples by path, invalidated when the file changes on disk
    private sealed record Decoded(float[] Samples, DateTime WriteTimeUtc);
    private static readonly Dictionary<string, Decoded> cache = new(StringComparer.OrdinalIgnoreCase);
    private static long cachedFloats;
    private const long MaxCachedFloats = 8 * 1024 * 1024; // 32 MB of float samples

    // Multi-hit crits can fire one sound many times per frame; repeats inside this window are dropped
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
        string.IsNullOrEmpty(configPath) ? Bundled(defaultRelative) : configPath;

    // Full path of a bundled sound (see SoundPaths)
    internal static string Bundled(string relative) =>
        Path.Combine(baseDir, relative.Replace('/', Path.DirectorySeparatorChar));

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
            catch (Exception ex) { log?.Warning(ex, "SoundEngine: failed to play {Path}", path); }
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
        DisposeQuietly(old);
    }

    private static void Start(ISampleProvider input)
    {
        DirectSoundOut? dead = null;
        lock (gate)
        {
            // A sound queued just before unload must not open a device nobody will close
            if (shutDown) return;
            var now = Environment.TickCount64;
            if (output != null && output.PlaybackState == PlaybackState.Playing &&
                now - Interlocked.Read(ref lastActivityTick) > StallMs)
            {
                log?.Warning("SoundEngine: output stalled, reopening the device");
                dead = DropDevice();
            }
            if (mixer == null || output == null)
            {
                mixer  = new MixingSampleProvider(MixFormat) { ReadFully = false };
                output = new DirectSoundOut();
                output.Init(new ActivityStamp(mixer));
                output.PlaybackStopped += OnStopped;
            }
            mixer.AddMixerInput(input);
            // Stopped on its own after the last sound; Play picks the mixer back up
            if (output.PlaybackState != PlaybackState.Playing) Resume(output, now);
        }
        // Outside the lock: the device's stop callback takes it
        DisposeQuietly(dead);
    }

    // Counts as activity, so a sound queued right after Play is not mistaken for a stall before the first read
    private static void Resume(DirectSoundOut device, long now)
    {
        Interlocked.Exchange(ref lastActivityTick, now);
        device.Play();
    }

    // Caller holds the gate; dispose the returned device after releasing it. The next sound opens a fresh device on
    // whatever the default output is by then, and anything still queued on the old mixer is dropped with it.
    private static DirectSoundOut? DropDevice()
    {
        var old = output;
        output = null;
        mixer  = null;
        return old;
    }

    private static void DisposeQuietly(DirectSoundOut? device)
    {
        if (device == null) return;
        try { device.Dispose(); }
        catch (Exception ex) { log?.Warning(ex, "SoundEngine: failed to close the old output device"); }
    }

    // A sound added while the device was draining its last buffer would otherwise wait for the next one
    private static void OnStopped(object? sender, StoppedEventArgs e)
    {
        DirectSoundOut? dead = null;
        lock (gate)
        {
            if (mixer == null || output == null || !ReferenceEquals(sender, output)) return;
            if (e.Exception != null)
            {
                // Usually the device went away (headset off, default device switched). Replaying here would fail the
                // same way in a tight loop; drop the device and let the next sound open a new one.
                log?.Warning(e.Exception, "SoundEngine: playback stopped with an error, reopening on the next sound");
                dead = DropDevice();
            }
            else
            {
                foreach (var _ in mixer.MixerInputs)
                {
                    Resume(output, Environment.TickCount64);
                    break;
                }
            }
        }
        DisposeQuietly(dead);
    }

    // Stamps every read the device makes, which is how Start tells a playing device from a dead one
    private sealed class ActivityStamp(ISampleProvider source) : ISampleProvider
    {
        public WaveFormat WaveFormat => source.WaveFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            Interlocked.Exchange(ref lastActivityTick, Environment.TickCount64);
            return source.Read(buffer, offset, count);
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
