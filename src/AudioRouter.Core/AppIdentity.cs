namespace AudioRouter.Core;

/// <summary>
/// 应用身份：优先使用规范化的 exe 全路径（exe:...），拿不到路径时退化为进程名（proc:...）。
/// 规则键存小写；匹配会话时 exe 键精确匹配、proc 键按基名匹配。
/// </summary>
public static class AppIdentity
{
    public static string NormalizePath(string path)
    {
        string p = path.Trim();
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) p = p[4..];
        p = p.Replace('/', '\\');
        return p.ToLowerInvariant();
    }

    public static string BaseName(string processOrExe)
    {
        string n = processOrExe.Trim();
        int slash = n.LastIndexOfAny(new[] { '\\', '/' });
        if (slash >= 0) n = n[(slash + 1)..];
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        return n.ToLowerInvariant();
    }

    public static string ForSession(SessionInfo s)
        => !string.IsNullOrEmpty(s.ExePath) ? "exe:" + NormalizePath(s.ExePath) : "proc:" + BaseName(s.ProcessName);

    public static string ProcKey(string nameOrExe) => "proc:" + BaseName(nameOrExe);

    public static AppRule? FindRule(RuleSet rules, SessionInfo s, out string? ruleKey)
    {
        ruleKey = null;
        string key = ForSession(s);
        if (rules.Apps.TryGetValue(key, out var rule))
        {
            ruleKey = key;
            return rule;
        }
        string pk = "proc:" + BaseName(string.IsNullOrEmpty(s.ExePath) ? s.ProcessName : s.ExePath);
        if (!string.Equals(pk, key, StringComparison.OrdinalIgnoreCase) && rules.Apps.TryGetValue(pk, out rule))
        {
            ruleKey = pk;
            return rule;
        }
        return null;
    }

    public static bool RuleMatchesSessionKey(string ruleKey, SessionInfo s)
    {
        if (string.Equals(ruleKey, ForSession(s), StringComparison.OrdinalIgnoreCase)) return true;
        if (ruleKey.StartsWith("proc:", StringComparison.OrdinalIgnoreCase))
        {
            string procBase = BaseName(string.IsNullOrEmpty(s.ExePath) ? s.ProcessName : s.ExePath);
            return string.Equals(ruleKey[5..], procBase, StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    public static string DisplayNameForKey(string key)
    {
        int idx = key.IndexOf(':');
        string rest = idx >= 0 ? key[(idx + 1)..] : key;
        return BaseName(rest);
    }
}
