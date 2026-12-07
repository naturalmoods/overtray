using System.Security.Cryptography;
using System.Text;

namespace Overtray.Core.Notifications;

public enum DedupResult
{
    New,
    Updated,
    Duplicate,
}

public sealed class NotificationDedup
{
    private static readonly TimeSpan ContentWindow = TimeSpan.FromSeconds(10);

    private readonly TimeProvider _time;
    private readonly Dictionary<long, string> _seen = [];
    private readonly Dictionary<string, (long Id, DateTimeOffset At)> _recentContent = [];

    public NotificationDedup(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public void AddBaseline(NotificationItem item)
    {
        var hash = Hash(item);
        _seen[item.Id] = hash;
        _recentContent[hash] = (item.Id, _time.GetUtcNow());
    }

    public DedupResult Observe(NotificationItem item)
    {
        var now = _time.GetUtcNow();
        Prune(now);
        var hash = Hash(item);

        if (_seen.TryGetValue(item.Id, out var seenHash))
        {
            if (string.Equals(seenHash, hash, StringComparison.Ordinal))
                return DedupResult.Duplicate;

            _seen[item.Id] = hash;
            _recentContent[hash] = (item.Id, now);
            return DedupResult.Updated;
        }

        // Remove-and-re-add: a different id carrying the same content in the recent window.
        if (_recentContent.TryGetValue(hash, out var recent) && recent.Id != item.Id)
        {
            _seen[item.Id] = hash;
            _recentContent[hash] = (item.Id, now);
            return DedupResult.Duplicate;
        }

        _seen[item.Id] = hash;
        _recentContent[hash] = (item.Id, now);
        return DedupResult.New;
    }

    public void RetainOnly(IReadOnlyCollection<long> presentIds)
    {
        var present = presentIds as ISet<long> ?? presentIds.ToHashSet();
        foreach (var id in _seen.Keys.Where(id => !present.Contains(id)).ToList())
            _seen.Remove(id);

        Prune(_time.GetUtcNow());
    }

    private void Prune(DateTimeOffset now)
    {
        if (_recentContent.Count == 0)
            return;

        var cutoff = now - ContentWindow;
        foreach (var hash in _recentContent.Where(pair => pair.Value.At < cutoff).Select(pair => pair.Key).ToList())
            _recentContent.Remove(hash);
    }

    private static string Hash(NotificationItem item)
    {
        // Length-prefixed parts keep the hash unambiguous even if text contains separators.
        var builder = new StringBuilder();
        foreach (var part in item.Lines.Prepend(item.App))
            builder.Append(part.Length).Append(':').Append(part).Append('\u001f');

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }
}
