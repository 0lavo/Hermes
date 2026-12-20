namespace Hermes.Api.Auth;

// Lida da secção "Otp" do appsettings. A chave HMAC nunca vive no repositório:
// em desenvolvimento vem dos user secrets e em produção de Otp__HmacKey.
public sealed class OtpOptions
{
    public const string SectionName = "Otp";

    public string HmacKey { get; set; } = string.Empty;
    public int LifetimeMinutes { get; set; } = 10;
    public int MaxAttempts { get; set; } = 5;
}
