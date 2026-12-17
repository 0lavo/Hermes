using System.Net;
using System.Net.Http.Json;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Hermes.Api.Questions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.Tests;

// Marcar dúvidas como respondidas e consultá-las (US06, US11).
public class AnswerQuestionTests : IClassFixture<HermesApiFactory>
{
    private readonly HermesApiFactory _factory;

    public AnswerQuestionTests(HermesApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task UpdateStatus_SemToken_Devolve401()
    {
        var response = await _factory.CreateClient()
            .PatchAsJsonAsync("/api/questions/1/status", new { status = "answered" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task UpdateStatus_DoDono_PassaDasPendentesParaAsRespondidas()
    {
        var (owner, _, room, question) = await ArrangeAsync();

        var response = await owner.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status = "answered" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<QuestionStatusResponse>();
        Assert.Equal(new QuestionStatusResponse(question.Id, "answered"), body);

        var pending = await owner.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{room}/questions");
        Assert.Empty(pending!);

        var answered = await owner.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{room}/questions?status=answered");
        var item = Assert.Single(answered!);
        Assert.Equal(question.Id, item.Id);
        Assert.Equal("answered", item.Status);
        Assert.NotNull(item.AnsweredAt);
    }

    [Fact]
    public async Task UpdateStatus_DuasVezes_Devolve200()
    {
        var (owner, _, _, question) = await ArrangeAsync();
        var url = $"/api/questions/{question.Id}/status";

        (await owner.PatchAsJsonAsync(url, new { status = "answered" })).EnsureSuccessStatusCode();
        var second = await owner.PatchAsJsonAsync(url, new { status = "answered" });

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    [Fact]
    public async Task UpdateStatus_DeUmAluno_Devolve403()
    {
        var (_, student, _, question) = await ArrangeAsync();

        var response = await student.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status = "answered" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("Answered")]
    [InlineData("")]
    public async Task UpdateStatus_EstadoInvalido_Devolve400(string status)
    {
        var (owner, _, _, question) = await ArrangeAsync();

        var response = await owner.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpdateStatus_DuvidaInexistente_Devolve404()
    {
        var owner = await _factory.NewUserClientAsync();

        var response = await owner.PatchAsJsonAsync("/api/questions/999999/status", new { status = "answered" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UpdateStatus_DuvidaRemovida_Devolve409()
    {
        var (owner, student, _, question) = await ArrangeAsync();
        (await student.DeleteAsync($"/api/questions/{question.Id}/votes")).EnsureSuccessStatusCode();

        var response = await owner.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status = "answered" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task UpdateStatus_DepoisDeEncerrarASessao_Devolve409()
    {
        var (owner, _, room, question) = await ArrangeAsync();
        (await owner.PostAsync($"/api/sessions/{room}/end", null)).EnsureSuccessStatusCode();

        var response = await owner.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status = "answered" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task UpdateStatus_DuvidaPendenteSemVotos_Devolve409()
    {
        var (owner, _, room, question) = await ArrangeAsync();

        // Estado anómalo (por exemplo, dados antigos): uma pendente sem votos não pode passar a respondida.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
            var votes = await db.Votes.Where(v => v.QuestionId == question.Id).ToListAsync();
            db.Votes.RemoveRange(votes);
            await db.SaveChangesAsync();
        }

        var response = await owner.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status = "answered" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var pending = await owner.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{room}/questions");
        Assert.Equal("pending", Assert.Single(pending!).Status);
    }

    [Fact]
    public async Task Unvote_EmDuvidaRespondida_Devolve409ENaoAlteraOVoto()
    {
        var (owner, student, room, question) = await ArrangeAsync();
        (await owner.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status = "answered" }))
            .EnsureSuccessStatusCode();

        var response = await student.DeleteAsync($"/api/questions/{question.Id}/votes");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var answered = await owner.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{room}/questions?status=answered");
        var item = Assert.Single(answered!);
        Assert.Equal("answered", item.Status);
        Assert.Equal(1, item.Votes);
    }

    [Fact]
    public async Task Vote_EmDuvidaRespondida_Devolve409()
    {
        var (owner, _, room, question) = await ArrangeAsync();
        var voter = await _factory.NewUserClientAsync();
        await voter.JoinAsync(room);
        (await owner.PatchAsJsonAsync($"/api/questions/{question.Id}/status", new { status = "answered" })).EnsureSuccessStatusCode();

        var response = await voter.PostAsync($"/api/questions/{question.Id}/votes", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    // Dono com sala ativa, um aluno que entrou e uma dúvida dele.
    private async Task<(HttpClient Owner, HttpClient Student, string Room, QuestionDto Question)> ArrangeAsync()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code);
        var question = await student.CreateQuestionAsync(room.Code, "O que é a mitocôndria?");
        return (owner, student, room.Code, question);
    }
}
