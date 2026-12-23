using System.Net;
using System.Net.Http.Json;
using System.Text;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Hermes.Api.Questions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.Tests;

public class QuestionClarificationTests(HermesApiFactory factory) : IClassFixture<HermesApiFactory>
{
    [Fact]
    public async Task SinalizarERetirar_PreservaEstadoVotosOrdemEAnonimato()
    {
        var (owner, student, code, question) = await ArrangeAsync();
        var otherQuestion = await student.CreateQuestionAsync(code, "Outra dúvida");
        var voter = await factory.NewUserClientAsync();
        await voter.JoinAsync(code);
        (await voter.PostAsync($"/api/questions/{otherQuestion.Id}/votes", null)).EnsureSuccessStatusCode();

        Assert.False(question.NeedsClarification);
        foreach (var flag in new[] { true, false })
        {
            var response = await owner.PatchAsJsonAsync(
                $"/api/questions/{question.Id}/clarification", new { needsClarification = flag });
            response.EnsureSuccessStatusCode();
            Assert.Equal(new QuestionClarificationResponse(question.Id, flag),
                await response.Content.ReadFromJsonAsync<QuestionClarificationResponse>());

            var items = (await student.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{code}/questions"))!;
            Assert.Equal(new[] { otherQuestion.Id, question.Id }, items.Select(item => item.Id));
            Assert.Equal(2, items[0].Votes);
            Assert.Equal(flag, items[1].NeedsClarification);
            Assert.Equal("pending", items[1].Status);
            Assert.True(items[1].VotedByMe);
            Assert.Equal(1, items[1].Votes);
            Assert.Null(items[1].Author);
            Assert.Null(items[1].AnsweredAt);
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"needsClarification\":null}")]
    [InlineData("{\"needsClarification\":\"false\"}")]
    public async Task Sinalizar_ExigeBooleanoNoPedido(string json)
    {
        var (owner, _, _, question) = await ArrangeAsync();
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        var response = await owner.PatchAsync($"/api/questions/{question.Id}/clarification", content);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Sinalizar_ExigeDonoDaSalaDaDuvida()
    {
        var (owner, student, _, question) = await ArrangeAsync();
        var url = $"/api/questions/{question.Id}/clarification";
        var body = new { needsClarification = true };
        var anotherOwner = await factory.NewUserClientAsync();
        await anotherOwner.CreateActiveRoomAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().PatchAsJsonAsync(url, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await student.PatchAsJsonAsync(url, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anotherOwner.PatchAsJsonAsync(url, body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.PatchAsJsonAsync("/api/questions/0/clarification", body)).StatusCode);
    }

    [Theory]
    [InlineData("answer", QuestionStatus.Answered)]
    [InlineData("delete", QuestionStatus.Removed)]
    [InlineData("unvote", QuestionStatus.Removed)]
    public async Task ResponderOuRemover_LimpaSinalizacaoEImpedeNovaAlteracao(string action, QuestionStatus status)
    {
        var (owner, student, _, question) = await ArrangeAsync();
        var url = $"/api/questions/{question.Id}";
        var flag = new { needsClarification = true };
        (await owner.PatchAsJsonAsync($"{url}/clarification", flag)).EnsureSuccessStatusCode();

        var response = action switch
        {
            "answer" => await owner.PatchAsJsonAsync($"{url}/status", new { status = "answered" }),
            "delete" => await owner.DeleteAsync(url),
            _ => await student.DeleteAsync($"{url}/votes"),
        };
        response.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PatchAsJsonAsync($"{url}/clarification", flag)).StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        var stored = await db.Questions.SingleAsync(q => q.Id == question.Id);
        Assert.Equal(status, stored.Status);
        Assert.False(stored.NeedsClarification);
    }

    [Fact]
    public async Task Sinalizar_RecusaDuvidaDaSessaoAnteriorMesmoDepoisDeReabrir()
    {
        var (owner, _, code, question) = await ArrangeAsync();
        (await owner.PostAsync($"/api/sessions/{code}/end", null)).EnsureSuccessStatusCode();
        (await owner.PostAsync($"/api/sessions/{code}/start", null)).EnsureSuccessStatusCode();

        var response = await owner.PatchAsJsonAsync(
            $"/api/questions/{question.Id}/clarification", new { needsClarification = true });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    private async Task<(HttpClient Owner, HttpClient Student, string Code, QuestionDto Question)> ArrangeAsync()
    {
        var owner = await factory.NewUserClientAsync();
        var student = await factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code, anonymous: true);
        var question = await student.CreateQuestionAsync(room.Code, "Dúvida anónima");
        return (owner, student, room.Code, question);
    }
}
