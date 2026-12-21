using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace Tesserafin.Server.Core.Passkeys;

/// <summary>
/// Pending WebAuthn ceremonies, in memory (RFC-0012 §4.4): single use, five minutes, bounded per person and in total.
/// A restart drops them, which only means "try again".
/// Anonymous sign-in ceremonies have their own bound: every sign-in page holds one open for autofill, so they must
/// neither share a per-person bound (a handful of open pages would cancel everyone else's) nor push out the
/// registrations of signed-in people.
/// </summary>
public sealed class PasskeyCeremonyStore
{
    /// <summary>The most ceremonies one signed-in person may have pending.</summary>
    public const int MaxPerOwner = 5;

    /// <summary>The most ceremonies of signed-in people pending at once.</summary>
    public const int MaxOwned = 500;

    /// <summary>The most anonymous sign-in ceremonies pending at once; the oldest goes first.</summary>
    public const int MaxAnonymous = 500;

    /// <summary>The most ceremonies pending at once.</summary>
    public const int MaxTotal = MaxOwned + MaxAnonymous;

    /// <summary>How long a ceremony stays valid.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<Guid, Entry> _entries = new();
    private readonly TimeProvider _time;
    private readonly object _addLock = new();

    /// <summary>Initializes a new instance of the <see cref="PasskeyCeremonyStore"/> class.</summary>
    /// <param name="time">The clock.</param>
    public PasskeyCeremonyStore(TimeProvider time)
    {
        _time = time;
    }

    /// <summary>Gets the number of ceremonies held, expired ones included until the next add.</summary>
    public int Count => _entries.Count;

    /// <summary>Starts a ceremony, evicting the oldest ones of the same owner, or of the same kind, beyond the bounds.</summary>
    /// <param name="ownerId">The person it belongs to, or <see cref="Guid.Empty"/> for an anonymous sign-in.</param>
    /// <param name="state">What the ceremony must be verified against.</param>
    /// <returns>The ceremony id.</returns>
    public Guid Add(Guid ownerId, object state)
    {
        var now = _time.GetUtcNow();
        var id = Guid.NewGuid();
        lock (_addLock)
        {
            foreach (var expired in _entries.Where(e => e.Value.ExpiresAt <= now).Select(e => e.Key).ToList())
            {
                _entries.TryRemove(expired, out _);
            }

            if (ownerId.Equals(Guid.Empty))
            {
                Evict(_entries.Where(e => e.Value.OwnerId.Equals(Guid.Empty)), MaxAnonymous - 1);
            }
            else
            {
                Evict(_entries.Where(e => e.Value.OwnerId.Equals(ownerId)), MaxPerOwner - 1);
                Evict(_entries.Where(e => !e.Value.OwnerId.Equals(Guid.Empty)), MaxOwned - 1);
            }

            _entries[id] = new Entry(ownerId, state, now, now + Lifetime);
        }

        return id;
    }

    /// <summary>Consumes a ceremony: it is gone afterwards, whether it matched or not.</summary>
    /// <param name="ceremonyId">The ceremony.</param>
    /// <param name="ownerId">The person answering it, or <see cref="Guid.Empty"/> for an anonymous sign-in.</param>
    /// <returns>Its state, or <c>null</c> if it is unknown, expired or someone else's.</returns>
    public object? Take(Guid ceremonyId, Guid ownerId)
    {
        if (!_entries.TryRemove(ceremonyId, out var entry))
        {
            return null;
        }

        return entry.OwnerId.Equals(ownerId) && entry.ExpiresAt > _time.GetUtcNow() ? entry.State : null;
    }

    private void Evict(IEnumerable<KeyValuePair<Guid, Entry>> candidates, int keep)
    {
        var list = candidates.OrderBy(e => e.Value.CreatedAt).ToList();
        foreach (var e in list.Take(Math.Max(0, list.Count - keep)))
        {
            _entries.TryRemove(e.Key, out _);
        }
    }

    private sealed record Entry(Guid OwnerId, object State, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);
}
