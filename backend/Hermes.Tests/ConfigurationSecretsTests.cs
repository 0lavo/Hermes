using Microsoft.Extensions.Configuration;

namespace Hermes.Tests;

// Guarda contra segredos versionados: a chave JWT e a password do SQL Server
// vivem nos user secrets (ou em variáveis de ambiente), nunca nos appsettings.
// Cada ficheiro é validado isoladamente: numa configuração combinada, o valor de
// um ficheiro sobrepõe-se ao do outro e pode esconder um segredo.
public class ConfigurationSecretsTests
{
    private static IConfiguration LoadSettings(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, fileName);
        Assert.True(File.Exists(path), $"{fileName} não foi copiado para a pasta de saída dos testes.");

        return new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile(fileName)
            .Build();
    }

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Development.json")]
    public void JwtKey_NaoEstaNosAppsettings(string fileName)
    {
        var settings = LoadSettings(fileName);

        Assert.True(
            string.IsNullOrWhiteSpace(settings["Jwt:Key"]),
            $"{fileName} não pode conter Jwt:Key. Definir com `dotnet user-secrets set \"Jwt:Key\" <chave>`.");
    }

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Development.json")]
    public void ConnectionString_NaoTemPassword(string fileName)
    {
        var connection = LoadSettings(fileName).GetConnectionString("Default") ?? string.Empty;

        Assert.DoesNotContain("Password=", connection, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Pwd=", connection, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Development.json")]
    public void SegredosDeOtpEEmail_NaoEstaoNosAppsettings(string fileName)
    {
        var settings = LoadSettings(fileName);

        Assert.True(
            string.IsNullOrWhiteSpace(settings["Otp:HmacKey"]),
            $"{fileName} não pode conter Otp:HmacKey. Definir com `dotnet user-secrets set \"Otp:HmacKey\" ...` ou Otp__HmacKey.");
        Assert.True(
            string.IsNullOrWhiteSpace(settings["Email:Resend:ApiKey"]),
            $"{fileName} não pode conter Email:Resend:ApiKey. Definir com Email__Resend__ApiKey.");
    }
}
