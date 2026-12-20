using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api.Auth;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.Tests;

// Fluxos HTTP de confirmação de e-mail (issue #80), em InMemory.
public class EmailConfirmationTests : IClassFixture<HermesApiFactory>
{
    private readonly HermesApiFactory _factory;

    public EmailConfirmationTests(HermesApiFactory factory)
    {
        _factory = factory;
    }

    private const string Password = HermesApiFactory.DefaultPassword;

    private static string NewEmail() => $"{Guid.NewGuid():N}@hermes.pt";

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client, string email) =>
        client.PostAsJsonAsync("/api/auth/register", new { name = "Teste", email, password = Password });

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password = Password) =>
        client.PostAsJsonAsync("/api/auth/login", new { email, password });

    private static Task<HttpResponseMessage> RequestEmailCodeAsync(HttpClient client, string email) =>
        client.PostAsJsonAsync("/api/auth/email/request", new { email });

    private static Task<HttpResponseMessage> ConfirmEmailAsync(HttpClient client, string email, string code) =>
        client.PostAsJsonAsync("/api/auth/email/confirm", new { email, code });

    private static Task<HttpResponseMessage> RequestResetAsync(HttpClient client, string email) =>
        client.PostAsJsonAsync("/api/auth/password/request", new { email });

    private static Task<HttpResponseMessage> ResetPasswordAsync(HttpClient client, string email, string code, string newPassword) =>
        client.PostAsJsonAsync("/api/auth/password/reset", new { email, code, newPassword });

    [Fact]
    public async Task Registo_ConfirmarComCodigoEPermiteLogin()
    {
        var client = _factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);
        var code = _factory.Email.LastCode(email, OtpPurpose.EmailConfirmation)!;

        Assert.Equal(HttpStatusCode.Forbidden, (await LoginAsync(client, email)).StatusCode);

        var confirm = await ConfirmEmailAsync(client, email, code);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        var login = await LoginAsync(client, email);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var auth = await login.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.False(string.IsNullOrWhiteSpace(auth!.Token));

        // Código já consumido: segundo uso falha com a mensagem genérica.
        var reuse = await ConfirmEmailAsync(client, email, code);
        Assert.Equal(HttpStatusCode.BadRequest, reuse.StatusCode);
        Assert.Contains("Código inválido ou expirado.", await reuse.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ReenviarCodigo_InvalidaOCodigoAnterior()
    {
        var client = _factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);
        var first = _factory.Email.LastCode(email, OtpPurpose.EmailConfirmation)!;

        var request = await RequestEmailCodeAsync(client, email);
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        var second = (await _factory.Email.WaitForSendAsync(email, OtpPurpose.EmailConfirmation, 2)).Code;
        Assert.NotEqual(first, second);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await ConfirmEmailAsync(client, email, first)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await ConfirmEmailAsync(client, email, second)).StatusCode);
    }

    [Fact]
    public async Task CodigosDeFinalidadesDiferentes_NaoSeSubstituem()
    {
        var client = _factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);
        var confirmationCode = _factory.Email.LastCode(email, OtpPurpose.EmailConfirmation)!;

        await RequestResetAsync(client, email);
        var resetCode = (await _factory.Email.WaitForSendAsync(email, OtpPurpose.PasswordReset)).Code;

        Assert.Equal(HttpStatusCode.BadRequest,
            (await ConfirmEmailAsync(client, email, resetCode)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await ResetPasswordAsync(client, email, confirmationCode, "NovaPassword2026")).StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await ConfirmEmailAsync(client, email, confirmationCode)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await ResetPasswordAsync(client, email, resetCode, "NovaPassword2026")).StatusCode);
    }

    [Fact]
    public async Task Confirmar_SemSessaoNormal_Funciona()
    {
        var client = _factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);
        var code = _factory.Email.LastCode(email, OtpPurpose.EmailConfirmation)!;

        Assert.Null(client.DefaultRequestHeaders.Authorization);
        var response = await ConfirmEmailAsync(client, email, code);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CincoTentativasErradas_DevolvemSempre400GenericoEBloqueiamCodigo()
    {
        var client = _factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);
        var code = _factory.Email.LastCode(email, OtpPurpose.EmailConfirmation)!;
        var wrong = code == "000000" ? "111111" : "000000";

        var bodies = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            var response = await ConfirmEmailAsync(client, email, wrong);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            bodies.Add(await response.Content.ReadAsStringAsync());
        }

        var sixth = await ConfirmEmailAsync(client, email, code);
        Assert.Equal(HttpStatusCode.BadRequest, sixth.StatusCode);
        bodies.Add(await sixth.Content.ReadAsStringAsync());

        Assert.All(bodies, b => Assert.Contains("Código inválido ou expirado.", b));
        Assert.Single(bodies.Distinct());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        var stored = await db.OneTimeCodes.SingleAsync(c => c.User.Email == email);
        Assert.Equal(5, stored.Attempts);
        Assert.Null(stored.ConsumedAt);
        Assert.Null((await db.Users.SingleAsync(u => u.Email == email)).EmailConfirmedAt);
    }

    [Fact]
    public async Task CodigoExpirado_Apos10Minutos_Devolve400Generico()
    {
        var client = _factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);
        var code = _factory.Email.LastCode(email, OtpPurpose.EmailConfirmation)!;

        _factory.Time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));

        var response = await ConfirmEmailAsync(client, email, code);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Código inválido ou expirado.", await response.Content.ReadAsStringAsync());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        Assert.Null((await db.Users.SingleAsync(u => u.Email == email)).EmailConfirmedAt);
    }

    [Fact]
    public async Task PedidosDeCodigo_RespostaGenericaIgual_AntiEnumeracao()
    {
        var client = _factory.CreateClient();

        var unconfirmedEmail = NewEmail();
        await RegisterAsync(client, unconfirmedEmail);

        var confirmedEmail = NewEmail();
        var (_, _, _, _) = await _factory.CreateConfirmedUserAsync(email: confirmedEmail);

        var googleEmail = $"{Guid.NewGuid():N}@gmail.com";
        var googleSubject = $"sub-{Guid.NewGuid():N}";
        _factory.Google.Add(googleSubject, new GoogleUserInfo(googleSubject, googleEmail, "Google", true));
        (await client.PostAsJsonAsync("/api/auth/google", new { idToken = googleSubject })).EnsureSuccessStatusCode();

        var missingEmail = NewEmail();

        var responses = new[]
        {
            await RequestEmailCodeAsync(client, confirmedEmail),
            await RequestEmailCodeAsync(client, googleEmail),
            await RequestEmailCodeAsync(client, missingEmail),
            await RequestEmailCodeAsync(client, unconfirmedEmail)
        };

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));
        var bodies = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()));
        Assert.Single(bodies.Distinct());

        // Só a conta local por confirmar recebe código; as outras não.
        await _factory.Email.WaitForSendAsync(unconfirmedEmail, OtpPurpose.EmailConfirmation, 2);
        Assert.Null(_factory.Email.LastFor(confirmedEmail, OtpPurpose.EmailConfirmation));
        Assert.Null(_factory.Email.LastFor(googleEmail, OtpPurpose.EmailConfirmation));
        Assert.Null(_factory.Email.LastFor(missingEmail, OtpPurpose.EmailConfirmation));
    }

    [Fact]
    public async Task PedidoDeReset_ContaSoGoogle_NuncaEmiteCodigoNemCriaPassword()
    {
        var client = _factory.CreateClient();
        var googleEmail = $"{Guid.NewGuid():N}@gmail.com";
        var googleSubject = $"sub-{Guid.NewGuid():N}";
        _factory.Google.Add(googleSubject, new GoogleUserInfo(googleSubject, googleEmail, "Google", true));
        (await client.PostAsJsonAsync("/api/auth/google", new { idToken = googleSubject })).EnsureSuccessStatusCode();

        var request = await RequestResetAsync(client, googleEmail);
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        var (_, _, localEmail, _) = await _factory.CreateConfirmedUserAsync();
        (await RequestResetAsync(client, localEmail)).EnsureSuccessStatusCode();
        await _factory.Email.WaitForSendAsync(localEmail, OtpPurpose.PasswordReset);
        Assert.Null(_factory.Email.LastFor(googleEmail, OtpPurpose.PasswordReset));

        var reset = await ResetPasswordAsync(client, googleEmail, "123456", "NovaPassword2026");
        Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);
        Assert.Contains("Código inválido ou expirado.", await reset.Content.ReadAsStringAsync());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == googleEmail);
        Assert.Null(user.PasswordHash);
        Assert.NotNull(user.EmailConfirmedAt);
        Assert.False(await db.OneTimeCodes.AnyAsync(c => c.UserId == user.Id));
    }

    [Fact]
    public async Task ErrosDeConfirmacao_DevolvemSempreOMesmoCorpo()
    {
        var client = _factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);
        var wrong = await ConfirmEmailAsync(client, email, "000000");
        var missing = await ConfirmEmailAsync(client, NewEmail(), "000000");

        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(await wrong.Content.ReadAsStringAsync(), await missing.Content.ReadAsStringAsync());
    }
}
