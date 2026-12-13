using System;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace HoliestFluffiness;

// A text search with a ".*" regex toggle glued to its left. The pattern is compiled only when it changes, with a
// match timeout, so a bad or pathological pattern marks the box invalid (red border) instead of throwing or
// hanging the UI thread.
internal sealed class SearchBox(string id)
{
    private const float RegexGap = 4f; // tighter than item spacing, so the toggle reads as part of the box
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    public string Text = "";
    public bool UseRegex;

    private Regex? regex;
    private string compiledText = "";
    private bool compiledUseRegex;

    public bool IsValid { get; private set; } = true;
    public bool IsEmpty => string.IsNullOrWhiteSpace(Text);

    // Bumped whenever the text or the regex toggle changes, for callers that cache filtered results
    public int Version { get; private set; }

    // reserveRight: width to leave free after the box, for buttons drawn on the same line
    public void Draw(string hint, float reserveRight = 0f)
    {
        using (UseRegex ? Styles.GoldButton() : Styles.GreyButton())
        using (ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, UiConst.Rounding))
        {
            if (ImGui.Button($".*##{id}regex"))
                UseRegex = !UseRegex;
        }
        Ui.TooltipOnHover(UseRegex ? "Regex search (click to disable)" : "Plain text search (click to enable regex)");

        ImGui.SameLine(0f, RegexGap);
        using (Styles.SearchInput().Push(ImGuiCol.Border, Theme.ColRed, !IsValid))
        {
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - reserveRight);
            ImGui.InputTextWithHint($"##{id}", hint, ref Text, 64);
        }
        if (!IsValid) Ui.TooltipOnHover("Invalid regex pattern");

        Update();
    }

    // Plain text is a case-insensitive contains; an empty box matches everything
    public bool Matches(string input)
    {
        if (IsEmpty) return true;
        if (!UseRegex) return input.Contains(Text, StringComparison.OrdinalIgnoreCase);
        if (regex == null) return false;
        try
        {
            return regex.IsMatch(input);
        }
        catch (RegexMatchTimeoutException)
        {
            IsValid = false;
            return false;
        }
    }

    private void Update()
    {
        if (compiledText == Text && compiledUseRegex == UseRegex) return;
        compiledText     = Text;
        compiledUseRegex = UseRegex;
        Version++;

        regex   = null;
        IsValid = true;
        if (!UseRegex || IsEmpty) return;
        try
        {
            regex = new Regex(Text, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);
        }
        catch (ArgumentException)
        {
            IsValid = false;
        }
    }
}
