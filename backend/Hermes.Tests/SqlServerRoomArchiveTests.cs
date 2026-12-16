using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api.Rooms;
using Microsoft.EntityFrameworkCore;

namespace Hermes.Tests;

// Arquivo, restauro, eliminação e histórico (T48) contra SQL Server real: as chaves estrangeiras com
// Restrict, as transações Serializable e a persistência que o InMemory não reproduz.
[Trait("Category", "SqlServer")]
public class SqlServerRoomArchiveTests : IClassFixture<SqlServerHermesApiFactory>
{
    private readonly SqlServerHermesApiFactory _factory;

    public SqlServerRoomArchiveTests(SqlServerHermesApiFactory factory)
    {
        _factory = factory;
    }

    [SqlServerFact]
    public async Task Delete_ApagaSessoesParticipantesDuvidasEVotos_SemTocarNoResto()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var voter = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        var kept = await owner.CreateActiveRoomAsync();

        // Duas sessões na sala a eliminar, com dúvidas, votos e uma dúvida removida.
        for (var i = 0; i < 2; i++)
        {
            if (i == 1)
            {
                (await owner.PostAsync($"/api/sessions/{room.Code}/start", null)).EnsureSuccessStatusCode();
            }
            await student.JoinAsync(room.Code);
            await voter.JoinAsync(room.Code);
            var question = await student.CreateQuestionAsync(room.Code, $"Dúvida da aula {i}");
            (await voter.PostAsync($"/api/questions/{question.Id}/votes", null)).EnsureSuccessStatusCode();
            var withdrawn = await voter.CreateQuestionAsync(room.Code, "Retirada");
            (await voter.DeleteAsync($"/api/questions/{withdrawn.Id}/votes")).EnsureSuccessStatusCode();
            (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();
        }

        // A outra sala do mesmo dono, com os mesmos alunos, tem de ficar intacta.
        await student.JoinAsync(kept.Code);
        await voter.JoinAsync(kept.Code);
        var keptQuestion = await student.CreateQuestionAsync(kept.Code, "Fica");
        (await voter.PostAsync($"/api/questions/{keptQuestion.Id}/votes", null)).EnsureSuccessStatusCode();

        (await owner.PostAsync($"/api/sessions/{room.Code}/archive", null)).EnsureSuccessStatusCode();
        var historyUrl = $"/api/sessions/{room.Code}/history";
        var history = (await owner.GetFromJsonAsync<List<SessionSummaryDto>>(historyUrl))!;
        Assert.Equal(2, history.Count);
        for (var i = 0; i < history.Count; i++)
        {
            var detail = (await owner.GetFromJsonAsync<SessionHistoryDto>($"{historyUrl}/{history[i].Id}"))!;
            var question = Assert.Single(detail.Questions);
            Assert.Equal($"Dúvida da aula {1 - i}", question.Text);
            Assert.Equal(2, question.Votes);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await student.GetAsync(historyUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await student.GetAsync($"{historyUrl}/{history[0].Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await student.PostAsync($"/api/sessions/{room.Code}/archive", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await student.PostAsync($"/api/sessions/{room.Code}/restore", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await student.DeleteAsync($"/api/sessions/{room.Code}")).StatusCode);

        var response = await owner.DeleteAsync($"/api/sessions/{room.Code}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using var db = _factory.CreateDbContext();
        Assert.False(await db.Rooms.AnyAsync(r => r.Code == room.Code));
        Assert.False(await db.Sessions.AnyAsync(s => s.Room.Code == room.Code));
        var keptRoom = await db.Rooms
            .Include(r => r.Sessions).ThenInclude(s => s.Participants)
            .Include(r => r.Sessions).ThenInclude(s => s.Questions).ThenInclude(q => q.Votes)
            .SingleAsync(r => r.Code == kept.Code);
        var keptSession = Assert.Single(keptRoom.Sessions);
        Assert.Equal(2, keptSession.Participants.Count);
        Assert.Equal(2, Assert.Single(keptSession.Questions).Votes.Count);
        // Sem órfãos: todas as dúvidas, votos e participantes que sobram pertencem a sessões que existem.
        Assert.False(await db.Questions.AnyAsync(q => !db.Sessions.Any(s => s.Id == q.SessionId)));
        Assert.False(await db.Participants.AnyAsync(p => !db.Sessions.Any(s => s.Id == p.SessionId)));
        Assert.False(await db.Votes.AnyAsync(v => !db.Questions.Any(q => q.Id == v.QuestionId)));
        // As contas continuam lá.
        Assert.Equal(HttpStatusCode.OK, (await student.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await voter.GetAsync("/api/auth/me")).StatusCode);
    }

    [SqlServerFact]
    public async Task Arquivo_PersisteDepoisDeReiniciarAApi_ERestaurarNaoCriaSessao()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync("Aluno Escondido");
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code, anonymous: true);
        await student.CreateQuestionAsync(room.Code, "Anónima");
        (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();
        var archive = await owner.PostAsync($"/api/sessions/{room.Code}/archive", null);
        archive.EnsureSuccessStatusCode();

        // O datetime2 não guarda o fuso: o archivedAt também tem de sair em UTC, com "Z".
        using (var json = JsonDocument.Parse(await archive.Content.ReadAsStringAsync()))
        {
            Assert.EndsWith("Z", json.RootElement.GetProperty("archivedAt").GetString());
        }

        // Uma API nova sobre a mesma base de dados: o que conta é o que ficou gravado.
        await using var restarted = _factory.WithWebHostBuilder(_ => { });
        var client = restarted.CreateClient();
        client.DefaultRequestHeaders.Authorization = owner.DefaultRequestHeaders.Authorization;

        var mine = (await client.GetFromJsonAsync<List<RoomDto>>("/api/sessions"))!;
        Assert.Equal("archived", mine.Single(r => r.Code == room.Code).Status);

        var history = (await client.GetFromJsonAsync<List<SessionSummaryDto>>($"/api/sessions/{room.Code}/history"))!;
        var session = await client.GetFromJsonAsync<SessionHistoryDto>(
            $"/api/sessions/{room.Code}/history/{Assert.Single(history).Id}");
        Assert.Null(Assert.Single(session!.Questions).Author);

        var restored = await client.PostAsync($"/api/sessions/{room.Code}/restore", null);
        Assert.Equal("ended", (await restored.Content.ReadFromJsonAsync<RoomDto>())!.Status);

        await using var db = _factory.CreateDbContext();
        var stored = await db.Rooms.Include(r => r.Sessions).SingleAsync(r => r.Code == room.Code);
        Assert.Null(stored.ArchivedAt);
        Assert.NotNull(Assert.Single(stored.Sessions).EndedAt);
    }

    [SqlServerFact]
    public async Task StartEArchiveEmParalelo_NuncaDeixamUmaSalaArquivadaComSessaoAtiva()
    {
        var owner = await _factory.NewUserClientAsync();

        // Várias rondas: a ordem em que os dois pedidos chegam à base de dados muda de uma para a outra.
        for (var i = 0; i < 5; i++)
        {
            var room = await owner.CreateActiveRoomAsync();
            (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();

            var responses = await Task.WhenAll(
                owner.PostAsync($"/api/sessions/{room.Code}/start", null),
                owner.PostAsync($"/api/sessions/{room.Code}/archive", null));

            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

            await using var db = _factory.CreateDbContext();
            var stored = await db.Rooms.Include(r => r.Sessions).SingleAsync(r => r.Code == room.Code);
            var active = stored.Sessions.Any(s => s.EndedAt == null);
            Assert.True(stored.ArchivedAt is null || !active, "Sala arquivada com uma sessão ativa.");
            Assert.Equal(responses[0].StatusCode == HttpStatusCode.OK, active);
        }
    }

    [SqlServerFact]
    public async Task RestoreEDeleteEmParalelo_OEstadoFinalBateCertoComAsRespostas()
    {
        var owner = await _factory.NewUserClientAsync();

        for (var i = 0; i < 5; i++)
        {
            var room = await owner.CreateActiveRoomAsync();
            (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();
            (await owner.PostAsync($"/api/sessions/{room.Code}/archive", null)).EnsureSuccessStatusCode();

            var responses = await Task.WhenAll(
                owner.PostAsync($"/api/sessions/{room.Code}/restore", null),
                owner.DeleteAsync($"/api/sessions/{room.Code}"));
            var (restore, delete) = (responses[0].StatusCode, responses[1].StatusCode);

            Assert.DoesNotContain(HttpStatusCode.InternalServerError, new[] { restore, delete });
            await using var db = _factory.CreateDbContext();
            var stored = await db.Rooms.SingleOrDefaultAsync(r => r.Code == room.Code);
            if (delete == HttpStatusCode.NoContent)
            {
                // Eliminada: o restauro não pode ter tido sucesso depois disso.
                Assert.Null(stored);
                Assert.NotEqual(HttpStatusCode.OK, restore);
            }
            else
            {
                // O restauro ganhou: a sala existe, já não está arquivada, e o delete foi recusado.
                Assert.Equal(HttpStatusCode.OK, restore);
                Assert.Equal(HttpStatusCode.Conflict, delete);
                Assert.Null(stored!.ArchivedAt);
            }
        }
    }
}
