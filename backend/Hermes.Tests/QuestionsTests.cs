using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Hermes.Api.Auth;
using Hermes.Api.Questions;
using Hermes.Api.Rooms;
using Xunit;

namespace Hermes.Tests;

// Dúvidas (US07, US10, US13): submeter e listar.
public class QuestionsTests : IClassFixture<HermesApiFactory>
{
    private readonly HermesApiFactory _factory;

    public QuestionsTests(HermesApiFactory factory)
    {
        _factory = factory;
    }

    // ---------- POST /api/sessions/{code}/questions ----------

    [Fact]
    public async Task Create_SemToken_Devolve401()
    {
        var response = await _factory.CreateClient()
            .PostAsJsonAsync("/api/sessions/123456/questions", new { text = "Olá?" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Create_AlunoVisivel_Devolve201ComUmVotoEOAutor()
    {
        var owner = await NewUserClientAsync();
        var student = await NewUserClientAsync("Maya Chen");
        var room = await CreateActiveRoomAsync(owner);
        await JoinAsync(student, room.Code, anonymous: false);

        var response = await student.PostAsJsonAsync($"/api/sessions/{room.Code}/questions",
            new { text = "  Porque é que a glicose precisa de uma proteína?  " });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var question = await response.Content.ReadFromJsonAsync<QuestionDto>();
        Assert.NotNull(question);
        Assert.Equal("Porque é que a glicose precisa de uma proteína?", question.Text);
        Assert.Equal("pending", question.Status);
        Assert.Equal(1, question.Votes);
        Assert.Equal("Maya Chen", question.Author);
    }

    [Fact]
    public async Task Create_AlunoAnonimo_AuthorFicaNulo()
    {
        var owner = await NewUserClientAsync();
        var student = await NewUserClientAsync("Maya Chen");
        var room = await CreateActiveRoomAsync(owner);
        await JoinAsync(student, room.Code, anonymous: true);

        var question = await CreateQuestionAsync(student, room.Code, "Posso perguntar?");

        Assert.Null(question.Author);
    }

    [Fact]
    public async Task Create_TextoVazio_Devolve400()
    {
        var owner = await NewUserClientAsync();
        var student = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);
        await JoinAsync(student, room.Code, anonymous: true);

        var response = await student.PostAsJsonAsync($"/api/sessions/{room.Code}/questions", new { text = "   " });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Create_SemTerEntrado_Devolve403()
    {
        var owner = await NewUserClientAsync();
        var stranger = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);

        var response = await stranger.PostAsJsonAsync($"/api/sessions/{room.Code}/questions", new { text = "Posso?" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Create_DoDono_Devolve403()
    {
        var owner = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);

        var response = await owner.PostAsJsonAsync($"/api/sessions/{room.Code}/questions", new { text = "Posso?" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Create_SalaSemSessaoAtiva_Devolve409()
    {
        var owner = await NewUserClientAsync();
        var student = await NewUserClientAsync();
        var room = await CreateRoomAsync(owner);

        var response = await student.PostAsJsonAsync($"/api/sessions/{room.Code}/questions", new { text = "Posso?" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Create_SalaInexistente_Devolve404()
    {
        var student = await NewUserClientAsync();

        var response = await student.PostAsJsonAsync("/api/sessions/000000/questions", new { text = "Posso?" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- GET /api/sessions/{code}/questions ----------

    [Fact]
    public async Task List_DevolveAsDuvidasPendentesEVotedByMeSoParaOAutor()
    {
        var owner = await NewUserClientAsync();
        var first = await NewUserClientAsync();
        var second = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);
        await JoinAsync(first, room.Code, anonymous: true);
        await JoinAsync(second, room.Code, anonymous: true);
        var q1 = await CreateQuestionAsync(first, room.Code, "Primeira?");
        await CreateQuestionAsync(second, room.Code, "Segunda?");

        var list = await first.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{room.Code}/questions");

        Assert.NotNull(list);
        Assert.Equal(2, list.Count);
        Assert.True(list.Single(q => q.Id == q1.Id).VotedByMe);
        Assert.False(list.Single(q => q.Id != q1.Id).VotedByMe);
    }

    [Fact]
    public async Task List_ComoDono_VeOAutorSoQuandoVisivel()
    {
        var owner = await NewUserClientAsync();
        var anonymous = await NewUserClientAsync("Anónimo");
        var visible = await NewUserClientAsync("Visível");
        var room = await CreateActiveRoomAsync(owner);
        await JoinAsync(anonymous, room.Code, anonymous: true);
        await JoinAsync(visible, room.Code, anonymous: false);
        await CreateQuestionAsync(anonymous, room.Code, "Pergunta anónima?");
        await CreateQuestionAsync(visible, room.Code, "Pergunta visível?");

        var list = await owner.GetFromJsonAsync<List<QuestionItemDto>>($"/api/sessions/{room.Code}/questions");

        Assert.NotNull(list);
        Assert.Equal(2, list.Count);
        Assert.Null(list.Single(q => q.Text == "Pergunta anónima?").Author);
        Assert.Equal("Visível", list.Single(q => q.Text == "Pergunta visível?").Author);
        Assert.All(list, q => Assert.False(q.VotedByMe));
    }

    [Fact]
    public async Task List_SemTerEntrado_Devolve403()
    {
        var owner = await NewUserClientAsync();
        var stranger = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);

        var response = await stranger.GetAsync($"/api/sessions/{room.Code}/questions");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task List_ComEstadoInvalido_Devolve400()
    {
        var owner = await NewUserClientAsync();
        var student = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);
        await JoinAsync(student, room.Code, anonymous: true);

        var response = await student.GetAsync($"/api/sessions/{room.Code}/questions?status=xpto");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task List_ComEstadoAnswered_DevolveListaVaziaQuandoNaoHaRespondidas()
    {
        var owner = await NewUserClientAsync();
        var student = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);
        await JoinAsync(student, room.Code, anonymous: true);
        await CreateQuestionAsync(student, room.Code, "Ainda por responder?");

        var list = await student.GetFromJsonAsync<List<QuestionItemDto>>(
            $"/api/sessions/{room.Code}/questions?status=answered");

        Assert.NotNull(list);
        Assert.Empty(list);
    }

    // ---------- helpers ----------

    // Regista um utilizador novo e devolve um cliente já autenticado com o token dele.
    private async Task<HttpClient> NewUserClientAsync(string name = "Teste")
    {
        var client = _factory.CreateClient();
        var register = await client.PostAsJsonAsync("/api/auth/register",
            new { name, email = $"{Guid.NewGuid():N}@hermes.pt", password = "Hermes2026" });
        var auth = await register.Content.ReadFromJsonAsync<AuthResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);
        return client;
    }

    private static async Task<RoomDto> CreateRoomAsync(HttpClient owner)
    {
        var response = await owner.PostAsync("/api/sessions", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RoomDto>())!;
    }

    private static async Task<RoomDto> CreateActiveRoomAsync(HttpClient owner)
    {
        var room = await CreateRoomAsync(owner);
        (await owner.PostAsync($"/api/sessions/{room.Code}/start", null)).EnsureSuccessStatusCode();
        return room;
    }

    private static async Task JoinAsync(HttpClient student, string code, bool anonymous)
    {
        var response = await student.PostAsJsonAsync($"/api/sessions/{code}/join", new { anonymous });
        response.EnsureSuccessStatusCode();
    }

    private static async Task<QuestionDto> CreateQuestionAsync(HttpClient student, string code, string text)
    {
        var response = await student.PostAsJsonAsync($"/api/sessions/{code}/questions", new { text });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<QuestionDto>())!;
    }
}
