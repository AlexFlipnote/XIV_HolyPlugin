using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// Big centred kill callout: pops in, holds, fades. A newer callout replaces the current one.
// The best callouts also throw sparkles.
public class PvpKillOverlay : HfOverlayWindow
{
    private const float PopMs  = 120f;
    private const float HoldMs = 1500f;
    private const float FadeMs = 500f;

    private readonly Sparkles sparkles = new();
    private long burstForTick;

    private readonly Configuration  config;
    private readonly PvpKillHandler handler;
    private readonly IFontHandle    font;

    public PvpKillOverlay(Configuration config, PvpKillHandler handler, IFontHandle font)
        : base("##HFPvpKillOverlay")
    {
        this.config  = config;
        this.handler = handler;
        this.font    = font;
    }

    private float Elapsed => Environment.TickCount64 - handler.ShownAtTick;

    public override void PreOpenCheck()
    {
        var textUp = handler.Shown != null && Elapsed < PopMs + HoldMs + FadeMs;
        IsOpen = config.PvpKillShowText && (textUp || sparkles.Any);
        if (!config.PvpKillShowText) sparkles.Clear();
    }

    public override void Draw()
    {
        var drawList = ImGui.GetWindowDrawList();
        var dt       = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.1f);
        var callout  = handler.Shown;
        var t        = Elapsed;

        if (callout != null && t < PopMs + HoldMs + FadeMs)
            DrawCallout(drawList, callout, t, dt);

        sparkles.UpdateAndDraw(drawList, dt);
    }

    private void DrawCallout(ImDrawListPtr drawList, PvpKillHandler.Callout callout, float t, float dt)
    {
        var alpha = t < PopMs ? t / PopMs : t < PopMs + HoldMs ? 1f : 1f - (t - PopMs - HoldMs) / FadeMs;
        alpha     = Math.Clamp(alpha, 0f, 1f);
        // Starts a touch large and settles, so a new callout visibly lands
        var scale = (t < PopMs ? 1.25f - 0.25f * (t / PopMs) : 1f) * config.PvpKillTextScale;

        using (font.Push())
        {
            var vp     = ImGui.GetMainViewport();
            var center = vp.Pos + new Vector2(vp.Size.X * 0.5f, vp.Size.Y * config.PvpKillTextHeight);

            if (callout.Sparkle > 0) EmitSparkles(callout, center, CalloutText.Measure(callout.Text, scale), t, dt);
            CalloutText.Draw(drawList, callout.Text, center, scale, callout.Color, alpha);
        }
    }

    private void EmitSparkles(PvpKillHandler.Callout callout, Vector2 center, Vector2 textSize, float t, float dt)
    {
        if (burstForTick != handler.ShownAtTick)
        {
            burstForTick = handler.ShownAtTick;
            sparkles.Burst(callout.Color, center, textSize, callout.Sparkle, config.PvpKillTextScale);
        }
        if (t < PopMs + HoldMs)
            sparkles.Shimmer(callout.Color, center, textSize, callout.Sparkle, config.PvpKillTextScale, dt);
    }
}
