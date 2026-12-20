using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Hermes.Tests;

// Configuração de produção (T06): a API recusa arrancar sem as origens do frontend,
// e só a origem configurada recebe os cabeçalhos CORS.
public class ProductionConfigTests : IClassFixture<HermesApiFactory>
{
    private readonly HermesApiFactory _factory;

    public ProductionConfigTests(HermesApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public void Producao_SemOrigensCors_NaoArranca()
    {
        using var production = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Default", "Server=localhost;Database=hermes-nao-usada");
        });

        var error = Assert.Throws<InvalidOperationException>(() => production.CreateClient());
        Assert.Contains("Cors:AllowedOrigins", error.Message);
    }

    [Fact]
    public void Producao_SemConfiguracaoDeEmail_NaoArranca()
    {
        using var production = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Default", "Server=localhost;Database=hermes-nao-usada");
            builder.UseSetting("Cors:AllowedOrigins:0", "https://hermes.exemplo.pt");
        });

        var error = Assert.Throws<InvalidOperationException>(() => production.CreateClient());
        Assert.Contains("Email:Provider", error.Message);
    }

    [Fact]
    public void Producao_ComConsoleEmail_NaoArranca()
    {
        using var production = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Default", "Server=localhost;Database=hermes-nao-usada");
            builder.UseSetting("Cors:AllowedOrigins:0", "https://hermes.exemplo.pt");
            builder.UseSetting("Email:Provider", "Console");
        });

        var error = Assert.Throws<InvalidOperationException>(() => production.CreateClient());
        Assert.Contains("Resend", error.Message);
    }

    [Fact]
    public void Producao_ResendSemCredenciais_NaoArranca()
    {
        using var production = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Default", "Server=localhost;Database=hermes-nao-usada");
            builder.UseSetting("Cors:AllowedOrigins:0", "https://hermes.exemplo.pt");
            builder.UseSetting("Email:Provider", "Resend");
            builder.UseSetting("Email:From", "Hermes <no-reply@hermes.pt>");
        });

        var error = Assert.Throws<InvalidOperationException>(() => production.CreateClient());
        Assert.Contains("Email:Resend:ApiKey", error.Message);
    }

    [Fact]
    public void Producao_ResendSemRemetente_NaoArranca()
    {
        using var production = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Default", "Server=localhost;Database=hermes-nao-usada");
            builder.UseSetting("Cors:AllowedOrigins:0", "https://hermes.exemplo.pt");
            builder.UseSetting("Email:Provider", "Resend");
            builder.UseSetting("Email:Resend:ApiKey", "re_chave-teste");
        });

        var error = Assert.Throws<InvalidOperationException>(() => production.CreateClient());
        Assert.Contains("Email:From", error.Message);
    }

    [Theory]
    [InlineData("https://hermes.exemplo.pt", true)]
    [InlineData("https://outro-site.pt", false)]
    public async Task Preflight_SoAOrigemConfiguradaRecebeCabecalhosCors(string origin, bool allowed)
    {
        var client = _factory
            .WithWebHostBuilder(builder => builder.UseSetting("Cors:AllowedOrigins:0", "https://hermes.exemplo.pt"))
            .CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/sessions");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");

        var response = await client.SendAsync(request);

        Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
