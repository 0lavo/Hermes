using System.Net;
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
    private readonly string _dbName = $"hermes-tests-{Guid.NewGuid()}";

    // A Google simulada: só aceita os tokens registados com Google.Add(...).
    public FakeGoogleTokenValidator Google { get; } = new();

    // Relógio controlável: os testes de bloqueio avançam a janela sem esperar.
    public TestTimeProvider Time { get; } = new();

    static HermesApiFactory()
    {
        // Definida antes de a API arrancar: o Program.cs lê a chave logo no arranque.
        Environment.SetEnvironmentVariable("Jwt__Key", "chave-de-testes-hermes-com-mais-de-32-caracteres");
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
        limits.Join = new AuthEndpointRateLimit(1000, 60);
        limits.CreateQuestion = new AuthEndpointRateLimit(1000, 60);
        limits.Vote = new AuthEndpointRateLimit(1000, 60);
        limits.HubJoinRoom = new AuthEndpointRateLimit(1000, 60);
    }

    // Cria utilizadores com password diretamente na base de dados: os testes de turma não
    // pagam o custo de 60 hashes BCrypt, que é o que o registo faria.
    public IReadOnlyList<string> SeedPasswordUsers(int count, string password = "Hermes2026")
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        var hash = BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4);

        var users = Enumerable.Range(0, count)
            .Select(i => new User { Name = $"Aluno {i}", Email = $"aluno{i}@hermes.pt", PasswordHash = hash })
            .ToList();

        db.Users.AddRange(users);
        db.SaveChanges();

        return users.Select(u => u.Email).ToList();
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
