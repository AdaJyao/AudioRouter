using System.Runtime.InteropServices;

namespace AudioRouter.Core;

public sealed class EngineInfo
{
    public int Pid { get; set; }
    public bool Elevated { get; set; }
    public string DataDir { get; set; } = "";
    public bool PolicyAvailable { get; set; }
    public string? PolicyError { get; set; }
}

public sealed class EndpointStatus
{
    public int Index { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsDefault { get; set; }
    public int Channels { get; set; }
    public int SampleRate { get; set; }
    public int Bits { get; set; }
}

public sealed class SessionStatus
{
    public int Pid { get; set; }
    public string EndpointId { get; set; } = "";
    public string EndpointName { get; set; } = "";
    public string SessionState { get; set; } = "";
    public string InstanceId { get; set; } = "";
    public float Volume { get; set; }
    public bool Mute { get; set; }
    public float Peak { get; set; }
    public string? Persisted { get; set; }
    public string State { get; set; } = "";
    public string? Detail { get; set; }
}

public sealed class AppStatus
{
    public string Key { get; set; } = "";
    public string? RuleKey { get; set; }
    public string Name { get; set; } = "";
    public string? ExePath { get; set; }
    public bool HasRule { get; set; }
    public string? TargetEndpointId { get; set; }
    public string? TargetEndpointName { get; set; }
    public bool TargetEndpointPresent { get; set; }
    public string? TargetResolvedEndpointId { get; set; }
    public string State { get; set; } = "";
    public string? Detail { get; set; }
    public List<SessionStatus> Sessions { get; set; } = new();
}

public sealed class ReconcileReport
{
    public int Version { get; set; } = 1;
    public string GeneratedAt { get; set; } = "";
    public EngineInfo Engine { get; set; } = new();
    public List<EndpointStatus> Endpoints { get; set; } = new();
    public List<AppStatus> Apps { get; set; } = new();
}

/// <summary>
/// 协调引擎：读取当前端点/会话快照，对照规则表得出每个应用的状态；
/// apply=true 时对“规则命中的活会话”执行持久化端点写入并回读校验。
/// 状态机：unmanaged / idle / unapplied / pending / active / denied / endpoint_missing / error。
/// </summary>
public sealed class RouterEngine : IDisposable
{
    private static readonly ERole[] AllRoles = { ERole.eConsole, ERole.eMultimedia, ERole.eCommunications };
    private readonly PolicyConfig? _policy;
    private readonly string? _policyError;

    public RouterEngine()
    {
        try { _policy = new PolicyConfig(); }
        catch (Exception ex) { _policyError = ex.Message; }
    }

    public bool PolicyAvailable => _policy != null;
    public string? PolicyError => _policyError;

    public ReconcileReport Reconcile(RuleSet rules, bool apply)
    {
        // 写入后立即用最新会话快照再评估一次：避免界面在“写入成功 → 会话已切换”的间隙里显示过时的“待生效”
        var report = ReconcileCore(rules, apply, out bool appliedAny);
        if (apply && appliedAny) report = ReconcileCore(rules, apply, out _);
        return report;
    }

    private ReconcileReport ReconcileCore(RuleSet rules, bool apply, out bool appliedAny)
    {
        appliedAny = false;
        var report = new ReconcileReport
        {
            GeneratedAt = DateTimeOffset.Now.ToString("o"),
            Engine = new EngineInfo
            {
                Pid = Environment.ProcessId,
                Elevated = Elevation.IsElevated(),
                DataDir = RulesStore.DataDir,
                PolicyAvailable = PolicyAvailable,
                PolicyError = _policyError,
            },
        };

        var endpoints = CoreAudio.GetEndpoints(EDataFlow.eRender);
        report.Endpoints = endpoints.Select(e => new EndpointStatus
        {
            Index = e.Index, Id = e.Id, Name = e.Name, IsDefault = e.IsDefault,
            Channels = e.Channels, SampleRate = e.SampleRate, Bits = e.Bits,
        }).ToList();

        var sessions = CoreAudio.GetSessions(EDataFlow.eRender)
            .Where(s => s.Pid > 0 && s.State != "Expired")
            .ToList();

        var groups = new Dictionary<string, List<SessionInfo>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var s in sessions)
        {
            string key = AppIdentity.ForSession(s);
            if (!groups.TryGetValue(key, out var list))
            {
                list = new List<SessionInfo>();
                groups[key] = list;
                order.Add(key);
            }
            list.Add(s);
        }

