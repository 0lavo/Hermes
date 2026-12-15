using System.Net;
using System.Net.Http.Json;
using Hermes.Api.Rooms;
using Xunit;

namespace Hermes.Tests;

// T14: salas onde o aluno entrou (GET /api/sessions/joined) e a última atividade das salas do dono.
public class JoinedRoomsTests : IClassFixture<HermesApiFactory>
{
    private readonly HermesApiFactory _factory;

    public JoinedRoomsTests(HermesApiFactory factory)
    {
        _factory = factory;
    }

    // ---------- GET /api/sessions/joined ----------

    [Fact]
    public async Task Joined_SemToken_Devolve401()
    {
        var response = await _factory.CreateClient().GetAsync("/api/sessions/joined");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Joined_DonoQueNuncaEntrou_DevolveListaVazia()
    {
        var owner = await _factory.NewUserClientAsync();
        await owner.CreateActiveRoomAsync();

        Assert.Empty(await JoinedAsync(owner));
    }

    [Fact]
    public async Task Joined_DuasSalas_DaEntradaMaisRecenteParaAMaisAntiga()
    {
        var owner = await _factory.NewUserClientAsync("Professora Ana");
        var student = await _factory.NewUserClientAsync();
        var first = await owner.CreateActiveRoomAsync();
        var second = await owner.CreateActiveRoomAsync();

        await student.JoinAsync(first.Code, anonymous: true);
        await student.JoinAsync(second.Code, anonymous: false);

        var joined = await JoinedAsync(student);
        Assert.Equal(new[] { second.Code, first.Code }, joined.Select(r => r.Code));
        Assert.All(joined, r => Assert.Equal("Professora Ana", r.OwnerName));
        Assert.All(joined, r => Assert.Equal("active", r.Status));
        Assert.False(joined[0].Anonymous);
        Assert.True(joined[1].Anonymous);
        Assert.True(joined[0].LastJoinedAt >= joined[1].LastJoinedAt);
    }

    [Fact]
    public async Task Joined_SessaoEncerrada_AparecePorEnded()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code);
        await EndAsync(owner, room.Code);

        Assert.Equal("ended", Assert.Single(await JoinedAsync(student)).Status);
    }

    [Fact]
    public async Task Joined_DuasSessoesDaMesmaSala_UmaLinhaComAEscolhaDaUltima()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code, anonymous: true);
        await EndAsync(owner, room.Code);
        (await owner.PostAsync($"/api/sessions/{room.Code}/start", null)).EnsureSuccessStatusCode();
        await student.JoinAsync(room.Code, anonymous: false);

        var only = Assert.Single(await JoinedAsync(student));
        Assert.Equal("active", only.Status);
        Assert.False(only.Anonymous);
    }

    [Fact]
    public async Task Joined_SalaArquivada_DesapareceERestauradaVolta()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code);
        await EndAsync(owner, room.Code);

        (await owner.PostAsync($"/api/sessions/{room.Code}/archive", null)).EnsureSuccessStatusCode();
        Assert.Empty(await JoinedAsync(student));

        (await owner.PostAsync($"/api/sessions/{room.Code}/restore", null)).EnsureSuccessStatusCode();
        Assert.Equal(room.Code, Assert.Single(await JoinedAsync(student)).Code);
    }

    [Fact]
    public async Task Joined_SoMostraAsSalasDoProprioAluno()
    {
        var owner = await _factory.NewUserClientAsync();
        var student = await _factory.NewUserClientAsync();
        var other = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code);

        Assert.Empty(await JoinedAsync(other));
    }

    // ---------- lastActivityAt no RoomDto ----------

    [Fact]
    public async Task LastActivityAt_SemSessoes_EACriacao()
    {
        var owner = await _factory.NewUserClientAsync();
        var created = (await (await owner.PostAsync("/api/sessions", null)).Content.ReadFromJsonAsync<RoomDto>())!;

        Assert.Equal(created.CreatedAt, created.LastActivityAt);
        var listed = (await owner.GetFromJsonAsync<List<RoomDto>>("/api/sessions"))!.Single(r => r.Code == created.Code);
        Assert.Equal(created.CreatedAt, listed.LastActivityAt);
    }

    [Fact]
    public async Task LastActivityAt_DepoisDeEncerrar_EOFimDaSessao_NaRespostaENaLista()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();

        var ended = await EndAsync(owner, room.Code);

        var history = (await owner.GetFromJsonAsync<List<SessionSummaryDto>>($"/api/sessions/{room.Code}/history"))!;
        Assert.Equal(Assert.Single(history).EndedAt, ended.LastActivityAt);
        var listed = (await owner.GetFromJsonAsync<List<RoomDto>>("/api/sessions"))!.Single(r => r.Code == room.Code);
        Assert.Equal(ended.LastActivityAt, listed.LastActivityAt);
        Assert.True(listed.LastActivityAt > listed.CreatedAt);
    }

    [Fact]
    public async Task LastActivityAt_NovaSessao_PassaAOInicioDela()
    {
        var owner = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        var ended = await EndAsync(owner, room.Code);

        var restart = await owner.PostAsync($"/api/sessions/{room.Code}/start", null);
        var started = (await restart.Content.ReadFromJsonAsync<RoomDto>())!;

        Assert.True(started.LastActivityAt > ended.LastActivityAt);
        var listed = (await owner.GetFromJsonAsync<List<RoomDto>>("/api/sessions"))!.Single(r => r.Code == room.Code);
        Assert.Equal(started.LastActivityAt, listed.LastActivityAt);
    }

    private static async Task<List<JoinedRoomDto>> JoinedAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<JoinedRoomDto>>("/api/sessions/joined"))!;

    private static async Task<RoomDto> EndAsync(HttpClient owner, string code)
    {
        var response = await owner.PostAsync($"/api/sessions/{code}/end", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RoomDto>())!;
    }
}
