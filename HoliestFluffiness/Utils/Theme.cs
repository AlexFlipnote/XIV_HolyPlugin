using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;

namespace HoliestFluffiness;

internal static class Theme
{
    internal static Configuration? Config;

    // Applied only to background colours, so text and accents stay solid
    internal static float Opacity => Math.Clamp(Config?.ThemeOpacity ?? 1f, 0.1f, 1f);
    internal static Vector4 Fade(Vector4 c) => c with { W = c.W * Opacity };

    // False pushes nothing so Dalamud's theme shows. Snapshotted per frame: a mid-frame flip between
    // a Push and its Pop would leak the colour stack.
    private static bool cachedUseCustom = true;
    internal static bool UseCustom => cachedUseCustom;

    // Call at the very start of each frame, before any window draws
    internal static void Sync() => cachedUseCustom = !(Config?.ThemeDisableCustom ?? false);

    // Three-shade hierarchy, all structural backgrounds derive from these
    internal static readonly Vector4 ColHighlight = new(24/255f, 24/255f, 24/255f, 1f); // #181818, topbar, FrameBg, scrollbar track
    internal static readonly Vector4 ColPrimary   = new(40/255f, 40/255f, 40/255f, 1f); // #282828, sidebar, sections, panels on background
    internal static readonly Vector4 ColSecondary = new(48/255f, 48/255f, 48/255f, 1f); // #303030, window background

    // Semantic colours below resolve to Dalamud's style editor when the custom theme is off,
    // so text, status and role colours match whatever theme the user picked in /xlstyle
    private static Vector4 Style(ImGuiCol slot) => ImGui.GetStyle().Colors[(int)slot];

    // Hover shade for a style Background colour, which ships at ~40% alpha
    private static Vector4 Lift(Vector4 c) => c with { W = Math.Min(1f, c.W * 1.6f) };

    // Text
    internal static Vector4 ColWhite    => UseCustom ? new(249/255f, 248/255f, 244/255f, 1f)    : Style(ImGuiCol.Text);         // #F9F8F4
    internal static Vector4 ColWhiteDim => UseCustom ? new(249/255f, 248/255f, 244/255f, 0.55f) : Style(ImGuiCol.TextDisabled); // #F9F8F4 @ 55%

    // Gold accent; the style's Attention colours stand in for it on the default theme
    internal static Vector4 ColGold    => UseCustom ? new(235/255f, 230/255f, 114/255f, 1f)    : ImGuiColors.AttentionForeground;       // #EBE672
    internal static Vector4 ColGoldMid => UseCustom ? new(235/255f, 230/255f, 114/255f, 0.35f) : Lift(ImGuiColors.AttentionBackground); // #EBE672 @ 35%
    internal static Vector4 ColGoldSub => UseCustom ? new(235/255f, 230/255f, 114/255f, 0.18f) : ImGuiColors.AttentionBackground;       // #EBE672 @ 18%

    // Secondary (neutral) button
    internal static Vector4 ColGrey    => UseCustom ? new( 68/255f,  68/255f,  68/255f, 1f) : Style(ImGuiCol.Button);        // #444444
    internal static Vector4 ColGreyHov => UseCustom ? new( 84/255f,  84/255f,  84/255f, 1f) : Style(ImGuiCol.ButtonHovered); // #545454
    internal static Vector4 ColGreyAct => UseCustom ? new(100/255f, 100/255f, 100/255f, 1f) : Style(ImGuiCol.ButtonActive);  // #646464

    // Rows and cards: the row itself, and the sunken part with its options. Half see-through on purpose: solid ones
    // cancel out the opacity setting, and faint tints vanish completely once it's turned down.
    internal static Vector4 ColCard    => UseCustom ? new(64/255f, 64/255f, 64/255f, 0.5f) : Style(ImGuiCol.FrameBg);        // #383838 on the window
    internal static Vector4 ColCardHov => UseCustom ? new(80/255f, 80/255f, 80/255f, 0.5f) : Style(ImGuiCol.FrameBgHovered); // #404040 on the window
    internal static Vector4 ColWell    => UseCustom ? new(38/255f, 38/255f, 38/255f, 0.5f) : Style(ImGuiCol.FrameBg) with { W = Style(ImGuiCol.FrameBg).W * 0.4f }; // #2B2B2B on the window

    // Inputs, darker than what they sit on
    internal static Vector4 ColInput       => UseCustom ? new(28/255f, 28/255f, 28/255f, 1f) : Style(ImGuiCol.FrameBg);        // #1C1C1C
    internal static Vector4 ColInputHov    => UseCustom ? new(38/255f, 38/255f, 38/255f, 1f) : Style(ImGuiCol.FrameBgHovered); // #262626
    internal static Vector4 ColInputBorder => UseCustom ? new(74/255f, 74/255f, 74/255f, 1f) : Style(ImGuiCol.Border);         // #4A4A4A

