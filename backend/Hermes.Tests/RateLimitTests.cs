using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api.Auth;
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

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/auth/login", new { email = "ninguem@hermes.pt", password = "Hermes2026" });

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/auth/register",
            new { name = "Teste", email = $"{Guid.NewGuid():N}@hermes.pt", password = "Hermes2026" });

    private static Task<HttpResponseMessage> GoogleAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/auth/google", new { idToken = $"token-{Guid.NewGuid():N}" });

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
