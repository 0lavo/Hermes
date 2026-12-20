using Hermes.Api.Auth;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.Api.Hubs;

// Valida o JWT contra User.TokensValidAfterUtc no handshake e em cada invocação do hub (issue #80).
// Assim uma ligação aberta com token revogado não consegue invocar JoinRoom/LeaveRoom, mesmo que o
// kick em processo não a tenha fechado (ex.: pedido noutra instância). Cada verificação usa um scope
// próprio para ler o estado atual da BD.
public sealed class RevokedTokenHubFilter(RevokedTokenNotifier notifier) : IHubFilter
{
    public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
    {
        var connection = context.Context;
        if (connection.User?.GetUserId() is not int userId)
        {
            connection.Abort();
            throw new HubException("Sessão expirada. Entra novamente.");
        }

        // Subscrever antes de ler a BD fecha a corrida entre o handshake e o reset.
        notifier.Subscribe(userId, connection.ConnectionId,
            JwtTokenClaims.GetPasswordVersion(connection.User), connection.Abort);
        try
        {
            if (!await IsValidAsync(connection, context.ServiceProvider))
            {
                connection.Abort();
                throw new HubException("Sessão expirada. Entra novamente.");
            }

            await next(context);
        }
        catch
        {
            notifier.Unsubscribe(userId, connection.ConnectionId);
            throw;
        }
    }

    public Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception,
        Func<HubLifetimeContext, Exception?, Task> next)
    {
        if (context.Context.User?.GetUserId() is int userId)
        {
            notifier.Unsubscribe(userId, context.Context.ConnectionId);
        }

        return next(context, exception);
    }

    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        if (!await IsValidAsync(invocationContext.Context, invocationContext.ServiceProvider))
        {
            invocationContext.Context.Abort();
            throw new HubException("Sessão expirada. Entra novamente.");
        }

        return await next(invocationContext);
    }

    private static async Task<bool> IsValidAsync(HubCallerContext context, IServiceProvider services)
    {
        var userId = context.User?.GetUserId();
        if (userId is null)
        {
            return false;
        }

        using var scope = services.CreateScope();
        var revocation = scope.ServiceProvider.GetRequiredService<ITokenRevocationService>();
        var version = JwtTokenClaims.GetPasswordVersion(context.User);
        return !await revocation.IsTokenRevokedAsync(
            userId.Value, version, context.ConnectionAborted);
    }
}
