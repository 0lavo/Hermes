using Hermes.Api.Questions;
using Microsoft.AspNetCore.SignalR;

namespace Hermes.Api.Hubs;

// Envia os eventos do hub a partir dos controllers, que não estão dentro de uma ligação SignalR.
// O grupo é a sessão e não a sala (ver RoomHub.JoinRoom): depois de encerrar e reabrir a sala,
// as ligações da sessão antiga deixam de receber os eventos da nova (SEC-07).
public interface IRoomNotifier
{
    Task SessionEndedAsync(int sessionId, string code);

    // Dúvida criada ou com os votos alterados. O payload é igual para todos os clientes da sessão.
    Task QuestionChangedAsync(int sessionId, QuestionDto question);

    // A dúvida ficou sem votos e saiu da lista.
    Task QuestionRemovedAsync(int sessionId, int id);
}

public class RoomNotifier : IRoomNotifier
{
    private readonly IHubContext<RoomHub> _hub;

    public RoomNotifier(IHubContext<RoomHub> hub)
    {
        _hub = hub;
    }

    // Nome do grupo SignalR de uma sessão. O RoomHub usa o mesmo.
    public static string SessionGroup(int sessionId) => $"session:{sessionId}";

    public Task SessionEndedAsync(int sessionId, string code) =>
        _hub.Clients.Group(SessionGroup(sessionId)).SendAsync("SessionEnded", new { code });

    public Task QuestionChangedAsync(int sessionId, QuestionDto question) =>
        _hub.Clients.Group(SessionGroup(sessionId)).SendAsync("QuestionChanged", question);

    public Task QuestionRemovedAsync(int sessionId, int id) =>
        _hub.Clients.Group(SessionGroup(sessionId)).SendAsync("QuestionRemoved", new { id });
}
