using System.Net;
using System.Net.Http.Json;
using Hermes.Api.Entities;
using Hermes.Api.Questions;
using Microsoft.EntityFrameworkCore;

namespace Hermes.Tests;

// Concorrência e integridade de dúvidas e votos (S3-T12) contra SQL Server real: transações
// Serializable, retry de deadlocks e as invariantes que o InMemory não consegue exercitar.
[Trait("Category", "SqlServer")]
public class SqlServerQuestionVoteIntegrityTests : IClassFixture<SqlServerHermesApiFactory>
{
    private readonly SqlServerHermesApiFactory _factory;

    public SqlServerQuestionVoteIntegrityTests(SqlServerHermesApiFactory factory)
    {
        _factory = factory;
    }

    [SqlServerFact]
    public async Task SinalizarEmParaleloComRespostaOuRemocao_NuncaDeixaSinalizacaoForaDasPendentes()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code);

        for (var round = 0; round < 9; round++)
        {
            var question = await student.CreateQuestionAsync(room.Code, $"Dúvida {round}");
            var url = $"/api/questions/{question.Id}";
            var flag = owner.PatchAsJsonAsync($"{url}/clarification", new { needsClarification = true });
            var action = round % 3;
            var finish = action switch
            {
                0 => owner.PatchAsJsonAsync($"{url}/status", new { status = "answered" }),
                1 => owner.DeleteAsync(url),
                _ => student.DeleteAsync($"{url}/votes"),
            };
            await Task.WhenAll(flag, finish);

            Assert.Contains((await flag).StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
            (await finish).EnsureSuccessStatusCode();

            await using var db = _factory.CreateDbContext();
            var stored = await db.Questions.Include(q => q.Votes).SingleAsync(q => q.Id == question.Id);
            Assert.Equal(action == 0 ? QuestionStatus.Answered : QuestionStatus.Removed, stored.Status);
            Assert.False(stored.NeedsClarification);
            Assert.Equal(action == 0 ? 1 : 0, stored.Votes.Count);
        }
    }

    [SqlServerFact]
    public async Task DoisVotosDoMesmoAlunoEmParalelo_ContamUmaSoVez()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var voter = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        await voter.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Dúvida");
        var url = $"/api/questions/{question.Id}/votes";

        var responses = await Task.WhenAll(voter.PostAsync(url, null), voter.PostAsync(url, null));

        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(2, (await response.Content.ReadFromJsonAsync<VoteResponse>())!.Votes);
        }

        await using var db = _factory.CreateDbContext();
        Assert.Equal(2, await db.Votes.CountAsync(v => v.QuestionId == question.Id));
    }

    // O caso que o atalho antigo do UpdateStatus deixava passar: o dono responde enquanto o
    // autor retira o único voto. Tem de ganhar um dos dois; nunca uma dúvida respondida com 0 votos
    // nem uma dúvida removida que depois foi respondida.
    [SqlServerFact]
    public async Task ResponderEDistituirOUnicoVotoEmParalelo_NuncaDeixaUmaDuvidaRespondidaSemVotos()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();

        for (var round = 0; round < 10; round++)
        {
            var room = await owner.CreateActiveRoomAsync();
            await student.JoinAsync(room.Code);
            var question = await student.CreateQuestionAsync(room.Code, $"Dúvida {round}");

            var responses = await Task.WhenAll(
                owner.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status = "answered" }),
                student.DeleteAsync($"/api/questions/{question.Id}/votes"));
            var (answer, unvote) = (responses[0], responses[1]);

            Assert.NotEqual(HttpStatusCode.InternalServerError, answer.StatusCode);
            Assert.NotEqual(HttpStatusCode.InternalServerError, unvote.StatusCode);
            Assert.Equal(1, new[] { answer.StatusCode, unvote.StatusCode }.Count(s => s == HttpStatusCode.OK));

            await using var db = _factory.CreateDbContext();
            var stored = await db.Questions.Include(q => q.Votes).SingleAsync(q => q.Id == question.Id);
            if (answer.StatusCode == HttpStatusCode.OK)
            {
                Assert.Equal(HttpStatusCode.Conflict, unvote.StatusCode);
                Assert.Equal(QuestionStatus.Answered, stored.Status);
                Assert.Single(stored.Votes);
                Assert.NotNull(stored.AnsweredAt);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
                var unvoteBody = await unvote.Content.ReadFromJsonAsync<UnvoteResponse>();
                Assert.True(unvoteBody?.Removed);
                Assert.Equal(QuestionStatus.Removed, stored.Status);
                Assert.Empty(stored.Votes);
                Assert.Null(stored.AnsweredAt);
            }
        }
    }

    // Um voto a chegar ao mesmo tempo que o último voto sai não pode desaparecer nem deixar
    // a dúvida removida com votos. Sequencialmente, ou o voto entra primeiro (fica pending com 1 voto)
    // ou o unvote fecha a dúvida primeiro (o voto recebe 404 e não fica nada gravado).
    [SqlServerFact]
    public async Task VotarEDistituirOUnicoVotoEmParalelo_NuncaDeixaDuvidaRemovidaComVotos()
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
                voter.PostAsync($"/api/questions/{question.Id}/votes", null),
                author.DeleteAsync($"/api/questions/{question.Id}/votes"));
            var (vote, unvote) = (responses[0], responses[1]);

            Assert.NotEqual(HttpStatusCode.InternalServerError, vote.StatusCode);
            Assert.Equal(HttpStatusCode.OK, unvote.StatusCode);

            await using var db = _factory.CreateDbContext();
            var stored = await db.Questions.Include(q => q.Votes).SingleAsync(q => q.Id == question.Id);
            if (vote.StatusCode == HttpStatusCode.OK)
            {
                Assert.Equal(QuestionStatus.Pending, stored.Status);
                Assert.Single(stored.Votes);
            }
            else
            {
                Assert.Equal(HttpStatusCode.NotFound, vote.StatusCode);
                Assert.Equal(QuestionStatus.Removed, stored.Status);
                Assert.Empty(stored.Votes);
            }

            Assert.True(stored.Status == QuestionStatus.Removed || stored.Votes.Count > 0);
            Assert.True(stored.Status != QuestionStatus.Removed || stored.Votes.Count == 0);
        }
    }

    // Dois alunos a retirar os últimos votos ao mesmo tempo: um deles pode ser vítima de deadlock
    // e tem de repetir; o resultado final é a dúvida removida e sem votos, nunca 500.
    [SqlServerFact]
    public async Task DoisAlunosARetirarOsVotosEmParalelo_TerminamSem500EDuvidaRemovida()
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
            (await voter.PostAsync($"/api/questions/{question.Id}/votes", null)).EnsureSuccessStatusCode();

            var responses = await Task.WhenAll(
                author.DeleteAsync($"/api/questions/{question.Id}/votes"),
                voter.DeleteAsync($"/api/questions/{question.Id}/votes"));

            Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            var bodies = await Task.WhenAll(
                responses[0].Content.ReadFromJsonAsync<UnvoteResponse>(),
                responses[1].Content.ReadFromJsonAsync<UnvoteResponse>());
            Assert.Equal(1, bodies.Count(b => b!.Removed));

            await using var db = _factory.CreateDbContext();
            var stored = await db.Questions.Include(q => q.Votes).SingleAsync(q => q.Id == question.Id);
            Assert.Equal(QuestionStatus.Removed, stored.Status);
            Assert.Empty(stored.Votes);
        }
    }

    // Remover a dúvida enquanto um aluno vota: a remoção responde sempre 204 e o resultado final
    // é a dúvida removida e sem votos (o voto que entrou antes sai com a remoção; o que chega
    // depois leva 404). Nunca fica uma dúvida removida com votos nem um 500.
    [SqlServerFact]
    public async Task RemoverEnquantoAlunoVota_AcabaSempreRemovidaSemVotos()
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
                voter.PostAsync($"/api/questions/{question.Id}/votes", null),
                owner.DeleteAsync($"/api/questions/{question.Id}"));
            var (vote, remove) = (responses[0], responses[1]);

            Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
            Assert.True(vote.StatusCode is HttpStatusCode.OK or HttpStatusCode.NotFound);

            await using var db = _factory.CreateDbContext();
            var stored = await db.Questions.Include(q => q.Votes).SingleAsync(q => q.Id == question.Id);
            Assert.Equal(QuestionStatus.Removed, stored.Status);
            Assert.Empty(stored.Votes);
        }
    }

    // Remover a dúvida enquanto o autor retira o único voto: os dois pedidos terminam sem 500,
    // a remoção dá 204 e o estado final é sempre a dúvida removida e sem votos.
    [SqlServerFact]
    public async Task RemoverEDistituirOUnicoVotoEmParalelo_AcabaSempreRemovidaSemVotos()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();

        for (var round = 0; round < 10; round++)
        {
            var room = await owner.CreateActiveRoomAsync();
            await author.JoinAsync(room.Code);
            var question = await author.CreateQuestionAsync(room.Code, $"Dúvida {round}");

            var responses = await Task.WhenAll(
                author.DeleteAsync($"/api/questions/{question.Id}/votes"),
                owner.DeleteAsync($"/api/questions/{question.Id}"));
            var (unvote, remove) = (responses[0], responses[1]);

            Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
            Assert.True(unvote.StatusCode is HttpStatusCode.OK or HttpStatusCode.NotFound);

            await using var db = _factory.CreateDbContext();
            var stored = await db.Questions.Include(q => q.Votes).SingleAsync(q => q.Id == question.Id);
            Assert.Equal(QuestionStatus.Removed, stored.Status);
            Assert.Empty(stored.Votes);
        }
    }

    // O voto e a resposta em paralelo: se o voto responder 200, tem de ficar contado na
    // dúvida respondida; se a resposta fechar primeiro, o voto recebe 409.
    [SqlServerFact]
    public async Task VotarEnquantoODonoResponde_ContagemFinalBateCertoComAsRespostas()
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
                voter.PostAsync($"/api/questions/{question.Id}/votes", null),
                owner.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status = "answered" }));
            var (vote, answer) = (responses[0], responses[1]);

            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            Assert.True(vote.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict);

            await using var db = _factory.CreateDbContext();
            var stored = await db.Questions.Include(q => q.Votes).SingleAsync(q => q.Id == question.Id);
            Assert.Equal(QuestionStatus.Answered, stored.Status);
            Assert.NotNull(stored.AnsweredAt);
            Assert.Equal(vote.StatusCode == HttpStatusCode.OK ? 2 : 1, stored.Votes.Count);
        }
    }
}
