using System;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public class MediaWindow : HfPopupWindow, IDisposable
{
    private const float SkipW        = 34f;
    private const float ControlsGap  = 6f;
    private const float SideW        = Width * 0.4f; // buttons left, volume right, the rest stays empty
    private const float PlayW        = SideW - SkipW * 2 - ControlsGap * 2;
    private const float LineH        = 6f;
    private const float KnobRadius   = 7f;
    private const float TimeGap      = 8f;

    private const float Width        = 300f;
    private const float ArtMaxHeight = 64f;
    private const float ArtMaxWidth  = ArtMaxHeight * 16f / 9f;
    private const float ArtGap       = 12f;

    // How long a released scrub keeps showing its target, so the bar does not snap back
    // to the old position before the player reports the new one
    private static readonly TimeSpan SeekHold = TimeSpan.FromSeconds(1.5);

    // Same idea for the volume: the player reports its level a moment after we set it
    private static readonly TimeSpan VolumeHold      = TimeSpan.FromSeconds(1.5);
    private const float              VolumeWheelStep = 0.05f;

    private readonly MediaHandler     media;
    private readonly ITextureProvider textures;

    private bool     scrubbing;
    private float    scrubFraction;
    private DateTime seekShownUntil;

    private bool     volumeDragging;
    private float    volumeTarget;
    private DateTime volumeShownUntil;

    // The cover on screen stays until the next one has finished loading, so skipping never flashes empty
    private byte[]?                    artSource;
    private Task<IDalamudTextureWrap>? artLoading;
    private IDalamudTextureWrap?       art;

    public MediaWindow(MediaHandler media, ITextureProvider textures)
        : base("Media###MediaPopup",
               ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse)
    {
        this.media         = media;
        this.textures      = textures;
    }

    // Like Nearby, ImGui saves the position; centring only applies before anything has been saved
    protected override ImGuiCond CenterCondition => ImGuiCond.FirstUseEver;

    protected override void BeforeBegin()
    {
        // The ### suffix keeps the window identity fixed while the visible title follows the player
        var song = media.Current;
        WindowName = song is { Title.Length: > 0 }
            ? $"{(song.IsPlaying ? "Playing" : "Paused")} in {song.AppName}###MediaPopup"
            : "Media###MediaPopup";
        base.BeforeBegin();
    }

    protected override void DrawContent()
    {
        var song = media.Current;
        if (song == null || song.Title.Length == 0)
        {
            DrawHeader("Nothing is playing",
                media.IsAvailable ? "Start a song and it shows up here" : "Windows media sessions don't work here", null);
            return;
        }

        DrawHeader(song.Title, song.Artist, GetArt(song.Artwork));
        ImGui.Dummy(new Vector2(Width, 2));

        // Firefox loses the timeline now and then, so its line stays or the buttons jump away from the mouse
        if (song.HasTimeline) DrawTimeline(song);
        else ImGui.Dummy(new Vector2(Width, ImGui.GetTextLineHeight()));

        var start = ImGui.GetCursorScreenPos();
        DrawControls(song);
        if (ShownVolume(song) is { } volume)
        {
            ImGui.SetCursorScreenPos(start + new Vector2(Width - SideW, 0));
            DrawVolume(volume, SideW);
        }
    }

    // While dragging, and briefly after a drag or scroll, the target instead of the last reading
    private float? ShownVolume(MediaSnapshot song) =>
        volumeDragging || DateTime.UtcNow < volumeShownUntil ? volumeTarget : song.Volume;

    // Drag to set the volume, or scroll over it. A drag sends each whole percent as it passes,
    // so the music follows the grab
    private void DrawVolume(float shown, float width)
    {
        const float iconW = 22f;
        var start  = ImGui.GetCursorScreenPos();
        var height = ImGui.GetFrameHeight();
        var icon   = shown <= 0f ? FontAwesomeIcon.VolumeMute : shown < 0.5f ? FontAwesomeIcon.VolumeDown : FontAwesomeIcon.VolumeUp;
        Widgets.Icon(ImGui.GetWindowDrawList(), icon, start + new Vector2(8f, height / 2f), Theme.ColWhiteDim, 0.85f);

        ImGui.SetCursorScreenPos(start + new Vector2(iconW, 0));
        var mouse = DrawSlider("##hfmediavolume", shown, new Vector2(width - iconW, height), Theme.ColWhite, true);

        if (ImGui.IsItemActive())
        {
            var target = MathF.Round(mouse * 100f) / 100f;
            if (!volumeDragging || target != volumeTarget) media.SetVolume(target);
            volumeDragging = true;
            volumeTarget   = target;
            shown          = target;
        }
        else if (volumeDragging)
        {
            volumeDragging   = false;
            volumeShownUntil = DateTime.UtcNow + VolumeHold;
        }
        else if (ImGui.IsItemHovered() && ImGui.GetIO().MouseWheel is var wheel and not 0f)
        {
            volumeTarget     = Math.Clamp(MathF.Round((shown + wheel * VolumeWheelStep) * 20f) / 20f, 0f, 1f);
            volumeShownUntil = DateTime.UtcNow + VolumeHold;
            shown            = volumeTarget;
            media.SetVolume(volumeTarget);
        }

        if (ImGui.IsItemHovered() || ImGui.IsItemActive()) Ui.Tooltip($"Volume {MathF.Round(shown * 100f)}%");
    }

    // A thin line with a knob that shows up under the mouse. Returns where along it the mouse is, and is
    // the last item when enabled, so the caller can ask whether it's held.
    private static float DrawSlider(string id, float fraction, Vector2 size, Vector4 colour, bool enabled)
    {
        // An invisible button makes the drag ours instead of moving the window
        if (enabled) ImGui.InvisibleButton(id, size);
        else ImGui.Dummy(size);

        var min    = ImGui.GetItemRectMin();
        var mouse  = Math.Clamp((ImGui.GetMousePos().X - min.X) / size.X, 0f, 1f);
        var active = enabled && ImGui.IsItemActive();
        if (active) fraction = mouse;

        var left  = new Vector2(min.X, min.Y + (size.Y - LineH) / 2f);
        var knobX = min.X + size.X * Math.Clamp(fraction, 0f, 1f);
        var dl    = ImGui.GetWindowDrawList();
        dl.AddRectFilled(left, left + new Vector2(size.X, LineH), ImGui.GetColorU32(Theme.ColInput), LineH / 2f);
        if (knobX - min.X >= 1f)
            dl.AddRectFilled(left, new Vector2(knobX, left.Y + LineH), ImGui.GetColorU32(colour), LineH / 2f);
        if (active || (enabled && ImGui.IsItemHovered()))
        {
            // Left to itself ImGui draws small circles with so few sides that you can count them
            dl.AddCircleFilled(new Vector2(knobX, left.Y + LineH / 2f), KnobRadius, ImGui.GetColorU32(colour), 32);
        }
        return mouse;
    }

    // Cover on the left, title and a dimmed line beside it, cut with "..." when too long
    private static void DrawHeader(string title, string subtitle, IDalamudTextureWrap? cover)
    {
        var start = ImGui.GetCursorScreenPos();
        var size  = cover != null ? ArtSize(cover) : new Vector2(ArtMaxHeight);
        if (cover != null) DrawArt(cover, start, size);
        else DrawNoArt(start, size);

        float titleH;
        using (Ui.TitleFont?.Push()) titleH = ImGui.GetTextLineHeightWithSpacing();
        var blockH = titleH + (subtitle.Length > 0 ? ImGui.GetTextLineHeight() : 0f);
        var height = Math.Max(size.Y, blockH);
        var textX  = start.X + size.X + ArtGap;
        var textW  = Width - size.X - ArtGap;
        var textY  = start.Y + (height - blockH) / 2f;

        ImGui.SetCursorScreenPos(new Vector2(textX, textY));
        string shownTitle;
        using (Ui.TitleFont?.Push()) shownTitle = Widgets.Ellipsize(title, textW);
        Ui.Title(shownTitle);
        if (shownTitle != title) Ui.TooltipOnHover(title);

        if (subtitle.Length > 0)
        {
            ImGui.SetCursorScreenPos(new Vector2(textX, textY + titleH));
            var shownSubtitle = Widgets.Ellipsize(subtitle, textW);
            Ui.DimmedText(shownSubtitle);
            if (shownSubtitle != subtitle) Ui.TooltipOnHover(subtitle);
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(Width, height));
    }

    private static void DrawNoArt(Vector2 start, Vector2 size)
    {
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(start, start + size, ImGui.GetColorU32(Theme.Fade(Theme.ColWell)), UiConst.Rounding);
        Widgets.Icon(dl, FontAwesomeIcon.Music, start + size / 2f, Theme.ColWhiteDim, 1.4f);
    }

    // Capped height keeps the window from jumping in size between square covers and 16:9 thumbnails
    private static Vector2 ArtSize(IDalamudTextureWrap cover)
    {
        var aspect = cover.Width / (float)Math.Max(1, cover.Height);
        return new Vector2(Math.Min(ArtMaxHeight * aspect, ArtMaxWidth), Math.Min(ArtMaxHeight, ArtMaxWidth / aspect));
    }

    private static void DrawArt(IDalamudTextureWrap cover, Vector2 start, Vector2 size) =>
        ImGui.GetWindowDrawList().AddImageRounded(cover.Handle, start, start + size, Vector2.Zero, Vector2.One,
            ImGui.ColorConvertFloat4ToU32(Vector4.One), UiConst.Rounding);

    private IDalamudTextureWrap? GetArt(byte[]? bytes)
    {
        if (!ReferenceEquals(bytes, artSource))
        {
            artSource = bytes;
            DropLoading();
            if (bytes == null)
            {
                art?.Dispose();
                art = null;
            }
            else
            {
                artLoading = textures.CreateFromImageAsync(bytes);
            }
        }

        if (artLoading is { IsCompleted: true } done)
        {
            artLoading = null;
            if (done.IsCompletedSuccessfully)
            {
                art?.Dispose();
                art = done.Result;
            }
            else
            {
                _ = done.Exception;
            }
        }
        return art;
    }

    // A load still in flight when the song changes again gets its texture freed once it lands
    private void DropLoading()
    {
        if (artLoading == null) return;
        artLoading.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); });
        artLoading = null;
    }

    public void Dispose()
    {
        DropLoading();
        art?.Dispose();
        art = null;
    }

    // Click or hold-and-drag on the bar to scrub; the seek is sent once the mouse is released
    private void DrawTimeline(MediaSnapshot song)
    {
        var showSeek = scrubbing || DateTime.UtcNow < seekShownUntil;
        var total    = TextFormat.Clock(song.Duration);

        // Sized for zeroes, or the bar wiggles every time a narrow digit ticks by
        var timeW = ImGui.CalcTextSize(total.Length > 5 ? "0:00:00" : total.Length > 4 ? "00:00" : "0:00").X;
        var start = ImGui.GetCursorScreenPos();
        var barX  = timeW + TimeGap;
        ImGui.SetCursorScreenPos(start + new Vector2(barX, 0));
        var mouse = DrawSlider("##hfmediascrub", showSeek ? scrubFraction : song.Progress,
            new Vector2(Width - barX * 2f, ImGui.GetTextLineHeight()), Theme.ColGold, song.CanSeek);

        if (song.CanSeek)
        {
            if (ImGui.IsItemActive())
            {
                scrubbing     = true;
                showSeek      = true;
                scrubFraction = mouse;
            }
            else if (ImGui.IsItemHovered())
            {
                Ui.Tooltip($"Jump to {TextFormat.Clock(song.Duration * mouse)}");
            }

            if (scrubbing && ImGui.IsItemDeactivated())
            {
                scrubbing      = false;
                seekShownUntil = DateTime.UtcNow + SeekHold;
                media.Seek(song.Duration * scrubFraction);
            }
        }

        // Both times keep the same distance to the bar
        var elapsed = TextFormat.Clock(showSeek ? song.Duration * scrubFraction : song.LivePosition);
        var textY   = DigitOffset();
        ImGui.SetCursorScreenPos(start + new Vector2(timeW - ImGui.CalcTextSize(elapsed).X, textY));
        Ui.DimmedText(elapsed);
        ImGui.SetCursorScreenPos(start + new Vector2(Width - timeW, textY));
        Ui.DimmedText(total);

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(Width, ImGui.GetTextLineHeight()));
    }

    // Digits don't sit in the middle of their line, so next to a thin bar they look like they're sliding off
    private static unsafe float DigitOffset()
    {
        var font  = ImGui.GetFont();
        var glyph = font.FindGlyph('0');
        if (glyph == null) return 0f;
        var scale = ImGui.GetFontSize() / font.FontSize;
        return MathF.Round(ImGui.GetTextLineHeight() / 2f - (glyph->Y0 + glyph->Y1) / 2f * scale);
    }

    private void DrawControls(MediaSnapshot song)
    {
        using (Styles.GreyButton())
        {
            if (Widgets.IconButton("##hfmediaprev", FontAwesomeIcon.StepBackward, new Vector2(SkipW, 0)))
                media.Send(MediaAction.Previous);
        }

        ImGui.SameLine(0, ControlsGap);
        using (Styles.PrimaryButton())
        {
            if (Widgets.IconButton("##hfmediatoggle", song.IsPlaying ? FontAwesomeIcon.Pause : FontAwesomeIcon.Play, new Vector2(PlayW, 0)))
                media.Send(MediaAction.TogglePlayPause);
        }

        ImGui.SameLine(0, ControlsGap);
        using (Styles.GreyButton())
        {
            if (Widgets.IconButton("##hfmedianext", FontAwesomeIcon.StepForward, new Vector2(SkipW, 0)))
                media.Send(MediaAction.Next);
        }
    }
}
