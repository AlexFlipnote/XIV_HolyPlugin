using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace HoliestFluffiness;

// Big outlined text for the on-screen announcers. Push the callout font before calling either
internal static class CalloutText
{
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

    internal static Vector2 Measure(string text, float scale) => ImGui.CalcTextSize(text) * scale;

    internal static void Draw(ImDrawListPtr drawList, string text, Vector2 center, float scale, Vector4 color, float alpha)
    {
        var imFont  = ImGui.GetFont();
        var size    = ImGui.GetFontSize() * scale;
        var pos     = center - Measure(text, scale) * 0.5f;
        var outline = Math.Max(2f, size / 24f);

        // Soft drop shadow first, then a solid ring outline on top of it
        var shadow = ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.45f * alpha));
        drawList.AddText(imFont, size, pos + new Vector2(outline * 1.5f, outline * 1.5f), shadow, text);

        var ring = ImGui.GetColorU32(new Vector4(0f, 0f, 0f, alpha));
        foreach (var dir in OutlineDirs)
            drawList.AddText(imFont, size, pos + dir * outline, ring, text);

        drawList.AddText(imFont, size, pos, ImGui.GetColorU32(color with { W = color.W * alpha }), text);
    }
}

// Sparkles around a callout: a burst as the text lands, then a light shimmer while it holds
internal sealed class Sparkles
{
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
    private float shimmerDebt;

    internal bool Any => sparkles.Count > 0;

    internal void Clear() => sparkles.Clear();

    // Flung out from the text
    internal void Burst(Vector4 color, Vector2 center, Vector2 textSize, int level, float unit)
    {
        shimmerDebt = 0f;
        for (var i = 0; i < level * BurstPerLevel; i++)
        {
            var p   = RandomPointIn(center, textSize * 0.9f);
            var dir = Vector2.Normalize(p - center + new Vector2(0.01f, -0.01f));
            Spawn(color, p, dir * Rand(90f, 260f) * unit + new Vector2(0, -40f * unit), Rand(0.7f, 1.3f), Rand(5f, 11f) * unit);
        }
    }

    // A gentle trickle over the text while it holds
    internal void Shimmer(Vector4 color, Vector2 center, Vector2 textSize, int level, float unit, float dt)
    {
        shimmerDebt += level * ShimmerPerLevel * dt;
        while (shimmerDebt >= 1f)
        {
            shimmerDebt -= 1f;
            var p = RandomPointIn(center, textSize * 1.15f);
            Spawn(color, p, new Vector2(Rand(-15f, 15f), Rand(-45f, -15f)) * unit, Rand(0.6f, 1.1f), Rand(3.5f, 8f) * unit);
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

    internal void UpdateAndDraw(ImDrawListPtr drawList, float dt)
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
