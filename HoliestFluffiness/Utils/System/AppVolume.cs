using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HoliestFluffiness;

// Per-app volume through Windows' audio sessions (the Volume Mixer slider). Matched by process name, and every matching
// session on every device moves together, since browsers play from several child processes. Media worker thread only.
//
// Raw COM instead of NAudio on purpose: NAudio's AudioSessionControl.Dispose never releases the session object, and
// each one alive is a listener Windows notifies on every volume change. Polling once a second piled up thousands,
// which flooded the kernel's paged pool (EtwD). Everything acquired here must be released before returning.
internal sealed unsafe class AppVolume : IDisposable
{
    private const int MaxCachedProcesses = 256;

    private const int RenderFlow     = 0;
    private const int ActiveDevices  = 1;
    private const int ClsCtxAll      = 23;
    private const int NotSystemSound = 1;

    // Vtable slots, in header order after the 3 IUnknown ones (IAudioSessionControl2 continues IAudioSessionControl)
    private const int EnumEndpointsSlot       = 3;
    private const int CollectionCountSlot     = 3;
    private const int CollectionItemSlot      = 4;
    private const int DeviceActivateSlot      = 3;
    private const int ManagerEnumeratorSlot   = 5;
    private const int SessionsCountSlot       = 3;
    private const int SessionsItemSlot        = 4;
    private const int ControlProcessIdSlot    = 14;
    private const int ControlSystemSoundsSlot = 15;
    private const int VolumeSetSlot           = 3;
    private const int VolumeGetSlot           = 4;

    private static readonly Guid DeviceEnumeratorClass = new("bcde0395-e52f-467c-8e3d-c4579291692e");
    private static readonly Guid DeviceEnumeratorId    = new("a95664d2-9614-4f35-a746-de8db63617e6");
    private static readonly Guid SessionManagerId      = new("77aa99a0-1bd6-484f-8bc7-2c654c9a9b6f");
    private static readonly Guid SessionControlId      = new("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d");
    private static readonly Guid SimpleVolumeId        = new("87ce5498-68d6-44e5-9215-6da47ef883d8");

    private readonly Dictionary<uint, string> processNames = new();
    private nint enumerator;

    // Null when the app has no audio session right now (not started, or between tracks in some players)
    // Audio devices come and go under us, so a failure only costs this read or write, never the poll
    public float? Read(string processName)
    {
        float? volume = null;
        ForEachSession(processName, session =>
        {
            if (volume != null) return true;
            var value = 0f;
            var hr = ((delegate* unmanaged<nint, float*, int>)WinRt.Slot(session, VolumeGetSlot))(session, &value);
            if (WinRt.Succeeded(hr)) volume = value;
            return WinRt.Succeeded(hr);
        });
        return volume;
    }

    public bool Write(string processName, float volume)
    {
        var target = Math.Clamp(volume, 0f, 1f);
        return ForEachSession(processName, session => WinRt.Succeeded(
            ((delegate* unmanaged<nint, float, Guid*, int>)WinRt.Slot(session, VolumeSetSlot))(session, target, null))) > 0;
    }

    // Returns how many matching sessions the action succeeded on
    private int ForEachSession(string processName, Func<nint, bool> action)
    {
        if (processName.Length == 0 || !EnsureEnumerator()) return 0;

        var count = 0;
        nint devices = 0;
        try
        {
            var hr = ((delegate* unmanaged<nint, int, int, nint*, int>)WinRt.Slot(enumerator, EnumEndpointsSlot))(
                enumerator, RenderFlow, ActiveDevices, &devices);
            if (!WinRt.Succeeded(hr) || !WinRt.Succeeded(WinRt.GetInt32(devices, CollectionCountSlot, out var deviceCount)))
                return 0;
            for (var i = 0; i < deviceCount; i++)
                count += ForEachDeviceSession(devices, (uint)i, processName, action);
        }
        finally
        {
            WinRt.Release(devices);
        }
        return count;
    }

    private int ForEachDeviceSession(nint devices, uint index, string processName, Func<nint, bool> action)
    {
        var count = 0;
        nint device = 0, manager = 0, sessions = 0;
        try
        {
            if (!WinRt.Succeeded(WinRt.GetPointerAt(devices, CollectionItemSlot, index, out device))) return 0;
            var iid = SessionManagerId;
            var hr = ((delegate* unmanaged<nint, Guid*, int, void*, nint*, int>)WinRt.Slot(device, DeviceActivateSlot))(
                device, &iid, ClsCtxAll, null, &manager);
            if (!WinRt.Succeeded(hr)
                || !WinRt.Succeeded(WinRt.GetPointer(manager, ManagerEnumeratorSlot, out sessions))
                || !WinRt.Succeeded(WinRt.GetInt32(sessions, SessionsCountSlot, out var sessionCount)))
                return 0;

            for (var i = 0; i < sessionCount; i++)
            {
                nint session = 0, control = 0, volume = 0;
                try
                {
                    if (WinRt.Succeeded(WinRt.GetPointerAt(sessions, SessionsItemSlot, (uint)i, out session))
                        && WinRt.Succeeded(WinRt.QueryInterface(session, SessionControlId, out control))
                        && IsOwnedBy(control, processName)
                        && WinRt.Succeeded(WinRt.QueryInterface(session, SimpleVolumeId, out volume))
                        && action(volume))
                        count++;
                }
                finally
                {
                    WinRt.Release(volume);
                    WinRt.Release(control);
                    WinRt.Release(session);
                }
            }
        }
        finally
        {
            WinRt.Release(sessions);
            WinRt.Release(manager);
            WinRt.Release(device);
        }
        return count;
    }

    private bool IsOwnedBy(nint control, string processName)
    {
        var system = ((delegate* unmanaged<nint, int>)WinRt.Slot(control, ControlSystemSoundsSlot))(control);
        return system == NotSystemSound
            && WinRt.Succeeded(WinRt.GetInt32(control, ControlProcessIdSlot, out var pid))
            && string.Equals(ProcessName((uint)pid), processName, StringComparison.OrdinalIgnoreCase);
    }

    private bool EnsureEnumerator()
    {
        if (enumerator != 0) return true;
        Guid classId = DeviceEnumeratorClass, interfaceId = DeviceEnumeratorId;
        nint created = 0;
        if (!WinRt.Succeeded(CoCreateInstance(&classId, 0, ClsCtxAll, &interfaceId, &created))) return false;
        enumerator = created;
        return true;
    }

    private string ProcessName(uint pid)
    {
        if (processNames.TryGetValue(pid, out var name)) return name;
        if (processNames.Count >= MaxCachedProcesses) processNames.Clear();
        try
        {
            using var process = Process.GetProcessById((int)pid);
            name = process.ProcessName;
        }
        catch (Exception)
        {
            // Exited or not ours to inspect
            name = "";
        }
        return processNames[pid] = name;
    }

    public void Dispose() => WinRt.Release(ref enumerator);

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(Guid* classId, nint outer, int context, Guid* interfaceId, nint* instance);
}
