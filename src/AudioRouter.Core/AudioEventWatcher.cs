using System.Runtime.InteropServices;
using System.Text;

namespace AudioRouter.Core;

// 回调接口定义参考 NAudio（MIT）：
// IMMNotificationClient IID 7991EEC9-7E89-4D85-8390-6C703CEC60C0
// IAudioSessionNotification IID 641DD20B-4D41-49CC-ABA3-174B9477BB08
[ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMMNotificationClient
{
    void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [MarshalAs(UnmanagedType.I4)] int newState);
    void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);
    void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
    void OnDefaultDeviceChanged(EDataFlow flow, ERole role, [MarshalAs(UnmanagedType.LPWStr)] string defaultDeviceId);
    void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, PropertyKey key);
}

[ComImport, Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioSessionNotification
{
    [PreserveSig] int OnSessionCreated(IntPtr newSession);
}

[ComVisible(true)]
public sealed class DeviceEventSink : IMMNotificationClient
{
    private readonly Action _wake;
    public DeviceEventSink(Action wake) { _wake = wake; }

    private void Fire() { try { _wake(); } catch { } }

    public void OnDeviceStateChanged(string deviceId, int newState) => Fire();
    public void OnDeviceAdded(string pwstrDeviceId) => Fire();
    public void OnDeviceRemoved(string deviceId) => Fire();
    public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string defaultDeviceId)
    {
        if (flow == EDataFlow.eRender) Fire();
    }
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
}

[ComVisible(true)]
public sealed class SessionEventSink : IAudioSessionNotification
{
    private readonly Action _wake;
    public SessionEventSink(Action wake) { _wake = wake; }

    public int OnSessionCreated(IntPtr newSession)
    {
        try { _wake(); } catch { }
        return 0;
    }
}

/// <summary>
/// 音频事件监听：所有回调只做一件事——唤醒引擎（_wake）。
/// 实际的端点/会话枚举与注册同步都在引擎线程里通过 <see cref="SyncEndpoints"/> 串行完成，避免跨线程 COM 重入。
/// </summary>
public sealed class AudioEventWatcher : IDisposable
{
    private sealed class Registration
    {
        public IAudioSessionManager2? Manager;
        public IMMDevice? Device;
    }

    private readonly Action _wake;
    private readonly DeviceEventSink _deviceSink;
    private readonly SessionEventSink _sessionSink;
    private readonly Dictionary<string, Registration> _registered = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private IMMDeviceEnumerator? _enumerator;
    private bool _deviceRegistered;
    private bool _disposed;

    public bool EventsActive { get; private set; }

    public AudioEventWatcher(Action wake)
    {
        _wake = wake;
        _deviceSink = new DeviceEventSink(wake);
        _sessionSink = new SessionEventSink(wake);
    }

    public bool Start()
    {
        try
        {
            _enumerator = CoreAudio.CreateEnumerator();
            int hr = _enumerator.RegisterEndpointNotificationCallback(_deviceSink);
            _deviceRegistered = hr >= 0;
            EventsActive = _deviceRegistered;
            SyncEndpoints();
            return _deviceRegistered;
        }
        catch
        {
            EventsActive = false;
            return false;
        }
    }

    public void SyncEndpoints()
    {
        lock (_gate)
        {
            if (_disposed || _enumerator == null) return;
            try
            {
                var eps = CoreAudio.GetEndpoints(EDataFlow.eRender);
                var active = new HashSet<string>(eps.Select(e => e.Id), StringComparer.OrdinalIgnoreCase);
                foreach (var id in _registered.Keys.Where(k => !active.Contains(k)).ToList()) Unregister(id);

                foreach (var ep in eps)
                {
                    if (_registered.ContainsKey(ep.Id)) continue;
                    IMMDevice? dev = null;
                    object? mgrObj = null;
                    try
                    {
                        if (_enumerator.GetDevice(ep.Id, out dev) < 0 || dev == null) continue;
                        Guid iid = typeof(IAudioSessionManager2).GUID;
                        if (dev.Activate(ref iid, 23, IntPtr.Zero, out mgrObj) < 0 || mgrObj == null) continue;
                        var mgr = (IAudioSessionManager2)mgrObj;
                        if (mgr.RegisterSessionNotification(_sessionSink) >= 0)
                        {
                            _registered[ep.Id] = new Registration { Manager = mgr, Device = dev };
                            dev = null;
                            mgrObj = null;
                        }
                    }
                    catch
                    {
                        // single endpoint registration failure: ignore, fallback polling still works
                    }
                    finally
                    {
                        if (mgrObj != null) { try { Marshal.ReleaseComObject(mgrObj); } catch { } }
                        if (dev != null) { try { Marshal.ReleaseComObject(dev); } catch { } }
                    }
                }
            }
            catch
            {
                // keep polling fallback alive
            }
        }
    }

    private void Unregister(string deviceId)
    {
        if (!_registered.TryGetValue(deviceId, out var reg)) return;
        try { reg.Manager?.UnregisterSessionNotification(_sessionSink); } catch { }
        try { if (reg.Manager != null) Marshal.ReleaseComObject(reg.Manager); } catch { }
        try { if (reg.Device != null) Marshal.ReleaseComObject(reg.Device); } catch { }
        _registered.Remove(deviceId);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var id in _registered.Keys.ToList()) Unregister(id);
            if (_enumerator != null)
            {
                try { if (_deviceRegistered) _enumerator.UnregisterEndpointNotificationCallback(_deviceSink); } catch { }
                try { Marshal.ReleaseComObject(_enumerator); } catch { }
                _enumerator = null;
            }
        }
    }
}
