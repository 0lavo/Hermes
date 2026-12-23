using System.Net;
using System.Net.Http.Json;
using Hermes.Api.Questions;
using Xunit;

namespace Hermes.Tests;

// Votos (US08, US12): votar, retirar o voto e a regra dos zero votos.
public class VotesTests : IClassFixture<HermesApiFactory>
{
    private readonly HermesApiFactory _factory;

    public VotesTests(HermesApiFactory factory)
    {
        _factory = factory;
    }

    // ---------- POST /api/questions/{id}/votes ----------

    [Fact]
    public async Task Vote_SemToken_Devolve401()
    {
        var response = await _factory.CreateClient().PostAsync("/api/questions/1/votes", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Vote_DeOutroAluno_SomaUmVotoEMostraVotedByMe()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var other = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        await other.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Alguém percebeu?");

        var response = await other.PostAsync($"/api/questions/{question.Id}/votes", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<VoteResponse>();
        Assert.NotNull(body);
        Assert.Equal(2, body.Votes);

        var list = await other.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{room.Code}/questions");
        Assert.NotNull(list);
        Assert.True(list.Single().VotedByMe);
    }

    [Fact]
    public async Task Vote_DuasVezes_NaoSomaDuasVezes()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var other = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        await other.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Alguém percebeu?");

        await other.PostAsync($"/api/questions/{question.Id}/votes", null);
        var second = await other.PostAsync($"/api/questions/{question.Id}/votes", null);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var body = await second.Content.ReadFromJsonAsync<VoteResponse>();
        Assert.NotNull(body);
        Assert.Equal(2, body.Votes);
    }

    [Fact]
    public async Task Vote_AListaFicaOrdenadaPorVotosDecrescente()
    {
        var owner = await _factory.NewUserClientAsync();
        var first = await _factory.NewUserClientAsync();
        var second = await _factory.NewUserClientAsync();
        var third = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await first.JoinAsync(room.Code);
        await second.JoinAsync(room.Code);
        await third.JoinAsync(room.Code);
        var fewer = await first.CreateQuestionAsync(room.Code, "Menos votada?");
        var more = await second.CreateQuestionAsync(room.Code, "Mais votada?");

        await third.PostAsync($"/api/questions/{more.Id}/votes", null);

        var list = await owner.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{room.Code}/questions");
        Assert.NotNull(list);
        Assert.Equal(new[] { more.Id, fewer.Id }, list.Select(q => q.Id).ToArray());
    }

    [Fact]
    public async Task Vote_DoDono_Devolve403()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Alguém percebeu?");

        var response = await owner.PostAsync($"/api/questions/{question.Id}/votes", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Vote_SemTerEntradoNaSala_Devolve403()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var stranger = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Alguém percebeu?");

        var response = await stranger.PostAsync($"/api/questions/{question.Id}/votes", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Vote_DuvidaInexistente_Devolve404()
    {
        var student = await _factory.NewUserClientAsync();

        var response = await student.PostAsync("/api/questions/999999/votes", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Vote_DepoisDeEncerrarASessao_Devolve409()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var other = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        await other.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Alguém percebeu?");
        (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();

        var response = await other.PostAsync($"/api/questions/{question.Id}/votes", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task AlunoDaSessaoAnterior_DepoisDeReabrir_NaoVotaNemListaSemVoltarAEntrar()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code);
        var question = await student.CreateQuestionAsync(room.Code, "Da aula anterior");
        (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();
        (await owner.PostAsync($"/api/sessions/{room.Code}/start", null)).EnsureSuccessStatusCode();

        var url = $"/api/questions/{question.Id}/votes";
        Assert.Equal(HttpStatusCode.Forbidden, (await student.PostAsync(url, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await student.DeleteAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await student.GetAsync($"/api/sessions/{room.Code}/questions")).StatusCode);
    }

    // ---------- DELETE /api/questions/{id}/votes ----------

    [Fact]
    public async Task Unvote_SemToken_Devolve401()
    {
        var response = await _factory.CreateClient().DeleteAsync("/api/questions/1/votes");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Unvote_AteZeroVotos_RemoveADuvidaDaLista()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var other = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        await other.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Alguém percebeu?");
        await other.PostAsync($"/api/questions/{question.Id}/votes", null);

        var first = await other.DeleteAsync($"/api/questions/{question.Id}/votes");
        var firstBody = await first.Content.ReadFromJsonAsync<UnvoteResponse>();
        var last = await author.DeleteAsync($"/api/questions/{question.Id}/votes");
        var lastBody = await last.Content.ReadFromJsonAsync<UnvoteResponse>();

        Assert.NotNull(firstBody);
        Assert.Equal(1, firstBody.Votes);
        Assert.False(firstBody.Removed);
        Assert.NotNull(lastBody);
        Assert.Equal(0, lastBody.Votes);
        Assert.True(lastBody.Removed);

        var list = await owner.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{room.Code}/questions");
        Assert.NotNull(list);
        Assert.Empty(list);

        var voteAgain = await other.PostAsync($"/api/questions/{question.Id}/votes", null);
        Assert.Equal(HttpStatusCode.NotFound, voteAgain.StatusCode);
    }

    [Fact]
    public async Task Unvote_SemTerVotado_NaoAlteraAContagem()
    {
        var owner = await _factory.NewUserClientAsync();
        var author = await _factory.NewUserClientAsync();
        var other = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await author.JoinAsync(room.Code);
        await other.JoinAsync(room.Code);
        var question = await author.CreateQuestionAsync(room.Code, "Alguém percebeu?");

        var response = await other.DeleteAsync($"/api/questions/{question.Id}/votes");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<UnvoteResponse>();
        Assert.NotNull(body);
        Assert.Equal(1, body.Votes);
        Assert.False(body.Removed);
    }
}
