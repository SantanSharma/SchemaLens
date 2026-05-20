using System.Collections.Concurrent;
using Microsoft.SqlServer.Dac.Compare;
using SchemaLens.Core.Domain;

namespace SchemaLens.Api.Sessions;

/// <summary>
/// In-memory record of a single compare run, kept around so the cockpit and
/// CLI can request derived artifacts (deploy script, HTML report, JSON,
/// diagnostics ZIP) without re-running DacFx.
/// </summary>
public sealed class CompareSession
{
    public Guid Id { get; init; }
    public CompareResult Result { get; init; } = default!;
    public SchemaComparisonResult Raw { get; init; } = default!;
    public string SourceLabel { get; init; } = string.Empty;
    public string TargetLabel { get; init; } = string.Empty;
    public DateTimeOffset CreatedAt { get; init; }
    public string? Profile { get; init; }
}

/// <summary>
/// Bounded session store. Older entries are evicted FIFO when capacity is
/// exceeded. Matches spec §10 "ephemeral by default" — no persistence.
/// </summary>
public sealed class CompareSessionStore
{
    public const int DefaultCapacity = 50;

    private readonly int _capacity;
    private readonly ConcurrentDictionary<Guid, CompareSession> _sessions = new();
    private readonly ConcurrentQueue<Guid> _order = new();

    public CompareSessionStore() : this(DefaultCapacity) { }

    public CompareSessionStore(int capacity)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be positive.");
        }
        this._capacity = capacity;
    }

    public CompareSession Add(
        CompareResult result,
        SchemaComparisonResult raw,
        string sourceLabel,
        string targetLabel,
        string? profile = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(raw);

        var session = new CompareSession
        {
            Id = Guid.NewGuid(),
            Result = result,
            Raw = raw,
            SourceLabel = sourceLabel ?? string.Empty,
            TargetLabel = targetLabel ?? string.Empty,
            CreatedAt = DateTimeOffset.UtcNow,
            Profile = profile
        };
        this._sessions[session.Id] = session;
        this._order.Enqueue(session.Id);
        EvictIfNeeded();
        return session;
    }

    public bool TryGet(Guid id, out CompareSession session)
    {
        return this._sessions.TryGetValue(id, out session!);
    }

    public int Count => this._sessions.Count;

    private void EvictIfNeeded()
    {
        while (this._sessions.Count > this._capacity && this._order.TryDequeue(out var oldest))
        {
            this._sessions.TryRemove(oldest, out _);
        }
    }
}
