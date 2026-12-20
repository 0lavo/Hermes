using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Hermes.Api.Auth;

// Rate limiting dos endpoints de autenticação (issue #28).
// Usa o middleware nativo do ASP.NET Core: não há dependências novas.
public static class AuthRateLimiting
{
    public const string LoginPolicy = "auth-login";
    public const string RegisterPolicy = "auth-register";
    public const string GooglePolicy = "auth-google";
    public const string OtpRequestPolicy = "auth-otp-request";
    public const string OtpConfirmPolicy = "auth-otp-confirm";
    public const string JoinPolicy = "room-join";
    public const string QuestionPolicy = "question-create";
    public const string VotePolicy = "vote";

    public static IServiceCollection AddAuthRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RateLimitOptions>(configuration.GetSection(RateLimitOptions.SectionName));

        // O relógio é injetado para os testes conseguirem avançar a janela do bloqueio.
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<FailedLoginTracker>();
        services.AddSingleton<OtpAbuseLimiter>();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.OnRejected = async (context, cancellationToken) =>
            {
                var response = context.HttpContext.Response;
                response.StatusCode = StatusCodes.Status429TooManyRequests;

                // A janela fixa sabe quando o limite volta a abrir: diz ao cliente quando tentar de novo.
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    response.Headers.RetryAfter =
                        ((long)Math.Ceiling(retryAfter.TotalSeconds)).ToString(NumberFormatInfo.InvariantInfo);
                }

                await response.WriteAsJsonAsync(
                    new ErrorResponse("Demasiados pedidos. Tenta novamente daqui a pouco."), cancellationToken);
            };

            options.AddPolicy(LoginPolicy, context => Partition(context, LoginPolicy, ClientIp(context), limits => limits.Login));
            options.AddPolicy(RegisterPolicy, context => Partition(context, RegisterPolicy, ClientIp(context), limits => limits.Register));
            options.AddPolicy(GooglePolicy, context => Partition(context, GooglePolicy, ClientIp(context), limits => limits.Google));
            options.AddPolicy(OtpRequestPolicy, context => Partition(context, OtpRequestPolicy, ClientIp(context), limits => limits.OtpRequest));
            options.AddPolicy(OtpConfirmPolicy, context => Partition(context, OtpConfirmPolicy, ClientIp(context), limits => limits.OtpConfirm));
            options.AddPolicy(JoinPolicy, context => Partition(context, JoinPolicy, UserOrIp(context), limits => limits.Join));
            options.AddPolicy(QuestionPolicy, context => Partition(context, QuestionPolicy, UserOrIp(context), limits => limits.CreateQuestion));
            // Votar e retirar o voto partilham o mesmo limite.
            options.AddPolicy(VotePolicy, context => Partition(context, VotePolicy, UserOrIp(context), limits => limits.Vote));
        });

        return services;
    }

    // Uma partição por cliente e por política: esgotar o login não gasta o limite do registo.
    private static RateLimitPartition<string> Partition(
        HttpContext context, string policy, string client, Func<RateLimitOptions, AuthEndpointRateLimit> select)
    {
        var limit = select(context.RequestServices.GetRequiredService<IOptions<RateLimitOptions>>().Value);

        return RateLimitPartition.GetFixedWindowLimiter($"{policy}:{client}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit.PermitLimit,
            Window = TimeSpan.FromSeconds(limit.WindowSeconds),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    }

    private static string ClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "desconhecido";

    // Salas, dúvidas e votos: por utilizador, porque a turma inteira sai pelo mesmo IP da escola (T04).
    // O UseRateLimiter corre depois do UseAuthorization, por isso há sempre utilizador; o IP é só a alternativa.
    private static string UserOrIp(HttpContext context) =>
        context.User.GetUserId() is int id ? $"user:{id}" : ClientIp(context);
}

// Secção "RateLimiting" do appsettings.json; os valores abaixo são o que vale quando falta a configuração.
public sealed class RateLimitOptions
{
    public const string SectionName = "RateLimiting";

    // Limites por IP pensados para uma turma inteira atrás do mesmo IP público da escola.
    public AuthEndpointRateLimit Login { get; set; } = new(120, 60);
    public AuthEndpointRateLimit Register { get; set; } = new(120, 300);
    public AuthEndpointRateLimit Google { get; set; } = new(150, 60);

    // Falhas de uma conta a partir do mesmo IP antes do bloqueio temporário (FailedLoginTracker).
    public AuthEndpointRateLimit LoginFailures { get; set; } = new(10, 300);

    // Pedidos de OTP por IP (issue #80): limite geral do middleware; os limites por conta/e-mail
    // e tentativas cumulativas vivem no OtpAbuseLimiter.
    public AuthEndpointRateLimit OtpRequest { get; set; } = new(120, 300);
    public AuthEndpointRateLimit OtpConfirm { get; set; } = new(180, 300);
    public AuthEndpointRateLimit OtpIssueAccount { get; set; } = new(5, 900);
    public AuthEndpointRateLimit OtpIssueIp { get; set; } = new(120, 900);
    public AuthEndpointRateLimit OtpVerifyFailuresAccount { get; set; } = new(10, 900);
    public AuthEndpointRateLimit OtpVerifyFailuresIp { get; set; } = new(180, 900);

    // Segundos mínimos entre códigos para a mesma conta/e-mail (0 desliga).
    public int OtpResendSeconds { get; set; } = 60;

    // Por utilizador e por minuto (T04). Os códigos de 6 dígitos são fáceis de enumerar: o join é o mais apertado.
    public AuthEndpointRateLimit Join { get; set; } = new(10, 60);
    public AuthEndpointRateLimit CreateQuestion { get; set; } = new(5, 60);
    public AuthEndpointRateLimit Vote { get; set; } = new(60, 60);
    public AuthEndpointRateLimit HubJoinRoom { get; set; } = new(30, 60);
}

public sealed class AuthEndpointRateLimit
{
    public AuthEndpointRateLimit()
    {
    }

    public AuthEndpointRateLimit(int permitLimit, int windowSeconds)
    {
        PermitLimit = permitLimit;
        WindowSeconds = windowSeconds;
    }

    public int PermitLimit { get; set; } = 5;
    public int WindowSeconds { get; set; } = 60;
}
