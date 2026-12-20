namespace Hermes.Api.Auth;

// Lida da secção "Email" do appsettings. Sem segredos no repositório:
// Email__Provider, Email__From e Email__Resend__ApiKey vêm de variáveis de ambiente/user secrets.
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    // "Console" (só em Development/demo local, ativação explícita) ou "Resend".
    public string Provider { get; set; } = string.Empty;
    public string From { get; set; } = string.Empty;
    public ResendOptions Resend { get; set; } = new();
}

public sealed class ResendOptions
{
    public string ApiKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://api.resend.com";
    public int TimeoutSeconds { get; set; } = 10;
}
