
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Balancely.ExperimentManager.Models;

namespace Balancely.ExperimentManager.Services;

public sealed record SessionAccess(
    ExperimentSession Session,
    string Token,
    bool Created);

public sealed class ExperimentSessionStore
{
    private readonly ConcurrentDictionary<string, ExperimentSession> _sessions =
        new(StringComparer.Ordinal);

    public SessionAccess GetOrCreate(string? sessionToken)
    {
        if (IsValidToken(sessionToken) &&
            _sessions.TryGetValue(sessionToken!, out var existing))
        {
            existing.Touch();
            return new SessionAccess(existing, sessionToken!, false);
        }

        var token = Convert.ToHexString(
            RandomNumberGenerator.GetBytes(32));

        var session = new ExperimentSession();

        _sessions[token] = session;

        return new SessionAccess(session, token, true);
    }

    public void RemoveExpired(TimeSpan idleTimeout)
    {
        var now = DateTimeOffset.UtcNow;

        foreach (var entry in _sessions)
        {
            if (!entry.Value.IsExpired(now, idleTimeout))
                continue;

            _sessions.TryRemove(entry.Key, out _);
        }
    }

    private static bool IsValidToken(string? token)
    {
        return token is { Length: 64 } &&
               token.All(Uri.IsHexDigit);
    }
}
