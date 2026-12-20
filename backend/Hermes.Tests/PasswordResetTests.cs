using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api.Auth;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.Tests;

// Recuperação de palavra-passe e revogação de JWT em REST e SignalR (issue #80).
public class PasswordResetTests : IClassFixture<HermesApiFactory>
{
    private const string OldPassword = HermesApiFactory.DefaultPassword;
    private const string NewPassword = "NovaPassword2026";

    private readonly HermesApiFactory _factory;

    public PasswordResetTests(HermesApiFactory factory)
    {
        _factory = factory;
    }

    private static Task<HttpResponseMessage> RequestResetAsync(HttpClient client, string email) =>
        client.PostAsJsonAsync("/api/auth/password/request", new { email });

    private static Task<HttpResponseMessage> ResetAsync(HttpClient client, string email, string code, string password) =>
        client.PostAsJsonAsync("/api/auth/password/reset", new { email, code, newPassword = password });

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/api/auth/login", new { email, password });

    private async Task<string> RequestCodeAsync(string email)
    {
        var client = _factory.CreateClient();
        var count = _factory.Email.CountFor(email, OtpPurpose.PasswordReset);
        var response = await RequestResetAsync(client, email);
        response.EnsureSuccessStatusCode();
        return (await _factory.Email.WaitForSendAsync(email, OtpPurpose.PasswordReset, count + 1)).Code;
    }

