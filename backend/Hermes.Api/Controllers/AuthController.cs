using System.Globalization;
using Hermes.Api.Auth;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Hermes.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly HermesDbContext _db;
    private readonly IJwtTokenService _tokens;
    private readonly IGoogleTokenValidator _google;
    private readonly FailedLoginTracker _failedLogins;
    private readonly IOtpDelivery _delivery;
    private readonly TimeProvider _time;
    private readonly OtpAbuseLimiter _otpLimiter;

    public AuthController(
        HermesDbContext db,
        IJwtTokenService tokens,
        IGoogleTokenValidator google,
        FailedLoginTracker failedLogins,
        IOtpDelivery delivery,
        TimeProvider time,
        OtpAbuseLimiter otpLimiter)
    {
        _db = db;
        _tokens = tokens;
        _google = google;
        _failedLogins = failedLogins;
        _delivery = delivery;
        _time = time;
        _otpLimiter = otpLimiter;
    }

    [HttpPost("register")]
    [EnableRateLimiting(AuthRateLimiting.RegisterPolicy)]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var email = request.Email.Trim().ToLowerInvariant();

        if (await _db.Users.AnyAsync(u => u.Email == email))
        {
            return Conflict(new ErrorResponse("Este e-mail já está registado."));
        }

        // Conta local nasce por confirmar e sem sessão: só entra depois de confirmar o e-mail.
        var user = new User
        {
            Name = request.Name.Trim(),
            Email = email,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password)
        };

        _db.Users.Add(user);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (Exception ex) when (SqlServerErrors.IsUniqueViolation(ex))
        {
            _db.Entry(user).State = EntityState.Detached;
            return Conflict(new ErrorResponse("Este e-mail já está registado."));
        }

        // Uma falha no envio não desfaz a conta: o utilizador pode pedir/reenviar o código.
        if (_otpLimiter.TryAdmitIssue(email, HttpContext.Connection.RemoteIpAddress?.ToString()).IsAllowed)
        {
            await _delivery.IssueAndSendAsync(
                user.Id, user.Email, OtpPurpose.EmailConfirmation, HttpContext.RequestAborted);
        }

        return StatusCode(StatusCodes.Status201Created,
            new MessageResponse("Conta criada. Confirma o teu e-mail para entrares."));
    }

    [HttpPost("login")]
    [EnableRateLimiting(AuthRateLimiting.LoginPolicy)]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    // 429 também vem do bloqueio por tentativas falhadas nesta conta e IP, não só do limite geral.
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var key = FailedLoginTracker.KeyFor(email, HttpContext.Connection.RemoteIpAddress?.ToString());

        // O bloqueio por conta + IP vem antes de tudo o resto: um pedido já bloqueado responde 429
        // sem ir à base de dados e sem gastar CPU com BCrypt. A tentativa admitida é contabilizada
        // no mesmo lock que a decide, por isso pedidos paralelos não ultrapassam o limite; as
        // bloqueadas não contam nem reiniciam a janela: o bloqueio abre sempre 300 s depois da
        // última falha contabilizada.
        if (_failedLogins.TryRegisterAttempt(key) is { } retryAfter)
        {
            Response.Headers.RetryAfter =
                ((long)Math.Ceiling(retryAfter.TotalSeconds)).ToString(NumberFormatInfo.InvariantInfo);

            return StatusCode(StatusCodes.Status429TooManyRequests,
                new { message = "Demasiadas tentativas falhadas para esta conta. Tenta novamente daqui a pouco." });
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == email);

        // Mesma resposta para e-mail inexistente e password errada (não revelar que e-mails existem).
        // Contas criadas só com Google não têm hash e não entram por password.
        var passwordOk = user?.PasswordHash is not null
            && BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash);

        if (passwordOk)
        {
            // Quem sabe a password é o dono da conta: as falhas anteriores deixam de contar.
            _failedLogins.Reset(key);

            // Contas locais só têm acesso normal depois de confirmar o e-mail.
            if (user!.EmailConfirmedAt is null)
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    new ErrorResponse("Confirma o teu e-mail antes de entrar."));
            }

            return Ok(ToResponse(user));
        }

        // Só as falhas chegam aqui: a tentativa já foi contabilizada na admissão e uma password
        // correta acima apaga-a com Reset. O bloqueio fica limitado a esta conta e a este IP, por
        // isso um colega no IP da escola não tranca a conta de outra pessoa em definitivo.
        return Unauthorized(new { message = "E-mail ou password incorretos." });
    }

    [HttpPost("google")]
    [EnableRateLimiting(AuthRateLimiting.GooglePolicy)]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> GoogleLogin(GoogleLoginRequest request)
    {
        var info = await _google.ValidateAsync(request.IdToken);

        if (info is null)
        {
            return Unauthorized(new { message = "Token do Google inválido ou expirado." });
        }

        if (!info.EmailVerified)
        {
            return Unauthorized(new { message = "O e-mail da conta Google não está verificado." });
        }

        // Conta já associada a este utilizador Google: entra.
        var user = await _db.Users.FirstOrDefaultAsync(u => u.GoogleSubject == info.Subject);
        if (user is not null)
        {
            // Só fica confirmada com o token validado a comprovar EmailVerified (já garantido acima).
            // Cobre contas Google antigas sem EmailConfirmedAt preenchido.
            if (user.EmailConfirmedAt is null)
            {
                user.EmailConfirmedAt = _time.GetUtcNow().UtcDateTime;
                await _db.SaveChangesAsync();
            }

            return Ok(ToResponse(user));
        }

        var email = info.Email.Trim().ToLowerInvariant();

        // Já existe uma conta por password com este e-mail: não se liga automaticamente,
        // porque o registo por password não confirma o e-mail.
        if (!await _db.Users.AnyAsync(u => u.Email == email))
        {
            var name = info.Name.Trim();
            user = new User
            {
                Name = name.Length > 100 ? name[..100] : name,
                Email = email,
                GoogleSubject = info.Subject,
                // Token Google validado com EmailVerified = true: conta já confirmada.
                EmailConfirmedAt = _time.GetUtcNow().UtcDateTime
            };

            _db.Users.Add(user);
            try
            {
                await _db.SaveChangesAsync();
                return StatusCode(StatusCodes.Status201Created, ToResponse(user));
            }
            catch (Exception ex) when (SqlServerErrors.IsUniqueViolation(ex))
            {
                _db.Entry(user).State = EntityState.Detached;
            }
        }

        // Outro pedido pode ter criado a conta desde a primeira pesquisa pelo identificador Google.
        user = await _db.Users.FirstOrDefaultAsync(u => u.GoogleSubject == info.Subject);
        if (user is not null)
        {
            return Ok(ToResponse(user));
        }

        return Conflict(new ErrorResponse("Já existe uma conta com este e-mail. Entra com e-mail e password."));
    }

    // Devolve o utilizador do token (o frontend usa-o para recuperar a sessão).
    [Authorize]
    [HttpGet("me")]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Me()
    {
        var id = User.GetUserId();
        if (id is null)
        {
            return Unauthorized();
        }

        var user = await _db.Users.FindAsync(id.Value);
        if (user is null)
        {
            return Unauthorized();
        }

        return Ok(new UserDto(user.Id, user.Name, user.Email));
    }

    // Com JWT o servidor não guarda sessão: o cliente apaga o token.
    [Authorize]
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public IActionResult Logout() => NoContent();

    private AuthResponse ToResponse(User user) =>
        new(new UserDto(user.Id, user.Name, user.Email), _tokens.CreateToken(user));
}
