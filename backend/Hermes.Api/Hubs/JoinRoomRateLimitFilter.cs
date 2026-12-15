using System.Threading.RateLimiting;
using Hermes.Api.Auth;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace Hermes.Api.Hubs;

// Limita o JoinRoom por utilizador (T04). O middleware de rate limiting só vê pedidos HTTP, e numa
// ligação WebSocket o cliente pode chamar o JoinRoom sem parar: sem isto, servia para adivinhar códigos.
// Tem de ser singleton: se fosse criado em cada invocação, os contadores começavam sempre do zero.
public sealed class JoinRoomRateLimitFilter : IHubFilter, IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public JoinRoomRateLimitFilter(IOptions<RateLimitOptions> options)
    {
        var limit = options.Value.HubJoinRoom;
        _limiter = PartitionedRateLimiter.Create<string, string>(user =>
            RateLimitPartition.GetFixedWindowLimiter(user, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit.PermitLimit,
                Window = TimeSpan.FromSeconds(limit.WindowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    }

    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        if (invocationContext.HubMethodName == nameof(RoomHub.JoinRoom))
        {
            // O hub tem [Authorize], por isso há sempre utilizador; o ConnectionId é só a alternativa.
            var hub = invocationContext.Context;
            var user = hub.User?.GetUserId()?.ToString() ?? hub.ConnectionId;

            using var lease = _limiter.AttemptAcquire(user);
            if (!lease.IsAcquired)
            {
                throw new HubException("Demasiadas tentativas. Tenta novamente daqui a pouco.");
            }
        }

        return await next(invocationContext);
    }

    public void Dispose() => _limiter.Dispose();
}
