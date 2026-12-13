using Hermes.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Hermes.Api.Hubs;

// Tempo real das salas (US14). O hub só envia avisos do servidor para os clientes; as alterações vão por REST.
// Um grupo por sessão (RoomNotifier.SessionGroup): o dono e os participantes recebem os mesmos eventos,
// porque o anonimato já vem resolvido no payload (author = null nas dúvidas anónimas).
// Depois de encerrar e reabrir, uma ligação da sessão antiga não recebe nada da nova (SEC-07).
[Authorize]
public class RoomHub : Hub
{
    private readonly IRoomAccessService _access;

    public RoomHub(IRoomAccessService access)
    {
        _access = access;
    }

    // O cliente chama isto ao ligar e sempre que reconecta: os grupos perdem-se quando a ligação cai.
    // Só entram o dono da sala ou um participante da sessão ativa (RNF05, RNF14).
    public async Task JoinRoom(string code)
    {
        var userId = Context.User?.GetUserId() ?? throw new HubException("Sessão inválida.");

        // Devolve a sessão ativa mesmo a quem não é participante (NotParticipant), e o dono nunca é.
        var access = await _access.CheckParticipantAsync(code, userId);
        if (access.Result == AccessResult.RoomNotFound)
        {
            throw new HubException("Sala não encontrada.");
        }
        if (access.Result == AccessResult.NoActiveSession)
        {
            throw new HubException("Esta sala não tem uma sessão ativa.");
        }
        if (access.Result == AccessResult.NotParticipant
            && (await _access.CheckOwnerAsync(code, userId)).Result != AccessResult.Allowed)
        {
            throw new HubException("Entra na sala antes de receberes as atualizações.");
        }

        var group = RoomNotifier.SessionGroup(access.Session!.Id);
        var roomCode = code.Trim();
        if (Context.Items.TryGetValue(roomCode, out var previous) && previous is string oldGroup && oldGroup != group)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, oldGroup);
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, group);
        // O LeaveRoom recebe o código, por isso guarda-se em que grupo esta ligação entrou por essa sala.
        Context.Items[roomCode] = group;
    }

    public async Task LeaveRoom(string code)
    {
        if (Context.Items.Remove(code.Trim(), out var group) && group is string name)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, name);
        }
    }
}
