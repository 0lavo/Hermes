using System.Net.Http.Json;
using Hermes.Api.Questions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Xunit;

namespace Hermes.Tests;

// Eventos em tempo real das dúvidas (US14): QuestionChanged e QuestionRemoved.
public class QuestionEventsTests : IClassFixture<HermesApiFactory>
{
    private readonly HermesApiFactory _factory;

    public QuestionEventsTests(HermesApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Create_AvisaOsOutrosDaSalaComQuestionChanged()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync("Maya Chen");
        var watcher = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code, anonymous: false);
        await watcher.JoinAsync(room.Code);

        await using var hub = await ConnectAsync(watcher, room.Code);
        var received = new TaskCompletionSource<QuestionDto>();
        hub.On<QuestionDto>("QuestionChanged", q => received.TrySetResult(q));

        await author.CreateQuestionAsync(room.Code, "Alguém ouviu?");

        var question = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Alguém ouviu?", question.Text);
        Assert.Equal(1, question.Votes);
        Assert.Equal("Maya Chen", question.Author);
    }

    [Fact]
    public async Task Vote_AvisaASalaComOsVotosAtualizados()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var voter = await _factory.NewUserClientAsync();
        var watcher = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        await voter.JoinAsync(room.Code);
        await watcher.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Também tenho esta dúvida?");

        await using var hub = await ConnectAsync(watcher, room.Code);
        var received = new TaskCompletionSource<QuestionDto>();
        hub.On<QuestionDto>("QuestionChanged", q => received.TrySetResult(q));

        (await voter.PostAsync($"/api/questions/{question.Id}/votes", null)).EnsureSuccessStatusCode();

        var changed = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(question.Id, changed.Id);
        Assert.Equal(2, changed.Votes);
    }

    [Fact]
    public async Task Unvote_ComUltimoVoto_AvisaASalaComQuestionRemoved()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var watcher = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        await watcher.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Vai desaparecer?");

        await using var hub = await ConnectAsync(watcher, room.Code);
        var removed = new TaskCompletionSource<RemovedPayload>();
        hub.On<RemovedPayload>("QuestionRemoved", p => removed.TrySetResult(p));

        (await author.DeleteAsync($"/api/questions/{question.Id}/votes")).EnsureSuccessStatusCode();

        var payload = await removed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(question.Id, payload.Id);
    }

    [Fact]
    public async Task UpdateStatus_AvisaASalaComStatusAnswered()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Já foi respondida?");

        await using var hub = await ConnectAsync(author, room.Code);
        var received = new TaskCompletionSource<QuestionDto>();
        hub.On<QuestionDto>("QuestionChanged", q => received.TrySetResult(q));

        (await owner.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status = "answered" }))
            .EnsureSuccessStatusCode();

        var changed = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(question.Id, changed.Id);
        Assert.Equal("answered", changed.Status);
        Assert.NotNull(changed.AnsweredAt);
    }

    // RNF17: depois de uma quebra, a ligação nova tem outro id e o servidor já não a tem no grupo da sala.
    // Só volta a receber eventos quando o cliente chama o JoinRoom outra vez (o front faz isto ao reconectar).
    [Fact]
    public async Task Reconectar_SoVoltaAReceberEventosDepoisDoJoinRoom()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);

        await using var hub = await ConnectAsync(owner, room.Code);
        var texts = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var afterRejoin = new TaskCompletionSource();
        hub.On<QuestionDto>("QuestionChanged", q =>
        {
            texts.Enqueue(q.Text);
            if (q.Text == "Depois") afterRejoin.TrySetResult();
        });

        await hub.StopAsync();
        await hub.StartAsync();
        await author.CreateQuestionAsync(room.Code, "Antes");

        await hub.InvokeAsync("JoinRoom", room.Code);
        await author.CreateQuestionAsync(room.Code, "Depois");

        await afterRejoin.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.DoesNotContain("Antes", texts);
    }

    private sealed record RemovedPayload(int Id);

    // Liga ao hub como o utilizador e entra no grupo da sala (o servidor de testes não tem WebSockets: long polling).
    private async Task<HubConnection> ConnectAsync(HttpClient user, string roomCode)
    {
        var token = user.DefaultRequestHeaders.Authorization!.Parameter!;
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "hubs/rooms"), options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();

        await hub.StartAsync();
        await hub.InvokeAsync("JoinRoom", roomCode);
        return hub;
    }
}
