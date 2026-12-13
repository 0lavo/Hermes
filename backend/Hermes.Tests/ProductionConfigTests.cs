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
