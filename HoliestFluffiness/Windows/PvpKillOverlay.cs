using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// Big centred kill callout: pops in, holds, fades. A newer callout replaces the current one.
// The best callouts also throw sparkles: a burst as the text lands, then a light shimmer while it holds.
public class PvpKillOverlay : HfOverlayWindow
{
    private const float PopMs  = 120f;
    private const float HoldMs = 1500f;
    private const float FadeMs = 500f;

    // Unit offsets around a circle; stamping the text at each gives an outline that also covers sharp corners
    private const int OutlineSamples = 16;
    private static readonly Vector2[] OutlineDirs = BuildOutlineDirs();

    private static Vector2[] BuildOutlineDirs()
    {
        var dirs = new Vector2[OutlineSamples];
        for (var i = 0; i < OutlineSamples; i++)
        {
            var a = i * MathF.Tau / OutlineSamples;
            dirs[i] = new Vector2(MathF.Cos(a), MathF.Sin(a));
        }
        return dirs;
    }

    // Per sparkle level: particles in the landing burst, and per second while the text holds
    private const int   BurstPerLevel   = 14;
    private const float ShimmerPerLevel = 9f;
    private const int   MaxSparkles     = 320;

    private struct Sparkle
    {
        public Vector2 Pos, Vel;
        public float   Age, Life, Size, Spin, Phase;
        public Vector4 Color;
    }

    private readonly List<Sparkle> sparkles = [];
    private readonly Random        rng      = new();
    private long  burstForTick;
    private float shimmerDebt;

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
        IsOpen = config.PvpKillShowText && (textUp || sparkles.Count > 0);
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

