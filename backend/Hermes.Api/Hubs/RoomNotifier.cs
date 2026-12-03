using Hermes.Api.Questions;
using Microsoft.AspNetCore.SignalR;

namespace Hermes.Api.Hubs;

// Envia os eventos do hub a partir dos controllers, que não estão dentro de uma ligação SignalR.
// O grupo é o código da sala (ver RoomHub.JoinRoom).
public interface IRoomNotifier
{
    Task SessionEndedAsync(string code);

    // Dúvida criada ou com os votos alterados. O payload é igual para todos os clientes da sala.
    Task QuestionChangedAsync(string code, QuestionDto question);

    // A dúvida ficou sem votos e saiu da lista.
    Task QuestionRemovedAsync(string code, int id);
}

public class RoomNotifier : IRoomNotifier
{
    private readonly IHubContext<RoomHub> _hub;

    public RoomNotifier(IHubContext<RoomHub> hub)
    {
        _hub = hub;
    }

    public Task SessionEndedAsync(string code) =>
        _hub.Clients.Group(code).SendAsync("SessionEnded", new { code });

    public Task QuestionChangedAsync(string code, QuestionDto question) =>
        _hub.Clients.Group(code).SendAsync("QuestionChanged", question);

    public Task QuestionRemovedAsync(string code, int id) =>
        _hub.Clients.Group(code).SendAsync("QuestionRemoved", new { id });
}
