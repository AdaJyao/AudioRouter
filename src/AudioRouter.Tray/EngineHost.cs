using System.Text.Json;
using AudioRouter.Core;

namespace AudioRouter.Tray;

/// <summary>
/// 托盘进程内嵌的引擎宿主：
/// - 若本进程拿到 Local\AudioRouter.Daemon 互斥体（owner），后台线程协调并写 status.json；
/// - 若已有 CLI daemon 在跑（非 owner），则只读 status.json 作为 UI 数据源。
/// 协调循环由音频事件（端点变更 / 新会话）唤醒，另保留兜底轮询（事件生效时 2s，否则 1s）。
/// 所有 COM 调用都在引擎线程内完成，UI 线程只读取不可变的 ReconcileReport 快照。
/// </summary>
internal sealed class EngineHost : IDisposable
{
    private readonly Mutex _mutex;
    private readonly bool _owner;
    private readonly Thread? _thread;
    private readonly ManualResetEventSlim _wake = new(false);
    private readonly ManualResetEventSlim _stop = new(false);
    private readonly object _gate = new();
    private ReconcileReport? _latest;

    public bool IsOwner => _owner;

    public EngineHost(Mutex mutex, bool owner)
    {
        _mutex = mutex;
        _owner = owner;
        if (!owner) return;
        try
        {
            Directory.CreateDirectory(RulesStore.DataDir);
            File.WriteAllText(RulesStore.PidPath, Environment.ProcessId.ToString());
        }
        catch { }
        _thread = new Thread(Loop) { IsBackground = true, Name = "AudioRouterEngine" };
        _thread.Start();
    }

    private void Loop()
    {
        RouterEngine? engine = null;
        try { engine = new RouterEngine(); } catch { }

        AudioEventWatcher? watcher = null;
        bool eventsActive = false;
        try
        {
            watcher = new AudioEventWatcher(() => _wake.Set());
            eventsActive = watcher.Start();
            TrayLog.Write($"EngineHost events active={eventsActive}");
        }
        catch (Exception ex)
        {
            TrayLog.Write("EngineHost events init failed: " + ex.Message);
        }

        RuleSet? lastRules = null;
        while (!_stop.IsSet)
        {
            int waitMs = eventsActive ? 2000 : 1000;
            try
            {
                watcher?.SyncEndpoints();
                if (engine != null)
                {
                    RuleSet rules;
                    try { rules = RulesStore.Load(); }
                    catch { rules = lastRules ?? new RuleSet(); }
                    if (lastRules != null) engine.ClearRemovedRules(lastRules, rules);
                    var report = engine.Reconcile(rules, apply: true);
                    try { RulesStore.WriteJsonAtomic(RulesStore.StatusPath, report); } catch { }
                    lock (_gate) _latest = report;
                    lastRules = rules;
                    // 有待生效/待写入的应用时更快复查（350ms），让状态切换及时显示，不等 2s 兜底轮询
                    if (report.Apps.Any(a => a.State == "pending" || a.State == "unapplied")) waitMs = 350;
                }
            }
            catch
            {
                // 单轮失败不影响常驻，下一轮重试
            }
            try { _wake.Wait(waitMs); } catch { break; }
            _wake.Reset();
        }

        try { watcher?.Dispose(); } catch { }
        engine?.Dispose();
        try
        {
            if (File.Exists(RulesStore.PidPath) &&
                File.ReadAllText(RulesStore.PidPath).Trim() == Environment.ProcessId.ToString())
            {
                File.Delete(RulesStore.PidPath);
            }
        }
        catch { }
    }

    public ReconcileReport? GetReport()
    {
        lock (_gate)
        {
            if (_latest != null) return _latest;
        }
        return TryReadStatusFile();
    }

    private static ReconcileReport? TryReadStatusFile()
    {
        try
        {
            if (!File.Exists(RulesStore.StatusPath)) return null;
            using var fs = new FileStream(RulesStore.StatusPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs);
            return JsonSerializer.Deserialize<ReconcileReport>(sr.ReadToEnd(), RulesStore.JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public void Signal() => _wake.Set();

    public void Dispose()
    {
        _stop.Set();
        _wake.Set();
        if (_owner) _thread?.Join(2000);
    }
}