        var usedRuleKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in order)
        {
            var list = groups[key];
            var first = list[0];
            var rule = AppIdentity.FindRule(rules, first, out string? ruleKey);
            if (rule != null && ruleKey != null) usedRuleKeys.Add(ruleKey);
            report.Apps.Add(EvaluateApp(key, first, rule, ruleKey, list, endpoints, apply, ref appliedAny));
        }

        foreach (var (ruleKey, rule) in rules.Apps)
        {
            if (usedRuleKeys.Contains(ruleKey)) continue;
            // proc: 规则若已被某个 exe: 规则“遮蔽”（同名 exe 有专属规则），不再单独显示为 idle
            if (ruleKey.StartsWith("proc:", StringComparison.OrdinalIgnoreCase) &&
                rules.Apps.Keys.Any(k => k.StartsWith("exe:", StringComparison.OrdinalIgnoreCase) &&
                                         AppIdentity.BaseName(k[4..]) == AppIdentity.BaseName(ruleKey[5..])))
            {
                continue;
            }

            var (target, how) = ResolveTarget(rule, endpoints);
            var st = new AppStatus
            {
                Key = ruleKey,
                RuleKey = ruleKey,
                Name = rule.DisplayName ?? AppIdentity.DisplayNameForKey(ruleKey),
                HasRule = true,
                TargetEndpointId = rule.EndpointId,
                TargetEndpointName = rule.EndpointName,
                TargetEndpointPresent = target != null,
                TargetResolvedEndpointId = target?.Id,
            };
            if (target == null)
            {
                st.State = "endpoint_missing";
                st.Detail = how == "ambiguous" ? $"目标端点名称不唯一：{rule.EndpointName}" : $"目标端点当前不可用：{rule.EndpointName}";
            }
            else
            {
                st.State = "idle";
                st.Detail = "没有音频会话，无法写入/校验；规则已保存，应用发声时自动处理";
            }
            report.Apps.Add(st);
        }

