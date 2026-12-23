using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api.Auth;
using Hermes.Api.Data;
using Hermes.Api.Rooms;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.Tests;

// Hub de tempo real (US14): quem pode entrar no grupo da sala e o aviso de sessão encerrada.
public class RoomHubTests : IClassFixture<HermesApiFactory>
{
    private readonly HermesApiFactory _factory;

    public RoomHubTests(HermesApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData(HttpTransportType.LongPolling)]
    [InlineData(HttpTransportType.WebSockets)]
    public async Task End_AvisaOsAlunosDaSala(HttpTransportType transport)
    {
        var (owner, _) = await NewUserAsync();
        var (student, studentToken) = await NewUserAsync();
        var room = await CreateActiveRoomAsync(owner);
        (await student.PostAsJsonAsync($"/api/sessions/{room.Code}/join", new { anonymous = true })).EnsureSuccessStatusCode();

        await using var hub = await ConnectAsync(studentToken, transport);
        var ended = new TaskCompletionSource<string?>();
        hub.On<JsonElement>("SessionEnded", e => ended.TrySetResult(e.GetProperty("code").GetString()));
        await hub.InvokeAsync("JoinRoom", room.Code);

        (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();

        Assert.Equal(room.Code, await ended.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task JoinRoom_SemTerEntradoNaSala_DaHubException()
    {
        var (owner, _) = await NewUserAsync();
        var (_, strangerToken) = await NewUserAsync();
        var room = await CreateActiveRoomAsync(owner);

        await using var hub = await ConnectAsync(strangerToken);

        var error = await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("JoinRoom", room.Code));
        Assert.Contains("Entra na sala", error.Message);
    }

    [Fact]
    public async Task JoinRoom_DonoSemSessaoAtiva_DaHubException()
    {
        var (owner, ownerToken) = await NewUserAsync();
        var room = (await (await owner.PostAsync("/api/sessions", null)).Content.ReadFromJsonAsync<RoomDto>())!;

        await using var hub = await ConnectAsync(ownerToken);

        var error = await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("JoinRoom", room.Code));
        Assert.Contains("sessão ativa", error.Message);
    }

    [Fact]
    public async Task Ligar_SemToken_ERecusado()
    {
        await using var hub = BuildConnection("/hubs/rooms");

        await Assert.ThrowsAsync<HttpRequestException>(() => hub.StartAsync());
    }

    [Fact]
    public async Task WebSocket_FechaQuandoOJwtExpira()
    {
        var (owner, _, _, userId) = await _factory.CreateConfirmedUserAsync();
        using var ownerClient = owner;
        var room = await CreateActiveRoomAsync(ownerClient);
        var token = CreateTokenExpiringIn(userId, TimeSpan.FromSeconds(8));
        var expiresAt = new JwtSecurityTokenHandler().ReadJwtToken(token).ValidTo;
        await using var hub = BuildConnection($"/hubs/rooms?access_token={token}", HttpTransportType.WebSockets);
        var closed = new TaskCompletionSource<DateTime>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.Closed += _ =>
        {
            closed.TrySetResult(DateTime.UtcNow);
            return Task.CompletedTask;
        };

        await hub.StartAsync();
        await hub.InvokeAsync("JoinRoom", room.Code);
        Assert.True(DateTime.UtcNow < expiresAt);

        var closedAt = await closed.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(closedAt >= expiresAt);
        Assert.Equal(HubConnectionState.Disconnected, hub.State);
    }

    // ---------- helpers ----------

    // O token vai no URL, como no browser (o WebSocket não manda cabeçalhos).
    private async Task<HubConnection> ConnectAsync(
        string token, HttpTransportType transport = HttpTransportType.LongPolling)
    {
        var hub = BuildConnection($"/hubs/rooms?access_token={token}", transport);
        await hub.StartAsync();
        return hub;
    }

    private HubConnection BuildConnection(
        string path, HttpTransportType transport = HttpTransportType.LongPolling) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, path), options =>
            {
                options.Transports = transport;
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                if (transport == HttpTransportType.WebSockets)
                {
                    options.WebSocketFactory = async (context, cancellationToken) =>
                        await _factory.Server.CreateWebSocketClient().ConnectAsync(context.Uri, cancellationToken);
                }
            })
            .Build();

    private string CreateTokenExpiringIn(int userId, TimeSpan lifetime)
    {
        using var scope = _factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var options = services.GetRequiredService<IOptions<JwtOptions>>();
        var user = services.GetRequiredService<HermesDbContext>().Users.Find(userId)!;
        // Ajusta só o relógio de emissão deste token. O SignalR controla a expiração em tempo real.
        var clock = new TestTimeProvider();
        clock.Advance(lifetime - TimeSpan.FromMinutes(options.Value.ExpiresMinutes));
        return new JwtTokenService(options, clock).CreateToken(user);
    }

    private async Task<(HttpClient Client, string Token)> NewUserAsync()
    {
        var (client, token, _, _) = await _factory.CreateConfirmedUserAsync();
        return (client, token);
    }

    private static async Task<RoomDto> CreateActiveRoomAsync(HttpClient owner)
    {
        var room = (await (await owner.PostAsync("/api/sessions", null)).Content.ReadFromJsonAsync<RoomDto>())!;
        (await owner.PostAsync($"/api/sessions/{room.Code}/start", null)).EnsureSuccessStatusCode();
        return room;
    }
}
