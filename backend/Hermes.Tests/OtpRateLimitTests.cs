using System.Net;
using System.Net.Http.Json;
using Hermes.Api.Auth;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.Tests;

// Limites de emissão/reenvio e tentativas cumulativas de OTP por conta/e-mail e por IP (issue #80).
public class OtpRateLimitTests
{
    private const string Password = HermesApiFactory.DefaultPassword;

    private sealed class SchoolFactory : HermesApiFactory
    {
        protected override void ConfigureRateLimits(RateLimitOptions limits) { }
    }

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
    public async Task TurmaDe60NoMesmoIp_PodePedirReenviarEConfirmar()
    {
        await using var factory = new SchoolFactory();
        var emails = factory.SeedPasswordUsers(60);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
            foreach (var user in await db.Users.ToListAsync())
            {
                user.EmailConfirmedAt = null;
            }

            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClientFromIp("203.0.113.60");
        const OtpPurpose purpose = OtpPurpose.EmailConfirmation;
        var firstRequests = await Task.WhenAll(emails.Select(email => RequestEmailCodeAsync(client, email)));
        Assert.All(firstRequests, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));
        await Task.WhenAll(emails.Select(email => factory.Email.WaitForSendAsync(email, purpose)));

        factory.Time.Advance(TimeSpan.FromSeconds(61));
        var retries = await Task.WhenAll(emails.Select(email => RequestEmailCodeAsync(client, email)));
        Assert.All(retries, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));
        var deliveries = await Task.WhenAll(emails.Select(email => factory.Email.WaitForSendAsync(email, purpose, 2)));

        var confirmations = await Task.WhenAll(deliveries.Select(async delivery =>
        {
            var wrong = delivery.Code == "000000" ? "111111" : "000000";
            for (var attempt = 0; attempt < 2; attempt++)
            {
                using var rejected = await ConfirmEmailAsync(client, delivery.Email, wrong);
                Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            }

            return await ConfirmEmailAsync(client, delivery.Email, delivery.Code);
        }));
        Assert.All(confirmations, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await ConfirmEmailAsync(client, emails[0], "000000")).StatusCode);
    }

    [Fact]
    public void Limpeza_RemoveChavesInativasPelaJanelaDeCadaLimite()
    {
        var time = new TestTimeProvider();
        var limiter = new OtpAbuseLimiter(time, Options.Create(new RateLimitOptions
        {
            OtpIssueAccount = new AuthEndpointRateLimit(5, 120),
            OtpIssueIp = new AuthEndpointRateLimit(120, 600),
            OtpVerifyFailuresAccount = new AuthEndpointRateLimit(10, 300),
            OtpVerifyFailuresIp = new AuthEndpointRateLimit(180, 900)
        }));

        Assert.True(limiter.TryAdmitIssue("inativa@example.test", "203.0.113.1").IsAllowed);
        Assert.True(limiter.TryRegisterVerifyAttempt("inativa@example.test", "203.0.113.1").IsAllowed);
        Assert.Equal(4, limiter.TrackedKeyCount);

        time.Advance(TimeSpan.FromSeconds(301));
        Assert.True(limiter.TryAdmitIssue("ativa@example.test", "203.0.113.2").IsAllowed);
        Assert.Equal(4, limiter.TrackedKeyCount); // Duas chaves de conta antigas foram removidas.

        time.Advance(TimeSpan.FromSeconds(600));
        Assert.True(limiter.TryRegisterVerifyAttempt("nova@example.test", "203.0.113.3").IsAllowed);
        Assert.Equal(2, limiter.TrackedKeyCount);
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

        // O código inicial do registo já contou para o cooldown e para a janela.
        Assert.Equal(HttpStatusCode.Accepted, (await RequestEmailCodeAsync(client, email)).StatusCode);

        factory.Time.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.Accepted, (await RequestEmailCodeAsync(client, email)).StatusCode);
        await factory.Email.WaitForSendAsync(email, purpose, sentAfterRegister + 1);

        factory.Time.Advance(TimeSpan.FromSeconds(61));
        var limited = await RequestEmailCodeAsync(client, email);
        Assert.Equal(HttpStatusCode.Accepted, limited.StatusCode);
        Assert.Equal(
            "Se o e-mail existir, receberás um código para confirmares a tua conta.",
            (await limited.Content.ReadFromJsonAsync<MessageResponse>())!.Message);

        // A entrega desta conta também confirma que a fila já processou os pedidos anteriores.
        var colleague = $"{Guid.NewGuid():N}@hermes.pt";
        await RegisterAsync(factory, client, colleague);
        factory.Time.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.Accepted, (await RequestEmailCodeAsync(client, colleague)).StatusCode);
        await factory.Email.WaitForSendAsync(colleague, purpose, 2);
        Assert.Equal(sentAfterRegister + 1, factory.Email.CountFor(email, purpose));

        factory.Time.Advance(TimeSpan.FromSeconds(900));
        Assert.Equal(HttpStatusCode.Accepted, (await RequestEmailCodeAsync(client, email)).StatusCode);
        await factory.Email.WaitForSendAsync(email, purpose, sentAfterRegister + 2);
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
        await factory.Email.WaitForSendAsync(email, purpose);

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
        var freshCode = (await factory.Email.WaitForSendAsync(email, Hermes.Api.Entities.OtpPurpose.EmailConfirmation, 2)).Code;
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
