using Hermes.Api.Entities;

namespace Hermes.Api.Auth;

public interface IOtpDelivery
{
    // Emite o código OTP e envia o e-mail. Falhas de envio não propagam: ficam só no log seguro.
    Task IssueAndSendAsync(
        int userId, string email, OtpPurpose purpose, CancellationToken cancellationToken = default);
}

// Ponto único de emissão + envio dos códigos OTP (registo, confirmação de e-mail e reset).
// Numa falha (ex.: Resend indisponível) registra apenas a finalidade, o e-mail mascarado e o
// tipo de erro — nunca o código OTP, o e-mail completo ou segredos — para a resposta HTTP se
// manter genérica (202/201).
public sealed class OtpDeliveryService : IOtpDelivery
{
    private readonly IOtpService _otp;
    private readonly IEmailSender _email;
    private readonly ILogger<OtpDeliveryService> _logger;

    public OtpDeliveryService(IOtpService otp, IEmailSender email, ILogger<OtpDeliveryService> logger)
    {
        _otp = otp;
        _email = email;
        _logger = logger;
    }

    public async Task IssueAndSendAsync(
        int userId, string email, OtpPurpose purpose, CancellationToken cancellationToken = default)
    {
        try
        {
            var code = await _otp.IssueAsync(userId, purpose, cancellationToken);
            await _email.SendOtpAsync(email, purpose, code, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "Falha ao emitir/enviar código OTP ({Purpose}) para {MaskedEmail}: {ErrorType}.",
                purpose, EmailMasking.Mask(email), ex.GetType().Name);
        }
    }
}
