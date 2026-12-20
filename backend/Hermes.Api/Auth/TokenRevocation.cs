using System.Globalization;
using System.Security.Claims;
using Hermes.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Hermes.Api.Auth;

public interface ITokenRevocationService
{
    Task<bool> IsTokenRevokedAsync(int userId, DateTime issuedAtUtc, CancellationToken cancellationToken = default);

    // Publica a revogação depois do commit: as ligações SignalR abertas desse utilizador são fechadas.
    void NotifyRevoked(int userId);
}

// Evento em processo para fechar ligações SignalR já abertas após reset de password.
// A autoridade continua na BD (User.TokensValidAfterUtc), verificado em cada pedido REST,
// no handshake e em cada invocação do hub; este evento é só o "kick" imediato.
public sealed class RevokedTokenNotifier
{
    private readonly object _gate = new();
    // Uma ação por ligação (connectionId) e utilizador: a subscrição vive no singleton, não no
    // Hub (o SignalR cria uma instância de Hub por invocação, incluindo OnConnectedAsync).
    private readonly Dictionary<int, Dictionary<string, Action>> _subscribers = new();

    public void Subscribe(int userId, string connectionId, Action onRevoked)
    {
        lock (_gate)
        {
            if (!_subscribers.TryGetValue(userId, out var connections))
            {
                connections = new Dictionary<string, Action>(StringComparer.Ordinal);
                _subscribers[userId] = connections;
            }

            connections[connectionId] = onRevoked;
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

    public void Publish(int userId)
    {
        Action[] actions;
        lock (_gate)
        {
            if (!_subscribers.TryGetValue(userId, out var connections) || connections.Count == 0)
            {
                return;
            }

            actions = connections.Values.ToArray();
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
    private readonly RevokedTokenNotifier _notifier;

    public TokenRevocationService(HermesDbContext db, RevokedTokenNotifier notifier)
    {
        _db = db;
        _notifier = notifier;
    }

    // O claim iat do JWT tem precisão de segundos (Unix seconds). Por isso a comparação com
    // User.TokensValidAfterUtc é feita ao segundo: trunca-se o instante de revogação a segundos
    // e rejeita-se qualquer token com iat <= esse segundo (emitido antes ou no mesmo segundo do
    // reset). Um token emitido num segundo posterior é aceite. Sem TokensValidAfterUtc, nada é
    // revogado; utilizador inexistente conta como revogado.
    public async Task<bool> IsTokenRevokedAsync(
        int userId, DateTime issuedAtUtc, CancellationToken cancellationToken = default)
    {
        var user = await _db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.TokensValidAfterUtc })
            .FirstOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            return true;
        }

        if (user.TokensValidAfterUtc is not { } validAfter)
        {
            return false;
        }

        var revokedCutoff = new DateTime(
            validAfter.Ticks - validAfter.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        return issuedAtUtc.ToUniversalTime() <= revokedCutoff;
    }

    public void NotifyRevoked(int userId) => _notifier.Publish(userId);
}

public static class JwtTokenClaims
{
    // Lê o iat (Unix seconds) do principal. Sem iat válido devolve DateTime.MinValue:
    // se houver revogação, o token é tratado como emitido antes do reset e recusado.
    public static DateTime GetIssuedAt(ClaimsPrincipal? principal)
    {
        var raw = principal?.FindFirst("iat")?.Value;
        if (raw is null)
        {
            // Alguns handlers mapeiam o claim para um URI longo; aceita qualquer claim que termine em "/iat".
            raw = principal?.Claims
                .FirstOrDefault(c => c.Type.EndsWith("/iat", StringComparison.OrdinalIgnoreCase))?.Value;
        }

        return long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime
            : DateTime.MinValue;
    }
}
