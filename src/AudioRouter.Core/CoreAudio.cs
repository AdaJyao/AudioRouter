using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AudioRouter.Core;

public sealed record EndpointInfo(int Index, string Id, string Name, bool IsDefault, int Channels, int SampleRate, int Bits)
{
    public string Display => $"[{Index}] {(IsDefault ? "*" : " ")} {Name}  ({Channels}ch/{SampleRate}Hz/{Bits}bit)  {Id}";
}

public sealed record SessionInfo(
    int EndpointIndex,
    string EndpointId,
    string EndpointName,
    int Pid,
    string ProcessName,
    string? ExePath,
    string State,
    float Volume,
    bool Mute,
    float Peak,
    string InstanceId);

public static class CoreAudio
{
    private const uint ClsctxAll = 23;
    private const int DeviceStateActive = 1;
    private static readonly PropertyKey PkeyDeviceFriendlyName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);

    internal static IMMDeviceEnumerator CreateEnumerator()
    {
        Type t = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!;
        return (IMMDeviceEnumerator)Activator.CreateInstance(t)!;
    }

    public static List<EndpointInfo> GetEndpoints(EDataFlow flow = EDataFlow.eRender)
    {
        var result = new List<EndpointInfo>();
        var en = CreateEnumerator();
        try
        {
            string? defaultId = null;
            if (en.GetDefaultAudioEndpoint(flow, ERole.eMultimedia, out IMMDevice defDev) >= 0 && defDev != null)
            {
                try
                {
                    if (defDev.GetId(out string did) >= 0) defaultId = did;
                }
                finally
                {
                    Marshal.ReleaseComObject(defDev);
                }
            }

            int hr = en.EnumAudioEndpoints(flow, DeviceStateActive, out IMMDeviceCollection coll);
            if (hr < 0) throw new COMException($"EnumAudioEndpoints failed 0x{hr:X8}", hr);
            try
            {
                hr = coll.GetCount(out uint count);
                if (hr < 0) throw new COMException($"GetCount failed 0x{hr:X8}", hr);
                for (uint i = 0; i < count; i++)
                {
                    if (coll.Item(i, out IMMDevice dev) < 0 || dev == null) continue;
                    try
                    {
                        dev.GetId(out string id);
                        string name = ReadFriendlyName(dev);
                        var (ch, rate, bits) = ReadMixFormat(dev);
                        result.Add(new EndpointInfo((int)i, id, name, id == defaultId, ch, rate, bits));
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(dev);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(coll);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(en);
        }
        return result;
    }

    public static List<SessionInfo> GetSessions(EDataFlow flow = EDataFlow.eRender)
    {
        var endpoints = GetEndpoints(flow);
        var result = new List<SessionInfo>();
        var en = CreateEnumerator();
        try
        {
            foreach (var ep in endpoints)
            {
                if (en.GetDevice(ep.Id, out IMMDevice dev) < 0 || dev == null) continue;
                try
                {
                    Guid iid = typeof(IAudioSessionManager2).GUID;
                    if (dev.Activate(ref iid, ClsctxAll, IntPtr.Zero, out object mgrObj) < 0 || mgrObj == null) continue;
                    try
                    {
                        var mgr = (IAudioSessionManager2)mgrObj;
                        if (mgr.GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum) < 0 || sessionEnum == null) continue;
                        try
                        {
                            if (sessionEnum.GetCount(out int count) < 0) continue;
                            for (int i = 0; i < count; i++)
                            {
                                if (sessionEnum.GetSession(i, out IAudioSessionControl control) < 0 || control == null) continue;
                                try
                                {
                                    var info = DescribeSession(control, ep);
                                    if (info != null) result.Add(info);
                                }
                                catch
                                {
                                    // One broken session must not kill the listing; skip it.
                                }
                                finally
                                {
                                    Marshal.ReleaseComObject(control);
                                }
                            }
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(sessionEnum);
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(mgrObj);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(dev);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(en);
        }
        return result;
    }

    private static SessionInfo? DescribeSession(IAudioSessionControl control, EndpointInfo ep)
    {
        IAudioSessionControl2 ctl2;
        try { ctl2 = (IAudioSessionControl2)control; }
        catch (InvalidCastException) { return null; }

        uint pid = 0;
        ctl2.GetProcessId(out pid);
        string instanceId = "";
        try { if (ctl2.GetSessionInstanceIdentifier(out string sid) >= 0) instanceId = sid ?? ""; } catch { }
        uint state = 0;
        control.GetState(out state);

        float vol = 0f;
        bool mute = false;
        float peak = 0f;
        try
        {
            var sav = (ISimpleAudioVolume)control;
            sav.GetMasterVolume(out vol);
            sav.GetMute(out mute);
        }
        catch { }
        try
        {
            var meter = (IAudioMeterInformation)control;
            meter.GetPeakValue(out peak);
        }
        catch { }

        var (procName, exePath) = GetProcessInfo(pid);
        return new SessionInfo(ep.Index, ep.Id, ep.Name, (int)pid, procName, exePath, StateName(state), vol, mute, peak, instanceId);
    }

    private static string StateName(uint state) => state switch
    {
        0 => "Inactive",
        1 => "Active",
        2 => "Expired",
        _ => $"State{state}"
    };

    private static (string name, string? path) GetProcessInfo(uint pid)
    {
        if (pid == 0) return ("SystemSounds", null);
        try
        {
            using var p = Process.GetProcessById((int)pid);
            string? path = null;
            try { path = p.MainModule?.FileName; } catch { }
            return (p.ProcessName, path);
        }
        catch
        {
            return ("pid:" + pid.ToString(), null);
        }
    }

    public static bool SetSessionVolume(string instanceId, float level)
        => ApplyToSession(instanceId, sav => sav.SetMasterVolume(Math.Clamp(level, 0f, 1f), IntPtr.Zero));

    public static bool SetSessionMute(string instanceId, bool mute)
        => ApplyToSession(instanceId, sav => sav.SetMute(mute, IntPtr.Zero));

    private static bool ApplyToSession(string instanceId, Action<ISimpleAudioVolume> action)
    {
        if (string.IsNullOrEmpty(instanceId)) return false;
        var en = CreateEnumerator();
        try
        {
            int hr = en.EnumAudioEndpoints(EDataFlow.eRender, DeviceStateActive, out IMMDeviceCollection coll);
            if (hr < 0) return false;
            try
            {
                coll.GetCount(out uint count);
                for (uint i = 0; i < count; i++)
                {
                    if (coll.Item(i, out IMMDevice dev) < 0 || dev == null) continue;
                    try
                    {
                        Guid iid = typeof(IAudioSessionManager2).GUID;
                        if (dev.Activate(ref iid, ClsctxAll, IntPtr.Zero, out object mgrObj) < 0 || mgrObj == null) continue;
                        try
                        {
                            var mgr = (IAudioSessionManager2)mgrObj;
                            if (mgr.GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum) < 0 || sessionEnum == null) continue;
                            try
                            {
                                if (sessionEnum.GetCount(out int scount) < 0) continue;
                                for (int k = 0; k < scount; k++)
                                {
                                    if (sessionEnum.GetSession(k, out IAudioSessionControl control) < 0 || control == null) continue;
                                    try
                                    {
                                        if (control is not IAudioSessionControl2 ctl2) continue;
                                        if (ctl2.GetSessionInstanceIdentifier(out string sid) < 0 || !string.Equals(sid, instanceId, StringComparison.Ordinal)) continue;
                                        var sav = (ISimpleAudioVolume)control;
                                        action(sav);
                                        return true;
                                    }
                                    catch
                                    {
                                        // broken session: keep looking
                                    }
                                    finally
                                    {
                                        Marshal.ReleaseComObject(control);
                                    }
                                }
                            }
                            finally
                            {
                                Marshal.ReleaseComObject(sessionEnum);
                            }
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(mgrObj);
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(dev);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(coll);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(en);
        }
        return false;
    }

    private static string ReadFriendlyName(IMMDevice dev)
    {
        int hr = dev.OpenPropertyStore(0, out IPropertyStore store);
        if (hr < 0 || store == null) return "";
        try
        {
            var pk = PkeyDeviceFriendlyName;
            if (store.GetValue(ref pk, out PropVariant pv) < 0) return "";
            try { return pv.GetString() ?? ""; }
            finally { pv.Clear(); }
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    private static (int channels, int sampleRate, int bits) ReadMixFormat(IMMDevice dev)
    {
        try
        {
            Guid iid = typeof(IAudioClient).GUID;
            if (dev.Activate(ref iid, ClsctxAll, IntPtr.Zero, out object obj) < 0 || obj == null) return (-1, -1, -1);
            try
            {
                var client = (IAudioClient)obj;
                if (client.GetMixFormat(out IntPtr fmt) < 0 || fmt == IntPtr.Zero) return (-1, -1, -1);
                try
                {
                    int channels = Marshal.ReadInt16(fmt, 2);
                    int sampleRate = Marshal.ReadInt32(fmt, 4);
                    int bits = Marshal.ReadInt16(fmt, 14);
                    return (channels, sampleRate, bits);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(fmt);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(obj);
            }
        }
        catch
        {
            return (-1, -1, -1);
        }
    }
}