    // Tables
    internal static Vector4 ColTableHead => UseCustom ? new(16/255f, 16/255f, 16/255f, 0.5f) : Style(ImGuiCol.TableHeaderBg);    // #202020 on the window
    internal static Vector4 ColRowGap    => UseCustom ? new(0f, 0f, 0f, 0.15f) : Style(ImGuiCol.TableBorderLight); // brings a row back down to the window colour
    internal static Vector4 ColLine      => UseCustom ? new(64/255f, 64/255f, 64/255f, 1f) : Style(ImGuiCol.TableBorderLight); // #404040
    internal static Vector4 ColRowHov    => ColWhite with { W = 0.05f };

    internal static Vector4 ColSwitchOn  => UseCustom ? ColGold : Style(ImGuiCol.CheckMark);
    internal static Vector4 ColSwitchOff => UseCustom ? new(90/255f, 90/255f, 90/255f, 1f) : Style(ImGuiCol.Button); // #5A5A5A

    // Line charts
    internal static Vector4 ColPlot => UseCustom ? ColGold : Style(ImGuiCol.PlotLines);

    // Status
    internal static Vector4 ColGreen    => UseCustom ? new( 80/255f, 200/255f,  80/255f, 1f) : ImGuiColors.SuccessForeground; // #50C850
    internal static Vector4 ColGreenMid => UseCustom ? ColGreen with { W = 0.35f } : Lift(ImGuiColors.SuccessBackground);
    internal static Vector4 ColGreenSub => UseCustom ? ColGreen with { W = 0.18f } : ImGuiColors.SuccessBackground;
    internal static Vector4 ColRed      => UseCustom ? new(220/255f,  80/255f,  80/255f, 1f) : ImGuiColors.ErrorForeground;   // #DC5050
    internal static Vector4 ColWarning  => UseCustom ? ColGold                                : ImGuiColors.WarningForeground;

    // Light blue accent (hdebug freeze). Same in both themes, so a frozen state always reads as frozen.
    internal static readonly Vector4 ColBlue    = new(20/255f, 186/255f, 228/255f, 1f); // #14BAE4
    internal static readonly Vector4 ColBlueMid = ColBlue with { W = 0.35f };
    internal static readonly Vector4 ColBlueSub = ColBlue with { W = 0.18f };

    // Orange accent for players targeting you (nearby list, default mark colour). Same in both themes.
    internal static readonly Vector4 ColOrange = new(235/255f, 130/255f, 80/255f, 1f); // #EB8250

    // Native game UI (server info bar text). Never follows the ImGui theme.
    internal static readonly Vector4 GameGreen = new(80/255f, 200/255f, 80/255f, 1f); // #50C850

    // PvP kill callouts, brighter than the UI palette so they read over the game world
    internal static readonly Vector4 CalloutWhite  = new(1f, 1f, 1f, 1f);
    internal static readonly Vector4 CalloutPurple = new(0.71f, 0.45f, 1f, 1f);
    internal static readonly Vector4 CalloutOrange = new(1f, 0.55f, 0.20f, 1f);
    internal static readonly Vector4 CalloutGold   = new(1f, 0.80f, 0.25f, 1f);

    // Tinted fills behind content (fate progress bars)
    internal static Vector4 ColRedBg     => UseCustom ? ColRed  with { W = 0.45f } : ImGuiColors.ErrorBackground;
    internal static Vector4 ColWarningBg => UseCustom ? ColGold with { W = 0.40f } : ImGuiColors.WarningBackground;

    // Job-role colours (nearby players "colour job names" option)
    internal static Vector4 ColRoleTank   => UseCustom ? new( 64/255f, 158/255f, 255/255f, 1f) : ImGuiColors.TankBlue;    // #409EFF
    internal static Vector4 ColRoleHealer => UseCustom ? new(127/255f, 247/255f,  94/255f, 1f) : ImGuiColors.HealerGreen; // #7FF75E
    internal static Vector4 ColRoleDps    => UseCustom ? new(255/255f, 125/255f, 125/255f, 1f) : ImGuiColors.DPSRed;      // #FF7D7D
    internal static Vector4 ColRoleOther  => UseCustom ? new(204/255f, 204/255f, 204/255f, 1f) : ImGuiColors.DalamudGrey; // #CCCCCC

    // Base classes included; anything unlisted (crafters, gatherers) falls through to "other"
    private static readonly HashSet<string> TankJobs =
        new(StringComparer.OrdinalIgnoreCase) { "PLD", "WAR", "DRK", "GNB", "GLA", "MRD" };
    private static readonly HashSet<string> HealerJobs =
        new(StringComparer.OrdinalIgnoreCase) { "WHM", "SCH", "AST", "SGE", "CNJ" };
    private static readonly HashSet<string> DpsJobs =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "MNK", "DRG", "NIN", "SAM", "RPR", "VPR", "PGL", "LNC", "ROG",  // melee
            "BRD", "MCH", "DNC", "ARC",                                     // physical ranged
            "BLM", "SMN", "RDM", "PCT", "BLU", "THM", "ACN",                // casters
        };

    internal static Vector4 JobRoleColor(string jobAbbr) =>
          TankJobs.Contains(jobAbbr)   ? Theme.ColRoleTank
        : HealerJobs.Contains(jobAbbr) ? Theme.ColRoleHealer
        : DpsJobs.Contains(jobAbbr)    ? Theme.ColRoleDps
        : Theme.ColRoleOther;
}
