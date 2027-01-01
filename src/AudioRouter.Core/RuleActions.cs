namespace AudioRouter.Core;

/// <summary>规则写操作（托盘 UI 与 CLI 共用）：保存规则、清除规则并清掉活会话上的持久化路由。</summary>
public static class RuleActions
{
    private static readonly ERole[] AllRoles = { ERole.eConsole, ERole.eMultimedia, ERole.eCommunications };

    public static void Assign(string key, string displayName, string endpointId, string endpointName)
    {
        var rules = RulesStore.Load();
        if (key.StartsWith("exe:", StringComparison.OrdinalIgnoreCase))
        {
            string pk = AppIdentity.ProcKey(key[4..]);
            rules.Apps.Remove(pk);
        }
        rules.Apps[key] = new AppRule
        {
            DisplayName = displayName,
            EndpointId = endpointId,
            EndpointName = endpointName,
            UpdatedAt = DateTimeOffset.Now.ToString("o"),
        };
        RulesStore.Save(rules);
    }

    public static (bool removed, int cleared, string? error) Unassign(string key)
    {
        var rules = RulesStore.Load();
        if (!rules.Apps.ContainsKey(key)) return (false, 0, null);

        var sessions = CoreAudio.GetSessions(EDataFlow.eRender)
            .Where(s => s.Pid > 0 && s.State != "Expired")
            .ToList();
        var pids = sessions
            .Where(s => AppIdentity.RuleMatchesSessionKey(key, s))
            .Select(s => s.Pid)
            .Distinct()
            .ToList();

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
        return (true, cleared, error);
    }
}
