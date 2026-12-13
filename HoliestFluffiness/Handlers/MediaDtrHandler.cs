using System;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness.Handlers;

// The current song as a server info bar entry, next to ping and FPS
public sealed class MediaDtrHandler : IDisposable
{
    private const int MaxLength = 60;

    private readonly Configuration config;
    private readonly MediaHandler  media;
    private readonly IFramework    framework;
    private readonly IClientState  clientState;
    private readonly DtrEntry      entry;


    // Song info only changes about once a second, so formatting every frame just makes garbage
    private readonly Throttle refresh = new(250);

    public MediaDtrHandler(Configuration config, MediaHandler media, IDtrBar dtrBar, IFramework framework, IClientState clientState)
    {
        this.config      = config;
        this.media       = media;
        this.framework   = framework;
        this.clientState = clientState;

        entry = new DtrEntry(dtrBar, "[HF] Media");

        framework.Update += OnUpdate;
    }

    public void SetClickAction(Action action) => entry.OnClick = _ => action();

    private void OnUpdate(IFramework fw)
    {
        // Reading Current keeps the media worker polling, so only read it when the entry could show
        var song  = config.MediaEnabled && config.MediaDtrEnabled && clientState.IsLoggedIn ? media.Current : null;
        var shown = song is { Title.Length: > 0 };
        entry.Shown = shown;
        if (!shown || song == null) return;

        if (!refresh.Due()) return;

        // Note and double bar are both in the game font, so they render like the rest of the bar
        var display = Format(config.MediaDtrFormat, song);
        if (display.Length > MaxLength) display = display[..(MaxLength - 3)].TrimEnd() + "...";
        var text = $"{(song.IsPlaying ? "♪" : "II")} {display}";
        entry.SetText(text);

        var time    = song.HasTimeline ? $"\n{song.TimeText}" : "";
        var tooltip = $"{song.Display}\n{(song.IsPlaying ? "Playing" : "Paused")} in {song.AppName}{time}";
        entry.SetTooltip(tooltip);
    }

    // Fills the user's template; separators left dangling by an empty token (no artist, no timeline)
    // are trimmed, and an empty result falls back to the song name
    internal static string Format(string template, MediaSnapshot song)
    {
        if (string.IsNullOrWhiteSpace(template)) template = Configuration.DefaultMediaDtrFormat;
        var text = template
            .Replace("<song>",   song.Title,    StringComparison.OrdinalIgnoreCase)
            .Replace("<artist>", song.Artist,   StringComparison.OrdinalIgnoreCase)
            .Replace("<app>",    song.AppName,  StringComparison.OrdinalIgnoreCase)
            .Replace("<time>",   song.TimeText, StringComparison.OrdinalIgnoreCase)
            .Trim(' ', '-', '|', ',', ':', '/');
        return text.Length > 0 ? text : song.Title;
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        entry.Dispose();
    }
}
