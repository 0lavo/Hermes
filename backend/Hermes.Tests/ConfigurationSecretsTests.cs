using Microsoft.Extensions.Configuration;

namespace Hermes.Tests;

// Guarda contra segredos versionados: a chave JWT e a password do SQL Server
// vivem nos user secrets (ou em variáveis de ambiente), nunca nos appsettings.
public class ConfigurationSecretsTests
{
    private static IConfiguration LoadSettings()
    {
        foreach (var name in new[] { "appsettings.json", "appsettings.Development.json" })
        {
            var path = Path.Combine(AppContext.BaseDirectory, name);
            Assert.True(File.Exists(path), $"{name} não foi copiado para a pasta de saída dos testes.");
        }

        return new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json")
            .Build();
    }

    [Fact]
    public void JwtKey_NaoEstaNosAppsettings()
    {
        var settings = LoadSettings();

        Assert.True(
            string.IsNullOrWhiteSpace(settings["Jwt:Key"]),
            "Jwt:Key não pode estar no repositório. Definir com `dotnet user-secrets set \"Jwt:Key\" <chave>`.");
    }

    [Fact]
    public void ConnectionString_DeDesenvolvimento_NaoTemPassword()
    {
        var settings = LoadSettings();
        var connection = settings.GetConnectionString("Default") ?? string.Empty;

        Assert.DoesNotContain("Password=", connection, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Pwd=", connection, StringComparison.OrdinalIgnoreCase);
    }
}
