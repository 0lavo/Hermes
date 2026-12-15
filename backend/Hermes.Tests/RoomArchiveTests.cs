using System.Net;
using System.Net.Http.Json;
using Hermes.Api.Rooms;
using Xunit;

namespace Hermes.Tests;

// Arquivo, restauro, eliminação e histórico das salas (T48). Só o dono; uma sala arquivada guarda tudo.
public class RoomArchiveTests : IClassFixture<HermesApiFactory>
{
    private readonly HermesApiFactory _factory;

    public RoomArchiveTests(HermesApiFactory factory)
    {
        _factory = factory;
    }

    // ---------- arquivar ----------

    [Fact]
    public async Task Archive_SalaEncerrada_FicaArquivadaEMyRoomsMostraOEstado()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await EndedRoomAsync(owner);

        var response = await owner.PostAsync($"/api/sessions/{room.Code}/archive", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var archived = (await response.Content.ReadFromJsonAsync<RoomDto>())!;
        Assert.Equal("archived", archived.Status);
        Assert.NotNull(archived.ArchivedAt);

        var mine = await owner.GetFromJsonAsync<List<RoomDto>>("/api/sessions");
        var listed = Assert.Single(mine!, r => r.Code == room.Code);
        Assert.Equal("archived", listed.Status);
        Assert.Equal(archived.ArchivedAt, listed.ArchivedAt);
    }

    [Fact]
    public async Task Archive_ComSessaoAtiva_Devolve409()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();

        var response = await owner.PostAsync($"/api/sessions/{room.Code}/archive", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Archive_DuasVezes_Devolve200EMantemAData()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await EndedRoomAsync(owner);

        var first = await ArchiveAsync(owner, room.Code);
        var second = await owner.PostAsync($"/api/sessions/{room.Code}/archive", null);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(first.ArchivedAt, (await second.Content.ReadFromJsonAsync<RoomDto>())!.ArchivedAt);
    }

    [Fact]
    public async Task Archive_SalaNuncaIniciada_EPermitido()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await CreateRoomAsync(owner);

