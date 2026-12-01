using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Tessra.Api.Data;
using Tessra.Plugins.Connections;
using Tessra.Plugins.Workflows;

namespace Tessra.Api.Connections;

public sealed record ConnectionLimits(Guid ConnectionId, int Revision, int? PerMinute, int? PerDay, int? Concurrent);

/// <summary>
/// Applies a connection's usage limits and counts its usage. The per-minute window and concurrent slots live in this
/// process; the daily count is reserved in the database before each request, so it holds across restarts.
/// </summary>
public sealed class ConnectionLimiter(IServiceScopeFactory scopes)
{
    private readonly ConcurrentDictionary<Guid, State> _states = new();

    public async Task<IDisposable> EnterAsync(ConnectionLimits limits, CancellationToken ct)
    {
        var state = _states.AddOrUpdate(limits.ConnectionId, _ => new State(limits), (_, s) => s.Limits == limits ? s : new State(limits));
        var now = DateTime.UtcNow;
        if (limits.PerMinute is { } perMinute)
        {
            lock (state.Minute)
            {
                while (state.Minute.TryPeek(out var oldest) && oldest <= now.AddMinutes(-1))
                {
                    state.Minute.Dequeue();
                }
                if (state.Minute.Count >= perMinute)
                {
                    throw new RetryLaterException("connection_limit_reached", $"The connection allows {perMinute} requests a minute.", state.Minute.Peek().AddMinutes(1));
                }
                state.Minute.Enqueue(now);
            }
        }
        if (state.Slots is { } slots)
        {
            await slots.WaitAsync(ct);
        }
        try
        {
            if (!await CountAsync(limits.ConnectionId, limits.PerDay, ct))
            {
                throw new RetryLaterException("connection_limit_reached", $"The connection allows {limits.PerDay} requests a day.", now.Date.AddDays(1));
            }
        }
        catch
        {
            state.Slots?.Release();
            throw;
        }
        return new Slot(state.Slots);
    }

    public void ReportTokens(Guid connectionId, int? input, int? output)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TessraDbContext>();
        var day = Day(DateTime.UtcNow);
        long i = input ?? 0, o = output ?? 0;
        var unknown = input is null || output is null ? 1 : 0;
        db.Database.ExecuteSql($"""
            INSERT INTO "ConnectionUsage" ("ConnectionId", "Day", "Requests", "InputTokens", "OutputTokens", "UnknownTokenRequests")
            VALUES ({Key(connectionId)}, {day}, 0, {i}, {o}, {unknown})
            ON CONFLICT ("ConnectionId", "Day") DO UPDATE SET
                "InputTokens" = "InputTokens" + excluded."InputTokens",
                "OutputTokens" = "OutputTokens" + excluded."OutputTokens",
                "UnknownTokenRequests" = "UnknownTokenRequests" + excluded."UnknownTokenRequests"
            """);
    }

    private async Task<bool> CountAsync(Guid connectionId, int? perDay, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TessraDbContext>();
        var day = Day(DateTime.UtcNow);
        var cap = perDay ?? int.MaxValue;
        if (cap <= 0)
        {
            return false;
        }
        var changed = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "ConnectionUsage" ("ConnectionId", "Day", "Requests", "InputTokens", "OutputTokens", "UnknownTokenRequests")
            VALUES ({Key(connectionId)}, {day}, 1, 0, 0, 0)
            ON CONFLICT ("ConnectionId", "Day") DO UPDATE SET "Requests" = "Requests" + 1 WHERE "Requests" < {cap}
            """, ct);
        return changed > 0;
    }

    private static string Key(Guid id) => id.ToString().ToUpperInvariant();

    private static string Day(DateTime now) => DateOnly.FromDateTime(now).ToString("yyyy-MM-dd");

    private sealed class State(ConnectionLimits limits)
    {
        public ConnectionLimits Limits { get; } = limits;
        public Queue<DateTime> Minute { get; } = new();
        public SemaphoreSlim? Slots { get; } = limits.Concurrent is { } n ? new SemaphoreSlim(n) : null;
    }

    private sealed class Slot(SemaphoreSlim? slots) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                slots?.Release();
            }
        }
    }
}

/// <summary>Counts and limits a connection's requests.</summary>
public sealed class UsageHandler(ConnectionLimiter limiter, ConnectionLimits limits) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var slot = await limiter.EnterAsync(limits, ct);
        return await base.SendAsync(request, ct);
    }
}

public sealed class ConnectionUsageReporter(ConnectionLimiter limiter, Guid connectionId) : IConnectionUsage
{
    public void ReportTokens(int? input, int? output) => limiter.ReportTokens(connectionId, input, output);
}
