using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using LifestreamAddress = (string Name, int World, int City, int Ward, int PropertyType, int Plot, int Apartment, bool ApartmentSubdivision, bool AliasEnabled, string Alias);

namespace HoliestFluffiness;

// The Lifestream plugin's IPC. Subscribers are made once; calling one while Lifestream is not loaded throws,
// so queries swallow that and return a safe value, while actions let it reach the caller to report.
internal static class LifestreamIpc
{
    internal const string PluginName = "Lifestream";

    internal const string IsBusyGate                        = "Lifestream.IsBusy";
    internal const string AbortGate                         = "Lifestream.Abort";
    internal const string ChangeCharacterGate               = "Lifestream.ChangeCharacter";
    internal const string GoToHousingAddressGate            = "Lifestream.GoToHousingAddress";
    internal const string HousingAethernetTeleportByIdGate  = "Lifestream.HousingAethernetTeleportById";
    internal const string GetActiveResidentialAetheryteGate = "Lifestream.GetActiveResidentialAetheryte";

    internal static readonly string[] All =
    [
        IsBusyGate, AbortGate, ChangeCharacterGate, GoToHousingAddressGate, HousingAethernetTeleportByIdGate,
        GetActiveResidentialAetheryteGate,
    ];

    private static IDalamudPluginInterface? pluginInterface;
    private static ICallGateSubscriber<bool>? isBusy;
    private static ICallGateSubscriber<object>? abort;
    // ChangeCharacter returns an ErrorCode enum; object avoids an InvalidCastException
    private static ICallGateSubscriber<string, string, object>? changeCharacter;
    private static ICallGateSubscriber<LifestreamAddress, object>? goToHousingAddress;
    private static ICallGateSubscriber<uint, bool>? housingAethernetTeleportById;
    private static ICallGateSubscriber<uint>? getActiveResidentialAetheryte;

    internal static void Initialize(IDalamudPluginInterface pi)
    {
        pluginInterface               = pi;
        isBusy                        = pi.GetIpcSubscriber<bool>(IsBusyGate);
        abort                         = pi.GetIpcSubscriber<object>(AbortGate);
        changeCharacter               = pi.GetIpcSubscriber<string, string, object>(ChangeCharacterGate);
        goToHousingAddress            = pi.GetIpcSubscriber<LifestreamAddress, object>(GoToHousingAddressGate);
        housingAethernetTeleportById  = pi.GetIpcSubscriber<uint, bool>(HousingAethernetTeleportByIdGate);
        getActiveResidentialAetheryte = pi.GetIpcSubscriber<uint>(GetActiveResidentialAetheryteGate);
    }

    internal static bool IsLoaded() => pluginInterface != null && InstalledPlugins.IsLoaded(pluginInterface, PluginName);

    // Whether Lifestream answers IPC at all
    internal static bool Responds()
    {
        try { Gate(isBusy).InvokeFunc(); return true; }
        catch { return false; }
    }

    // False when busy can't be asked
    internal static bool IsBusy()
    {
        try { return Gate(isBusy).InvokeFunc(); }
        catch { return false; }
    }

    // 0 when unknown or Lifestream can't be asked
    internal static uint ActiveResidentialAetheryte()
    {
        try { return Gate(getActiveResidentialAetheryte).InvokeFunc(); }
        catch { return 0; }
    }

    // Actions below throw when Lifestream is missing; callers report the failure
    internal static void Abort() => Gate(abort).InvokeAction();

    internal static void ChangeCharacter(string name, string world) => Gate(changeCharacter).InvokeFunc(name, world);

    internal static void GoToHousingAddress(LifestreamAddress address) => Gate(goToHousingAddress).InvokeAction(address);

    internal static bool HousingAethernetTeleport(uint aethernetId) => Gate(housingAethernetTeleportById).InvokeFunc(aethernetId);

    private static T Gate<T>(T? subscriber) where T : class =>
        subscriber ?? throw new InvalidOperationException("LifestreamIpc.Initialize was not called");
}