    private HubConnection BuildHub(string path) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, path), options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
            })
            .Build();

    private async Task<HubConnection> ConnectHubAsync(string token)
    {
        var hub = BuildHub($"/hubs/rooms?access_token={token}");
        await hub.StartAsync();
        return hub;
    }

    [Fact]
    public async Task PedidoDeReset_RespondeEnquantoORemetenteEstaBloqueado()
    {
        await using var factory = new HermesApiFactory();
        using var client = factory.CreateClient();
        var (_, _, email, _) = await factory.CreateConfirmedUserAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.Email.BeforeSendAsync = cancellationToken =>
        {
            entered.TrySetResult();
            return release.Task.WaitAsync(cancellationToken);
        };

        try
        {
            var existing = RequestResetAsync(client, email);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var accepted = await existing.WaitAsync(TimeSpan.FromSeconds(5));
            using var missing = await RequestResetAsync(client, $"{Guid.NewGuid():N}@hermes.pt")
                .WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            Assert.Equal(accepted.StatusCode, missing.StatusCode);
            Assert.Equal(await accepted.Content.ReadAsStringAsync(), await missing.Content.ReadAsStringAsync());
            Assert.Empty(factory.Email.Sent);
        }
        finally
        {
            release.TrySetResult();
        }

        await factory.Email.WaitForSendAsync(email, OtpPurpose.PasswordReset);
    }

    [Fact]
    public async Task Reset_ValidoMudaPasswordSemLoginAutomaticoENaoConfirmaEmail()
    {
        var client = _factory.CreateClient();
        var email = $"{Guid.NewGuid():N}@hermes.pt";
        (await client.PostAsJsonAsync("/api/auth/register",
            new { name = "Teste", email, password = OldPassword })).EnsureSuccessStatusCode();

        // O email ainda não está confirmado; o reset não pode confirmá-lo implicitamente.
        var code = await RequestCodeAsync(email);
        var reset = await ResetAsync(client, email, code, NewPassword);

        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        using (var json = JsonDocument.Parse(await reset.Content.ReadAsStringAsync()))
        {
            Assert.False(json.RootElement.TryGetProperty("token", out _));
        }

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        Assert.Null(user.EmailConfirmedAt);

        // Login com a nova password continua bloqueado até confirmar o e-mail.
        var login = await LoginAsync(client, email, NewPassword);
        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
    }

    [Fact]
    public async Task Reset_ValidoInvalidaCodigoEPermiteLoginComNovaPassword()
    {
        var (_, _, email, _) = await _factory.CreateConfirmedUserAsync();
        var code = await RequestCodeAsync(email);
        var client = _factory.CreateClient();

        var reset = await ResetAsync(client, email, code, NewPassword);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

        // O código é de utilização única.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await ResetAsync(client, email, code, "OutraPassword2026")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, email, OldPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task Reset_LoginNoMesmoSegundo_RecebeTokenValidoERevogaOAnterior()
    {
        var (oldClient, _, email, _) = await _factory.CreateConfirmedUserAsync();
        var code = await RequestCodeAsync(email);
        var reset = await ResetAsync(_factory.CreateClient(), email, code, NewPassword);
        reset.EnsureSuccessStatusCode();

        // O login novo é no mesmo segundo do reset.
        var login = await LoginAsync(_factory.CreateClient(), email, NewPassword);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var auth = await login.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(auth);

        var newClient = _factory.CreateClient();
        newClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);
        Assert.Equal(HttpStatusCode.OK, (await newClient.GetAsync("/api/auth/me")).StatusCode);

        // O JWT emitido antes do reset continua revogado.
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldClient.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Reset_ComCodigoDeConfirmacaoDeEmail_Falha()
    {
        var client = _factory.CreateClient();
        var email = $"{Guid.NewGuid():N}@hermes.pt";
        (await client.PostAsJsonAsync("/api/auth/register",
            new { name = "Teste", email, password = OldPassword })).EnsureSuccessStatusCode();
        var confirmationCode = _factory.Email.LastCode(email, OtpPurpose.EmailConfirmation)!;

        // Existe também um código de reset ativo; o código de confirmação não o pode substituir.
        await RequestCodeAsync(email);
        var reset = await ResetAsync(client, email, confirmationCode, NewPassword);

        Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);
        Assert.Contains("Código inválido ou expirado.", await reset.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ReenviarPedidoDeReset_InvalidaCodigoAnterior()
    {
        var (_, _, email, _) = await _factory.CreateConfirmedUserAsync();
        var first = await RequestCodeAsync(email);
        var second = await RequestCodeAsync(email);
        Assert.NotEqual(first, second);
        var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync(client, email, first, NewPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ResetAsync(client, email, second, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task Reset_RevogaJwtAnteriorEmRest_OnTokenValidated()
    {
        var (oldClient, oldToken, email, _) = await _factory.CreateConfirmedUserAsync();
        Assert.Equal(HttpStatusCode.OK, (await oldClient.GetAsync("/api/auth/me")).StatusCode);

        var code = await RequestCodeAsync(email);
        var reset = await ResetAsync(_factory.CreateClient(), email, code, NewPassword);
        reset.EnsureSuccessStatusCode();

        // O mesmo JWT deixa de ser aceite em REST (OnTokenValidated verifica a versão das credenciais).
        var me = await oldClient.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);

        var sessions = await oldClient.GetAsync("/api/sessions");
        Assert.Equal(HttpStatusCode.Unauthorized, sessions.StatusCode);

        // O token não foi trocado: continua o antigo.
        Assert.Equal(oldToken, oldClient.DefaultRequestHeaders.Authorization!.Parameter);
    }

    [Fact]
    public async Task Reset_RevogaJwtAntigoNoHandshakeDoSignalR()
    {
        var (_, oldToken, email, _) = await _factory.CreateConfirmedUserAsync();
        var code = await RequestCodeAsync(email);
        (await ResetAsync(_factory.CreateClient(), email, code, NewPassword)).EnsureSuccessStatusCode();

        await using var hub = BuildHub($"/hubs/rooms?access_token={oldToken}");
        await Assert.ThrowsAsync<HttpRequestException>(() => hub.StartAsync());
    }

    [Fact]
    public async Task Reset_FechaLigacaoSignalRAberta_KickEmProcesso()
    {
        var (_, oldToken, email, _) = await _factory.CreateConfirmedUserAsync();
        await using var hub = await ConnectHubAsync(oldToken);

        var closed = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.Closed += ex =>
        {
            closed.TrySetResult(ex);
            return Task.CompletedTask;
        };

        // Garante que o OnConnectedAsync do hub já correu e a subscrição está ativa.
        await hub.InvokeAsync("LeaveRoom", "000000");

        var code = await RequestCodeAsync(email);
        (await ResetAsync(_factory.CreateClient(), email, code, NewPassword)).EnsureSuccessStatusCode();

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(HubConnectionState.Disconnected, hub.State);
    }

    [Fact]
    public async Task TokenRevogadoNoutraInstancia_LigacaoAberta_EBarradaPeloFiltroDoHub()
    {
        var (_, token, email, userId) = await _factory.CreateConfirmedUserAsync();
        await using var hub = await ConnectHubAsync(token);
        await hub.InvokeAsync("LeaveRoom", "000000");

        var closed = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.Closed += ex =>
        {
            closed.TrySetResult(ex);
            return Task.CompletedTask;
        };

        // Simula revogação feita por outra instância: grava TokensValidAfterUtc na BD sem publicar
        // o evento em processo. O RevokedTokenHubFilter tem de recusar a invocação seguinte.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == userId);
            user.TokensValidAfterUtc = _factory.Time.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync();
        }

        var error = await Assert.ThrowsAnyAsync<Exception>(
            () => hub.InvokeAsync("LeaveRoom", "000000"));

        // A ligação é abortada pelo filtro; o cliente pode ver HubException ou o fecho do transporte.
        Assert.True(
            error is HubException || error is InvalidOperationException || error is IOException
                || error is OperationCanceledException || error is HttpRequestException,
            $"Exceção inesperada: {error.GetType().Name}");
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(HubConnectionState.Disconnected, hub.State);
        Assert.False(string.IsNullOrEmpty(email));
    }

    [Fact]
    public async Task Reset_ErrosUsamMensagemGenericaIgual()
    {
        var (_, _, email, _) = await _factory.CreateConfirmedUserAsync();
        var client = _factory.CreateClient();
        var wrong = await ResetAsync(client, email, "000000", NewPassword);
        var missing = await ResetAsync(client, $"{Guid.NewGuid():N}@hermes.pt", "000000", NewPassword);

        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(await wrong.Content.ReadAsStringAsync(), await missing.Content.ReadAsStringAsync());
    }
}