        Assert.Equal("archived", (await ArchiveAsync(owner, room.Code)).Status);
    }

    [Fact]
    public async Task Start_SalaArquivada_Devolve409()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await EndedRoomAsync(owner);
        await ArchiveAsync(owner, room.Code);

        var response = await owner.PostAsync($"/api/sessions/{room.Code}/start", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Join_SalaArquivada_Devolve409()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await EndedRoomAsync(owner);
        await ArchiveAsync(owner, room.Code);

        var response = await student.PostAsJsonAsync($"/api/sessions/{room.Code}/join", new { anonymous = true });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    // ---------- restaurar ----------

    [Fact]
    public async Task Restore_VoltaAEndedSemCriarSessao()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await EndedRoomAsync(owner);
        await ArchiveAsync(owner, room.Code);

        var response = await owner.PostAsync($"/api/sessions/{room.Code}/restore", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var restored = (await response.Content.ReadFromJsonAsync<RoomDto>())!;
        Assert.Equal("ended", restored.Status);
        Assert.Null(restored.ArchivedAt);
        // Continua só com a sessão antiga, encerrada: o restauro não abriu nenhuma.
        Assert.Single((await owner.GetFromJsonAsync<List<SessionSummaryDto>>($"/api/sessions/{room.Code}/history"))!);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync($"/api/sessions/{room.Code}/start", null)).StatusCode);
    }

    [Fact]
    public async Task Restore_SalaNuncaIniciada_VoltaACreated()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await CreateRoomAsync(owner);
        await ArchiveAsync(owner, room.Code);

        var restored = await (await owner.PostAsync($"/api/sessions/{room.Code}/restore", null))
            .Content.ReadFromJsonAsync<RoomDto>();

        Assert.Equal("created", restored!.Status);
    }

    [Fact]
    public async Task Restore_SalaNaoArquivada_Devolve200SemMudarNada()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();

        var response = await owner.PostAsync($"/api/sessions/{room.Code}/restore", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("active", (await response.Content.ReadFromJsonAsync<RoomDto>())!.Status);
    }

    // ---------- eliminar ----------

    [Fact]
    public async Task Delete_SalaNaoArquivada_Devolve409()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await EndedRoomAsync(owner);

        var response = await owner.DeleteAsync($"/api/sessions/{room.Code}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Delete_SalaArquivada_ApagaASalaENaoTocaEmContasNemNoutrasSalas()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        var other = await EndedRoomAsync(owner);
        await student.JoinAsync(room.Code);
        var question = await student.CreateQuestionAsync(room.Code, "Pode repetir?");
        await owner.PostAsync($"/api/sessions/{room.Code}/end", null);
        await ArchiveAsync(owner, room.Code);

        var response = await owner.DeleteAsync($"/api/sessions/{room.Code}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/api/sessions/{room.Code}")).StatusCode);
        var mine = (await owner.GetFromJsonAsync<List<RoomDto>>("/api/sessions"))!;
        Assert.DoesNotContain(mine, r => r.Code == room.Code);
        Assert.Contains(mine, r => r.Code == other.Code);
        // As contas continuam a funcionar e a dúvida desapareceu com a sala.
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await student.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await student.PostAsync($"/api/questions/{question.Id}/votes", null)).StatusCode);
    }

    [Fact]
    public async Task Delete_DuasVezes_ASegundaDa404()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await EndedRoomAsync(owner);
        await ArchiveAsync(owner, room.Code);
        await owner.DeleteAsync($"/api/sessions/{room.Code}");

        var response = await owner.DeleteAsync($"/api/sessions/{room.Code}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- só o dono ----------

    [Theory]
    [InlineData("POST", "archive")]
    [InlineData("POST", "restore")]
    [InlineData("DELETE", "")]
    [InlineData("GET", "history")]
    public async Task NaoDono_Devolve403(string method, string action)
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code);
        await owner.PostAsync($"/api/sessions/{room.Code}/end", null);
        await ArchiveAsync(owner, room.Code);

        var url = action == "" ? $"/api/sessions/{room.Code}" : $"/api/sessions/{room.Code}/{action}";
        var response = await student.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("archived", (await owner.GetFromJsonAsync<List<RoomDto>>("/api/sessions"))!
            .Single(r => r.Code == room.Code).Status);
    }

    [Theory]
    [InlineData("POST", "archive")]
    [InlineData("POST", "restore")]
    [InlineData("DELETE", "")]
    [InlineData("GET", "history")]
    public async Task SalaInexistente_Devolve404(string method, string action)
    {
        var owner = await _factory.NewUserClientAsync();

        var url = action == "" ? "/api/sessions/000001" : $"/api/sessions/000001/{action}";
        var response = await owner.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- histórico ----------

    [Fact]
    public async Task History_SoSessoesEncerradas_CadaUmaComAsSuasContagens()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code);
        var answered = await student.CreateQuestionAsync(room.Code, "Primeira aula");
        await student.CreateQuestionAsync(room.Code, "Outra da primeira aula");
        await owner.PatchAsJsonAsync($"/api/questions/{answered.Id}/status", new { status = "answered" });
        await owner.PostAsync($"/api/sessions/{room.Code}/end", null);
        await owner.PostAsync($"/api/sessions/{room.Code}/start", null); // segunda aula, sem ninguém
        await owner.PostAsync($"/api/sessions/{room.Code}/end", null);
        await owner.PostAsync($"/api/sessions/{room.Code}/start", null); // terceira, ainda ativa

        var history = (await owner.GetFromJsonAsync<List<SessionSummaryDto>>($"/api/sessions/{room.Code}/history"))!;

        Assert.Equal(2, history.Count);
        var second = history[0];
        var first = history[1];
        Assert.True(second.StartedAt >= first.StartedAt);
        Assert.Equal((1, 2, 1), (first.Participants, first.Questions, first.AnsweredQuestions));
        Assert.Equal((0, 0, 0), (second.Participants, second.Questions, second.AnsweredQuestions));
    }

    [Fact]
    public async Task SessionHistory_EscondeAutoresAnonimosESemRemovidas()
    {
        var owner = await _factory.NewUserClientAsync();
        var visible = await _factory.NewUserClientAsync("Aluno Visível");
        var hidden = await _factory.NewUserClientAsync("Aluno Escondido");
        var room = await owner.CreateActiveRoomAsync();
        await visible.JoinAsync(room.Code, anonymous: false);
        await hidden.JoinAsync(room.Code, anonymous: true);
        var named = await visible.CreateQuestionAsync(room.Code, "Com nome");
        var anonymous = await hidden.CreateQuestionAsync(room.Code, "Sem nome");
        var removed = await hidden.CreateQuestionAsync(room.Code, "Retirada");
        await hidden.DeleteAsync($"/api/questions/{removed.Id}/votes"); // sem votos → removed
        await hidden.PostAsync($"/api/questions/{named.Id}/votes", null);
        await owner.PostAsync($"/api/sessions/{room.Code}/end", null);
        var sessionId = (await owner.GetFromJsonAsync<List<SessionSummaryDto>>($"/api/sessions/{room.Code}/history"))!
            .Single().Id;

        var response = await owner.GetAsync($"/api/sessions/{room.Code}/history/{sessionId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Aluno Escondido", json);
        Assert.DoesNotContain("@hermes.pt", json);
        var session = (await response.Content.ReadFromJsonAsync<SessionHistoryDto>())!;
        Assert.Equal([named.Id, anonymous.Id], session.Questions.Select(q => q.Id));
        Assert.Equal(("Aluno Visível", 2), (session.Questions[0].Author, session.Questions[0].Votes));
        Assert.Null(session.Questions[1].Author);
    }

    [Fact]
    public async Task SessionHistory_SessaoDeOutraSalaOuAtiva_Devolve404()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await EndedRoomAsync(owner);
        var other = await EndedRoomAsync(owner);
        var otherSession = (await owner.GetFromJsonAsync<List<SessionSummaryDto>>($"/api/sessions/{other.Code}/history"))!
            .Single().Id;
        var active = await owner.CreateActiveRoomAsync();

        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.GetAsync($"/api/sessions/{room.Code}/history/{otherSession}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.GetAsync($"/api/sessions/{active.Code}/history/{otherSession + 1000}")).StatusCode);
    }

    [Fact]
    public async Task History_SalaArquivada_ContinuaDisponivel()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await EndedRoomAsync(owner);
        await ArchiveAsync(owner, room.Code);

        var history = await owner.GetFromJsonAsync<List<SessionSummaryDto>>($"/api/sessions/{room.Code}/history");

        Assert.Single(history!);
    }

    // ---------- helpers ----------

    private static async Task<RoomDto> CreateRoomAsync(HttpClient owner) =>
        (await (await owner.PostAsync("/api/sessions", null)).Content.ReadFromJsonAsync<RoomDto>())!;

    private static async Task<RoomDto> EndedRoomAsync(HttpClient owner)
    {
        var room = await owner.CreateActiveRoomAsync();
        (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();
        return room;
    }

    private static async Task<RoomDto> ArchiveAsync(HttpClient owner, string code)
    {
        var response = await owner.PostAsync($"/api/sessions/{code}/archive", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RoomDto>())!;
    }
}
