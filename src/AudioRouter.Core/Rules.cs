using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AudioRouter.Core;

public sealed class AppRule
{
    public string? DisplayName { get; set; }
    public string EndpointId { get; set; } = "";
    public string EndpointName { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
}

public sealed class RuleSet
{
    public int Version { get; set; } = 1;
    public Dictionary<string, AppRule> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public void Normalize()
    {
        var normalized = new Dictionary<string, AppRule>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, rule) in Apps)
        {
            string k = key.StartsWith("exe:", StringComparison.OrdinalIgnoreCase)
                ? "exe:" + AppIdentity.NormalizePath(key[4..])
                : key.ToLowerInvariant();
            normalized[k] = rule;
        }
        Apps = normalized;
    }
}

/// <summary>
/// 规则文件与运行数据的读写。数据目录默认 %LOCALAPPDATA%\AudioRouter，
/// 可用环境变量 AUDIOROUTER_DATA 重定向（测试/便携场景）。
/// 写文件一律“临时文件 + 原子替换”，避免 daemon 读到半截 JSON。
/// </summary>
public static class RulesStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string DataDir => Environment.GetEnvironmentVariable("AUDIOROUTER_DATA") is { Length: > 0 } d
        ? d
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioRouter");

    public static string RulesPath => Path.Combine(DataDir, "rules.json");
    public static string StatusPath => Path.Combine(DataDir, "status.json");
    public static string PidPath => Path.Combine(DataDir, "daemon.pid");
    public static string LogPath => Path.Combine(DataDir, "engine.log");

    public static RuleSet Load()
    {
        if (!File.Exists(RulesPath)) return new RuleSet();
        string text = ReadWithRetry(RulesPath);
        RuleSet? rules;
        try
        {
            rules = JsonSerializer.Deserialize<RuleSet>(text, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"规则文件解析失败（{RulesPath}）：{ex.Message}", ex);
        }
        rules ??= new RuleSet();
        rules.Normalize();
        return rules;
    }

    public static void Save(RuleSet rules)
    {
        rules.Normalize();
        WriteJsonAtomic(RulesPath, rules);
    }

    public static void WriteJsonAtomic<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string json = JsonSerializer.Serialize(value, JsonOptions);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }

    private static string ReadWithRetry(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs);
                return sr.ReadToEnd();
            }
            catch (IOException) when (attempt < 3)
            {
                Thread.Sleep(50);
            }
        }
    }
}
