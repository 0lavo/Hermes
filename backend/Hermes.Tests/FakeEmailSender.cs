using Hermes.Api.Auth;
using Hermes.Api.Entities;

namespace Hermes.Tests;

public sealed record SentEmail(string Email, OtpPurpose Purpose, string Code);

// Remetente simulado: guarda os códigos emitidos para os testes os poderem usar e pode
// simular falhas de envio sem rede nem serviço externo.
public sealed class FakeEmailSender : IEmailSender
{
    private readonly object _gate = new();
    private readonly List<SentEmail> _sent = new();

    public bool FailSends { get; set; }
    public Func<CancellationToken, Task>? BeforeSendAsync { get; set; }

    public IReadOnlyList<SentEmail> Sent
    {
        get
        {
            lock (_gate)
            {
                return _sent.ToArray();
            }
        }
    }

    public async Task SendOtpAsync(string email, OtpPurpose purpose, string code, CancellationToken cancellationToken = default)
    {
        if (BeforeSendAsync is { } beforeSend)
        {
            await beforeSend(cancellationToken);
        }

        lock (_gate)
        {
            _sent.Add(new SentEmail(email, purpose, code));
        }

        if (FailSends)
        {
            throw new EmailDeliveryException("Falha simulada de envio.");
        }

    }

    public async Task<SentEmail> WaitForSendAsync(string email, OtpPurpose purpose, int count = 1)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            lock (_gate)
            {
                if (CountFor(email, purpose) >= count)
                {
                    return LastFor(email, purpose)!;
                }
            }

            await Task.Delay(10, timeout.Token);
        }
    }

    public SentEmail? LastFor(string email, OtpPurpose purpose)
    {
        lock (_gate)
        {
            return _sent.LastOrDefault(s =>
                string.Equals(s.Email, email, StringComparison.OrdinalIgnoreCase) && s.Purpose == purpose);
        }
    }

    public int CountFor(string email, OtpPurpose purpose)
    {
        lock (_gate)
        {
            return _sent.Count(s =>
                string.Equals(s.Email, email, StringComparison.OrdinalIgnoreCase) && s.Purpose == purpose);
        }
    }

    public string? LastCode(string email, OtpPurpose purpose) => LastFor(email, purpose)?.Code;
}
