using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api.Auth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.Tests;

public class RateLimitTests
{
    // Os limites são apertados e cada teste tem a sua fábrica: o TestServer não tem IP de
    // cliente, por isso todos os pedidos caem na mesma partição e partilhariam a janela.
    private sealed class TightLimitsFactory : HermesApiFactory
    {
        protected override void ConfigureRateLimits(RateLimitOptions limits)
        {
            limits.Login = new AuthEndpointRateLimit(2, 60);
            limits.Register = new AuthEndpointRateLimit(2, 300);
            limits.Google = new AuthEndpointRateLimit(2, 60);
        }
    }

    // Sem limites de teste: valida os valores reais que vêm do appsettings.json.
    private sealed class DefaultLimitsFactory : HermesApiFactory
    {
        protected override void ConfigureRateLimits(RateLimitOptions limits)
        {
        }
    }

    // O IP público de uma escola: a turma inteira sai por ele.
    private const string SchoolIp = "203.0.113.10";

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client) =>
        LoginAsync(client, "ninguem@hermes.pt");

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email) =>
        client.PostAsJsonAsync("/api/auth/login", new { email, password = "Hermes2026" });

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/auth/register",
            new { name = "Teste", email = $"{Guid.NewGuid():N}@hermes.pt", password = "Hermes2026" });

    private static Task<HttpResponseMessage> GoogleAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/auth/google", new { idToken = $"token-{Guid.NewGuid():N}" });

    [Fact]
    public async Task TurmaDe60_TodosEntramPorLoginNoMesmoIp()
    {
        using var factory = new DefaultLimitsFactory();
        var emails = factory.SeedPasswordUsers(60);
        var client = factory.CreateClientFromIp(SchoolIp);

        foreach (var email in emails)
        {
            var response = await LoginAsync(client, email);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task TurmaDe60_TodosSeRegistamNoMesmoIp()
    {
        using var factory = new DefaultLimitsFactory();
        var client = factory.CreateClientFromIp(SchoolIp);

        for (var i = 0; i < 60; i++)
        {
            var response = await RegisterAsync(client);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }
    }

    [Fact]
    public async Task TurmaDe60_TodosUsamGoogleNoMesmoIp()
    {
        using var factory = new DefaultLimitsFactory();
        var client = factory.CreateClientFromIp(SchoolIp);

        for (var i = 0; i < 60; i++)
        {
            // Token inválido: a Google simulada recusa, mas o limite de 150 deixa passar a turma toda.
            var response = await GoogleAsync(client);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public void LimitesPorOmissao_SuportamTurmaDe60Alunos()
    {
        using var factory = new DefaultLimitsFactory();
        var limits = factory.Services.GetRequiredService<IOptions<RateLimitOptions>>().Value;

        Assert.True(limits.Login.PermitLimit >= 60, $"auth-login={limits.Login.PermitLimit}");
        Assert.True(limits.Register.PermitLimit >= 60, $"auth-register={limits.Register.PermitLimit}");
        Assert.True(limits.Google.PermitLimit >= 60, $"auth-google={limits.Google.PermitLimit}");

        Assert.Equal(10, limits.LoginFailures.PermitLimit);
        Assert.Equal(300, limits.LoginFailures.WindowSeconds);
    }

    [Fact]
    public async Task Login_ExcedeLimite_Devolve429()
    {
        using var factory = new TightLimitsFactory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client)).StatusCode);

        var response = await LoginAsync(client);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.Contains("Retry-After"), "A resposta 429 deve trazer Retry-After.");
    }

    [Fact]
    public async Task Registo_ExcedeLimite_Devolve429()
    {
        using var factory = new TightLimitsFactory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Created, (await RegisterAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await RegisterAsync(client)).StatusCode);

        var response = await RegisterAsync(client);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task Google_ExcedeLimite_Devolve429()
    {
        using var factory = new TightLimitsFactory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await GoogleAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GoogleAsync(client)).StatusCode);

        var response = await GoogleAsync(client);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task Resposta429_TemCorpoDeErroJson()
    {
        using var factory = new TightLimitsFactory();
        var client = factory.CreateClient();

        await LoginAsync(client);
        await LoginAsync(client);
        var response = await LoginAsync(client);

        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var message = body.RootElement.GetProperty("message").GetString();
        Assert.False(string.IsNullOrWhiteSpace(message));
    }

    [Fact]
    public async Task LimiteDoLogin_NaoBloqueiaRegisto()
    {
        using var factory = new TightLimitsFactory();
        var client = factory.CreateClient();

        await LoginAsync(client);
        await LoginAsync(client);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(client)).StatusCode);

        var response = await RegisterAsync(client);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Me_NaoEAfetadoPeloLimiteDeLogin()
    {
        using var factory = new TightLimitsFactory();
        var client = factory.CreateClient();

        await LoginAsync(client);
        await LoginAsync(client);
        await LoginAsync(client);

        var response = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
