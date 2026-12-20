using System.Globalization;
using Hermes.Api.Auth;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Hermes.Api.Controllers;

// Confirmação de e-mail e recuperação de palavra-passe (issue #80).
//
// - Endpoints públicos (não exigem sessão normal).
// - Pedidos de código respondem sempre 202 com a mesma mensagem, mesmo para e-mail inexistente,
//   já confirmado ou conta só Google; o trabalho HMAC é equivalente para o tempo ser comparável.
// - Erros de confirmação/reset usam sempre a mesma mensagem genérica (não distinguem inexistente,
//   expirado, tentativas esgotadas ou código errado).
// - O reset não autentica, não confirma o e-mail e não cria password em contas só Google.
[ApiController]
[Route("api/auth")]
public class AccountController : ControllerBase
{
    private const string EmailRequestMessage =
        "Se o e-mail existir, receberás um código para confirmares a tua conta.";
    private const string PasswordRequestMessage =
        "Se o e-mail existir, receberás um código para redefinires a palavra-passe.";
    private const string InvalidCodeMessage = "Código inválido ou expirado.";

    private readonly HermesDbContext _db;
    private readonly IOtpService _otp;
    private readonly IOtpDelivery _delivery;
    private readonly OtpAbuseLimiter _limiter;
    private readonly ITokenRevocationService _revocations;

    public AccountController(
        HermesDbContext db,
        IOtpService otp,
        IOtpDelivery delivery,
        OtpAbuseLimiter limiter,
        ITokenRevocationService revocations)
    {
        _db = db;
        _otp = otp;
        _delivery = delivery;
        _limiter = limiter;
        _revocations = revocations;
    }

    [HttpPost("email/request")]
    [EnableRateLimiting(AuthRateLimiting.OtpRequestPolicy)]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> RequestEmailConfirmation(EmailRequest request, CancellationToken cancellationToken)
    {
        var email = Normalize(request.Email);
        var ip = ClientIp();

        var admission = _limiter.TryAdmitIssue(email, ip);
        if (admission.Kind == OtpLimitKind.IpLimited)
        {
            return TooMany(admission.RetryAfter);
        }

        if (admission.Kind == OtpLimitKind.AccountLimited)
        {
            _otp.SimulateHashWork(OtpPurpose.EmailConfirmation);
            return Accepted(new MessageResponse(EmailRequestMessage));
        }

        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email, cancellationToken);

        // Só contas locais ainda não confirmadas recebem código; todas as outras seguem a mesma resposta.
        if (user is not null && user.PasswordHash is not null && user.EmailConfirmedAt is null)
        {
            await _delivery.IssueAndSendAsync(
                user.Id, user.Email, OtpPurpose.EmailConfirmation, cancellationToken);
        }
        else
        {
            _otp.SimulateHashWork(OtpPurpose.EmailConfirmation);
        }

        return Accepted(new MessageResponse(EmailRequestMessage));
    }

    [HttpPost("email/confirm")]
    [EnableRateLimiting(AuthRateLimiting.OtpConfirmPolicy)]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ConfirmEmail(EmailConfirmRequest request, CancellationToken cancellationToken)
    {
        var email = Normalize(request.Email);
        var ip = ClientIp();

        var admission = _limiter.TryRegisterVerifyAttempt(email, ip);
        if (!admission.IsAllowed)
        {
            return TooMany(admission.RetryAfter);
        }

        var user = await _db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Email == email && u.PasswordHash != null, cancellationToken);

        var result = user is null
            ? OtpVerificationResult.Invalid
            : await _otp.ConfirmEmailAsync(user.Id, request.Code, cancellationToken);

        if (result != OtpVerificationResult.Success)
        {
            if (user is null)
            {
                _otp.SimulateHashWork(OtpPurpose.EmailConfirmation);
            }

            return BadRequest(new ErrorResponse(InvalidCodeMessage));
        }

        _limiter.ResetVerify(email);
        return Ok(new MessageResponse("E-mail confirmado. Já podes entrar."));
    }

    [HttpPost("password/request")]
    [EnableRateLimiting(AuthRateLimiting.OtpRequestPolicy)]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> RequestPasswordReset(PasswordRequest request, CancellationToken cancellationToken)
    {
        var email = Normalize(request.Email);
        var ip = ClientIp();

        var admission = _limiter.TryAdmitIssue(email, ip);
        if (admission.Kind == OtpLimitKind.IpLimited)
        {
            return TooMany(admission.RetryAfter);
        }

        if (admission.Kind == OtpLimitKind.AccountLimited)
        {
            _otp.SimulateHashWork(OtpPurpose.PasswordReset);
            return Accepted(new MessageResponse(PasswordRequestMessage));
        }

        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email, cancellationToken);

        // Só contas locais com password recebem código; contas só Google nunca criam credencial.
        if (user is not null && user.PasswordHash is not null)
        {
            await _delivery.IssueAndSendAsync(user.Id, user.Email, OtpPurpose.PasswordReset, cancellationToken);
        }
        else
        {
            _otp.SimulateHashWork(OtpPurpose.PasswordReset);
        }

        return Accepted(new MessageResponse(PasswordRequestMessage));
    }

    [HttpPost("password/reset")]
    [EnableRateLimiting(AuthRateLimiting.OtpConfirmPolicy)]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ResetPassword(PasswordResetRequest request, CancellationToken cancellationToken)
    {
        var email = Normalize(request.Email);
        var ip = ClientIp();

        var admission = _limiter.TryRegisterVerifyAttempt(email, ip);
        if (!admission.IsAllowed)
        {
            return TooMany(admission.RetryAfter);
        }

        var user = await _db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Email == email && u.PasswordHash != null, cancellationToken);

        var result = user is null
            ? OtpVerificationResult.Invalid
            : await _otp.ResetPasswordAsync(user.Id, request.Code, request.NewPassword, cancellationToken);

        if (result != OtpVerificationResult.Success)
        {
            if (user is null)
            {
                _otp.SimulateHashWork(OtpPurpose.PasswordReset);
            }

            return BadRequest(new ErrorResponse(InvalidCodeMessage));
        }

        _limiter.ResetVerify(email);

        // O OtpService já fez commit de TokensValidAfterUtc: publicar agora fecha as ligações
        // SignalR abertas e os JWT anteriores passam a ser recusados em REST e no hub.
        _revocations.NotifyRevoked(user!.Id);

        return Ok(new MessageResponse("Palavra-passe redefinida. Entra com a nova palavra-passe."));
    }

    private ObjectResult TooMany(TimeSpan retryAfter)
    {
        Response.Headers.RetryAfter =
            ((long)Math.Ceiling(Math.Max(retryAfter.TotalSeconds, 1))).ToString(NumberFormatInfo.InvariantInfo);
        return StatusCode(StatusCodes.Status429TooManyRequests,
            new ErrorResponse("Demasiados pedidos. Tenta novamente daqui a pouco."));
    }

    private string? ClientIp() => HttpContext.Connection.RemoteIpAddress?.ToString();

    private static string Normalize(string email) => email.Trim().ToLowerInvariant();
}
