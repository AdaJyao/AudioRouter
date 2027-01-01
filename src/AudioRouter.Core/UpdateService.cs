using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace AudioRouter.Core;

public sealed class UpdateAsset
{
    public string? File { get; set; }
    public string? Url { get; set; }
    public string? Sha256 { get; set; }
    public long Size { get; set; }
}

public sealed class UpdateManifest
{
    public string Version { get; set; } = "";
    public string? PublishedAt { get; set; }
    public string? Notes { get; set; }
    public UpdateAsset? Portable { get; set; }
    public UpdateAsset? Installer { get; set; }
}

/// <summary>
/// 更新服务：从 GitHub Releases 最新版本的 latest.json 清单检查更新，下载单文件便携版到 updates 目录并做 SHA-256/PE 校验。
/// 清单 URL 可用环境变量 AUDIOROUTER_UPDATE_URL 覆盖（测试/自建源）。
/// </summary>
public static class UpdateService
{
    public const string DefaultManifestUrl = "https://github.com/AdaJyao/AudioRouter/releases/latest/download/latest.json";
    private static readonly HttpClient Http = CreateHttpClient();

    public static string ManifestUrl
    {
        get
        {
            string? env = Environment.GetEnvironmentVariable("AUDIOROUTER_UPDATE_URL");
            return string.IsNullOrWhiteSpace(env) ? DefaultManifestUrl : env!;
        }
    }

    public static string UpdatesDir => Path.Combine(RulesStore.DataDir, "updates");

    private static HttpClient CreateHttpClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("AudioRouter-Updater/1.0");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/json, application/octet-stream, */*");
        return c;
    }

    public static string NormalizeVersion(string? version)
    {
        string s = (version ?? "").Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        if (Version.TryParse(s, out var v))
            return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        return s;
    }

    public static bool IsNewer(string currentVersion, string latestVersion)
    {
        if (!Version.TryParse(NormalizeVersion(latestVersion), out var latest)) return false;
        if (!Version.TryParse(NormalizeVersion(currentVersion), out var current)) return false;
        return latest > current;
    }

    public static async Task<(UpdateManifest? Manifest, string? Error)> FetchManifestAsync(CancellationToken ct = default)
    {
        try
        {
            using var resp = await Http.GetAsync(ManifestUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (null, $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
            string text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var manifest = JsonSerializer.Deserialize<UpdateManifest>(text, RulesStore.JsonOptions);
            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Version)) return (null, "更新清单格式无效");
            return (manifest, null);
        }
        catch (OperationCanceledException)
        {
            return (null, "请求超时");
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    public static async Task DownloadAsync(string url, string destPath, long expectedSize, IProgress<int>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? expectedSize;
        await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true);
        byte[] buf = new byte[65536];
        long done = 0;
        int lastPct = -1;
        while (true)
        {
            int n = await src.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false);
            if (n <= 0) break;
            await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            done += n;
            if (total > 0)
            {
                int pct = (int)Math.Clamp(done * 100 / total, 0, 100);
                if (pct != lastPct)
                {
                    lastPct = pct;
                    progress?.Report(pct);
                }
            }
        }
        progress?.Report(100);
    }

    public static string Sha256Hex(string path)
    {
        using var fs = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(fs));
    }

    public static (bool ok, string? error) VerifyAsset(string filePath, UpdateAsset asset)
    {
        if (!File.Exists(filePath)) return (false, "下载文件不存在");
        var fi = new FileInfo(filePath);
        if (asset.Size > 0 && fi.Length != asset.Size) return (false, $"文件大小不符（期望 {asset.Size}，实际 {fi.Length}）");
        if (string.IsNullOrWhiteSpace(asset.Sha256)) return (false, "清单缺少 SHA-256");
        string hash = Sha256Hex(filePath);
        if (!string.Equals(hash, asset.Sha256.Trim(), StringComparison.OrdinalIgnoreCase)) return (false, "SHA-256 不匹配");
        if (!Autostart.IsGuiSubsystem(filePath)) return (false, "更新包不是 GUI 程序（PE 子系统校验失败）");
        return (true, null);
    }
}
