using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Hermes.Api.Auth;
using Hermes.Api.Rooms;
using Xunit;

namespace Hermes.Tests;

// Salas e sessões (US03, US09): criar, iniciar, encerrar, entrar e listar.
public class SessionsTests : IClassFixture<HermesApiFactory>
{
    private readonly HermesApiFactory _factory;

    public SessionsTests(HermesApiFactory factory)
    {
        _factory = factory;
    }

    // ---------- POST /api/sessions ----------

    [Fact]
    public async Task Create_SemToken_Devolve401()
    {
        var response = await _factory.CreateClient().PostAsync("/api/sessions", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Create_SemCorpo_CriaSalaComCodigoDe6DigitosENomePorDefeito()
    {
        var owner = await NewUserClientAsync();

        var response = await owner.PostAsync("/api/sessions", null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var room = await response.Content.ReadFromJsonAsync<RoomDto>();
        Assert.NotNull(room);
        Assert.Matches("^[1-9][0-9]{5}$", room.Code);
        Assert.Equal($"Sala {room.Code}", room.Name);
        Assert.Equal("created", room.Status);
    }

    [Fact]
    public async Task Create_ComNome_UsaONome()
    {
        var owner = await NewUserClientAsync();

        var room = await CreateRoomAsync(owner, "LDP - Turma A");

        Assert.Equal("LDP - Turma A", room.Name);
    }

    // ---------- POST /api/sessions/{code}/start ----------

    [Fact]
    public async Task Start_DoDono_AtivaASala_ESegundoStartDevolve409()
    {
        var owner = await NewUserClientAsync();
        var room = await CreateRoomAsync(owner);

        var first = await owner.PostAsync($"/api/sessions/{room.Code}/start", null);
        var second = await owner.PostAsync($"/api/sessions/{room.Code}/start", null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("active", (await first.Content.ReadFromJsonAsync<RoomDto>())!.Status);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Start_DeOutroUtilizador_Devolve403()
    {
        var owner = await NewUserClientAsync();
        var other = await NewUserClientAsync();
        var room = await CreateRoomAsync(owner);

        var response = await other.PostAsync($"/api/sessions/{room.Code}/start", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Start_SalaInexistente_Devolve404()
    {
        var owner = await NewUserClientAsync();

        // Os códigos gerados vão de 100000 a 999999, por isso este nunca existe.
        var response = await owner.PostAsync("/api/sessions/000000/start", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- POST /api/sessions/{code}/end ----------

    [Fact]
    public async Task End_SemSessaoAtiva_Devolve409()
    {
        var owner = await NewUserClientAsync();
        var room = await CreateRoomAsync(owner);

        var response = await owner.PostAsync($"/api/sessions/{room.Code}/end", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task End_DepoisDoStart_EncerraASala_EPodeReabrir()
    {
        var owner = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);

        var end = await owner.PostAsync($"/api/sessions/{room.Code}/end", null);
        var restart = await owner.PostAsync($"/api/sessions/{room.Code}/start", null);

        Assert.Equal(HttpStatusCode.OK, end.StatusCode);
        Assert.Equal("ended", (await end.Content.ReadFromJsonAsync<RoomDto>())!.Status);
        Assert.Equal(HttpStatusCode.OK, restart.StatusCode);
        Assert.Equal("active", (await restart.Content.ReadFromJsonAsync<RoomDto>())!.Status);
    }

    [Fact]
    public async Task End_DeUmAlunoOuDeOutroUtilizador_Devolve403EASalaContinuaAtiva()
    {
        var owner = await NewUserClientAsync();
        var student = await NewUserClientAsync();
        var stranger = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);
        await student.JoinAsync(room.Code);

        var byStudent = await student.PostAsync($"/api/sessions/{room.Code}/end", null);
        var byStranger = await stranger.PostAsync($"/api/sessions/{room.Code}/end", null);

        Assert.Equal(HttpStatusCode.Forbidden, byStudent.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, byStranger.StatusCode);
        // Se algum tivesse encerrado a sala, este end do dono dava 409.
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).StatusCode);
    }

    // ---------- POST /api/sessions/{code}/join ----------

    [Fact]
    public async Task Join_SemAnonymous_Devolve400()
    {
        var owner = await NewUserClientAsync();
        var student = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);

        var response = await student.PostAsJsonAsync($"/api/sessions/{room.Code}/join", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Join_DoDono_Devolve403()
    {
        var owner = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);

        var response = await owner.PostAsJsonAsync($"/api/sessions/{room.Code}/join", new { anonymous = true });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Join_SemSessaoAtiva_Devolve409()
    {
        var owner = await NewUserClientAsync();
        var student = await NewUserClientAsync();
        var room = await CreateRoomAsync(owner);

        var response = await student.PostAsJsonAsync($"/api/sessions/{room.Code}/join", new { anonymous = true });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Join_DuasVezes_AtualizaAEscolha()
    {
        var owner = await NewUserClientAsync();
        var student = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);

        var first = await student.PostAsJsonAsync($"/api/sessions/{room.Code}/join", new { anonymous = true });
        var second = await student.PostAsJsonAsync($"/api/sessions/{room.Code}/join", new { anonymous = false });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True((await first.Content.ReadFromJsonAsync<JoinResponse>())!.Anonymous);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.False((await second.Content.ReadFromJsonAsync<JoinResponse>())!.Anonymous);
    }

    // ---------- GET /api/sessions ----------

    [Fact]
    public async Task MyRooms_DevolveSoAsSalasDoDonoComOEstadoCalculado()
    {
        var owner = await NewUserClientAsync();
        var other = await NewUserClientAsync();
        var created = await CreateRoomAsync(owner);
        var active = await CreateActiveRoomAsync(owner);
        var ended = await CreateActiveRoomAsync(owner);
        (await owner.PostAsync($"/api/sessions/{ended.Code}/end", null)).EnsureSuccessStatusCode();
        await CreateRoomAsync(other);

        var rooms = await owner.GetFromJsonAsync<List<RoomDto>>("/api/sessions");

        Assert.NotNull(rooms);
        var status = rooms.ToDictionary(r => r.Code, r => r.Status);
        Assert.Equal(3, status.Count);
        Assert.Equal("created", status[created.Code]);
        Assert.Equal("active", status[active.Code]);
        Assert.Equal("ended", status[ended.Code]);
    }

    // ---------- GET /api/sessions/{code} ----------

    [Fact]
    public async Task Details_SemToken_Devolve401()
    {
        var owner = await NewUserClientAsync();
        var room = await CreateRoomAsync(owner);

        var response = await _factory.CreateClient().GetAsync($"/api/sessions/{room.Code}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Details_SalaInexistente_Devolve404()
    {
        var user = await NewUserClientAsync();

        var response = await user.GetAsync("/api/sessions/000000");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Details_DoDono_DevolveOEstadoONomeDoProfessorEAnonymousNull()
    {
        var owner = await _factory.NewUserClientAsync("Prof. Ana");
        var room = await CreateRoomAsync(owner, "LDP - Turma A");

        var created = await owner.GetFromJsonAsync<RoomDetailsDto>($"/api/sessions/{room.Code}");
        (await owner.PostAsync($"/api/sessions/{room.Code}/start", null)).EnsureSuccessStatusCode();
        var active = await owner.GetFromJsonAsync<RoomDetailsDto>($"/api/sessions/{room.Code}");

        Assert.Equal(new RoomDetailsDto(room.Code, "LDP - Turma A", "created", "Prof. Ana", null), created);
        Assert.Equal("active", active!.Status);
    }

    [Fact]
    public async Task Details_DoAluno_DevolveAEscolhaDeAnonimato()
    {
        var owner = await _factory.NewUserClientAsync("Prof. Ana");
        var student = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);
        await student.JoinAsync(room.Code, anonymous: false);

        var details = await student.GetFromJsonAsync<RoomDetailsDto>($"/api/sessions/{room.Code}");

        Assert.Equal(new RoomDetailsDto(room.Code, room.Name, "active", "Prof. Ana", false), details);
    }

    [Fact]
    public async Task Details_DoAlunoDepoisDoEnd_DevolveEnded()
    {
        // Reconexão: o aluno perdeu o SessionEnded e o GET diz-lhe que a sala encerrou.
        var owner = await NewUserClientAsync();
        var student = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);
        await student.JoinAsync(room.Code);
        (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();

        var response = await student.GetAsync($"/api/sessions/{room.Code}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var details = await response.Content.ReadFromJsonAsync<RoomDetailsDto>();
        Assert.Equal("ended", details!.Status);
        Assert.True(details.Anonymous);
    }

    [Fact]
    public async Task Details_DeQuemNaoEntrou_Devolve403()
    {
        var owner = await NewUserClientAsync();
        var stranger = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);

        var response = await stranger.GetAsync($"/api/sessions/{room.Code}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Details_AlunoDeUmaSessaoAntigaDepoisDeReabrir_Devolve403()
    {
        // Cada start cria uma sessão nova: quem estava na anterior tem de voltar a entrar.
        var owner = await NewUserClientAsync();
        var student = await NewUserClientAsync();
        var room = await CreateActiveRoomAsync(owner);
        await student.JoinAsync(room.Code);
        (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();
        (await owner.PostAsync($"/api/sessions/{room.Code}/start", null)).EnsureSuccessStatusCode();

        var response = await student.GetAsync($"/api/sessions/{room.Code}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ---------- helpers ----------

    private Task<HttpClient> NewUserClientAsync() => _factory.NewUserClientAsync();

    private static async Task<RoomDto> CreateRoomAsync(HttpClient owner, string? name = null)
    {
        var response = await owner.PostAsJsonAsync("/api/sessions", new { name });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RoomDto>())!;
    }

    private static async Task<RoomDto> CreateActiveRoomAsync(HttpClient owner)
    {
        var room = await CreateRoomAsync(owner);
        (await owner.PostAsync($"/api/sessions/{room.Code}/start", null)).EnsureSuccessStatusCode();
        return room;
    }
}
