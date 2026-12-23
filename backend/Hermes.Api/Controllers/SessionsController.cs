using System.Data;
using System.Security.Cryptography;
using Hermes.Api.Auth;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Hermes.Api.Hubs;
using Hermes.Api.Questions;
using Hermes.Api.Rooms;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Hermes.Api.Controllers;

// Salas e sessões (US03, US09). A rota segue o contrato da API: /api/sessions.
[ApiController]
[Authorize]
[Route("api/sessions")]
public class SessionsController : ControllerBase
{
    private readonly HermesDbContext _db;
    private readonly IRoomAccessService _access;
    private readonly IRoomNotifier _notifier;

    public SessionsController(HermesDbContext db, IRoomAccessService access, IRoomNotifier notifier)
    {
        _db = db;
        _access = access;
        _notifier = notifier;
    }

    // Cria uma sala; quem a cria passa a ser o dono (RF03). Fica "created" até ao start.
    [HttpPost]
    [ProducesResponseType(typeof(RoomDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(
        // Allow: o corpo é opcional, um POST sem corpo também cria a sala.
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CreateRoomRequest? request)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            var code = await NewRoomCodeAsync();
            var name = string.IsNullOrWhiteSpace(request?.Name) ? $"Sala {code}" : request.Name.Trim();

            var room = new Room { Code = code, Name = name, OwnerId = userId.Value };
            _db.Rooms.Add(room);
            try
            {
                await _db.SaveChangesAsync();
                return StatusCode(StatusCodes.Status201Created,
                    new RoomDto(room.Code, room.Name, "created", room.CreatedAt, null, room.CreatedAt));
            }
            catch (Exception ex) when (SqlServerErrors.IsUniqueViolation(ex))
            {
                _db.Entry(room).State = EntityState.Detached;
            }
        }

        return Conflict(new ErrorResponse("Não foi possível gerar um código de sala. Tenta novamente."));
    }

    // As salas de que o utilizador é dono, das mais recentes para as mais antigas ("As minhas salas").
    // Fora do contrato original: acrescentado para a Tarefa 8.
    [HttpGet]
    [ProducesResponseType(typeof(List<RoomDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> MyRooms()
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        // O estado é calculado a partir das sessões, não tem coluna na BD. O arquivo prevalece (T48).
        // Devolve também as arquivadas: o frontend separa-as em "Archives".
        var rooms = await _db.Rooms
            .Where(r => r.OwnerId == userId.Value)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new RoomDto(
                r.Code,
                r.Name,
                r.ArchivedAt != null ? "archived"
                    : !r.Sessions.Any() ? "created"
                    : r.Sessions.Any(s => s.EndedAt == null) ? "active"
                    : "ended",
                r.CreatedAt,
                r.ArchivedAt,
                r.Sessions.Max(s => (DateTime?)(s.EndedAt ?? s.StartedAt)) ?? r.CreatedAt))
            .ToListAsync();

        return Ok(rooms);
    }

    // Salas onde o utilizador entrou como aluno (T14), da entrada mais recente para a mais antiga.
    // As arquivadas não aparecem (o aluno já não pode fazer nada nelas); as eliminadas já não existem.
    [HttpGet("joined")]
    [ProducesResponseType(typeof(List<JoinedRoomDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Joined()
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        // Uma linha por sessão em que entrou; agrupa-se por sala em memória (são poucas por aluno).
        var rows = await _db.Participants
            .Where(p => p.UserId == userId.Value && p.Session.Room.ArchivedAt == null)
            .Select(p => new
            {
                p.Session.Room.Code,
                p.Session.Room.Name,
                OwnerName = p.Session.Room.Owner.Name,
                p.IsAnonymous,
                p.JoinedAt,
                p.SessionId,
                Active = p.Session.Room.Sessions.Any(s => s.EndedAt == null)
            })
            .ToListAsync();

        var rooms = rows
            .GroupBy(r => r.Code)
            .Select(g => g.MaxBy(r => (r.JoinedAt, r.SessionId))!)
            .OrderByDescending(r => r.JoinedAt)
            .Select(r => new JoinedRoomDto(r.Code, r.Name, r.Active ? "active" : "ended", r.OwnerName, r.IsAnonymous, r.JoinedAt))
            .ToList();

        return Ok(rooms);
    }

    // Detalhes de uma sala pelo código, para a vista do aluno e o dashboard,
    // e para ressincronizar depois de uma reconexão ao hub. Vê o dono (sempre) ou um
    // participante da sessão mais recente, ativa ou encerrada: assim um aluno que
    // perdeu o SessionEnded fica a saber que a sala encerrou.
    [HttpGet("{code}")]
    [ProducesResponseType(typeof(RoomDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Details(string code)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var room = await _db.Rooms
            .Include(r => r.Owner)
            .FirstOrDefaultAsync(r => r.Code == code.Trim());
        if (room is null)
        {
            return NotFound(new ErrorResponse("Sala não encontrada."));
        }

        // A sessão mais recente decide o estado e quem é participante. Só pode haver
        // uma ativa e é sempre a última, por isso o estado bate certo com o MyRooms.
        var latest = await _db.Sessions
            .Where(s => s.RoomId == room.Id)
            .OrderByDescending(s => s.Id)
            .FirstOrDefaultAsync();
        var status = room.ArchivedAt != null ? "archived"
            : latest is null ? "created"
            : latest.EndedAt == null ? "active"
            : "ended";

        bool? anonymous = null; // o dono nunca é participante
        if (room.OwnerId != userId.Value)
        {
            var participant = latest is null ? null : await _db.Participants
                .FirstOrDefaultAsync(p => p.SessionId == latest.Id && p.UserId == userId.Value);
            if (participant is null)
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    new ErrorResponse("Entra na sala antes de a consultares."));
            }
            anonymous = participant.IsAnonymous;
        }

        return Ok(new RoomDetailsDto(room.Code, room.Name, status, room.Owner.Name, anonymous));
    }

    // Inicia uma sessão nova na sala (só o dono). Uma sala encerrada pode ser reaberta (RF30):
    // cada start cria uma Session nova, por isso os participantes e as dúvidas não passam de uma para a outra.
    // Uma sala arquivada tem de ser restaurada antes (T48).
    [HttpPost("{code}/start")]
    [ProducesResponseType(typeof(RoomDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public Task<IActionResult> Start(string code) => OwnerTransactionAsync(code, async room =>
    {
        if (room.ArchivedAt is not null)
        {
            return Conflict(new ErrorResponse("Esta sala está arquivada. Restaura-a antes de iniciar uma sessão."));
        }

        if (await _db.Sessions.AnyAsync(s => s.RoomId == room.Id && s.EndedAt == null))
        {
            return Conflict(new ErrorResponse("Esta sala já tem uma sessão ativa."));
        }

        _db.Sessions.Add(new Session { RoomId = room.Id });
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (!IsConcurrentChange(ex))
        {
            // Dois starts ao mesmo tempo: o índice único filtrado (1 sessão ativa por sala) trava o segundo.
            // Só acontece no SQL Server; a BD em memória dos testes não tem esse índice.
            // O deadlock (1205) sobe para o OwnerTransactionAsync: a transação já foi desfeita.
            return Conflict(new ErrorResponse("Esta sala já tem uma sessão ativa."));
        }

        return Ok(new RoomDto(room.Code, room.Name, "active", room.CreatedAt, room.ArchivedAt, await LastActivityAsync(room)));
    });

    // Arquiva a sala (T48): sai de "As minhas salas", mas guarda as sessões, dúvidas, votos e participantes.
    // Só sem sessão ativa. Arquivar outra vez devolve 200 e mantém a data original.
    [HttpPost("{code}/archive")]
    [ProducesResponseType(typeof(RoomDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public Task<IActionResult> Archive(string code) => OwnerTransactionAsync(code, async room =>
    {
        if (room.ArchivedAt is null)
        {
            if (await _db.Sessions.AnyAsync(s => s.RoomId == room.Id && s.EndedAt == null))
            {
                return Conflict(new ErrorResponse("Encerra a sessão ativa antes de arquivar a sala."));
            }

            room.ArchivedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }

        return Ok(new RoomDto(room.Code, room.Name, "archived", room.CreatedAt, room.ArchivedAt, await LastActivityAsync(room)));
    });

    // Restaura uma sala arquivada (T48), sem criar nem reativar sessão: volta a "created" ou "ended".
    // Restaurar uma sala que não está arquivada devolve 200 sem mudar nada.
    [HttpPost("{code}/restore")]
    [ProducesResponseType(typeof(RoomDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public Task<IActionResult> Restore(string code) => OwnerTransactionAsync(code, async room =>
    {
        if (room.ArchivedAt is not null)
        {
            room.ArchivedAt = null;
            await _db.SaveChangesAsync();
        }

        var hasSessions = await _db.Sessions.AnyAsync(s => s.RoomId == room.Id);
        var active = await _db.Sessions.AnyAsync(s => s.RoomId == room.Id && s.EndedAt == null);
        var status = active ? "active" : hasSessions ? "ended" : "created";
        return Ok(new RoomDto(room.Code, room.Name, status, room.CreatedAt, null, await LastActivityAsync(room)));
    });

    // Elimina a sala de vez (T48), e só se estiver arquivada. Apaga as sessões, os participantes, as dúvidas
    // e os votos dela num único SaveChanges: ou desaparece tudo, ou nada. As contas dos utilizadores ficam.
    // O código fica livre para uma sala nova, que não herda nada: quem tinha o código antigo tem de fazer join.
    [HttpDelete("{code}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public Task<IActionResult> Delete(string code) => OwnerTransactionAsync(code, async room =>
    {
        if (room.ArchivedAt is null)
        {
            return Conflict(new ErrorResponse("Só se pode eliminar uma sala arquivada. Arquiva-a primeiro."));
        }

        // Cada linha é marcada para apagar explicitamente: a dúvida e o voto apontam para o participante com
        // Restrict, e a cascata (do EF ou da BD) apagaria o participante antes deles. Com tudo marcado,
        // o EF ordena os DELETE sozinho (votos → dúvidas → participantes → sessões → sala).
        var sessions = await _db.Sessions.Where(s => s.RoomId == room.Id)
            .Include(s => s.Participants)
            .Include(s => s.Questions).ThenInclude(q => q.Votes)
            .ToListAsync();
        var questions = sessions.SelectMany(s => s.Questions).ToList();
        _db.Votes.RemoveRange(questions.SelectMany(q => q.Votes));
        _db.Questions.RemoveRange(questions);
        _db.Participants.RemoveRange(sessions.SelectMany(s => s.Participants));
        _db.Sessions.RemoveRange(sessions);
        _db.Rooms.Remove(room);
        await _db.SaveChangesAsync();
        return NoContent();
    });

    // Histórico da sala (T48, US21): as sessões encerradas, das mais recentes para as mais antigas.
    // Funciona com a sala normal ou arquivada. A sessão ativa não entra: essa vê-se no dashboard.
    [HttpGet("{code}/history")]
    [ProducesResponseType(typeof(List<SessionSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> History(string code)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var access = await _access.CheckOwnerAsync(code, userId.Value);
        if (access.Room is null)
        {
            return OwnerAccessError(access.Result);
        }

        var sessions = await _db.Sessions
            .Where(s => s.RoomId == access.Room.Id && s.EndedAt != null)
            .OrderByDescending(s => s.StartedAt)
            .Select(s => new SessionSummaryDto(
                s.Id,
                s.StartedAt,
                s.EndedAt!.Value,
                s.Participants.Count,
                s.Questions.Count(q => q.Status != QuestionStatus.Removed),
                s.Questions.Count(q => q.Status == QuestionStatus.Answered)))
            .ToListAsync();

        return Ok(sessions);
    }

    // Uma sessão encerrada da sala (T48): as dúvidas com votos, estado de resposta e datas.
    // O nome do autor só sai da base de dados quando a dúvida não é anónima. Não há emails nem ids de utilizador.
    [HttpGet("{code}/history/{sessionId:int}")]
    [ProducesResponseType(typeof(SessionHistoryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SessionHistory(string code, int sessionId)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var access = await _access.CheckOwnerAsync(code, userId.Value);
        if (access.Room is null)
        {
            return OwnerAccessError(access.Result);
        }

        // Tem de ser uma sessão desta sala e já encerrada: um id de outra sala dá 404, como se não existisse.
        var history = await _db.Sessions
            .Where(s => s.Id == sessionId && s.RoomId == access.Room.Id && s.EndedAt != null)
            .Select(s => new SessionHistoryDto(s.Id, s.StartedAt, s.EndedAt!.Value, s.Questions
                .Where(q => q.Status != QuestionStatus.Removed)
                .OrderByDescending(q => q.Votes.Count)
                .ThenBy(q => q.CreatedAt)
                .Select(q => new QuestionDto(
                    q.Id,
                    q.Text,
                    q.Status == QuestionStatus.Answered ? "answered" : "pending",
                    q.Votes.Count,
                    q.IsAnonymous ? null : q.Author.User.Name,
                    q.CreatedAt,
                    q.AnsweredAt,
                    q.NeedsClarification))
                .ToList()))
            .FirstOrDefaultAsync();

        return history is null ? NotFound(new ErrorResponse("Sessão não encontrada.")) : Ok(history);
    }

    // Encerra a sessão ativa (só o dono). A partir daqui não entram alunos, dúvidas nem votos.
    [HttpPost("{code}/end")]
    [ProducesResponseType(typeof(RoomDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> End(string code)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var access = await _access.CheckOwnerAsync(code, userId.Value);
        if (access.Room is null)
        {
            return OwnerAccessError(access.Result);
        }
        var room = access.Room;

        var session = await _db.Sessions.FirstOrDefaultAsync(s => s.RoomId == room.Id && s.EndedAt == null);
        if (session is null)
        {
            return Conflict(new ErrorResponse("Esta sala não tem uma sessão ativa."));
        }

        session.EndedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        // Avisa todos os que estão na sala: os alunos saem do ecrã da sessão.
        await _notifier.SessionEndedAsync(session.Id, room.Code);

        return Ok(new RoomDto(room.Code, room.Name, "ended", room.CreatedAt, room.ArchivedAt, await LastActivityAsync(room)));
    }

    // Um aluno entra na sessão ativa e escolhe se fica anónimo (US09, RF06).
    // A escolha é obrigatória sempre que entra e pode mudar durante a sessão: se já é participante,
    // grava a escolha nova. As dúvidas guardam a escolha do momento em que foram criadas (Question.IsAnonymous).
    [HttpPost("{code}/join")]
    // Os códigos de 6 dígitos são fáceis de enumerar: o limite trava quem anda a adivinhar salas.
    [EnableRateLimiting(AuthRateLimiting.JoinPolicy)]
    [ProducesResponseType(typeof(JoinResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status429TooManyRequests)]
    public Task<IActionResult> Join(string code, JoinRequest request) => RoomTransactionAsync(async () =>
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        // Não usa o CheckParticipantAsync: aqui o participante ainda não existe, é este endpoint que o cria.
        var room = await _db.Rooms.FirstOrDefaultAsync(r => r.Code == code.Trim());
        if (room is null)
        {
            return NotFound(new ErrorResponse("Sala não encontrada."));
        }

        if (room.OwnerId == userId.Value)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                new ErrorResponse("O dono da sala não pode entrar como participante."));
        }

        if (room.ArchivedAt is not null)
        {
            return Conflict(new ErrorResponse("Esta sala está arquivada."));
        }

        var session = await _db.Sessions.FirstOrDefaultAsync(s => s.RoomId == room.Id && s.EndedAt == null);
        if (session is null)
        {
            return Conflict(new ErrorResponse("Esta sala não tem uma sessão ativa."));
        }

        // request.Anonymous nunca é null aqui: o [Required] do JoinRequest já devolveu 400.
        var existing = await _db.Participants
            .FirstOrDefaultAsync(p => p.SessionId == session.Id && p.UserId == userId.Value);
        if (existing is not null)
        {
            existing.IsAnonymous = request.Anonymous!.Value;
            await _db.SaveChangesAsync();
            return Ok(new JoinResponse(existing.IsAnonymous));
        }

        var participant = new Participant
        {
            SessionId = session.Id,
            UserId = userId.Value,
            IsAnonymous = request.Anonymous!.Value
        };
        _db.Participants.Add(participant);
        await _db.SaveChangesAsync();

        return Ok(new JoinResponse(participant.IsAnonymous));
    });

    // Start, archive, restore e delete mudam o estado da sala (T48). Correm numa transação Serializable, e
    // a verificação do dono faz parte dela: dois pedidos ao mesmo tempo (ex.: start + archive) nunca deixam
    // uma sala arquivada com uma sessão ativa. O InMemory dos testes não tem transações nem pedidos concorrentes.
    private Task<IActionResult> OwnerTransactionAsync(string code, Func<Room, Task<IActionResult>> action) =>
        RoomTransactionAsync(async () =>
        {
            var userId = User.GetUserId();
            if (userId is null)
            {
                return Unauthorized();
            }

            var access = await _access.CheckOwnerAsync(code, userId.Value);
            return access.Room is null ? OwnerAccessError(access.Result) : await action(access.Room);
        });

    private async Task<IActionResult> RoomTransactionAsync(Func<Task<IActionResult>> action)
    {
        try
        {
            await using var tx = _db.Database.IsRelational()
                ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable)
                : null;

            var result = await action();
            if (tx is not null)
            {
                await tx.CommitAsync();
            }
            return result;
        }
        catch (Exception ex) when (IsConcurrentChange(ex))
        {
            return Conflict(new ErrorResponse("A sala foi alterada ao mesmo tempo por outro pedido. Atualiza e tenta outra vez."));
        }
    }

    // 1205 = deadlock: o SQL Server desfez esta transação para deixar passar a outra.
    // DbUpdateConcurrencyException = a sala desapareceu entre a leitura e a escrita (eliminada ao mesmo tempo).
    // Percorre a cadeia toda: o EF embrulha o deadlock num InvalidOperationException ("transient failure").
    private static bool IsConcurrentChange(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is DbUpdateConcurrencyException || e is SqlException { Number: 1205 })
            {
                return true;
            }
        }
        return false;
    }

    // Última atividade da sala (T14): o início ou fim de sessão mais recente; sem sessões, a criação.
    private async Task<DateTime> LastActivityAsync(Room room) =>
        await _db.Sessions.Where(s => s.RoomId == room.Id)
            .MaxAsync(s => (DateTime?)(s.EndedAt ?? s.StartedAt)) ?? room.CreatedAt;

    // Mapeamento do docs/permissoes.md: RoomNotFound → 404, NotOwner → 403.
    private IActionResult OwnerAccessError(AccessResult result) => result == AccessResult.RoomNotFound
        ? NotFound(new ErrorResponse("Sala não encontrada."))
        : StatusCode(StatusCodes.Status403Forbidden, new ErrorResponse("Só o dono da sala pode fazer isto."));

    // Código curto e numérico, estilo Kahoot: fácil de ditar e de escrever no telemóvel.
    private async Task<string> NewRoomCodeAsync()
    {
        string code;
        do
        {
            code = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString();
        } while (await _db.Rooms.AnyAsync(r => r.Code == code));
        return code;
    }
}
