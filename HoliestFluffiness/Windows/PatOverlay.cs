using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Plugin.Services;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// The pat combo: the count, its rank, and a line that runs out. Milestones land just above it, "+1 Name" to the right.
// What you give gets the same, just smaller and over their head
public class PatOverlay : HfOverlayWindow
{
    private const float PopMs           = 120f;
    private const float ComboHoldMs     = 1000f; // after the combo is over, so the last sound gets its moment
    private const float MilestoneHoldMs = 1500f;
    private const float FadeMs          = 500f;

    private const float NumberGap   = 18f; // between the number and the name
    private const float LineHeight  = 6f;
    private const float HurryBelow  = 0.3f; // the line turns red from here

    private const float TotalScale   = 0.45f;
    private const float TotalHoldMs  = 2500f; // for a lone pat, in a combo it stays for as long as that does
    private const float TotalFlashMs = 400f;

    private const float FeedScale   = 0.4f;
    private const float FeedGap     = 30f;
    private const float FeedSlide   = 40f; // new lines slide in from this far out
    private const float FeedSlideMs = 150f;

    private readonly Sparkles sparkles = new();

    // One combo on screen and how it's drawn
    private sealed class View(PatCombo combo)
    {
        public readonly PatCombo Combo = combo;
        public long  BurstTick;
        public float Unit;
        public bool  ShowCombo, ShowTotal;
        public bool  Tight; // centre what's there now, instead of leaving room for the longest name
    }

    private readonly View received;
    private readonly View given;

    // Room for the nameplate itself
    private const float HeadGap = 35f;

    private long milestoneBurstTick;

    private readonly Configuration config;
    private readonly PatHandler    handler;
    private readonly IFontHandle   font;
    private readonly IObjectTable  objectTable;
    private readonly IGameGui      gameGui;

    public PatOverlay(Configuration config, PatHandler handler, IFontHandle font, IObjectTable objectTable, IGameGui gameGui)
        : base("##HFPatOverlay")
    {
        this.objectTable = objectTable;
        this.gameGui     = gameGui;
        received = new View(handler.Received);
        given    = new View(handler.Given) { Tight = true };
        this.config  = config;
        this.handler = handler;
        this.font    = font;
    }

    private static float Since(long tick) => Environment.TickCount64 - tick;

    private bool ComboUp(View v) => v.ShowCombo && v.Combo.Count > 0 &&
                                    (v.Combo.EndTick == 0 || Since(v.Combo.EndTick) < ComboHoldMs + FadeMs);

    private bool MilestoneUp => config.PatMilestoneText && handler.Milestone != null &&
                                Since(handler.MilestoneTick) < MilestoneHoldMs + FadeMs;

    private bool TotalUp(View v) => v.ShowTotal && v.Combo.TotalTick != 0 &&
                                    (Since(v.Combo.TotalTick) < TotalHoldMs + FadeMs || ComboUp(v));

    private bool GivenUp => ComboUp(given) || TotalUp(given);

    private bool FeedUp => config.PatFeedShow && handler.Feed.Count > 0;

    public override void PreOpenCheck()
    {
        (received.ShowCombo, received.ShowTotal, received.Unit) = (config.PatComboShow, config.PatTotalShow, config.PatTextScale);
        (given.ShowCombo, given.ShowTotal, given.Unit)          = (config.PatGivenShow, config.PatGivenTotal, config.PatGivenScale);
        IsOpen = ComboUp(received) || TotalUp(received) || GivenUp || MilestoneUp || FeedUp || sparkles.Any;
    }

    public override void Draw()
    {
        var drawList = ImGui.GetWindowDrawList();
        var dt       = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.1f);

        using (font.Push())
        {
            var vp     = ImGui.GetMainViewport();
            var center = vp.Pos + new Vector2(vp.Size.X * 0.5f, vp.Size.Y * config.PatTextHeight);
            if (GivenUp && HeadPosition(handler.GivenTargetId) is { } head) DrawView(drawList, given, AboveHead(head), dt);
            DrawView(drawList, received, center, dt);
            if (FeedUp) DrawFeed(drawList, center);
            // Halfway between the two sizes, so they clear each other however they're scaled
            var main  = config.PatComboShow ? config.PatTextScale
                      : Math.Max(config.PatTotalShow ? TotalScale * config.PatTextScale : 0f, config.PatFeedShow ? FeedScale * config.PatFeedScale : 0f);
            var above = ImGui.GetFontSize() * (main + config.PatSplashScale) * 0.5f;
            if (MilestoneUp) DrawMilestone(drawList, center - new Vector2(0, above), dt);
        }

