using System.Globalization;
using System.Security.Principal;
using System.Text;

namespace AudioRouter.Spike;

internal static class Program
{
    private static int Main(string[] args)
    {
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
        if (args.Length == 0) { Usage(); return 0; }
        try
        {
            switch (args[0].ToLowerInvariant())
            {
                case "endpoints": return CmdEndpoints(args);
                case "sessions": return CmdSessions(args);
                case "probe": return CmdProbe();
                case "get": return CmdGet(args);
                case "set": return CmdSet(args);
                case "setraw": return CmdSetRaw(args);
                case "clear": return CmdClear(args);
                case "route": return CmdRoute(args);
                case "play": return CmdPlay(args);
                default: Usage(); return 2;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex);
            return 1;
        }
    }

    private static void Usage()
    {
        Console.WriteLine(
            "AudioRouter.Spike (M0) - Core Audio routing feasibility spike\n" +
            "\n" +
            "Usage:\n" +
            "  endpoints [--flow output|input]             List active endpoints\n" +
            "  sessions  [--flow output|input]             List active endpoints and audio sessions\n" +
            "  probe                                       OS/build and policy factory availability\n" +
            "  get <pid>                                   Read persisted per-app default render endpoint\n" +
            "  set <pid> <endpointIndex|deviceId|name>     Pin a pid to a render endpoint\n" +
            "  route <exeName> <endpointIndex|deviceId>    Pin all active session pids of an exe\n" +
            "  clear <pid>                                 Clear persisted per-app route\n" +
            "  play [--seconds N]                          Open a silent shared-mode stream for N seconds");
    }

    private static EDataFlow ParseFlow(string[] args)
    {
        for (int i = 1; i < args.Length - 1; i++)
        {
            if (args[i] == "--flow")
            {
                string v = args[i + 1].ToLowerInvariant();
                return v is "input" or "capture" ? EDataFlow.eCapture : EDataFlow.eRender;
            }
        }
        return EDataFlow.eRender;
    }

    private static int CmdEndpoints(string[] args)
    {
        var flow = ParseFlow(args);
        var eps = CoreAudio.GetEndpoints(flow);
        Console.WriteLine($"{(flow == EDataFlow.eCapture ? "Capture" : "Render")} endpoints: {eps.Count}");
        foreach (var ep in eps) Console.WriteLine("  " + ep.Display);
        if (eps.Count == 0) Console.WriteLine("  (none)");
        return 0;
    }

    private static int CmdSessions(string[] args)
    {
        var flow = ParseFlow(args);
        Console.WriteLine("== Endpoints ==");
        CmdEndpoints(args);
        Console.WriteLine();
        var sessions = CoreAudio.GetSessions(flow);
        Console.WriteLine($"== Sessions ({sessions.Count}) ==");
        foreach (var s in sessions.OrderBy(s => s.EndpointIndex).ThenBy(s => s.ProcessName, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Pid))
        {
            Console.WriteLine($"  pid={s.Pid,6} {s.ProcessName,-22} state={s.State,-8} vol={s.Volume * 100,3:0}% mute={(s.Mute ? "Y" : "N")} peak={s.Peak:0.0000} @#{s.EndpointIndex} {s.EndpointName}");
            if (!string.IsNullOrEmpty(s.ExePath)) Console.WriteLine($"            exe: {s.ExePath}");
        }
        return 0;
    }

