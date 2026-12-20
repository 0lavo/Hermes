using System.Net;
using System.Net.Http.Json;
using Hermes.Api.Auth;
using Xunit;

namespace Hermes.Tests;

// Limites de emissão/reenvio e tentativas cumulativas de OTP por conta/e-mail e por IP (issue #80).
public class OtpRateLimitTests
{
    private const string Password = HermesApiFactory.DefaultPassword;

    private sealed class LimitingFactory : HermesApiFactory
    {
        private readonly Action<RateLimitOptions> _configure;

        public LimitingFactory(Action<RateLimitOptions> configure)
        {
            _configure = configure;
        }

        protected override void ConfigureRateLimits(RateLimitOptions limits)
        {
            base.ConfigureRateLimits(limits);
            _configure(limits);
        }
    }

    private static Task<HttpResponseMessage> RequestEmailCodeAsync(HttpClient client, string email) =>
        client.PostAsJsonAsync("/api/auth/email/request", new { email });

    private static Task<HttpResponseMessage> RequestResetAsync(HttpClient client, string email) =>
        client.PostAsJsonAsync("/api/auth/password/request", new { email });

    private static Task<HttpResponseMessage> ConfirmEmailAsync(HttpClient client, string email, string code) =>
        client.PostAsJsonAsync("/api/auth/email/confirm", new { email, code });

    private static async Task<string> RegisterAsync(HermesApiFactory factory, HttpClient client, string email)
    {
        var register = await client.PostAsJsonAsync("/api/auth/register",
            new { name = "Teste", email, password = Password });
        register.EnsureSuccessStatusCode();
        return factory.Email.LastCode(email, Hermes.Api.Entities.OtpPurpose.EmailConfirmation)!;
    }

    [Fact]
    public async Task LimitePorIp_NoPedidoDeCodigo_Devolve429ComRetryAfter()
    {
        using var factory = new LimitingFactory(limits => limits.OtpRequest = new AuthEndpointRateLimit(2, 300));
        var schoolIp = "203.0.113.40";
        var client = factory.CreateClientFromIp(schoolIp);

        Assert.Equal(HttpStatusCode.Accepted,
            (await RequestEmailCodeAsync(client, $"{Guid.NewGuid():N}@hermes.pt")).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted,
            (await RequestEmailCodeAsync(client, $"{Guid.NewGuid():N}@hermes.pt")).StatusCode);

        var blocked = await RequestEmailCodeAsync(client, $"{Guid.NewGuid():N}@hermes.pt");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.True(blocked.Headers.Contains("Retry-After"));
        Assert.Contains("Demasiados pedidos", await blocked.Content.ReadAsStringAsync());

        var otherIp = factory.CreateClientFromIp("198.51.100.40");
        Assert.Equal(HttpStatusCode.Accepted,
            (await RequestEmailCodeAsync(otherIp, $"{Guid.NewGuid():N}@hermes.pt")).StatusCode);
    }

    [Fact]
    public async Task PorConta_CooldownEReenvioLimitado_NaoUltrapassaOsPedidosPermitidos()
    {
        using var factory = new LimitingFactory(limits =>
        {
            limits.OtpIssueAccount = new AuthEndpointRateLimit(2, 900);
            limits.OtpIssueIp = new AuthEndpointRateLimit(100, 900);
            limits.OtpResendSeconds = 60;
        });
        var client = factory.CreateClientFromIp("203.0.113.41");
        var email = $"{Guid.NewGuid():N}@hermes.pt";
        await RegisterAsync(factory, client, email);
        const Hermes.Api.Entities.OtpPurpose purpose = Hermes.Api.Entities.OtpPurpose.EmailConfirmation;
        var sentAfterRegister = factory.Email.CountFor(email, purpose);

        // Primeiro pedido: admitido (1.º dos 2 permitidos na janela) e envia código novo.
        Assert.Equal(HttpStatusCode.Accepted, (await RequestEmailCodeAsync(client, email)).StatusCode);
        Assert.Equal(sentAfterRegister + 1, factory.Email.CountFor(email, purpose));

        // Pedido imediato dentro do cooldown: 202 genérico mas sem emissão/envio novo.
        Assert.Equal(HttpStatusCode.Accepted, (await RequestEmailCodeAsync(client, email)).StatusCode);
        Assert.Equal(sentAfterRegister + 1, factory.Email.CountFor(email, purpose));

        // Passado o cooldown: segundo código permitido (limite da janela = 2).
        factory.Time.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.Accepted, (await RequestEmailCodeAsync(client, email)).StatusCode);
        Assert.Equal(sentAfterRegister + 2, factory.Email.CountFor(email, purpose));

        // Terceiro pedido na mesma janela de 900 s: conta limitada → 202 genérico, sem enviar.
        factory.Time.Advance(TimeSpan.FromSeconds(61));
        var limited = await RequestEmailCodeAsync(client, email);
        Assert.Equal(HttpStatusCode.Accepted, limited.StatusCode);
        Assert.Equal(
            "Se o e-mail existir, receberás um código para confirmares a tua conta.",
            (await limited.Content.ReadFromJsonAsync<MessageResponse>())!.Message);
        Assert.Equal(sentAfterRegister + 2, factory.Email.CountFor(email, purpose));

