using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace HoliestFluffiness.Windows;

public class NoKillWindow : HfPopupWindow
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
    }

    public void Show(int count, string? name, string? world, IReadOnlyList<DateTime> log)
    {
        interceptCount  = count;
        autoLoginName   = name;
        autoLoginWorld  = world;
        interceptLog    = log;
        IsOpen = true;
    }

    protected override void DrawContent()
    {
        Ui.Title("Lobby error intercepted");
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

        if (Widgets.CenteredButton("OK", Styles.PrimaryButton()))
            IsOpen = false;
    }
}
