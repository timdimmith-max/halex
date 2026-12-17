namespace Halex.Core;

/// <summary>Ranks CDN hosts by recent health. In-memory; caller may persist the snapshot into state.json.</summary>
public sealed class MirrorSelector(IEnumerable<Uri> bases, Func<DateTime>? clock = null)
{
    private readonly List<Uri> _bases = bases.ToList();
    private readonly Dictionary<string, (int Fails, DateTime Cooldown)> _health = [];
    private readonly Dictionary<string, double> _kbps = [];
    private readonly Func<DateTime> _now = clock ?? (() => DateTime.UtcNow);
    private readonly object _l = new();

    public IReadOnlyList<Uri> Ordered()
    {
        lock (_l)
        {
            var now = _now();
            return _bases.Select((b, i) => (b, i, h: _health.GetValueOrDefault(b.Authority)))
                .OrderBy(x => x.h.Cooldown > now ? 1 : 0).ThenBy(x => x.h.Fails).ThenByDescending(x => Band(_kbps.GetValueOrDefault(x.b.Authority))).ThenBy(x => x.i).Select(x => x.b).ToList();
        }
    }

    // faster hosts win, but only by whole bands (log2 steps) so near-equal hosts keep the configured order instead of flapping
    private static int Band(double kbps) => kbps <= 1 ? 0 : (int)Math.Log2(kbps);

    /// <summary>EWMA of observed throughput per host (KB/s).</summary>
    public void Throughput(Uri b, long bytes, TimeSpan took)
    {
        if (took.TotalSeconds < 0.05) return;
        var kbps = bytes / 1024.0 / took.TotalSeconds;
        lock (_l) _kbps[b.Authority] = _kbps.TryGetValue(b.Authority, out var old) ? old * 0.7 + kbps * 0.3 : kbps;
    }

    public IReadOnlyDictionary<string, Halex.Config.MirrorHealth> Snapshot()
    {
        lock (_l)
            return _bases.ToDictionary(b => b.Host, b =>
            {
                var h = _health.GetValueOrDefault(b.Authority);
                return new Halex.Config.MirrorHealth { ConsecutiveFailures = h.Fails, CooldownUntil = h.Cooldown > _now() ? h.Cooldown.ToString("o") : null, EwmaKBps = Math.Round(_kbps.GetValueOrDefault(b.Authority)) };
            });
    }

    public void Load(IReadOnlyDictionary<string, Halex.Config.MirrorHealth> saved)
    {
        lock (_l)
            foreach (var b in _bases)
                if (saved.TryGetValue(b.Host, out var h))
                {
                    _health[b.Authority] = (h.ConsecutiveFailures, DateTime.TryParse(h.CooldownUntil, null, System.Globalization.DateTimeStyles.RoundtripKind, out var c) ? c : default);
                    if (h.EwmaKBps > 0) _kbps[b.Authority] = h.EwmaKBps;
                }
    }

    public void Success(Uri b) { lock (_l) _health[b.Authority] = (0, default); }

    /// <summary>cooldown for 429/403 style blocks; plain failures just sink the host in the ordering.</summary>
    public void Failure(Uri b, TimeSpan? cooldown = null)
    {
        lock (_l)
        {
            var h = _health.GetValueOrDefault(b.Authority);
            _health[b.Authority] = (h.Fails + 1, cooldown is { } c ? _now() + c : h.Cooldown);
        }
    }
}
