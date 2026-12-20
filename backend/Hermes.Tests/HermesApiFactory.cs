using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Hermes.Api.Auth;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hermes.Tests;

// Arranca a API dentro do teste, com uma base de dados em memória própria.
public class HermesApiFactory : WebApplicationFactory<Program>
{
    public const string OtpHmacKey = "chave-otp-de-testes-hermes-com-mais-de-32-caracteres";
    public const string DefaultPassword = "Hermes2026";

    private readonly string _dbName = $"hermes-tests-{Guid.NewGuid()}";

    // A Google simulada: só aceita os tokens registados com Google.Add(...).
    public FakeGoogleTokenValidator Google { get; } = new();

    // Remetente simulado: guarda os códigos OTP para os testes.
    public FakeEmailSender Email { get; } = new();

    // Relógio controlável: os testes avançam janelas e validade de códigos sem esperar.
    public TestTimeProvider Time { get; } = new();

    static HermesApiFactory()
    {
        // Definidas antes de a API arrancar: o Program.cs lê-as logo no arranque.
        Environment.SetEnvironmentVariable("Jwt__Key", "chave-de-testes-hermes-com-mais-de-32-caracteres");
        Environment.SetEnvironmentVariable("Otp__HmacKey", OtpHmacKey);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureServices(services =>
        {
            ConfigureDatabase(services);

            // Troca a validação real da Google pela simulada.
            services.RemoveAll<IGoogleTokenValidator>();
            services.AddSingleton<IGoogleTokenValidator>(Google);

            // Troca o envio real por um remetente simulado (os testes nunca enviam e-mail).
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Email);

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);

            // O TestServer não tem IP de cliente: o cabeçalho dá a cada cliente um IP próprio,
            // exercitando as mesmas partições que a produção usa (rate limiting e falhas de login).
            services.AddSingleton<IStartupFilter, TestClientIpStartupFilter>();

            services.Configure<RateLimitOptions>(ConfigureRateLimits);
        });
    }

    // A base de dados dos testes é substituível: os testes de integração com SQL Server real
    // derivam desta fábrica e apontam-na para uma base de dados descartável (SqlServerHermesApiFactory).
    protected virtual void ConfigureDatabase(IServiceCollection services)
        => services.AddDbContext<HermesDbContext>(options => options.UseInMemoryDatabase(_dbName));

    // Os testes existentes fazem muitos registos (29 numa só classe): limites largos por omissão.
    // Os testes de rate limiting derivam desta fábrica e apertam os limites.
    protected virtual void ConfigureRateLimits(RateLimitOptions limits)
    {
        limits.Login = new AuthEndpointRateLimit(1000, 60);
        limits.Register = new AuthEndpointRateLimit(1000, 60);
        limits.Google = new AuthEndpointRateLimit(1000, 60);
        limits.LoginFailures = new AuthEndpointRateLimit(1000, 300);
        limits.OtpRequest = new AuthEndpointRateLimit(1000, 60);
        limits.OtpConfirm = new AuthEndpointRateLimit(1000, 60);
        limits.OtpIssueAccount = new AuthEndpointRateLimit(1000, 60);
        limits.OtpIssueIp = new AuthEndpointRateLimit(1000, 60);
        limits.OtpVerifyFailuresAccount = new AuthEndpointRateLimit(1000, 60);
        limits.OtpVerifyFailuresIp = new AuthEndpointRateLimit(1000, 60);
        limits.OtpResendSeconds = 0;
        limits.Join = new AuthEndpointRateLimit(1000, 60);
        limits.CreateQuestion = new AuthEndpointRateLimit(1000, 60);
        limits.Vote = new AuthEndpointRateLimit(1000, 60);
        limits.HubJoinRoom = new AuthEndpointRateLimit(1000, 60);
    }

    // Cria utilizadores com password já confirmados diretamente na base de dados: os testes de
    // turma não pagam o custo de 60 hashes BCrypt, que é o que o registo faria.
    public IReadOnlyList<string> SeedPasswordUsers(int count, string password = DefaultPassword)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        var hash = BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4);

        var users = Enumerable.Range(0, count)
            .Select(i => new User
            {
                Name = $"Aluno {i}",
                Email = $"aluno{i}@hermes.pt",
                PasswordHash = hash,
                EmailConfirmedAt = DateTime.UtcNow
            })
            .ToList();

        db.Users.AddRange(users);
        db.SaveChanges();

        return users.Select(u => u.Email).ToList();
    }

    // Cria uma conta local já confirmada e devolve um cliente autenticado (login normal).
    // Evita repetir o fluxo OTP nos testes que não são sobre confirmação/reset.
    public async Task<(HttpClient Client, string Token, string Email, int UserId)> CreateConfirmedUserAsync(
        string name = "Teste", string password = DefaultPassword, string? email = null)
    {
        var normalized = (email ?? $"{Guid.NewGuid():N}@hermes.pt").Trim().ToLowerInvariant();
        var user = new User
        {
            Name = name,
            Email = normalized,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4),
            EmailConfirmedAt = Time.GetUtcNow().UtcDateTime
        };

        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
            db.Users.Add(user);
            db.SaveChanges();
        }

        var client = CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email = normalized, password });
        login.EnsureSuccessStatusCode();
        var auth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return (client, auth.Token, normalized, user.Id);
    }

    // Devolve um cliente cujos pedidos chegam à API com o IP indicado.
    public HttpClient CreateClientFromIp(string ip)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Client-Ip", ip);
        return client;
    }
}

// Relógio que os testes fazem avançar; em produção é sempre o TimeProvider.System.
public sealed class TestTimeProvider : TimeProvider
{
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan delta) => _now += delta;
}

// Só existe no arranque da API dentro dos testes: lê o IP do cabeçalho para a ligação HTTP.
internal sealed class TestClientIpStartupFilter : IStartupFilter
{
    private const string HeaderName = "X-Test-Client-Ip";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            if (context.Request.Headers.TryGetValue(HeaderName, out var value) &&
                IPAddress.TryParse(value.ToString(), out var ip))
            {
                context.Connection.RemoteIpAddress = ip;
            }

            return nextMiddleware();
        });

        next(app);
    };
}
