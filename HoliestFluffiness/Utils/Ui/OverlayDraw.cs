using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace HoliestFluffiness;

// Draw-list helpers for overlays on top of game UI
internal static class OverlayDraw
{
    private static (float expand, float alpha) CalcPulse(
        float maxPx = 15f, float period = 2f, float active = 0.7f, float maxAlpha = 0.75f)
    {
        var phase = (float)(ImGui.GetTime() % period) / period;
        if (phase >= active) return (0f, 0f);
        var t = phase / active;
        return (t * maxPx, maxAlpha * (1f - t));
    }

    internal static void DrawHighlightRect(ImDrawListPtr dl, Vector2 min, Vector2 max,
        float rounding, Vector4 color, string? text = null, bool pulse = true, float scale = 1f, float progress = 1f)
    {
        if (progress >= 1f)
        {
            dl.AddRectFilled(min, max, ImGui.ColorConvertFloat4ToU32(color with { W = 0.25f }), rounding);
        }
        else
        {
            // Progress bar fill: full strength up to the split, faint for the rest
            var split = min.X + (max.X - min.X) * Math.Clamp(progress, 0f, 1f);
            dl.AddRectFilled(min, new Vector2(split, max.Y), ImGui.ColorConvertFloat4ToU32(color with { W = 0.4f }), rounding, ImDrawFlags.RoundCornersLeft);
            dl.AddRectFilled(new Vector2(split, min.Y), max, ImGui.ColorConvertFloat4ToU32(color with { W = 0.1f }), rounding, ImDrawFlags.RoundCornersRight);
        }
        dl.AddRect(min, max, ImGui.ColorConvertFloat4ToU32(color), rounding);

        if (pulse)
        {
            var (expand, baseAlpha) = CalcPulse();
            if (baseAlpha > 0.005f)
            {
                for (var i = 0; i <= 8; i++)
                {
                    var frac  = (float)i / 8;
                    var size  = expand * frac * scale;
                    var alpha = baseAlpha * (1f - frac);
                    if (alpha < 0.005f) continue;
                    dl.AddRect(
                        min - new Vector2(size),
                        max + new Vector2(size),
                        ImGui.ColorConvertFloat4ToU32(color with { W = alpha }),
                        rounding + size);
                }
            }
        }

        if (text != null)
        {
            var textSize = ImGui.CalcTextSize(text);
            var textPos  = new Vector2(
                max.X - 5f - textSize.X,
                min.Y + ((max.Y - min.Y) - textSize.Y) / 2f);
            DrawTextShadowed(dl, text, textPos);
        }
    }

    // Thickness > 1 draws a solid core ring plus a half-faded outer ring for a smooth edge.
    // Position is pixel-snapped; text on a half pixel blurs.
    internal static void DrawTextShadowed(ImDrawListPtr dl, string text, Vector2 pos, int thickness = 1)
    {
        pos = Vector2.Round(pos);
        var white = ImGui.ColorConvertFloat4ToU32(Theme.ColWhite);
        if (thickness <= 1)
        {
            var shadow = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 1f));
            for (var dx = -1; dx <= 1; dx++)
            for (var dy = -1; dy <= 1; dy++)
                if (dx != 0 || dy != 0)
                    dl.AddText(pos + new Vector2(dx, dy), shadow, text);
            dl.AddText(pos, white, text);
            return;
        }

        var outer  = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.5f));
        var inner  = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 1f));
        var core   = thickness - 0.5f;
        var radius = thickness + 0.5f;
        for (var pass = 0; pass < 2; pass++)
        for (var dx = -thickness; dx <= thickness; dx++)
        for (var dy = -thickness; dy <= thickness; dy++)
        {
            var dist   = MathF.Sqrt(dx * dx + dy * dy);
            var isCore = dist <= core;
            if (dist == 0 || dist > radius || isCore != (pass == 1)) continue;
            dl.AddText(pos + new Vector2(dx, dy), isCore ? inner : outer, text);
        }
        dl.AddText(pos, white, text);
    }
}