    private static int CmdProbe()
    {
        bool elevated;
        try { elevated = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
        catch { elevated = false; }
        Console.WriteLine($"OS version: {Environment.OSVersion.Version}  build={Environment.OSVersion.Version.Build}");
        Console.WriteLine($"Process: pid={Environment.ProcessId}  elevated={elevated}  user={Environment.UserName}");
        Console.WriteLine($"Policy interface IID (build-gated): {PolicyConfig.CurrentIid}");
        try
        {
            using var pc = new PolicyConfig();
            Console.WriteLine("RoGetActivationFactory(Windows.Media.Internal.AudioPolicyConfig): OK");
            string? self = pc.Get((uint)Environment.ProcessId, EDataFlow.eRender, ERole.eMultimedia);
            Console.WriteLine($"GetPersistedDefaultAudioEndpoint(self): {Describe(self)}");
        }
        catch (Exception ex)
        {
            Console.WriteLine("Policy probe FAILED: " + ex.Message);
            return 1;
        }
        return 0;
    }

    private static int CmdGet(string[] args)
    {
        if (args.Length < 2) { Usage(); return 2; }
        uint pid = uint.Parse(args[1], CultureInfo.InvariantCulture);
        using var pc = new PolicyConfig();
        foreach (var role in new[] { ERole.eConsole, ERole.eMultimedia })
        {
            string? raw = pc.Get(pid, EDataFlow.eRender, role);
            Console.WriteLine($"pid={pid} role={role}: {Describe(raw)}");
        }
        return 0;
    }

    private static int CmdSet(string[] args)
    {
        if (args.Length < 3) { Usage(); return 2; }
        uint pid = uint.Parse(args[1], CultureInfo.InvariantCulture);
        var eps = CoreAudio.GetEndpoints();
        var target = ResolveEndpoint(eps, args[2]);
        return ApplyRoute(new[] { pid }, target);
    }

    private static int CmdSetRaw(string[] args)
    {
        if (args.Length < 3) { Usage(); return 2; }
        uint pid = uint.Parse(args[1], CultureInfo.InvariantCulture);
        using var pc = new PolicyConfig();
        foreach (var role in new[] { ERole.eConsole, ERole.eMultimedia })
        {
            pc.Set(pid, EDataFlow.eRender, role, args[2]);
        }
        Console.WriteLine($"pid={pid} setraw OK; readback: {Describe(pc.Get(pid, EDataFlow.eRender, ERole.eMultimedia))}");
        return 0;
    }

    private static int CmdClear(string[] args)
    {
        if (args.Length < 2) { Usage(); return 2; }
        uint pid = uint.Parse(args[1], CultureInfo.InvariantCulture);
        using var pc = new PolicyConfig();
        foreach (var role in new[] { ERole.eConsole, ERole.eMultimedia })
        {
            pc.Set(pid, EDataFlow.eRender, role, null);
        }
        bool ok = pc.Get(pid, EDataFlow.eRender, ERole.eMultimedia) == null;
        Console.WriteLine($"pid={pid} cleared -> {(ok ? "OK (follow system default)" : "MISMATCH, still pinned")}");
        return ok ? 0 : 1;
    }

    private static int CmdRoute(string[] args)
    {
        if (args.Length < 3) { Usage(); return 2; }
        string exe = args[1];
        var sessions = CoreAudio.GetSessions();
        var pids = sessions.Where(s => MatchesExe(s, exe)).Select(s => (uint)s.Pid).Distinct().OrderBy(p => p).ToList();
        if (pids.Count == 0)
        {
            Console.Error.WriteLine($"No active render session for '{exe}'");
            return 1;
        }
        var target = ResolveEndpoint(CoreAudio.GetEndpoints(), args[2]);
        return ApplyRoute(pids, target);
    }

    private static int ApplyRoute(IReadOnlyCollection<uint> pids, EndpointInfo target)
    {
        string packed = PolicyConfig.PackRender(target.Id);
        using var pc = new PolicyConfig();
        bool ok = true;
        foreach (uint pid in pids)
        {
            foreach (var role in new[] { ERole.eConsole, ERole.eMultimedia })
            {
                pc.Set(pid, EDataFlow.eRender, role, packed);
            }
            string? back = pc.Get(pid, EDataFlow.eRender, ERole.eMultimedia);
            bool match = back == packed;
            ok &= match;
            Console.WriteLine($"pid={pid} -> [{target.Index}] {target.Name}  verify={(match ? "OK" : "MISMATCH")}");
            if (!match) Console.WriteLine($"    readback: {Describe(back)}");
        }
        return ok ? 0 : 1;
    }

    private static bool MatchesExe(SessionInfo s, string exe)
    {
        string want = exe;
        if (!want.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) want += ".exe";
        string proc = s.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s.ProcessName : s.ProcessName + ".exe";
        if (string.Equals(proc, want, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(s.ExePath) &&
            string.Equals(Path.GetFileName(s.ExePath), want, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static EndpointInfo ResolveEndpoint(List<EndpointInfo> eps, string spec)
    {
        if (int.TryParse(spec, out int idx))
        {
            var byIdx = eps.FirstOrDefault(e => e.Index == idx);
            if (byIdx == null) throw new ArgumentException($"endpoint index {idx} not found");
            return byIdx;
        }
        var byId = eps.FirstOrDefault(e => string.Equals(e.Id, spec, StringComparison.OrdinalIgnoreCase));
        if (byId != null) return byId;
        var byName = eps.Where(e => e.Name.Contains(spec, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byName.Count == 1) return byName[0];
        if (byName.Count > 1) throw new ArgumentException($"ambiguous endpoint name '{spec}'");
        throw new ArgumentException($"endpoint '{spec}' not found");
    }

    private static string Describe(string? packed)
    {
        if (string.IsNullOrEmpty(packed)) return "<none / follow system default>";
        string unpacked = PolicyConfig.Unpack(packed);
        string name = "";
        try
        {
            name = CoreAudio.GetEndpoints().FirstOrDefault(e => string.Equals(e.Id, unpacked, StringComparison.OrdinalIgnoreCase))?.Name ?? "(not active)";
        }
        catch { }
        return $"{packed}  ->  {unpacked}  [{name}]";
    }

    private static int CmdPlay(string[] args)
    {
        int seconds = 30;
        int? pin = null;
        for (int i = 1; i < args.Length - 1; i++)
        {
            if (args[i] == "--seconds" && int.TryParse(args[i + 1], out int v)) seconds = v;
            if (args[i] == "--pin" && int.TryParse(args[i + 1], out int p)) pin = p;
        }
        return TonePlayer.Run(seconds, pin);
    }
}
