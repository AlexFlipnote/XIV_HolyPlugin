using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Utility;

namespace HoliestFluffiness;

// Plugin toasts, stacked at the right edge of the screen. Draw is called once per frame from Plugin.
internal static class Toasts
{
    private const float ToastMaxWidth    = 440f;
    private const float ToastMinWidth    = 160f;
    private const float ToastPadX       = 10f;
    private const float ToastTitlePadY  = 6f;
    private const float ToastContentPadY = 8f;
    private const float ToastGap        = 8f;
    private const float ToastAnimSpeed  = 5f;
    private const float ToastXBtnSize   = 17f;
    private const float ToastXBtnPad    = 8f;
    private const float ToastProgressH  = 3f;

    private sealed class HfToast
    {
        public string   Title     = string.Empty;
        public string   Message   = string.Empty;
        public float    Width     = 0f;   // 0 = auto-size per-line; >0 = fixed exact width
        public float    Alpha;
        public bool     AnimOut;
        public bool     Hovered;
        public DateTime CreatedAt = DateTime.UtcNow;
        public DateTime ExpiresAt;
    }

    private static readonly List<HfToast> _toasts    = [];
    private static readonly object        _toastLock = new();

    // Short toasts confirm a quick action (copied to clipboard); the default suits news the player should read
    internal const float ShortSec   = 3f;
    internal const float DefaultSec = 6f;

    internal static void Show(string title, string message = "", float durationSec = DefaultSec, float width = 0f)
    {
        lock (_toastLock)
            _toasts.Add(new HfToast
            {
                Title     = title,
                Message   = message,
                Width     = width,
                ExpiresAt = DateTime.UtcNow.AddSeconds(durationSec),
            });
    }