        report.Apps = report.Apps
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return report;
    }

    private AppStatus EvaluateApp(string key, SessionInfo first, AppRule? rule, string? ruleKey, List<SessionInfo> list, List<EndpointInfo> eps, bool apply, ref bool appliedAny)
    {
        var app = new AppStatus
        {
            Key = key, RuleKey = ruleKey, Name = first.ProcessName, ExePath = first.ExePath, HasRule = rule != null,
        };
        if (rule == null)
        {
            app.State = "unmanaged";
            app.Detail = "未分配（跟随系统默认）";
            app.Sessions = list.Select(s => NewSession(s, "unmanaged")).ToList();
            return app;
        }

        app.TargetEndpointId = rule.EndpointId;
        app.TargetEndpointName = rule.EndpointName;
        var (target, how) = ResolveTarget(rule, eps);
        app.TargetEndpointPresent = target != null;
        app.TargetResolvedEndpointId = target?.Id;

        if (target == null)
        {
            app.State = "endpoint_missing";
            app.Detail = how == "ambiguous" ? $"目标端点名称不唯一：{rule.EndpointName}" : $"目标端点当前不可用：{rule.EndpointName}";
            app.Sessions = list.Select(s => NewSession(s, "endpoint_missing")).ToList();
            return app;
        }

        if (_policy == null)
        {
            app.State = "error";
            app.Detail = "策略接口不可用：" + _policyError;
            app.Sessions = list.Select(s =>
            {
                var x = NewSession(s, "error");
                x.Detail = "策略接口不可用";
                return x;
            }).ToList();
            return app;
        }

        string packed = PolicyConfig.PackRender(target.Id);
        var setCache = new Dictionary<int, (bool ok, string kind, string? message, string? readback)>();

        foreach (var s in list)
        {
            var ss = NewSession(s);
            string? persisted;
            try
            {
                persisted = _policy.Get((uint)s.Pid, EDataFlow.eRender, ERole.eMultimedia);
            }
            catch (COMException ex) when (ex.ErrorCode == PolicyConfig.HresultInvalidArg)
            {
                ss.State = "error"; ss.Detail = "进程已无音频会话（0x80070057）"; app.Sessions.Add(ss); continue;
            }
            catch (Exception ex)
            {
                ss.State = "error"; ss.Detail = "读取持久化路由失败：" + ex.Message; app.Sessions.Add(ss); continue;
            }

            ss.Persisted = persisted == null ? null : PolicyConfig.Unpack(persisted);
            bool matches = persisted != null && string.Equals(persisted, packed, StringComparison.OrdinalIgnoreCase);

            if (!matches && apply)
            {
                if (!setCache.TryGetValue(s.Pid, out var result))
                {
                    result = ApplyPin(_policy, (uint)s.Pid, packed);
                    appliedAny = true;
                    setCache[s.Pid] = result;
                }
                if (!result.ok)
                {
                    ss.State = result.kind;
                    ss.Detail = result.message;
                    ss.Persisted = result.readback == null ? ss.Persisted : PolicyConfig.Unpack(result.readback);
                    app.Sessions.Add(ss);
                    continue;
                }
                persisted = result.readback;
                matches = persisted != null && string.Equals(persisted, packed, StringComparison.OrdinalIgnoreCase);
                ss.Persisted = persisted == null ? null : PolicyConfig.Unpack(persisted);
            }

            bool liveOnTarget = string.Equals(s.EndpointId, target.Id, StringComparison.OrdinalIgnoreCase);
            if (!matches)
            {
                ss.State = apply ? "error" : "unapplied";
                ss.Detail = apply ? "写入后回读不一致" : $"规则已保存，尚未写入该进程；当前流在 {s.EndpointName}";
            }
            else
            {
                ss.State = ClassifyMatchedSession(liveOnTarget, s.State);
                if (ss.State == "pending")
                    ss.Detail = $"已固定到目标端点，但当前正在播放的音频流仍在 {s.EndpointName}；重开音频或重启应用后会切到目标端点";
                else if (ss.State == "stale")
                    ss.Detail = "旧端点上的非活动会话（已固定到目标端点；无需重启，下次发声直接生效）";
            }
            app.Sessions.Add(ss);
        }

        Aggregate(app);
        return app;
    }

    /// <summary>
    /// 持久化路由已写入（回读一致）时的会话状态判定：
    /// - 会话就在目标端点 → active；
    /// - 会话在别的端点且**正在播放**（Active）→ pending（Windows 不会迁移正在播放的流）；
    /// - 会话在别的端点但已非活动（Inactive 等，切换后的旧会话残留）→ stale，不算“待生效”。
    /// </summary>
    internal static string ClassifyMatchedSession(bool liveOnTarget, string sessionState)
    {
        if (liveOnTarget) return "active";
        if (string.Equals(sessionState, "Active", StringComparison.OrdinalIgnoreCase)) return "pending";
        return "stale";
    }

    private static SessionStatus NewSession(SessionInfo s, string state = "") => new()
    {
        Pid = s.Pid,
        InstanceId = s.InstanceId,
        EndpointId = s.EndpointId,
        EndpointName = s.EndpointName,
        SessionState = s.State,
        Volume = s.Volume,
        Mute = s.Mute,
        Peak = s.Peak,
        State = state,
    };

    private static void Aggregate(AppStatus app)
    {
        var states = app.Sessions.Select(s => s.State).ToList();
        if (states.Count == 0) { app.State = "idle"; app.Detail = "没有音频会话"; return; }
        if (states.Contains("denied"))
        {
            app.State = "denied";
            app.Detail = app.Sessions.First(s => s.State == "denied").Detail;
        }
        else if (states.Contains("error"))
        {
            app.State = "error";
            app.Detail = app.Sessions.First(s => s.State == "error").Detail;
        }
        else if (states.Contains("unapplied"))
        {
            app.State = "unapplied";
            app.Detail = "规则已保存，尚未写入该进程（运行 reconcile 或启动 daemon）";
        }
        else if (states.Contains("pending"))
        {
            app.State = "pending";
            app.Detail = "已固定到目标端点；当前仍有正在播放的音频流在其它端点，重开音频或重启应用后会切到目标端点";
        }
        else if (states.Contains("active"))
        {
            app.State = "active";
            app.Detail = null;
        }
        else if (states.Contains("stale"))
        {
            app.State = "pinned";
            app.Detail = "已固定到目标端点；无需重启应用或重开音频，下次发声将直接生效";
        }
        else
        {
            app.State = "pending";
            app.Detail = "已固定到目标端点；等待目标路由生效";
        }
    }

    private static (bool ok, string kind, string? message, string? readback) ApplyPin(PolicyConfig policy, uint pid, string packed)
    {
        try
        {
            foreach (var role in AllRoles) policy.Set(pid, EDataFlow.eRender, role, packed);
        }
        catch (COMException ex) when (ex.ErrorCode == PolicyConfig.HresultAccessDenied)
        {
            return (false, "denied", "目标进程以管理员/高权限运行，系统拒绝路由（0x80070005）", null);
        }
        catch (COMException ex) when (ex.ErrorCode == PolicyConfig.HresultInvalidArg)
        {
            return (false, "error", "目标进程已无音频会话（0x80070057）", null);
        }
        catch (Exception ex)
        {
            return (false, "error", "写入失败：" + ex.Message, null);
        }

        try
        {
            string? back = policy.Get(pid, EDataFlow.eRender, ERole.eMultimedia);
            if (back != null && string.Equals(back, packed, StringComparison.OrdinalIgnoreCase)) return (true, "ok", null, back);
            return (false, "error", "写入后回读不一致", back);
        }
        catch (Exception ex)
        {
            return (false, "error", "回读失败：" + ex.Message, null);
        }
    }

    private static (EndpointInfo? target, string how) ResolveTarget(AppRule rule, List<EndpointInfo> eps)
    {
        var byId = eps.FirstOrDefault(e => string.Equals(e.Id, rule.EndpointId, StringComparison.OrdinalIgnoreCase));
        if (byId != null) return (byId, "id");
        if (!string.IsNullOrWhiteSpace(rule.EndpointName))
        {
            var byName = eps.Where(e => string.Equals(e.Name, rule.EndpointName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (byName.Count == 1) return (byName[0], "name");
            if (byName.Count > 1) return (null, "ambiguous");
        }
        return (null, "missing");
    }

    /// <summary>
    /// daemon 用：当规则被移除（非 unassign 路径，例如手改文件）时，清掉对应应用活会话上的持久化路由，
    /// 让系统状态与规则表保持一致。已存在新规则的应用不清。
    /// </summary>
    public int ClearRemovedRules(RuleSet previous, RuleSet current)
    {
        if (_policy == null) return 0;
        var removed = previous.Apps.Keys.Where(k => !current.Apps.ContainsKey(k)).ToList();
        if (removed.Count == 0) return 0;
        int cleared = 0;
        var sessions = CoreAudio.GetSessions(EDataFlow.eRender)
            .Where(s => s.Pid > 0 && s.State != "Expired")
            .ToList();
        foreach (string key in removed)
        {
            foreach (var s in sessions)
            {
                if (!AppIdentity.RuleMatchesSessionKey(key, s)) continue;
                if (AppIdentity.FindRule(current, s, out _) != null) continue;
                try
                {
                    foreach (var role in AllRoles) _policy.Set((uint)s.Pid, EDataFlow.eRender, role, null);
                    cleared++;
                }
                catch
                {
                    // 会话已消失/进程已退出等情况忽略；下一轮规则已不存在，不会重复处理
                }
            }
        }
        return cleared;
    }

    public void Dispose() => _policy?.Dispose();
}
