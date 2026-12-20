using System.Threading.Channels;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Hermes.Api.Auth;

public sealed class OtpRequestQueue(IServiceScopeFactory scopes, ILogger<OtpRequestQueue> logger) : BackgroundService
{
    private readonly Channel<(string Email, OtpPurpose Purpose)> _requests =
        Channel.CreateBounded<(string, OtpPurpose)>(new BoundedChannelOptions(256) { SingleReader = true });

    public bool TryEnqueue(string email, OtpPurpose purpose) => _requests.Writer.TryWrite((email, purpose));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (email, purpose) in _requests.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
                var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email
                    && u.PasswordHash != null
                    && (purpose == OtpPurpose.PasswordReset || u.EmailConfirmedAt == null), stoppingToken);

                if (user is not null)
                {
                    var delivery = scope.ServiceProvider.GetRequiredService<IOtpDelivery>();
                    await delivery.IssueAndSendAsync(user.Id, user.Email, purpose, stoppingToken);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("Falha ao processar pedido de OTP ({Purpose}): {ErrorType}.",
                    purpose, ex.GetType().Name);
            }
        }
    }
}