        UpdateAndDrawSparkles(drawList, dt);
    }

    private void DrawCallout(ImDrawListPtr drawList, PvpKillHandler.Callout callout, float t, float dt)
    {
        var alpha = t < PopMs ? t / PopMs : t < PopMs + HoldMs ? 1f : 1f - (t - PopMs - HoldMs) / FadeMs;
        alpha     = Math.Clamp(alpha, 0f, 1f);
        // Starts a touch large and settles, so a new callout visibly lands
        var scale = t < PopMs ? 1.25f - 0.25f * (t / PopMs) : 1f;

        using (font.Push())
        {
            var imFont   = ImGui.GetFont();
            var size     = ImGui.GetFontSize() * scale * config.PvpKillTextScale;
            var textSize = ImGui.CalcTextSize(callout.Text) * (size / ImGui.GetFontSize());
            var vp       = ImGui.GetMainViewport();
            var center   = vp.Pos + new Vector2(vp.Size.X * 0.5f, vp.Size.Y * config.PvpKillTextHeight);
            var pos      = center - textSize * 0.5f;

            if (callout.Sparkle > 0) EmitSparkles(callout, center, textSize, t, dt);

            var outline = Math.Max(2f, size / 24f);

            // Soft drop shadow first, then a solid ring outline on top of it
            var shadow = ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.45f * alpha));
            drawList.AddText(imFont, size, pos + new Vector2(outline * 1.5f, outline * 1.5f), shadow, callout.Text);

            var ring = ImGui.GetColorU32(new Vector4(0f, 0f, 0f, alpha));
            foreach (var dir in OutlineDirs)
                drawList.AddText(imFont, size, pos + dir * outline, ring, callout.Text);

            var col = callout.Color with { W = callout.Color.W * alpha };
            drawList.AddText(imFont, size, pos, ImGui.GetColorU32(col), callout.Text);
        }
    }

    private void EmitSparkles(PvpKillHandler.Callout callout, Vector2 center, Vector2 textSize, float t, float dt)
    {
        var level = callout.Sparkle;
        var unit  = config.PvpKillTextScale;

        // Landing burst: once per callout, flung out from the text
        if (burstForTick != handler.ShownAtTick)
        {
            burstForTick = handler.ShownAtTick;
            shimmerDebt  = 0f;
            for (var i = 0; i < level * BurstPerLevel; i++)
            {
                var p   = RandomPointIn(center, textSize * 0.9f);
                var dir = Vector2.Normalize(p - center + new Vector2(0.01f, -0.01f));
                Spawn(callout.Color, p, dir * Rand(90f, 260f) * unit + new Vector2(0, -40f * unit), Rand(0.7f, 1.3f), Rand(5f, 11f) * unit);
            }
        }

        // Shimmer: a gentle trickle over the text while it holds
        if (t >= PopMs + HoldMs) return;
        shimmerDebt += level * ShimmerPerLevel * dt;
        while (shimmerDebt >= 1f)
        {
            shimmerDebt -= 1f;
            var p = RandomPointIn(center, textSize * 1.15f);
            Spawn(callout.Color, p, new Vector2(Rand(-15f, 15f), Rand(-45f, -15f)) * unit, Rand(0.6f, 1.1f), Rand(3.5f, 8f) * unit);
        }
    }

    private void Spawn(Vector4 baseColor, Vector2 pos, Vector2 vel, float life, float size)
    {
        if (sparkles.Count >= MaxSparkles) return;
        // Mostly the callout colour, washed towards white so they read as light
        var white = Rand(0.35f, 0.85f);
        sparkles.Add(new Sparkle
        {
            Pos   = pos,
            Vel   = vel,
            Life  = life,
            Size  = size,
            Spin  = Rand(-2.5f, 2.5f),
            Phase = Rand(0f, MathF.Tau),
            Color = Vector4.Lerp(baseColor with { W = 1f }, Vector4.One, white),
        });
    }

    private void UpdateAndDrawSparkles(ImDrawListPtr drawList, float dt)
    {
        for (var i = sparkles.Count - 1; i >= 0; i--)
        {
            var s = sparkles[i];
            s.Age += dt;
            if (s.Age >= s.Life) { sparkles.RemoveAt(i); continue; }

            s.Vel *= MathF.Pow(0.18f, dt);          // drag, so the burst slows and hangs
            s.Vel += new Vector2(0, 30f) * dt;      // a hint of gravity
            s.Pos += s.Vel * dt;
            sparkles[i] = s;

            var life    = s.Age / s.Life;
            var fade    = life < 0.15f ? life / 0.15f : 1f - (life - 0.15f) / 0.85f;
            var twinkle = 0.65f + 0.35f * MathF.Sin(s.Age * 14f + s.Phase);
            DrawStar(drawList, s.Pos, s.Size * twinkle, s.Phase + s.Age * s.Spin, s.Color with { W = fade });
        }
    }

    // Four-point star with a faint glow behind it
    private static void DrawStar(ImDrawListPtr drawList, Vector2 c, float r, float angle, Vector4 color)
    {
        if (color.W <= 0f || r <= 0.5f) return;
        drawList.AddCircleFilled(c, r * 0.9f, ImGui.GetColorU32(color with { W = color.W * 0.18f }), 12);

        var col   = ImGui.GetColorU32(color);
        var inner = r * 0.26f;
        for (var k = 0; k < 4; k++)
        {
            var a   = angle + k * MathF.PI / 2f;
            var tip = c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
            var l   = c + new Vector2(MathF.Cos(a - MathF.PI / 4f), MathF.Sin(a - MathF.PI / 4f)) * inner;
            var rr  = c + new Vector2(MathF.Cos(a + MathF.PI / 4f), MathF.Sin(a + MathF.PI / 4f)) * inner;
            drawList.AddQuadFilled(c, l, tip, rr, col);
        }
    }

    private Vector2 RandomPointIn(Vector2 center, Vector2 size) =>
        center + new Vector2(Rand(-0.5f, 0.5f) * size.X, Rand(-0.5f, 0.5f) * size.Y);

    private float Rand(float min, float max) => min + (float)rng.NextDouble() * (max - min);
}
