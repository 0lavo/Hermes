using System.Net;
using System.Net.Http.Json;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Hermes.Api.Questions;
using Hermes.Api.Rooms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.Tests;

// Remover dúvidas inadequadas (US18).
public class RemoveQuestionTests : IClassFixture<HermesApiFactory>
{
    private readonly HermesApiFactory _factory;

    public RemoveQuestionTests(HermesApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Delete_SemToken_Devolve401()
    {
        var response = await _factory.CreateClient().DeleteAsync("/api/questions/1");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Delete_DoDono_RemoveDuvidaEVotosEDevolve204()
    {
        var (owner, _, _, voter, room, question) = await ArrangeAsync();
        (await voter.PostAsync($"/api/questions/{question.Id}/votes", null)).EnsureSuccessStatusCode();

        var response = await owner.DeleteAsync($"/api/questions/{question.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
            var stored = await db.Questions.Include(q => q.Votes).SingleAsync(q => q.Id == question.Id);
            Assert.Equal(QuestionStatus.Removed, stored.Status);
            Assert.Empty(stored.Votes);
        }

        var pending = await owner.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{room}/questions");
        Assert.Empty(pending!);
        var answered = await owner.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{room}/questions?status=answered");
        Assert.Empty(answered!);
    }

    [Fact]
    public async Task Delete_DuvidaRespondida_RemoveDasRespondidas()
    {
        var (owner, _, _, _, room, question) = await ArrangeAsync();
        (await owner.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status = "answered" }))
            .EnsureSuccessStatusCode();

        var response = await owner.DeleteAsync($"/api/questions/{question.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var answered = await owner.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{room}/questions?status=answered");
        Assert.Empty(answered!);
    }

    [Fact]
    public async Task Delete_DuvidaJaRemovida_Devolve204()
    {
        var (owner, _, _, _, _, question) = await ArrangeAsync();

        (await owner.DeleteAsync($"/api/questions/{question.Id}")).EnsureSuccessStatusCode();
        var second = await owner.DeleteAsync($"/api/questions/{question.Id}");

        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
    }

    [Fact]
    public async Task Delete_JaRemovidaPorUnvote_Devolve204()
    {
        var (owner, author, _, _, _, question) = await ArrangeAsync();
        (await author.DeleteAsync($"/api/questions/{question.Id}/votes")).EnsureSuccessStatusCode();

        var response = await owner.DeleteAsync($"/api/questions/{question.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Delete_DeUmAluno_Devolve403ENaoRemove()
    {
        var (_, _, student, _, room, question) = await ArrangeAsync();

        var response = await student.DeleteAsync($"/api/questions/{question.Id}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var pending = await student.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{room}/questions");
        Assert.Equal(question.Id, Assert.Single(pending!).Id);
    }

    [Fact]
    public async Task Delete_DuvidaInexistente_Devolve404()
    {
        var owner = await _factory.NewUserClientAsync();

        var response = await owner.DeleteAsync("/api/questions/999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Delete_DepoisDeEncerrarASessao_Devolve409ENaoRemove()
    {
        var (owner, _, _, _, room, question) = await ArrangeAsync();
        (await owner.PostAsync($"/api/sessions/{room}/end", null)).EnsureSuccessStatusCode();

        var response = await owner.DeleteAsync($"/api/questions/{question.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        var stored = await db.Questions.SingleAsync(q => q.Id == question.Id);
        Assert.Equal(QuestionStatus.Pending, stored.Status);
    }

    [Fact]
    public async Task Delete_JaRemovidaEDepoisSessaoEncerrada_Devolve204()
    {
        var (owner, _, _, _, room, question) = await ArrangeAsync();
        (await owner.DeleteAsync($"/api/questions/{question.Id}")).EnsureSuccessStatusCode();
        (await owner.PostAsync($"/api/sessions/{room}/end", null)).EnsureSuccessStatusCode();

        var response = await owner.DeleteAsync($"/api/questions/{question.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Delete_DuvidaRemovida_NaoAceitaVotosNemAlteracaoDeEstado()
    {
        var (owner, _, student, _, room, question) = await ArrangeAsync();
        var voter = await _factory.NewUserClientAsync();
        await voter.JoinAsync(room);
        (await owner.DeleteAsync($"/api/questions/{question.Id}")).EnsureSuccessStatusCode();

        var vote = await voter.PostAsync($"/api/questions/{question.Id}/votes", null);
        Assert.Equal(HttpStatusCode.NotFound, vote.StatusCode);

        var unvote = await student.DeleteAsync($"/api/questions/{question.Id}/votes");
        Assert.Equal(HttpStatusCode.NotFound, unvote.StatusCode);

        var status = await owner.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status = "answered" });
        Assert.Equal(HttpStatusCode.Conflict, status.StatusCode);
    }

    [Fact]
    public async Task Delete_NaoApareceNoHistoricoDaSessao()
    {
        var (owner, _, _, _, room, question) = await ArrangeAsync();
        (await owner.DeleteAsync($"/api/questions/{question.Id}")).EnsureSuccessStatusCode();
        (await owner.PostAsync($"/api/sessions/{room}/end", null)).EnsureSuccessStatusCode();

        var sessions = await owner.GetFromJsonAsync<List<SessionSummaryDto>>($"/api/sessions/{room}/history");
        var summary = Assert.Single(sessions!);
        Assert.Equal(0, summary.Questions);
        Assert.Equal(0, summary.AnsweredQuestions);

        var history = await owner.GetFromJsonAsync<SessionHistoryDto>($"/api/sessions/{room}/history/{summary.Id}");
        Assert.Empty(history!.Questions);
    }

    // Dono com sala ativa, autor, outro aluno, votante e uma dúvida do autor.
    private async Task<(HttpClient Owner, HttpClient Author, HttpClient Student, HttpClient Voter, string Room, QuestionDto Question)> ArrangeAsync()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var voter = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        await student.JoinAsync(room.Code);
        await voter.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Isto é inadequado?");
        return (owner, author, student, voter, room.Code, question);
    }
}
