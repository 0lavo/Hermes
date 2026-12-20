using System.Net.Http.Headers;
using System.Net.Http.Json;
using Hermes.Api.Auth;
using Hermes.Api.Questions;
using Hermes.Api.Rooms;

namespace Hermes.Tests;

// Atalhos para os testes de integração: utilizadores autenticados, salas e dúvidas.
public static class TestHelpers
{
    // Cria um utilizador já confirmado e devolve um cliente autenticado (login normal).
    public static async Task<HttpClient> NewUserClientAsync(this HermesApiFactory factory, string name = "Teste")
    {
        var (client, _, _, _) = await factory.CreateConfirmedUserAsync(name);
        return client;
    }

    public static async Task<RoomDto> CreateActiveRoomAsync(this HttpClient owner)
    {
        var created = await owner.PostAsync("/api/sessions", null);
        created.EnsureSuccessStatusCode();
        var room = (await created.Content.ReadFromJsonAsync<RoomDto>())!;
        (await owner.PostAsync($"/api/sessions/{room.Code}/start", null)).EnsureSuccessStatusCode();
        return room;
    }

    public static async Task JoinAsync(this HttpClient student, string code, bool anonymous = true)
    {
        var response = await student.PostAsJsonAsync($"/api/sessions/{code}/join", new { anonymous });
        response.EnsureSuccessStatusCode();
    }

    public static async Task<QuestionDto> CreateQuestionAsync(this HttpClient student, string code, string text)
    {
        var response = await student.PostAsJsonAsync($"/api/sessions/{code}/questions", new { text });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<QuestionDto>())!;
    }
}
