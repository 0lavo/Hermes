using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api.Entities;
using Hermes.Api.Questions;
using Hermes.Api.Rooms;
using Microsoft.EntityFrameworkCore;

namespace Hermes.Tests;

// Os mesmos fluxos dos testes em memória, mas contra SQL Server real: validam o esquema, as
// transações, a serialização das datas e a persistência que o InMemory não reproduz.
[Trait("Category", "SqlServer")]
public class SqlServerApiFlowTests : IClassFixture<SqlServerHermesApiFactory>
{
    private readonly SqlServerHermesApiFactory _factory;

    public SqlServerApiFlowTests(SqlServerHermesApiFactory factory)
    {
        _factory = factory;
    }

    [SqlServerFact]
    public async Task FluxoDaAula_GuardaSalasParticipantesDuvidasEVotosNoSqlServer()
    {
        var owner = await _factory.NewUserClientAsync("Prof. Ana");
        var room = await owner.CreateActiveRoomAsync();
        var student = await _factory.NewUserClientAsync("Aluno Visível");
        await student.JoinAsync(room.Code, anonymous: false);
        var question = await student.CreateQuestionAsync(room.Code, "Porque é que o índice filtrado falha?");

        var voter = await _factory.NewUserClientAsync("Aluno Anónimo");
        await voter.JoinAsync(room.Code, anonymous: true);
        var vote = await voter.PostAsync($"/api/questions/{question.Id}/votes", null);
        vote.EnsureSuccessStatusCode();

        Assert.Equal(2, (await vote.Content.ReadFromJsonAsync<VoteResponse>())!.Votes);

        var items = await voter.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{room.Code}/questions");
        var listed = Assert.Single(items ?? []);
        Assert.True(listed.VotedByMe);
        Assert.Equal("Aluno Visível", listed.Author);

        (await owner.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status = "answered" }))
            .EnsureSuccessStatusCode();
        (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();

        await using var db = _factory.CreateDbContext();
        var stored = await db.Rooms
            .Include(r => r.Sessions).ThenInclude(s => s.Participants)
            .Include(r => r.Sessions).ThenInclude(s => s.Questions).ThenInclude(q => q.Votes)
            .SingleAsync(r => r.Code == room.Code);

        var session = Assert.Single(stored.Sessions);
        Assert.NotNull(session.EndedAt);
        Assert.Equal(2, session.Participants.Count);

        var storedQuestion = Assert.Single(session.Questions);
        Assert.Equal(QuestionStatus.Answered, storedQuestion.Status);
        Assert.NotNull(storedQuestion.AnsweredAt);
        Assert.Equal(2, storedQuestion.Votes.Count);
    }

    [SqlServerFact]
    public async Task ReabrirASala_CriaUmaSegundaSessaoSemViolarOIndiceUnicoDaSessaoAtiva()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();

        (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();
        var reopened = await owner.PostAsync($"/api/sessions/{room.Code}/start", null);
        reopened.EnsureSuccessStatusCode();

        Assert.Equal("active", (await reopened.Content.ReadFromJsonAsync<RoomDto>())!.Status);

        await using var db = _factory.CreateDbContext();
        var sessions = await db.Sessions.Where(s => s.Room.Code == room.Code).OrderBy(s => s.Id).ToListAsync();
        Assert.Equal(2, sessions.Count);
        Assert.NotNull(sessions[0].EndedAt);
        Assert.Null(sessions[1].EndedAt);
    }

    [SqlServerFact]
    public async Task DoisStartsEmParalelo_UmaSessaoCriadaEOutroPedidoRecebe409()
    {
        var owner = await _factory.NewUserClientAsync();
        var created = await owner.PostAsync("/api/sessions", null);
        created.EnsureSuccessStatusCode();
        var room = (await created.Content.ReadFromJsonAsync<RoomDto>())!;

        // O check "já existe sessão ativa" deixa os dois pedidos passar: quem os separa é o índice
        // único filtrado do SQL Server, e o segundo cai no catch do DbUpdateException.
        var startUrl = $"/api/sessions/{room.Code}/start";
        var responses = await Task.WhenAll(
            owner.PostAsync(startUrl, null),
            owner.PostAsync(startUrl, null));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        await using var db = _factory.CreateDbContext();
        Assert.Equal(1, await db.Sessions.CountAsync(s => s.Room.Code == room.Code));
    }

    [SqlServerFact]
    public async Task DatasGuardadasNoSqlServer_VoltamEmUtcComZSNoJson()
    {
        var owner = await _factory.NewUserClientAsync();
        var created = await owner.PostAsync("/api/sessions", null);
        created.EnsureSuccessStatusCode();

        // O datetime2 não guarda o fuso: sem o UtcDateTimeConverter, o JSON sairia sem "Z".
        using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var createdAt = json.RootElement.GetProperty("createdAt").GetString();
        Assert.EndsWith("Z", createdAt);

        var room = (await created.Content.ReadFromJsonAsync<RoomDto>())!;
        await using var db = _factory.CreateDbContext();
        var stored = await db.Rooms.SingleAsync(r => r.Code == room.Code);

        Assert.Equal(DateTimeKind.Utc, stored.CreatedAt.Kind);
        Assert.Equal(room.CreatedAt, stored.CreatedAt);
    }
}