        sparkles.UpdateAndDraw(drawList, dt);
    }

    private void DrawView(ImDrawListPtr drawList, View v, Vector2 center, float dt)
    {
        if (ComboUp(v)) DrawCombo(drawList, v, center, dt);
        if (TotalUp(v)) DrawTotal(drawList, v, center);
    }

    // Where the nameplate sits. Null when they're gone or off screen
    private unsafe Vector2? HeadPosition(ulong id)
    {
        if (objectTable.SearchById(id) is not { } target) return null;
        FFXIVClientStructs.FFXIV.Common.Math.Vector3 world;
        ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)target.Address)->GetNamePlateWorldPosition(&world);
        return gameGui.WorldToScreen(world, out var screen) ? screen : null;
    }

    // High enough that the lowest line clears the nameplate
    private Vector2 AboveHead(Vector2 head)
    {
        var lines = !given.ShowCombo ? TotalScale * 0.5f : given.ShowTotal ? 1.25f : 0.7f;
        return head - new Vector2(0, HeadGap + ImGui.GetFontSize() * given.Unit * lines);
    }

    // Starts a touch large and settles, so every hit visibly lands
    private static float Pop(float t) => t < PopMs ? 1.25f - 0.25f * (t / PopMs) : 1f;

    private static float Fade(float t, float holdMs) => Math.Clamp(1f - (t - holdMs) / FadeMs, 0f, 1f);

    // Where the number ends and the name starts. Fixed, so the number grows left, the name grows right and nothing
    // jumps around. Sits so that the longest name ends up centred on screen
    private static (Vector2 Split, float NameWidth) Layout(View v, Vector2 center)
    {
        var name   = 0f;
        // The first one has no number yet, but its spot is kept so nothing moves when x2 shows up
        var number = CalloutText.Measure(v.Tight ? $"x{Math.Max(v.Combo.Count, PatHandler.MinCombo)}" : "x00", v.Unit).X;
        if (v.Tight) name = CalloutText.Measure(PatHandler.TierFor(v.Combo.Count).Name(v.Combo.Kind), v.Unit).X;
        else foreach (var tier in PatHandler.Tiers)
            foreach (var kind in PatHandler.Kinds) name = Math.Max(name, CalloutText.Measure(tier.Name(kind), v.Unit).X);
        // Just a name and nothing under it to line up with
        if (v.Tight && !v.Combo.IsCombo && !v.ShowTotal) number = -NumberGap * v.Unit;
        return (center + new Vector2((number - name) * 0.5f, 0), name);
    }

    private void DrawCombo(ImDrawListPtr drawList, View v, Vector2 center, float dt)
    {
        var combo  = v.Combo;
        var unit   = v.Unit;
        var tier   = PatHandler.TierFor(combo.Count);
        var over   = combo.EndTick != 0;
        var alpha  = over ? Fade(Since(combo.EndTick), ComboHoldMs) : 1f;
        var name   = tier.Name(combo.Kind);
        var number = combo.IsCombo ? $"x{combo.Count}" : "";
        var height = ImGui.GetFontSize() * unit;
        var gap    = NumberGap * unit * 0.5f;
        var split  = Layout(v, center).Split;

        var left  = combo.IsCombo ? split.X - gap - CalloutText.Measure(number, unit).X : split.X + gap;
        var right = split.X + gap + CalloutText.Measure(name, unit).X;
        var mid   = new Vector2((left + right) * 0.5f, center.Y);
        var size  = new Vector2(right - left, height);

        // A burst for every new rank and one for the end, a shimmer in between
        var burstTick = over ? combo.EndTick : combo.Count == tier.From ? combo.HitTick : v.BurstTick;
        if (burstTick != v.BurstTick)
        {
            v.BurstTick = burstTick;
            sparkles.Burst(tier.Color, mid, size, tier.Sparkle, unit);
        }
        if (!over) sparkles.Shimmer(tier.Color, mid, size, tier.Sparkle, unit, dt);

        // The number pops on every hit, the name only when it changes
        var numberScale = Pop(Since(over ? combo.EndTick : combo.HitTick)) * unit;
        var nameScale   = Pop(Since(v.BurstTick)) * unit;
        var numberHalf  = CalloutText.Measure(number, numberScale).X * 0.5f;
        var nameHalf    = CalloutText.Measure(name, nameScale).X * 0.5f;
        if (combo.IsCombo) CalloutText.Draw(drawList, number, split - new Vector2(gap + numberHalf, 0), numberScale, tier.Color, alpha);
        CalloutText.Draw(drawList, name, split + new Vector2(gap + nameHalf, 0), nameScale, tier.Color, alpha);

        if (!over) DrawTimer(drawList, combo, new Vector2(left, center.Y + height * 0.55f), right - left, tier.Color, unit);
    }

    // Runs under the whole text and drains towards the number
    private void DrawTimer(ImDrawListPtr drawList, PatCombo combo, Vector2 pos, float width, Vector4 color, float unit)
    {
        var timeLeft = combo.TimeLeft(handler.ComboWindowMs);
        var height   = Math.Max(3f, LineHeight * unit);
        var round    = height * 0.5f;
        var border   = new Vector2(2f);
        drawList.AddRectFilled(pos - border, pos + new Vector2(width, height) + border, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.7f)), round + 2f);

        var fill = width * timeLeft;
        if (fill < 1f) return;
        drawList.AddRectFilled(pos, pos + new Vector2(fill, height), ImGui.GetColorU32(timeLeft < HurryBelow ? Theme.ColRed : color), round);
    }

    private static (string Number, string Label) TotalText(PatCombo combo)
    {
        var word = PatHandler.Words(combo.TotalKind);
        return ($"{combo.Total:N0}", (combo.Total == 1 ? word.One : word.Many).ToUpperInvariant());
    }

    // Lined up with the combo above it: the number grows left, the word stays put. With the combo switched off there's
    // nothing to line up with, so it takes the middle instead
    private void DrawTotal(ImDrawListPtr drawList, View v, Vector2 center)
    {
        var combo = v.Combo;
        var t     = Since(combo.TotalTick);
        var alpha = Fade(t, TotalHoldMs);
        if (ComboUp(v))
            alpha = Math.Max(alpha, combo.EndTick == 0 ? 1f : Fade(Since(combo.EndTick), ComboHoldMs));

        var unit = TotalScale * v.Unit;
        var gap  = NumberGap * unit * 0.5f;
        var (number, label) = TotalText(combo);
        var at   = v.ShowCombo
            ? Layout(v, center).Split + new Vector2(0, ImGui.GetFontSize() * v.Unit * 0.98f)
            : center + new Vector2((CalloutText.Measure(number, unit).X - CalloutText.Measure(label, unit).X) * 0.5f, 0);

        // Flashes gold as it goes up
        var color = Vector4.Lerp(Theme.CalloutGold, Theme.CalloutWhite, Math.Clamp(t / TotalFlashMs, 0f, 1f));
        var scale = Pop(t) * unit;
        CalloutText.Draw(drawList, number, at - new Vector2(gap + CalloutText.Measure(number, scale).X * 0.5f, 0), scale, color, alpha);
        CalloutText.Draw(drawList, label, at + new Vector2(gap + CalloutText.Measure(label, unit).X * 0.5f, 0), unit, Theme.CalloutWhite, alpha);
    }

    private void DrawFeed(ImDrawListPtr drawList, Vector2 center)
    {
        var scale = FeedScale * config.PatFeedScale;
        var step  = ImGui.GetFontSize() * scale * 1.1f;

        // To the right of the combo, or of the centred total. With neither on it's just a centred list
        var centred = !config.PatComboShow && !config.PatTotalShow;
        var left    = center;
        if (config.PatComboShow)
        {
            var (split, nameWidth) = Layout(received, center);
            left = split + new Vector2(nameWidth + (NumberGap * 0.5f + FeedGap) * config.PatTextScale, 0);
        }
        else if (config.PatTotalShow)
        {
            var unit = TotalScale * config.PatTextScale;
            var (number, label) = TotalText(handler.Received);
            var width = CalloutText.Measure(number, unit).X + NumberGap * unit + CalloutText.Measure(label, unit).X;
            left.X += width * 0.5f + FeedGap * config.PatTextScale;
        }

        for (var i = 0; i < handler.Feed.Count; i++)
        {
            var line  = handler.Feed[i];
            var t     = Since(line.Tick);
            var slide = Math.Clamp(1f - t / FeedSlideMs, 0f, 1f);
            var pos   = (centred ? center : left + new Vector2(CalloutText.Measure(line.Text, scale).X * 0.5f, 0))
                      + new Vector2(slide * FeedSlide, i * step);
            CalloutText.Draw(drawList, line.Text, pos, scale, Theme.CalloutWhite, (1f - slide) * Fade(t, PatHandler.FeedMs - FadeMs));
        }
    }

    private void DrawMilestone(ImDrawListPtr drawList, Vector2 center, float dt)
    {
        const int Sparkle = 3;
        var unit  = config.PatSplashScale;
        var t     = Since(handler.MilestoneTick);
        var text  = handler.Milestone!;
        var scale = Pop(t) * unit;
        var size  = CalloutText.Measure(text, unit);

        if (milestoneBurstTick != handler.MilestoneTick)
        {
            milestoneBurstTick = handler.MilestoneTick;
            sparkles.Burst(Theme.CalloutGold, center, size, Sparkle, unit);
        }
        if (t < MilestoneHoldMs) sparkles.Shimmer(Theme.CalloutGold, center, size, Sparkle, unit, dt);

        CalloutText.Draw(drawList, text, center, scale, Theme.CalloutGold, Fade(t, MilestoneHoldMs));
    }
}
