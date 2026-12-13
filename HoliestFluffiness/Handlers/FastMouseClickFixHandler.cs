using System;
using Dalamud.Memory;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness.Handlers;

// Patches out a jump in the client's mouse click handler that imposes an artificial delay between clicks. The sig's
// first two bytes are fixed (EB 3F = "jmp short +0x3F"), so disable restores them without reading memory back.
public sealed class FastMouseClickFixHandler : IDisposable
{
    private static readonly byte[] OriginalBytes = [0xEB, 0x3F];
    private static readonly byte[] PatchedBytes  = [0x90, 0x90];

    private readonly Configuration config;
    private readonly IPluginLog log;

    private nint address;
    private bool patched;

    public bool IsAvailable => address != nint.Zero;
    public bool IsEnabled   => patched;

    public FastMouseClickFixHandler(Configuration config, ISigScanner sigScanner, IPluginLog log)
    {
        this.config = config;
        this.log    = log;

        try
        {
            address = sigScanner.ScanText(Sigs.MouseClickDelay);
            if (config.FastMouseClickFixEnabled)
                EnableInternal();
        }
        catch (Exception ex)
        {
            FeatureFaults.Report("FastMouseClickFix", ex, disabled: true);
            log.Warning(ex, "FastMouseClickFix: sig scan failed.");
        }
    }

    public void Enable()
    {
        config.FastMouseClickFixEnabled = true;
        config.Save();
        EnableInternal();
    }

    public void Disable()
    {
        config.FastMouseClickFixEnabled = false;
        config.Save();
        DisableInternal();
    }

    private void EnableInternal()
    {
        if (patched || address == nint.Zero) return;
        if (WriteBytes(address, PatchedBytes))
            patched = true;
        else
            log.Warning("FastMouseClickFix: patch write failed.");
    }

    private void DisableInternal()
    {
        if (!patched) return;
        WriteBytes(address, OriginalBytes);
        patched = false;
    }

    // Code pages are read/execute only, so open them for the write and put the old protection back
    private static bool WriteBytes(nint address, byte[] bytes)
    {
        try
        {
            MemoryHelper.ChangePermission(address, bytes.Length, MemoryProtection.ExecuteReadWrite, out var oldProtect);
            MemoryHelper.WriteRaw(address, bytes);
            MemoryHelper.ChangePermission(address, bytes.Length, oldProtect, out _);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Dispose() => DisableInternal();
}
