using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AudioRouter.Core;

namespace AudioRouter.Cli;

internal static class Program
{
    private static readonly ERole[] AllRoles = { ERole.eConsole, ERole.eMultimedia, ERole.eCommunications };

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
                case "rules": return CmdRules(args);
                case "status": return CmdStatus(args);
                case "reconcile": return CmdReconcile(args);
                case "assign": return CmdAssign(args);
                case "unassign": return CmdUnassign(args);
                case "daemon": return CmdDaemon(args);
                case "autostart": return CmdAutostart(args);
                case "help": case "-h": case "--help": Usage(); return 0;
                default: Usage(); return 2;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex);
            return 1;
        }
    }

    private static bool HasFlag(string[] args, string flag)
    {
        for (int i = 1; i < args.Length; i++) if (args[i] == flag) return true;
        return false;
    }

    private static string? OptionValue(string[] args, string name)
    {
        for (int i = 1; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
        return null;
    }

    private static void Usage()
    {
        Console.WriteLine(
            "AudioRouter.Cli (M1) - 按应用分配音频输出端点的常驻引擎与命令行\n\n" +
            "Usage:\n" +
            "  endpoints [--json]                             列出活跃渲染端点\n" +
            "  sessions  [--json]                             列出端点与全部音频会话\n" +
            "  rules     [--json]                             列出已保存的规则\n" +
            "  status    [--json]                             只读状态快照（不写入系统）\n" +
            "  reconcile [--json] [--show-unmanaged]          按规则表执行一次写入/校验并落 status.json\n" +
            "  assign <exe|pid> <端点索引|设备id|名称>         新增/更新规则并立即尝试写入\n" +
            "  unassign <exe|pid|规则键>                      删除规则并清除该应用活会话上的固定\n" +
            "  daemon [--interval 毫秒] [--once] [--verbose]  常驻循环协调（默认每 1500ms 一轮；事件唤醒）\n" +
            "  autostart [status|on <exePath>|off]            开机自启（HKCU Run，当前用户）\n" +
            "  help");
    }

    private static int CmdEndpoints(string[] args)
    {
        var eps = CoreAudio.GetEndpoints();
        if (HasFlag(args, "--json")) { Console.WriteLine(JsonSerializer.Serialize(eps, RulesStore.JsonOptions)); return 0; }
        Console.WriteLine($"Render endpoints: {eps.Count}");
        foreach (var e in eps) Console.WriteLine("  " + e.Display);
        return 0;
    }

    private static int CmdSessions(string[] args)
    {
        var eps = CoreAudio.GetEndpoints();
        var sessions = CoreAudio.GetSessions();
        if (HasFlag(args, "--json"))
        {
            Console.WriteLine(JsonSerializer.Serialize(new { endpoints = eps, sessions }, RulesStore.JsonOptions));
            return 0;
        }
        Console.WriteLine($"Render endpoints: {eps.Count}");
        foreach (var e in eps) Console.WriteLine("  " + e.Display);
        Console.WriteLine();
        Console.WriteLine($"Sessions ({sessions.Count})");
        foreach (var s in sessions.OrderBy(s => s.EndpointIndex).ThenBy(s => s.ProcessName, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Pid))
        {
            Console.WriteLine($"  pid={s.Pid,6} {s.ProcessName,-22} state={s.State,-8} vol={s.Volume * 100,3:0}% mute={(s.Mute ? "Y" : "N")} peak={s.Peak:0.0000} @#{s.EndpointIndex} {s.EndpointName}");
            if (!string.IsNullOrEmpty(s.ExePath)) Console.WriteLine("            exe: " + s.ExePath);
        }
        return 0;
    }

    private static int CmdRules(string[] args)
    {
        var rules = RulesStore.Load();
        if (HasFlag(args, "--json")) { Console.WriteLine(JsonSerializer.Serialize(rules, RulesStore.JsonOptions)); return 0; }
        Console.WriteLine($"Rules ({rules.Apps.Count})  [{RulesStore.RulesPath}]");
        foreach (var (key, rule) in rules.Apps.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            Console.WriteLine($"  {key}\n      -> {rule.EndpointName}  [{rule.EndpointId}]");
        return 0;
    }

    private static int CmdStatus(string[] args)
    {
        var rules = RulesStore.Load();
        using var engine = new RouterEngine();
        var report = engine.Reconcile(rules, apply: false);
        if (HasFlag(args, "--json")) { Console.WriteLine(JsonSerializer.Serialize(report, RulesStore.JsonOptions)); return 0; }
        PrintReport(report, showUnmanaged: HasFlag(args, "--show-unmanaged"));
        return 0;
    }

    private static int CmdReconcile(string[] args)
    {
        var rules = RulesStore.Load();
        using var engine = new RouterEngine();
        var report = engine.Reconcile(rules, apply: true);
        RulesStore.WriteJsonAtomic(RulesStore.StatusPath, report);
        if (HasFlag(args, "--json")) { Console.WriteLine(JsonSerializer.Serialize(report, RulesStore.JsonOptions)); return 0; }
        PrintReport(report, showUnmanaged: HasFlag(args, "--show-unmanaged"));
        return 0;
    }

    private static void PrintReport(ReconcileReport report, bool showUnmanaged)
    {
        Console.WriteLine($"Data: {report.Engine.DataDir}   engine pid={report.Engine.Pid} elevated={report.Engine.Elevated} policy={(report.Engine.PolicyAvailable ? "OK" : "UNAVAILABLE: " + report.Engine.PolicyError)}");
        Console.WriteLine($"Endpoints: {report.Endpoints.Count}  default={report.Endpoints.FirstOrDefault(e => e.IsDefault)?.Name ?? "(none)"}");
        var apps = showUnmanaged ? report.Apps : report.Apps.Where(a => a.HasRule).ToList();
        Console.WriteLine($"Apps ({apps.Count}):");
        foreach (var a in apps) PrintApp(a);
    }

    private static void PrintApp(AppStatus a)
    {
        string target = a.HasRule ? $" -> {a.TargetEndpointName}" : "";
        Console.WriteLine($"  [{a.State}] {a.Name}{target}" + (a.Detail != null ? " — " + a.Detail : ""));
        if (!a.HasRule) return;
        foreach (var s in a.Sessions)
        {
            Console.WriteLine($"      pid={s.Pid} {s.SessionState} live@{s.EndpointName} persisted={(s.Persisted ?? "<follow-default>")} [{s.State}]" + (s.Detail != null ? " " + s.Detail : ""));
        }
    }

    private static EndpointInfo ResolveEndpoint(List<EndpointInfo> eps, string spec)
    {
        if (int.TryParse(spec, out int idx))
        {
            var byIdx = eps.FirstOrDefault(e => e.Index == idx);
            if (byIdx == null) throw new ArgumentException($"endpoint index {idx} not found (use 'endpoints' to list)");
            return byIdx;
        }
        var byId = eps.FirstOrDefault(e => string.Equals(e.Id, spec, StringComparison.OrdinalIgnoreCase));
        if (byId != null) return byId;
        var byExactName = eps.Where(e => string.Equals(e.Name, spec, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byExactName.Count == 1) return byExactName[0];
        if (byExactName.Count > 1) throw new ArgumentException($"ambiguous endpoint name '{spec}'");
        var byPart = eps.Where(e => e.Name.Contains(spec, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byPart.Count == 1) return byPart[0];
        if (byPart.Count > 1) throw new ArgumentException($"ambiguous endpoint name '{spec}'");
        throw new ArgumentException($"endpoint '{spec}' not found");
    }

    private static int CmdAssign(string[] args)
    {
        if (args.Length < 3) { Usage(); return 2; }
        string appSpec = args[1];
        string targetSpec = args[2];
        var endpoints = CoreAudio.GetEndpoints();
        if (endpoints.Count == 0) { Console.Error.WriteLine("No active render endpoints"); return 1; }
        var target = ResolveEndpoint(endpoints, targetSpec);
        var sessions = CoreAudio.GetSessions();

        string key;
        string displayName;
        if (int.TryParse(appSpec, out int pidArg))
        {
            var s = sessions.FirstOrDefault(x => x.Pid == pidArg && x.Pid > 0);
            if (s != null)
            {
                key = AppIdentity.ForSession(s);
                displayName = s.ProcessName;
            }
            else
            {
                string? path = null;
                string? pname = null;
                try
                {
                    using var p = Process.GetProcessById(pidArg);
                    path = p.MainModule?.FileName;
                    pname = p.ProcessName;
                }
                catch { }
                if (string.IsNullOrEmpty(path)) { Console.Error.WriteLine($"No audio session and cannot read exe path for pid {pidArg}"); return 1; }
                key = "exe:" + AppIdentity.NormalizePath(path!);
                displayName = pname ?? appSpec;
            }
        }
        else
        {
            string want = appSpec;
            string wantBase = AppIdentity.BaseName(want);
            string wantExe = want.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? want : want + ".exe";
            var matches = sessions.Where(x => x.Pid > 0 &&
                (string.Equals(AppIdentity.BaseName(x.ProcessName), wantBase, StringComparison.OrdinalIgnoreCase) ||
                 (!string.IsNullOrEmpty(x.ExePath) && string.Equals(Path.GetFileName(x.ExePath), wantExe, StringComparison.OrdinalIgnoreCase)))).ToList();
            if (matches.Count > 0)
            {
                var keys = matches.Select(AppIdentity.ForSession).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (keys.Count > 1)
                {
                    Console.Error.WriteLine("Multiple apps match, use pid instead: " + string.Join(", ", keys));
                    return 1;
                }
                key = keys[0];
                displayName = matches[0].ProcessName;
            }
            else
            {
                key = AppIdentity.ProcKey(want);
                displayName = want;
            }
        }

        var rules = RulesStore.Load();
        if (key.StartsWith("exe:", StringComparison.OrdinalIgnoreCase))
        {
            string pk = AppIdentity.ProcKey(key[4..]);
            rules.Apps.Remove(pk);
        }
        rules.Apps[key] = new AppRule
        {
            DisplayName = displayName,
            EndpointId = target.Id,
            EndpointName = target.Name,
            UpdatedAt = DateTimeOffset.Now.ToString("o"),
        };
        RulesStore.Save(rules);
        Console.WriteLine($"Rule saved: {key} -> [{target.Index}] {target.Name}");

        using var engine = new RouterEngine();
        var report = engine.Reconcile(rules, apply: true);
        RulesStore.WriteJsonAtomic(RulesStore.StatusPath, report);

        var app = report.Apps.FirstOrDefault(a => string.Equals(a.RuleKey, key, StringComparison.OrdinalIgnoreCase))
                  ?? report.Apps.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));
        if (app == null) { Console.WriteLine("State: idle (规则已保存，当前没有匹配的音频会话)"); return 0; }
        PrintApp(app);
        return 0;
    }

    private static int CmdUnassign(string[] args)
    {
        if (args.Length < 2) { Usage(); return 2; }
        string spec = args[1];
        var rules = RulesStore.Load();
        var sessions = CoreAudio.GetSessions();
        string? key = ResolveRuleKey(rules, sessions, spec);
        if (key == null) { Console.Error.WriteLine($"No rule found for '{spec}'"); return 1; }

        var pids = sessions.Where(s => s.Pid > 0 && AppIdentity.RuleMatchesSessionKey(key, s)).Select(s => s.Pid).Distinct().ToList();
        int cleared = 0;
        string? error = null;
        try
        {
            using var pc = new PolicyConfig();
            foreach (int pid in pids)
            {
                try
                {
                    foreach (var role in AllRoles) pc.Set((uint)pid, EDataFlow.eRender, role, null);
                    cleared++;
                }
                catch (Exception ex)
                {
                    error = $"pid {pid}: {ex.Message}";
                }
            }
        }
        catch (Exception ex)
        {
            error = "policy unavailable: " + ex.Message;
        }

        rules.Apps.Remove(key);
        RulesStore.Save(rules);
        Console.WriteLine($"Rule removed: {key}");
        Console.WriteLine(cleared > 0 ? $"Cleared persisted route on {cleared} live process(es)" : "No live session to clear");
        if (error != null) Console.WriteLine("warning: " + error);
        return 0;
    }

    private static string? ResolveRuleKey(RuleSet rules, List<SessionInfo> sessions, string spec)
    {
        if (rules.Apps.ContainsKey(spec)) return spec;
        if (spec.Contains(':'))
        {
            string norm = spec.StartsWith("exe:", StringComparison.OrdinalIgnoreCase)
                ? "exe:" + AppIdentity.NormalizePath(spec[4..])
                : spec.StartsWith("proc:", StringComparison.OrdinalIgnoreCase) ? AppIdentity.ProcKey(spec[5..]) : spec;
            if (rules.Apps.ContainsKey(norm)) return norm;
        }
        if (int.TryParse(spec, out int pidArg))
        {
            var s = sessions.FirstOrDefault(x => x.Pid == pidArg && x.Pid > 0);
            if (s != null && AppIdentity.FindRule(rules, s, out string? rk) != null) return rk;
            try
            {
                using var p = Process.GetProcessById(pidArg);
                string? path = p.MainModule?.FileName;
                if (!string.IsNullOrEmpty(path))
                {
                    string k = "exe:" + AppIdentity.NormalizePath(path!);
                    if (rules.Apps.ContainsKey(k)) return k;
                }
            }
            catch { }
            return null;
        }
        string wantBase = AppIdentity.BaseName(spec);
        var cands = rules.Apps.Keys.Where(k => AppIdentity.BaseName(k.StartsWith("exe:", StringComparison.OrdinalIgnoreCase) ? k[4..] : k[(k.IndexOf(':') + 1)..]) == wantBase).ToList();
        if (cands.Count == 1) return cands[0];
        if (cands.Count > 1) throw new InvalidOperationException("Multiple rules match, specify full key: " + string.Join(", ", cands));
        return null;
    }

    private static int CmdAutostart(string[] args)
    {
        string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "status";
        switch (sub)
        {
            case "status":
                Console.WriteLine($"HKCU\\{Autostart.RunKeyPath}\\{Autostart.ValueName}: {(Autostart.IsEnabled() ? "enabled" : "disabled")}");
                Console.WriteLine("command: " + (Autostart.GetCommand() ?? "<none>"));
                return 0;
            case "on":
                bool explicitPath = args.Length > 2;
                string? exe = explicitPath ? args[2] : Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exe) ||
                    (!explicitPath && !Path.GetFileName(exe).Equals("AudioRouter.Tray.exe", StringComparison.OrdinalIgnoreCase)))
                {
                    Console.Error.WriteLine("请显式传入 Tray exe 路径：autostart on <AudioRouter.Tray.exe>");
                    return 2;
                }
                Autostart.SetEnabled(true, exe);
                Console.WriteLine($"Autostart enabled -> {Autostart.GetCommand()}");
                return 0;
            case "off":
                Autostart.SetEnabled(false);
                Console.WriteLine("Autostart disabled");
                return 0;
            default:
                Console.Error.WriteLine("Usage: autostart [status|on <exePath>|off]");
                return 2;
        }
    }

    private static int CmdDaemon(string[] args)
    {
        int interval = 1500;
        if (OptionValue(args, "--interval") is string iv && int.TryParse(iv, out int parsed)) interval = Math.Max(250, parsed);
        bool once = HasFlag(args, "--once");
        bool verbose = HasFlag(args, "--verbose");
        Directory.CreateDirectory(RulesStore.DataDir);

        if (once)
        {
            var rules = RulesStore.Load();
            using var eng = new RouterEngine();
            var rep = eng.Reconcile(rules, apply: true);
            RulesStore.WriteJsonAtomic(RulesStore.StatusPath, rep);
            if (HasFlag(args, "--json")) Console.WriteLine(JsonSerializer.Serialize(rep, RulesStore.JsonOptions));
            else PrintReport(rep, HasFlag(args, "--show-unmanaged"));
            return 0;
        }

        using var mutex = new Mutex(true, @"Local\AudioRouter.Daemon", out bool createdNew);
        if (!createdNew)
        {
            Console.Error.WriteLine("AudioRouter daemon already running");
            return 1;
        }

        File.WriteAllText(RulesStore.PidPath, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        bool stop = false;
        var signal = new ManualResetEventSlim(false);
        ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; stop = true; signal.Set(); };
        Console.CancelKeyPress += handler;
        using var engine = new RouterEngine();
        using var watcher = new AudioEventWatcher(() => signal.Set());
        bool eventsActive = watcher.Start();
        RuleSet? lastRules = null;
        try
        {
            if (verbose) Console.WriteLine($"AudioRouter daemon started pid={Environment.ProcessId} interval={interval}ms events={eventsActive} data={RulesStore.DataDir}");
            while (!stop)
            {
                try
                {
                    watcher.SyncEndpoints();
                    RuleSet rules;
                    try { rules = RulesStore.Load(); }
                    catch (Exception ex)
                    {
                        AppendLog("rules load failed: " + ex.Message);
                        rules = lastRules ?? new RuleSet();
                    }
                    if (lastRules != null) engine.ClearRemovedRules(lastRules, rules);
                    var report = engine.Reconcile(rules, apply: true);
                    RulesStore.WriteJsonAtomic(RulesStore.StatusPath, report);
                    lastRules = rules;
                    if (verbose)
                    {
                        string summary = string.Join(" ", report.Apps.Where(a => a.HasRule).Select(a => $"{a.Name}={a.State}"));
                        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] pass: endpoints={report.Endpoints.Count} apps={report.Apps.Count} {summary}");
                    }
                }
                catch (Exception ex)
                {
                    AppendLog("pass failed: " + ex.Message);
                }
                signal.Wait(eventsActive ? Math.Max(interval, 2000) : interval);
                signal.Reset();
            }
        }
        finally
        {
            Console.CancelKeyPress -= handler;
            try
            {
                if (File.Exists(RulesStore.PidPath) && File.ReadAllText(RulesStore.PidPath).Trim() == Environment.ProcessId.ToString(CultureInfo.InvariantCulture))
                    File.Delete(RulesStore.PidPath);
            }
            catch { }
        }
        return 0;
    }

    private static void AppendLog(string message)
    {
        try
        {
            Directory.CreateDirectory(RulesStore.DataDir);
            string log = RulesStore.LogPath;
            var fi = new FileInfo(log);
            if (fi.Exists && fi.Length > 1_000_000) File.Move(log, log + ".1", overwrite: true);
            File.AppendAllText(log, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {message}{Environment.NewLine}");
        }
        catch { }
    }
}
