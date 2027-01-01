namespace HoliestFluffiness;

// Single source of truth for byte signatures. SigTracker parses this file (SigTracker/index.py) and
// keys history off field names; `make check` fails if a sig literal appears in any other file.
//
// Renaming a field orphans its SigTracker/sigs/<name>.json history. Rename the JSON to match.
//
// Prefer FFXIVClientStructs when it already resolves the function.
public static class Sigs
{
    // AddonFadeMiddleBack draw; skipping it removes the black zone change fade (from Henchman)
    public const string FadeMiddleBackDraw     = "48 83 EC 28 80 B9 ?? ?? ?? ?? ?? 0F 84 ?? ?? ?? ?? 80 B9 ?? ?? ?? ?? ??";
    // Runs through `cmp byte [rcx+38]` and `mov [rcx+2C]`, so a patch moving the countdown fields FoodCheckHandler
    // reads (0x38 active, 0x2C remaining) breaks this sig instead of silently misreading memory
    public const string CountdownTimer         = "40 53 48 83 EC 40 80 79 38 00 48 8B D9 0F 84 ?? ?? ?? ?? 8B 41 28 89 41 2C";
    // A character emoting at a target
    public const string EmoteReceived          = "E8 ?? ?? ?? ?? 48 8D 8B ?? ?? ?? ?? 4C 89 74 24";
    public const string LoadIconByID           = "E8 ?? ?? ?? ?? 41 8D 45 3E";
    public const string LobbyError             = "40 53 48 83 EC 30 48 8B D9 49 8B C8 E8 ?? ?? ?? ?? 8B D0";
    public const string MouseClickDelay        = "EB 3F B8 ?? ?? ?? ?? 48 8B D7";
    // Includes the event-type switch (6/7/9/12) so the pattern stays unique across patches
    public const string ReceiveEvent           = "44 0F B7 C2 4D 8B D1 41 83 E8 06 74 ?? 41 83 E8 01 74 ?? 41 83 E8 02 74 ?? 41 83 F8 03";
    // Ground movement input (PlayerMoveController::ReadInput) and its two "is input enabled" checks,
    // same patterns as Lifestream's OverrideMovement.
    public const string RMIWalk                = "E8 ?? ?? ?? ?? 80 7B 3E 00 48 8D 3D";
    public const string RMIWalkIsInputEnabled1 = "E8 ?? ?? ?? ?? 84 C0 75 10 38 43 3C";
    public const string RMIWalkIsInputEnabled2 = "E8 ?? ?? ?? ?? 84 C0 75 03 88 47 3F";
}