        // Outra conta no mesmo IP não é afetada pelo limite da primeira.
        var colleague = $"{Guid.NewGuid():N}@hermes.pt";
        await RegisterAsync(factory, client, colleague);
        var colleagueBefore = factory.Email.CountFor(colleague, purpose);
        Assert.Equal(HttpStatusCode.Accepted, (await RequestEmailCodeAsync(client, colleague)).StatusCode);
        Assert.Equal(colleagueBefore + 1, factory.Email.CountFor(colleague, purpose));

        // Passada a janela, a conta volta a poder pedir código.
        factory.Time.Advance(TimeSpan.FromSeconds(900));
        Assert.Equal(HttpStatusCode.Accepted, (await RequestEmailCodeAsync(client, email)).StatusCode);
        Assert.Equal(sentAfterRegister + 3, factory.Email.CountFor(email, purpose));
    }

    [Fact]
    public async Task PorConta_PedidoDeResetTambemLimitado_SemEnumerarConta()
    {
        using var factory = new LimitingFactory(limits =>
        {
            limits.OtpIssueAccount = new AuthEndpointRateLimit(1, 900);
            limits.OtpResendSeconds = 0;
        });
        var (_, _, email, _) = await factory.CreateConfirmedUserAsync();
        var client = factory.CreateClientFromIp("203.0.113.42");
        const Hermes.Api.Entities.OtpPurpose purpose = Hermes.Api.Entities.OtpPurpose.PasswordReset;

        Assert.Equal(HttpStatusCode.Accepted, (await RequestResetAsync(client, email)).StatusCode);
        Assert.Equal(1, factory.Email.CountFor(email, purpose));

        var limited = await RequestResetAsync(client, email);
        Assert.Equal(HttpStatusCode.Accepted, limited.StatusCode);
        Assert.Equal(
            "Se o e-mail existir, receberás um código para redefinires a palavra-passe.",
            (await limited.Content.ReadFromJsonAsync<MessageResponse>())!.Message);
        Assert.Equal(1, factory.Email.CountFor(email, purpose));

        // E-mail inexistente recebe exatamente a mesma resposta 202.
        var missing = await RequestResetAsync(client, $"{Guid.NewGuid():N}@hermes.pt");
        Assert.Equal(HttpStatusCode.Accepted, missing.StatusCode);
        Assert.Equal(
            await limited.Content.ReadAsStringAsync(),
            await missing.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TentativasCumulativasEsgotadas_Devolvem429EDepoisDaJanelaPermitemConfirmar()
    {
        using var factory = new LimitingFactory(limits =>
        {
            limits.OtpVerifyFailuresAccount = new AuthEndpointRateLimit(3, 60);
            limits.OtpResendSeconds = 0;
        });
        var client = factory.CreateClientFromIp("203.0.113.43");
        var email = $"{Guid.NewGuid():N}@hermes.pt";
        var code = await RegisterAsync(factory, client, email);
        var wrong = code == "000000" ? "111111" : "000000";

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmEmailAsync(client, email, wrong)).StatusCode);
        }

        // Pedir um código novo não repõe o limite cumulativo: a tentativa seguinte é 429,
        // mesmo com o código correto.
        Assert.Equal(HttpStatusCode.Accepted, (await RequestEmailCodeAsync(client, email)).StatusCode);
        var freshCode = factory.Email.LastCode(email, Hermes.Api.Entities.OtpPurpose.EmailConfirmation)!;
        var blocked = await ConfirmEmailAsync(client, email, freshCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.True(blocked.Headers.Contains("Retry-After"));
        Assert.InRange(blocked.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);

        // Passada a janela, o código novo (ainda dentro dos 10 min) confirma a conta.
        factory.Time.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.OK, (await ConfirmEmailAsync(client, email, freshCode)).StatusCode);
    }

    [Fact]
    public async Task TentativasCumulativasPorIp_BloqueiamOutrasContasNoMesmoIp()
    {
        using var factory = new LimitingFactory(limits =>
        {
            limits.OtpVerifyFailuresIp = new AuthEndpointRateLimit(2, 60);
            limits.OtpVerifyFailuresAccount = new AuthEndpointRateLimit(100, 60);
        });
        var client = factory.CreateClientFromIp("203.0.113.44");
        var first = await factory.CreateConfirmedUserAsync();
        var second = await factory.CreateConfirmedUserAsync();
        var third = await factory.CreateConfirmedUserAsync();

        Assert.Equal(HttpStatusCode.BadRequest,
            (await ConfirmEmailAsync(client, first.Email, "000000")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await ConfirmEmailAsync(client, second.Email, "000000")).StatusCode);

        var blocked = await ConfirmEmailAsync(client, third.Email, "000000");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);

        var otherIp = factory.CreateClientFromIp("198.51.100.44");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await ConfirmEmailAsync(otherIp, third.Email, "000000")).StatusCode);
    }
}
