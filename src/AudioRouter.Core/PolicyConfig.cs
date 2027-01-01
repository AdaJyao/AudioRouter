using System.Runtime.InteropServices;

namespace AudioRouter.Core;

/// <summary>
/// Raw WinRT factory for Windows.Media.Internal.AudioPolicyConfig
/// (same path used by the Settings "App volume and device preferences" page,
/// EarTrumpet and SoundVolumeView). Undocumented; version-gated IID.
/// Vtable: [.. IInspectable ..] ... slot 25 = SetPersistedDefaultAudioEndpoint,
/// slot 26 = GetPersistedDefaultAudioEndpoint, slot 2 = Release.
/// </summary>
public sealed class PolicyConfig : IDisposable
{
    private const string ClassId = "Windows.Media.Internal.AudioPolicyConfig";
    private const int SlotSetPersisted = 25;
    private const int SlotGetPersisted = 26;
    public const int HresultAccessDenied = unchecked((int)0x80070005);
    public const int HresultInvalidArg = unchecked((int)0x80070057);
    public const int HresultNotFound = unchecked((int)0x80070490);

    public static readonly Guid IidDownlevel = new("2a59116d-6c4f-45e0-a74f-707e3fef9258");
    public static readonly Guid Iid21H2 = new("ab3d4648-e242-459f-b02f-541c70306324");

    public static Guid CurrentIid => Environment.OSVersion.Version.Build >= 21390 ? Iid21H2 : IidDownlevel;

    private IntPtr _factory;

    public PolicyConfig()
    {
        int hr = Native.WindowsCreateString(ClassId, (uint)ClassId.Length, out IntPtr classHString);
        if (hr < 0) throw Error("WindowsCreateString(classId)", hr);
        try
        {
            Guid iid = CurrentIid;
            hr = Native.RoGetActivationFactory(classHString, ref iid, out _factory);
            if (hr < 0) throw Error("RoGetActivationFactory(AudioPolicyConfig)", hr);
        }
        finally
        {
            Native.WindowsDeleteString(classHString);
        }
    }

    public void Set(uint processId, EDataFlow flow, ERole role, string? packedDeviceId)
    {
        IntPtr deviceHString = IntPtr.Zero;
        if (packedDeviceId != null)
        {
            int hr0 = Native.WindowsCreateString(packedDeviceId, (uint)packedDeviceId.Length, out deviceHString);
            if (hr0 < 0) throw Error("WindowsCreateString(deviceId)", hr0);
        }
        try
        {
            var fn = GetDelegate<SetPersistedDelegate>(_factory, SlotSetPersisted);
            int hr = fn(_factory, processId, (int)flow, (int)role, deviceHString);
            if (hr < 0) throw Error($"SetPersistedDefaultAudioEndpoint(pid={processId}, flow={flow}, role={role})", hr);
        }
        finally
        {
            if (deviceHString != IntPtr.Zero) Native.WindowsDeleteString(deviceHString);
        }
    }

    public string? Get(uint processId, EDataFlow flow, ERole role)
    {
        var fn = GetDelegate<GetPersistedDelegate>(_factory, SlotGetPersisted);
        int hr = fn(_factory, processId, (int)flow, (int)role, out IntPtr deviceHString);
        if (hr == HresultNotFound) return null;
        if (hr < 0) throw Error($"GetPersistedDefaultAudioEndpoint(pid={processId}, flow={flow}, role={role})", hr);
        if (deviceHString == IntPtr.Zero) return null;
        try
        {
            IntPtr buffer = Native.WindowsGetStringRawBuffer(deviceHString, out uint length);
            if (buffer == IntPtr.Zero) return null;
            return Marshal.PtrToStringUni(buffer, (int)length);
        }
        finally
        {
            Native.WindowsDeleteString(deviceHString);
        }
    }

    public const string MmdevapiPrefix = "\\\\?\\SWD#MMDEVAPI#";
    private const string RenderInterfaceSuffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
    private const string CaptureInterfaceSuffix = "#{2eef81be-33fa-4800-9670-1cd474972c3f}";

    public static string PackRender(string deviceId) => MmdevapiPrefix + deviceId + RenderInterfaceSuffix;
    public static string PackCapture(string deviceId) => MmdevapiPrefix + deviceId + CaptureInterfaceSuffix;

    public static string Unpack(string packed)
    {
        string s = packed;
        if (s.StartsWith(MmdevapiPrefix, StringComparison.Ordinal)) s = s.Substring(MmdevapiPrefix.Length);
        if (s.EndsWith(RenderInterfaceSuffix, StringComparison.OrdinalIgnoreCase)) s = s[..^RenderInterfaceSuffix.Length];
        else if (s.EndsWith(CaptureInterfaceSuffix, StringComparison.OrdinalIgnoreCase)) s = s[..^CaptureInterfaceSuffix.Length];
        return s;
    }

    private static T GetDelegate<T>(IntPtr obj, int slot) where T : Delegate
    {
        IntPtr vtable = Marshal.ReadIntPtr(obj);
        IntPtr fn = Marshal.ReadIntPtr(vtable, slot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<T>(fn);
    }

    private static COMException Error(string what, int hr) => new($"{what} failed: HRESULT 0x{hr:X8}", hr);

    public void Dispose()
    {
        if (_factory != IntPtr.Zero)
        {
            try
            {
                var release = GetDelegate<ReleaseDelegate>(_factory, 2);
                release(_factory);
            }
            finally
            {
                _factory = IntPtr.Zero;
            }
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetPersistedDelegate(IntPtr self, uint processId, int flow, int role, IntPtr deviceHString);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetPersistedDelegate(IntPtr self, uint processId, int flow, int role, out IntPtr deviceHString);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint ReleaseDelegate(IntPtr self);
}