    internal static void Draw()
    {
        lock (_toastLock)
        {
            var dt = ImGui.GetIO().DeltaTime;

            for (int i = _toasts.Count - 1; i >= 0; i--)
            {
                var t = _toasts[i];
                // Hovering pauses the timer by sliding ExpiresAt forward
                if (t.Hovered && !t.AnimOut)
                    t.ExpiresAt += TimeSpan.FromSeconds(dt);
                if (!t.AnimOut && DateTime.UtcNow >= t.ExpiresAt) t.AnimOut = true;
                t.Alpha = Math.Clamp(t.Alpha + (t.AnimOut ? -1f : 1f) * dt * ToastAnimSpeed, 0f, 1f);
                if (t.AnimOut && t.Alpha <= 0f) _toasts.RemoveAt(i);
            }

            if (_toasts.Count == 0) return;

            var   s    = ImGuiHelpers.GlobalScale;
            var   vp   = ImGui.GetMainViewport();
            float padX = ToastPadX * s;
            float gap  = ToastGap  * s;

            var   widths  = new float[_toasts.Count];
            var   heights = new float[_toasts.Count];
            for (int i = 0; i < _toasts.Count; i++)
                widths[i] = ToastCalcWidth(_toasts[i], s, padX);

            float totalH = (_toasts.Count - 1) * gap;
            for (int i = 0; i < _toasts.Count; i++)
            {
                heights[i] = ToastCalcHeight(_toasts[i], widths[i], s);
                totalH += heights[i];
            }

            float maxW = widths.Max();

            ImGui.SetNextWindowPos(new Vector2(vp.WorkPos.X + vp.WorkSize.X - maxW, vp.WorkPos.Y), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(maxW, vp.WorkSize.Y), ImGuiCond.Always);
            ImGui.SetNextWindowBgAlpha(0f);

            const ImGuiWindowFlags Flags =
                ImGuiWindowFlags.NoDecoration       |
                ImGuiWindowFlags.NoMove             |
                ImGuiWindowFlags.NoResize           |
                ImGuiWindowFlags.NoSavedSettings    |
                ImGuiWindowFlags.NoFocusOnAppearing |
                ImGuiWindowFlags.NoNav              |
                ImGuiWindowFlags.NoBackground       |
                ImGuiWindowFlags.NoScrollbar        |
                ImGuiWindowFlags.NoInputs;

            // Zero padding so cursor pos 0 is exactly the screen edge
            bool visible;
            using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero))
                visible = ImGui.Begin("##hf_toasts", Flags);
            if (!visible) { ImGui.End(); return; }
            // Re-raised every frame so other windows never cover the toasts, without taking focus
            ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());

            float curY = (vp.WorkSize.Y - totalH) * 0.5f;
            for (int i = 0; i < _toasts.Count; i++)
            {
                float w = widths[i];
                float h = heights[i];
                ImGui.SetCursorPos(new Vector2(maxW - w, curY));
                bool ok;
                using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero))
                {
                    ok = ImGui.BeginChild($"##ht{i}", new Vector2(w, h), false,
                        ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoBackground);
                }
                if (ok) ToastDrawChild(_toasts[i], w, s);
                ImGui.EndChild();
                curY += h + gap;
            }

            ImGui.End();
        }
    }

    private static float ToastCalcWidth(HfToast t, float s, float padX)
    {
        // Explicit width wins; the caller may have glyphs ImGui cannot measure
        if (t.Width > 0f) return t.Width * s;

        // Measure each line independently so per-glyph measurement stays accurate
        float xArea = (ToastXBtnSize + ToastXBtnPad * 2f) * s;
        float best  = ImGui.CalcTextSize(t.Title).X + padX + xArea;

        if (!string.IsNullOrEmpty(t.Message))
        {
            foreach (var line in t.Message.Split('\n'))
            {
                float lw = ImGui.CalcTextSize(line.TrimEnd('\r')).X + padX * 2f;
                if (lw > best) best = lw;
            }
        }

        return Math.Clamp(best, ToastMinWidth * s, ToastMaxWidth * s);
    }

    private static float ToastCalcHeight(HfToast t, float w, float s)
    {
        float padX       = ToastPadX        * s;
        float titlePadY  = ToastTitlePadY   * s;
        float contentPadY = ToastContentPadY * s;
        float xArea      = (ToastXBtnSize + ToastXBtnPad * 2f) * s;

        float titleBarH = titlePadY + ImGui.CalcTextSize(t.Title, false, w - padX - xArea).Y + titlePadY;
        float h         = titleBarH;
        if (!string.IsNullOrEmpty(t.Message))
            h += contentPadY + ImGui.CalcTextSize(t.Message, false, w - padX * 2f).Y + contentPadY;
        h += ToastProgressH * s;
        return h;
    }

    private static void ToastDrawChild(HfToast t, float w, float s)
    {
        var   dl  = ImGui.GetWindowDrawList();
        var   pos = ImGui.GetWindowPos();
        var   sz  = ImGui.GetWindowSize();
        float a   = t.Alpha;

        float padX        = ToastPadX        * s;
        float titlePadY   = ToastTitlePadY   * s;
        float contentPadY = ToastContentPadY * s;
        float xArea       = (ToastXBtnSize + ToastXBtnPad * 2f) * s;
        float xBtnS       = ToastXBtnSize * s;
        float xBtnPad     = ToastXBtnPad  * s;

        float titleTextH = ImGui.CalcTextSize(t.Title, false, w - padX - xArea).Y;
        float titleBarH  = titlePadY + titleTextH + titlePadY;

        // Title bar
        dl.AddRectFilled(pos, new Vector2(pos.X + w, pos.Y + titleBarH), ToastU32(Theme.ColHighlight, a),
            UiConst.Rounding * s, ImDrawFlags.RoundCornersTop);

        // Content area
        float contentTop = titleBarH;
        float progressH  = ToastProgressH * s;
        if (!string.IsNullOrEmpty(t.Message))
            dl.AddRectFilled(
                new Vector2(pos.X, pos.Y + contentTop),
                new Vector2(pos.X + w, pos.Y + sz.Y - progressH),
                ToastU32(Theme.ColSecondary, a));

        // X dismiss button, vertically centred in the title bar
        var  xMin     = new Vector2(pos.X + w - xBtnPad - xBtnS, pos.Y + (titleBarH - xBtnS) * 0.5f);
        var  xMax     = new Vector2(xMin.X + xBtnS, xMin.Y + xBtnS);
        var  mouse    = ImGui.GetIO().MousePos;
        bool xHovered = mouse.X >= xMin.X && mouse.X <= xMax.X && mouse.Y >= xMin.Y && mouse.Y <= xMax.Y;

        if (xHovered && ImGui.GetIO().MouseClicked[0] && !t.AnimOut) t.AnimOut = true;
        if (xHovered) dl.AddRectFilled(xMin, xMax, ToastU32(Theme.ColGold, 0.2f * a));

        float xi  = 4f * s;
        uint  xc  = ToastU32(xHovered ? Theme.ColGold : Theme.ColGoldMid, a);
        dl.AddLine(new Vector2(xMin.X + xi, xMin.Y + xi), new Vector2(xMax.X - xi, xMax.Y - xi), xc, 1.5f * s);
        dl.AddLine(new Vector2(xMax.X - xi, xMin.Y + xi), new Vector2(xMin.X + xi, xMax.Y - xi), xc, 1.5f * s);

        ImGui.SetCursorPos(new Vector2(padX, titlePadY));
        ImGui.PushTextWrapPos(w - padX - xArea);
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.ColGold with { W = a }))
        {
            ImGui.TextWrapped(t.Title);
        }
        ImGui.PopTextWrapPos();

        if (!string.IsNullOrEmpty(t.Message))
        {
            ImGui.SetCursorPos(new Vector2(padX, contentTop + contentPadY));
            ImGui.PushTextWrapPos(w - padX);
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.ColWhiteDim with { W = a }))
            {
                ImGui.TextWrapped(t.Message);
            }
            ImGui.PopTextWrapPos();
        }

        // Progress bar
        float totalSec = (float)(t.ExpiresAt - t.CreatedAt).TotalSeconds;
        float elapsed  = (float)(DateTime.UtcNow - t.CreatedAt).TotalSeconds;
        float progress = t.AnimOut ? 0f : Math.Clamp(1f - elapsed / totalSec, 0f, 1f);
        float barY     = pos.Y + sz.Y - progressH;

        dl.AddRectFilled(new Vector2(pos.X, barY), new Vector2(pos.X + w, barY + progressH),
            ToastU32(Theme.ColGold, 0.15f * a));
        if (progress > 0f)
            dl.AddRectFilled(new Vector2(pos.X, barY), new Vector2(pos.X + w * progress, barY + progressH),
                ToastU32(Theme.ColGold, 0.65f * a));

        t.Hovered = mouse.X >= pos.X && mouse.X <= pos.X + sz.X
                 && mouse.Y >= pos.Y && mouse.Y <= pos.Y + sz.Y;
        if (t.Hovered && ImGui.GetIO().MouseClicked[2] && !t.AnimOut) t.AnimOut = true;
    }

    private static uint ToastU32(Vector4 c, float a) =>
        ImGui.ColorConvertFloat4ToU32(c with { W = Math.Clamp(a, 0f, 1f) });
}
