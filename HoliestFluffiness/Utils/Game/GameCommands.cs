using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace HoliestFluffiness;

// Running chat commands through the game, including native ones ProcessCommand cannot
internal static class GameCommands
{
    internal static unsafe void Execute(string command)
    {
        var uiModule = UIModule.Instance();
        if (uiModule == null) return;
        var shellModule = uiModule->GetRaptureShellModule();
        if (shellModule == null) return;
        var str = Utf8String.FromString(command);
        shellModule->ExecuteCommandInner(str, uiModule);
        str->Dtor(true);
    }

    // For commands that only accept placeholders (/blacklist add, /partycmd add): targets obj, runs
    // with <t>, restores the target. <t> resolves synchronously, so the swap never shows.
    internal static void ExecuteOnTarget(ITargetManager targetManager, IGameObject obj, string commandWithT)
    {
        var previous = targetManager.Target;
        targetManager.Target = obj;
        Execute(commandWithT);
        targetManager.Target = previous;
    }

    internal static void StopAutoMove() => Execute("/automove off");
}
