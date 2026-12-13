using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace HoliestFluffiness.Windows;

public class NoKillWindow : Window
{

    private int interceptCount;
    private string? autoLoginName;
    private string? autoLoginWorld;
    private IReadOnlyList<DateTime> interceptLog = [];

    public NoKillWindow()
        : base("No-kill##NoKillPopup",
               ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoScrollbar |
               ImGuiWindowFlags.NoSavedSettings  | ImGuiWindowFlags.NoCollapse)
    {
        RespectCloseHotkey = true;
    }

    public void Show(int count, string? name, string? world, IReadOnlyList<DateTime> log)
    {
        interceptCount  = count;
        autoLoginName   = name;
        autoLoginWorld  = world;
        interceptLog    = log;
        IsOpen = true;
    }

    public override void PreDraw()
    {
        ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        Styles.PushPopupTheme();
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16, 12));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4f);
    }

    public override void PostDraw()
    {
        Styles.PopPopupTheme();
        ImGui.PopStyleVar(2);
    }

    public override void Draw()
    {
        Ui.GoldText("A lobby error was intercepted.");

        Ui.DimmedText("The error was converted to a connection lost.");
        Ui.DimmedText("Auto-dismiss + reconnect will be attempted.");

        ImGui.Dummy(new Vector2(0, 4));

        Ui.DimmedText($"Intercepted this session: {interceptCount}");

        if (interceptLog.Count > 0)
        {
            var start = Math.Max(0, interceptLog.Count - 5);
            for (int i = interceptLog.Count - 1; i >= start; i--)
                Ui.DimmedText($"- {interceptLog[i]:HH:mm:ss}");
        }

        var charLabel = (autoLoginName != null && autoLoginWorld != null)
            ? $"{autoLoginName} @ {autoLoginWorld}"
            : "none";
        Ui.DimmedText($"Reconnect target: {charLabel}");

        ImGui.Dummy(new Vector2(0, 4));

        const float btnW = 80f;
        Ui.CenterCursorForWidth(btnW);
        Styles.PushGoldButton();
        if (ImGui.Button("OK", new Vector2(btnW, 0)))
            IsOpen = false;
        Styles.PopGoldButton();
    }
}
