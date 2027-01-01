using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AudioRouter.Spike;

/// <summary>
/// Opens a silent shared-mode WASAPI render stream on the system default endpoint.
/// Used by the M0 spike to create a self-owned audio session for live-migration tests
/// without disturbing the user.
/// </summary>
internal static class TonePlayer
{
    public static int Run(int seconds, int? pinIndex = null)
    {
        var en = CoreAudio.CreateEnumerator();
        try
        {
            int hr = en.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out IMMDevice dev);
            if (hr < 0 || dev == null)
            {
                Console.Error.WriteLine($"No default render endpoint (hr=0x{hr:X8})");
                return 1;
            }
            try
            {
                Guid iid = typeof(IAudioClient).GUID;
                hr = dev.Activate(ref iid, 23, IntPtr.Zero, out object obj);
                if (hr < 0 || obj == null)
                {
                    Console.Error.WriteLine($"IAudioClient activate failed (hr=0x{hr:X8})");
                    return 1;
                }
                try
                {
                    var client = (IAudioClient)obj;
                    hr = client.GetMixFormat(out IntPtr fmt);
                    if (hr < 0 || fmt == IntPtr.Zero)
                    {
                        Console.Error.WriteLine($"GetMixFormat failed (hr=0x{hr:X8})");
                        return 1;
                    }

                    int blockAlign, channels, sampleRate, formatTag;
                    try
                    {
                        formatTag = Marshal.ReadInt16(fmt, 0);
                        channels = Marshal.ReadInt16(fmt, 2);
                        sampleRate = Marshal.ReadInt32(fmt, 4);
                        blockAlign = Marshal.ReadInt16(fmt, 12);
                        hr = client.Initialize(0, 0, 10_000_000, 0, fmt, IntPtr.Zero);
                        if (hr < 0)
                        {
                            Console.Error.WriteLine($"IAudioClient.Initialize failed (hr=0x{hr:X8})");
                            return 1;
                        }
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(fmt);
                    }

                    hr = client.GetBufferSize(out uint bufferFrames);
                    if (hr < 0)
                    {
                        Console.Error.WriteLine($"GetBufferSize failed (hr=0x{hr:X8})");
                        return 1;
                    }

                    Guid riid = typeof(IAudioRenderClient).GUID;
                    hr = client.GetService(ref riid, out object svcObj);
                    if (hr < 0 || svcObj == null)
                    {
                        Console.Error.WriteLine($"GetService failed (hr=0x{hr:X8})");
                        return 1;
                    }
                    try
                    {
                        var render = (IAudioRenderClient)svcObj;
                        hr = client.Start();
                        if (hr < 0)
                        {
                            Console.Error.WriteLine($"Start failed (hr=0x{hr:X8})");
                            return 1;
                        }

                        Console.WriteLine($"PLAYING pid={Environment.ProcessId} seconds={seconds} formatTag={formatTag} channels={channels} rate={sampleRate} blockAlign={blockAlign} bufferFrames={bufferFrames}");
                        if (pinIndex is int pin)
                        {
                            try
                            {
                                var eps = CoreAudio.GetEndpoints();
                                var target = eps.FirstOrDefault(e => e.Index == pin);
                                if (target == null) Console.WriteLine($"SELF-PIN: endpoint index {pin} not found");
                                else
                                {
                                    string packed = PolicyConfig.PackRender(target.Id);
                                    using var pc = new PolicyConfig();
                                    foreach (var role in new[] { ERole.eConsole, ERole.eMultimedia })
                                    {
                                        pc.Set((uint)Environment.ProcessId, EDataFlow.eRender, role, packed);
                                    }
                                    Console.WriteLine($"SELF-PIN OK -> [{pin}] {target.Name}");
                                }
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine("SELF-PIN FAILED: " + ex.Message);
                            }
                        }
                        var sw = Stopwatch.StartNew();
                        while (sw.Elapsed.TotalSeconds < seconds)
                        {
                            hr = client.GetCurrentPadding(out uint padding);
                            if (hr < 0) break;
                            uint available = bufferFrames - padding;
                            if (available > 0)
                            {
                                hr = render.GetBuffer(available, out IntPtr data);
                                if (hr < 0 || data == IntPtr.Zero) break;
                                int bytes = checked((int)(available * (uint)blockAlign));
                                unsafe
                                {
                                    new Span<byte>((void*)data, bytes).Clear();
                                }
                                hr = render.ReleaseBuffer(available, 0);
                                if (hr < 0) break;
                            }
                            Thread.Sleep(20);
                        }
                        client.Stop();
                        Console.WriteLine("PLAY-DONE");
                        return 0;
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(svcObj);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(obj);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(dev);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(en);
        }
    }
}
