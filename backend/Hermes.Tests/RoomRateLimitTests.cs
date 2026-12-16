using System.Net;
using System.Net.Http.Json;
using Hermes.Api.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Xunit;

namespace Hermes.Tests;

// Rate limiting do join, das dúvidas, dos votos e do JoinRoom do hub (T04): por utilizador, não por IP.
// A fábrica é partilhada pela classe: cada teste usa utilizadores novos, logo partições novas.
public class RoomRateLimitTests : IClassFixture<RoomRateLimitTests.TightRoomLimitsFactory>
{
    private const string FrontendOrigin = "https://hermes.exemplo.pt";

    public sealed class TightRoomLimitsFactory : HermesApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Cors:AllowedOrigins:0", FrontendOrigin);
        }

        protected override void ConfigureRateLimits(RateLimitOptions limits)
        {
            base.ConfigureRateLimits(limits);
            limits.Join = new AuthEndpointRateLimit(2, 60);
            limits.CreateQuestion = new AuthEndpointRateLimit(2, 60);
            limits.Vote = new AuthEndpointRateLimit(2, 60);
            limits.HubJoinRoom = new AuthEndpointRateLimit(2, 60);
        }
    }

    private readonly TightRoomLimitsFactory _factory;

    public RoomRateLimitTests(TightRoomLimitsFactory factory)
    {
        _factory = factory;
    }

    private static Task<HttpResponseMessage> JoinAsync(HttpClient client, string code) =>
        client.PostAsJsonAsync($"/api/sessions/{code}/join", new { anonymous = true });

    [Fact]
    public async Task Join_ExcedeLimite_Devolve429ComRetryAfterExpostoAoFrontend()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();

        Assert.Equal(HttpStatusCode.OK, (await JoinAsync(student, room.Code)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await JoinAsync(student, room.Code)).StatusCode);

        student.DefaultRequestHeaders.Add("Origin", FrontendOrigin);
        var response = await JoinAsync(student, room.Code);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.Contains("Retry-After"), "A resposta 429 deve trazer Retry-After.");
        Assert.Equal(FrontendOrigin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Contains("Retry-After", response.Headers.GetValues("Access-Control-Expose-Headers"));
    }

    [Fact]
    public async Task Join_TentarCodigosQueNaoExistem_TambemGastaOLimite()
    {
        var student = await _factory.NewUserClientAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await JoinAsync(student, "000001")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await JoinAsync(student, "000002")).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await JoinAsync(student, "000003")).StatusCode);
    }

    [Fact]
    public async Task Join_LimiteEPorUtilizador_OColegaNoMesmoIpEntra()
    {
        // Os clientes do TestServer não têm IP: todos caem no mesmo, como uma turma atrás do IP da escola.
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var colleague = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();

        await JoinAsync(student, room.Code);
        await JoinAsync(student, room.Code);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await JoinAsync(student, room.Code)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await JoinAsync(colleague, room.Code)).StatusCode);
    }

    [Fact]
    public async Task CriarDuvida_ExcedeLimite_Devolve429()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code);

        await student.CreateQuestionAsync(room.Code, "Primeira dúvida");
        await student.CreateQuestionAsync(room.Code, "Segunda dúvida");

        var response = await student.PostAsJsonAsync($"/api/sessions/{room.Code}/questions", new { text = "Terceira" });

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task VotarERetirar_PartilhamOLimite_Devolve429()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var voter = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        await voter.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Pode repetir?");
        var votes = $"/api/questions/{question.Id}/votes";

        Assert.Equal(HttpStatusCode.OK, (await voter.PostAsync(votes, null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await voter.DeleteAsync(votes)).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await voter.PostAsync(votes, null)).StatusCode);
    }

    [Fact]
    public async Task HubJoinRoom_ExcedeLimite_DaHubException()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code);

        await using var hub = await ConnectAsync(student.DefaultRequestHeaders.Authorization!.Parameter!);
        await hub.InvokeAsync("JoinRoom", room.Code);
        await hub.InvokeAsync("JoinRoom", room.Code);

        var error = await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("JoinRoom", room.Code));
        Assert.Contains("Demasiadas tentativas", error.Message);
    }

    // O servidor de testes é em memória: liga por long polling através do handler dele (como no RoomHubTests).
    private async Task<HubConnection> ConnectAsync(string token)
    {
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, $"/hubs/rooms?access_token={token}"), options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
            })
            .Build();
        await hub.StartAsync();
        return hub;
    }
}
