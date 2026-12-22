using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;

namespace Hermes.Tests;

// Concorrência entre entrar, encerrar, criar dúvida e votar (S3-T13) contra SQL Server real.
[Trait("Category", "SqlServer")]
public class SqlServerSessionConcurrencyTests : IClassFixture<SqlServerHermesApiFactory>
{
    private readonly SqlServerHermesApiFactory _factory;

    public SqlServerSessionConcurrencyTests(SqlServerHermesApiFactory factory)
    {
        _factory = factory;
    }

    // Duplo clique no "Entrar": um dos pedidos pode perder (409), mas nunca há 500 nem dois participantes.
    [SqlServerFact]
    public async Task DoisJoinsDoMesmoAlunoEmParalelo_CriamUmSoParticipante()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();

        for (var round = 0; round < 10; round++)
        {
            var room = await owner.CreateActiveRoomAsync();
            var url = $"/api/sessions/{room.Code}/join";

            var responses = await Task.WhenAll(
                student.PostAsJsonAsync(url, new { anonymous = true }),
                student.PostAsJsonAsync(url, new { anonymous = true }));

            Assert.All(responses, r => Assert.True(
                r.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, $"join: {r.StatusCode}"));
            Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.OK);

            await using var db = _factory.CreateDbContext();
            Assert.Equal(1, await db.Participants.CountAsync(p => p.Session.Room.Code == room.Code));
        }
    }

    [SqlServerFact]
    public async Task EncerrarEnquantoUmAlunoPublica_SoGravaADuvidaSeResponder201()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();

        for (var round = 0; round < 10; round++)
        {
            var room = await owner.CreateActiveRoomAsync();
            await student.JoinAsync(room.Code);

            var responses = await Task.WhenAll(
                owner.PostAsync($"/api/sessions/{room.Code}/end", null),
                student.PostAsJsonAsync($"/api/sessions/{room.Code}/questions", new { text = "No fim da aula" }));
            var (end, create) = (responses[0], responses[1]);

            Assert.Equal(HttpStatusCode.OK, end.StatusCode);
            Assert.True(create.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict,
                $"create: {create.StatusCode}");

            await using var db = _factory.CreateDbContext();
            Assert.Equal(create.StatusCode == HttpStatusCode.Created ? 1 : 0,
                await db.Questions.CountAsync(q => q.Session.Room.Code == room.Code));
        }
    }

    [SqlServerFact]
    public async Task EncerrarEnquantoUmAlunoVota_SoContaOVotoSeResponder200()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var voter = await _factory.NewUserClientAsync();

        for (var round = 0; round < 10; round++)
        {
            var room = await owner.CreateActiveRoomAsync();
            await author.JoinAsync(room.Code);
            await voter.JoinAsync(room.Code);
            var question = await author.CreateQuestionAsync(room.Code, $"Dúvida {round}");

            var responses = await Task.WhenAll(
                owner.PostAsync($"/api/sessions/{room.Code}/end", null),
                voter.PostAsync($"/api/questions/{question.Id}/votes", null));
            var (end, vote) = (responses[0], responses[1]);

            Assert.Equal(HttpStatusCode.OK, end.StatusCode);
            Assert.True(vote.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, $"vote: {vote.StatusCode}");

            await using var db = _factory.CreateDbContext();
            Assert.Equal(vote.StatusCode == HttpStatusCode.OK ? 2 : 1,
                await db.Votes.CountAsync(v => v.QuestionId == question.Id));
        }
    }
}
