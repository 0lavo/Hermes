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
//   já confirmado ou conta só Google; a pesquisa e o envio decorrem fora do pedido HTTP.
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
    private readonly OtpRequestQueue _requests;
    private readonly OtpAbuseLimiter _limiter;

    public AccountController(
        HermesDbContext db,
        IOtpService otp,
        OtpRequestQueue requests,
        OtpAbuseLimiter limiter)
    {
        _db = db;
        _otp = otp;
        _requests = requests;
        _limiter = limiter;
    }

    [HttpPost("email/request")]
    [EnableRateLimiting(AuthRateLimiting.OtpRequestPolicy)]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status429TooManyRequests)]
    public IActionResult RequestEmailConfirmation(EmailRequest request) =>
        RequestCode(Normalize(request.Email), OtpPurpose.EmailConfirmation, EmailRequestMessage);

    [HttpPost("email/confirm")]
    [EnableRateLimiting(AuthRateLimiting.OtpConfirmPolicy)]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest, "application/json")]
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
            return BadRequest(new ErrorResponse(InvalidCodeMessage));
        }

        return Ok(new MessageResponse("E-mail confirmado. Já podes entrar."));
    }

    [HttpPost("password/request")]
    [EnableRateLimiting(AuthRateLimiting.OtpRequestPolicy)]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status429TooManyRequests)]
    public IActionResult RequestPasswordReset(PasswordRequest request) =>
        RequestCode(Normalize(request.Email), OtpPurpose.PasswordReset, PasswordRequestMessage);

    [HttpPost("password/reset")]
    [EnableRateLimiting(AuthRateLimiting.OtpConfirmPolicy)]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest, "application/json")]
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
            return BadRequest(new ErrorResponse(InvalidCodeMessage));
        }


        return Ok(new MessageResponse("Palavra-passe redefinida. Entra com a nova palavra-passe."));
    }

    private IActionResult RequestCode(string email, OtpPurpose purpose, string message)
    {
        var admission = _limiter.TryAdmitIssue(email, ClientIp(), () => _requests.TryEnqueue(email, purpose));
        if (admission.Kind is OtpLimitKind.IpLimited or OtpLimitKind.QueueFull)
        {
            return TooMany(admission.RetryAfter);
        }

        return Accepted(new MessageResponse(message));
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
