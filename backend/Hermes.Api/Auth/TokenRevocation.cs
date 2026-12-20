using System.Globalization;
using System.Security.Claims;
using Hermes.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Hermes.Api.Auth;

public interface ITokenRevocationService
{
    Task<bool> IsTokenRevokedAsync(int userId, long passwordVersion, CancellationToken cancellationToken = default);
}

// Evento em processo para fechar ligações SignalR já abertas após reset de password.
// A autoridade continua na BD (User.TokensValidAfterUtc), verificado em cada pedido REST,
// no handshake e em cada invocação do hub; este evento é só o "kick" imediato.
public sealed class RevokedTokenNotifier
{
    private readonly object _gate = new();
    // Uma ação por ligação (connectionId) e utilizador: a subscrição vive no singleton, não no
    // Hub (o SignalR cria uma instância de Hub por invocação, incluindo OnConnectedAsync).
    private readonly Dictionary<int, Dictionary<string, (long Version, Action Abort)>> _subscribers = new();

    public void Subscribe(int userId, string connectionId, long passwordVersion, Action abort)
    {
        lock (_gate)
        {
            if (!_subscribers.TryGetValue(userId, out var connections))
            {
                connections = new Dictionary<string, (long Version, Action Abort)>(StringComparer.Ordinal);
                _subscribers[userId] = connections;
            }

            connections[connectionId] = (passwordVersion, abort);
        }
    }

    public void Unsubscribe(int userId, string connectionId)
    {
        lock (_gate)
        {
            if (_subscribers.TryGetValue(userId, out var connections))
            {
                connections.Remove(connectionId);
                if (connections.Count == 0)
                {
                    _subscribers.Remove(userId);
                }
            }
        }
    }

    public void Publish(int userId, long passwordVersion)
    {
        Action[] actions;
        lock (_gate)
        {
            if (!_subscribers.TryGetValue(userId, out var connections) || connections.Count == 0)
            {
                return;
            }

            actions = connections.Values.Where(c => c.Version < passwordVersion).Select(c => c.Abort).ToArray();
        }

        foreach (var action in actions)
        {
            try
            {
                action();
            }
            catch
            {
                // A ligação pode ter fechado entretanto; ignorar.
            }
        }
    }

    // Só para os testes: confirma que a ligação do hub se subscreveu ao kick em processo.
    internal int SubscriberCountForTest(int userId)
    {
        lock (_gate)
        {
            return _subscribers.TryGetValue(userId, out var connections) ? connections.Count : 0;
        }
    }
}

public sealed class TokenRevocationService : ITokenRevocationService
{
    private readonly HermesDbContext _db;
    public TokenRevocationService(HermesDbContext db)
    {
        _db = db;
    }

    public async Task<bool> IsTokenRevokedAsync(
        int userId, long passwordVersion, CancellationToken cancellationToken = default)
    {
        if (passwordVersion < 0)
        {
            return true;
        }

        var user = await _db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.TokensValidAfterUtc, u.EmailConfirmedAt })
            .SingleOrDefaultAsync(cancellationToken);

        return user?.EmailConfirmedAt is null || passwordVersion != (user.TokensValidAfterUtc?.Ticks ?? 0);
    }
}

public static class JwtTokenClaims
{
    internal const string PasswordVersion = "password_version";

    public static long GetPasswordVersion(ClaimsPrincipal? principal)
    {
        var raw = principal?.FindFirst(PasswordVersion)?.Value;
        return long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var version) ? version : -1;
    }
}
