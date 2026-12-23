using System.Net.Http.Json;
using Hermes.Api.Data;
using Hermes.Api.Hubs;
using Hermes.Api.Questions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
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
    public async Task Delete_DoDono_AvisaASalaComQuestionRemoved()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var watcher = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        await watcher.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Vai ser removida?");

        await using var hub = await ConnectAsync(watcher, room.Code);
        var removed = new TaskCompletionSource<RemovedPayload>();
        hub.On<RemovedPayload>("QuestionRemoved", p => removed.TrySetResult(p));

        (await owner.DeleteAsync($"/api/questions/{question.Id}")).EnsureSuccessStatusCode();

        var payload = await removed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(question.Id, payload.Id);
    }

    [Fact]
    public async Task Delete_Repetido_NaoEnviaOutroQuestionRemoved()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Só sai uma vez?");

        await using var hub = await ConnectAsync(owner, room.Code);
        var received = new TaskCompletionSource<RemovedPayload>();
        var events = new System.Collections.Concurrent.ConcurrentQueue<int>();
        hub.On<RemovedPayload>("QuestionRemoved", p =>
        {
            events.Enqueue(p.Id);
            received.TrySetResult(p);
        });

        (await owner.DeleteAsync($"/api/questions/{question.Id}")).EnsureSuccessStatusCode();
        await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        (await owner.DeleteAsync($"/api/questions/{question.Id}")).EnsureSuccessStatusCode();

        // Um evento do segundo DELETE chegaria antes da resposta desta invocação.
        await hub.InvokeAsync("LeaveRoom", room.Code);
        Assert.Equal(question.Id, Assert.Single(events));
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

    // SEC-07: depois de encerrar e reabrir a sala, uma ligação que entrou na sessão antiga não recebe
    // os eventos da nova. Quem chama o JoinRoom depois de reabrir fica no grupo da sessão nova.
    [Fact]
    public async Task Reabrir_LigacaoDaSessaoAntiga_NaoRecebeEventosDaNova()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code);

        await using var oldHub = await ConnectAsync(student, room.Code);
        var oldTexts = new System.Collections.Concurrent.ConcurrentQueue<string>();
        oldHub.On<QuestionDto>("QuestionChanged", q => oldTexts.Enqueue(q.Text));

        (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();
        (await owner.PostAsync($"/api/sessions/{room.Code}/start", null)).EnsureSuccessStatusCode();
        await student.JoinAsync(room.Code);

        await using var newHub = await ConnectAsync(owner, room.Code);
        var received = new TaskCompletionSource();
        newHub.On<QuestionDto>("QuestionChanged", q => { if (q.Text == "Sessão nova") received.TrySetResult(); });

        await student.CreateQuestionAsync(room.Code, "Sessão nova");

        await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await oldHub.InvokeAsync("LeaveRoom", room.Code); // um evento para a ligação antiga chegaria antes desta resposta
        Assert.Empty(oldTexts);
    }

    // O LeaveRoom tira a ligação do grupo da sessão: deixa de receber os eventos da sala.
    [Fact]
    public async Task LeaveRoom_DeixaDeReceberEventos()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code);

        await using var hub = await ConnectAsync(owner, room.Code);
        var texts = new System.Collections.Concurrent.ConcurrentQueue<string>();
        hub.On<QuestionDto>("QuestionChanged", q => texts.Enqueue(q.Text));

        await hub.InvokeAsync("LeaveRoom", room.Code);
        await student.CreateQuestionAsync(room.Code, "Depois de sair");

        await hub.InvokeAsync("LeaveRoom", room.Code); // um evento para esta ligação chegaria antes desta resposta
        Assert.Empty(texts);
    }

    [Fact]
    public async Task JoinRoom_MesmaLigacaoAposReabrir_RecebeApenasEventosDaNovaSessao()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await using var hub = await ConnectAsync(owner, room.Code);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        var notifier = scope.ServiceProvider.GetRequiredService<IRoomNotifier>();
        int ActiveSessionId() => db.Sessions
            .Where(s => s.Room.Code == room.Code && s.EndedAt == null)
            .Select(s => s.Id).Single();

        var previous = ActiveSessionId();
        (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();
        (await owner.PostAsync($"/api/sessions/{room.Code}/start", null)).EnsureSuccessStatusCode();
        await hub.InvokeAsync("JoinRoom", room.Code);

        var received = new System.Collections.Concurrent.ConcurrentQueue<int>();
        var current = new TaskCompletionSource();
        hub.On<RemovedPayload>("QuestionRemoved", e =>
        {
            received.Enqueue(e.Id);
            if (e.Id == 2) current.TrySetResult();
        });
        // Simula um evento atrasado da sessão anterior antes do evento da nova sessão.
        await notifier.QuestionRemovedAsync(previous, 1);
        await notifier.QuestionRemovedAsync(ActiveSessionId(), 2);
        // Os handlers correm depois de o InvokeAsync poder regressar: esperar pelo evento, que chega por ordem.
        await current.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, Assert.Single(received));
    }

    // T13: uma dúvida anónima não revela o autor em nenhum evento, nem ao professor.
    [Fact]
    public async Task DuvidaAnonima_NenhumEventoRevelaOAutor()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync("Maya Chen");
        var voter = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code, anonymous: true);
        await voter.JoinAsync(room.Code, anonymous: false);

        await using var hub = await ConnectAsync(owner, room.Code);
        var events = new System.Collections.Concurrent.ConcurrentQueue<QuestionDto>();
        var all = new TaskCompletionSource();
        hub.On<QuestionDto>("QuestionChanged", q =>
        {
            events.Enqueue(q);
            if (events.Count == 3) all.TrySetResult();
        });

        var question = await author.CreateQuestionAsync(room.Code, "Quem sou eu?");
        (await voter.PostAsync($"/api/questions/{question.Id}/votes", null)).EnsureSuccessStatusCode();
        (await owner.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status = "answered" }))
            .EnsureSuccessStatusCode();

        await all.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.All(events, e => Assert.Null(e.Author));
    }

    private sealed record RemovedPayload(int Id);

    [Fact]
    public async Task Sinalizacao_EmiteApenasAlteracoesEARespostaParaDonoEAluno()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code, anonymous: true);
        var question = await student.CreateQuestionAsync(room.Code, "Dúvida anónima");

        await using var ownerHub = await ConnectAsync(owner, room.Code);
        await using var studentHub = await ConnectAsync(student, room.Code);
        var ownerEvents = System.Threading.Channels.Channel.CreateUnbounded<QuestionDto>();
        var studentEvents = System.Threading.Channels.Channel.CreateUnbounded<QuestionDto>();
        ownerHub.On<QuestionDto>("QuestionChanged", q => { ownerEvents.Writer.TryWrite(q); });
        studentHub.On<QuestionDto>("QuestionChanged", q => { studentEvents.Writer.TryWrite(q); });

        var url = $"/api/questions/{question.Id}";
        foreach (var flag in new[] { true, true, false, false, true })
        {
            (await owner.PatchAsJsonAsync($"{url}/clarification", new { needsClarification = flag }))
                .EnsureSuccessStatusCode();
        }
        (await owner.PatchAsJsonAsync($"{url}/status", new { status = "answered" })).EnsureSuccessStatusCode();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        foreach (var events in new[] { ownerEvents.Reader, studentEvents.Reader })
        {
            foreach (var (flag, status) in new[] { (true, "pending"), (false, "pending"), (true, "pending"), (false, "answered") })
            {
                var change = await events.ReadAsync(timeout.Token);
                Assert.Equal(question.Id, change.Id);
                Assert.Equal(flag, change.NeedsClarification);
                Assert.Equal(status, change.Status);
                Assert.Equal(1, change.Votes);
                Assert.Null(change.Author);
            }
        }
    }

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
