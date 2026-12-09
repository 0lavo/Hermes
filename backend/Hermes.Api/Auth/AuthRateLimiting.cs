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

    public static IServiceCollection AddAuthRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RateLimitOptions>(configuration.GetSection(RateLimitOptions.SectionName));

        // O relógio é injetado para os testes conseguirem avançar a janela do bloqueio.
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<FailedLoginTracker>();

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

            options.AddPolicy(LoginPolicy, context => Partition(context, LoginPolicy, limits => limits.Login));
            options.AddPolicy(RegisterPolicy, context => Partition(context, RegisterPolicy, limits => limits.Register));
            options.AddPolicy(GooglePolicy, context => Partition(context, GooglePolicy, limits => limits.Google));
        });

        return services;
    }

    // Uma partição por IP do cliente e por política: esgotar o login não gasta o limite do registo.
    private static RateLimitPartition<string> Partition(
        HttpContext context, string policy, Func<RateLimitOptions, AuthEndpointRateLimit> select)
    {
        var limit = select(context.RequestServices.GetRequiredService<IOptions<RateLimitOptions>>().Value);
        var client = context.Connection.RemoteIpAddress?.ToString() ?? "desconhecido";

        return RateLimitPartition.GetFixedWindowLimiter($"{policy}:{client}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit.PermitLimit,
            Window = TimeSpan.FromSeconds(limit.WindowSeconds),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    }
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
