using System.Data;
using Hermes.Api.Auth;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Hermes.Api.Hubs;
using Hermes.Api.Questions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Hermes.Api.Controllers;

// Dúvidas da sessão ativa (US07, US10, US13, US18). Os votos entram no passo seguinte.
[ApiController]
[Authorize]
public class QuestionsController : ControllerBase
{
    private readonly HermesDbContext _db;
    private readonly IRoomAccessService _access;
    private readonly IRoomNotifier _notifier;

    public QuestionsController(HermesDbContext db, IRoomAccessService access, IRoomNotifier notifier)
    {
        _db = db;
        _access = access;
        _notifier = notifier;
    }

    // Um aluno que entrou na sessão ativa submete uma dúvida. O autor conta como o 1.º voto (RF14)
    // e o anonimato fica copiado para a dúvida nesse momento.
    // A verificação de acesso e a gravação (dúvida + voto do autor) correm na mesma transação:
    // ou fica tudo, ou nada, e a sessão não pode encerrar a meio.
    [HttpPost("api/sessions/{code}/questions")]
    [EnableRateLimiting(AuthRateLimiting.QuestionPolicy)]
    [ProducesResponseType(typeof(QuestionDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Create(string code, CreateQuestionRequest request)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        return await WithDeadlockRetryAsync(() => CreateOnceAsync(code, userId.Value, request));
    }

    private async Task<IActionResult> CreateOnceAsync(string code, int userId, CreateQuestionRequest request)
    {
        await using var tx = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable)
            : null;

        var access = await _access.CheckParticipantAsync(code, userId);
        if (access.Result != AccessResult.Allowed)
        {
            return ParticipantAccessError(access.Result);
        }

        var participant = access.Participant!;
        var question = new Question
        {
            SessionId = participant.SessionId,
            AuthorId = participant.Id,
            IsAnonymous = participant.IsAnonymous,
            Text = request.Text.Trim(),
            Votes = { new Vote { ParticipantId = participant.Id } }
        };

        _db.Questions.Add(question);
        await _db.SaveChangesAsync();

        var authorName = await _db.Users.Where(u => u.Id == userId).Select(u => u.Name).FirstAsync();
        var dto = new QuestionDto(
            question.Id,
            question.Text,
            StatusText(question.Status),
            1,
            question.IsAnonymous ? null : authorName,
            question.CreatedAt,
            question.AnsweredAt,
            question.NeedsClarification);

        if (tx is not null)
        {
            await tx.CommitAsync();
        }

        await _notifier.QuestionChangedAsync(participant.SessionId, dto);

        return StatusCode(StatusCodes.Status201Created, dto);
    }

    // Lista as dúvidas pendentes (por defeito) ou respondidas da sessão ativa, das mais votadas para as menos
    // votadas (RF17). Vê quem é dono da sala ou participante da sessão; o dono recebe sempre votedByMe = false.
    [HttpGet("api/sessions/{code}/questions")]
    [ProducesResponseType(typeof(List<QuestionItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> List(string code, [FromQuery] string? status)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        QuestionStatus wanted;
        switch (status?.Trim().ToLowerInvariant())
        {
            case null:
            case "":
            case "pending":
                wanted = QuestionStatus.Pending;
                break;
            case "answered":
                wanted = QuestionStatus.Answered;
                break;
            default:
                return BadRequest(new ErrorResponse("O estado tem de ser pending ou answered."));
        }

        int sessionId;
        var myParticipantId = 0; // os ids começam em 1, por isso 0 nunca coincide com um voto

        var owner = await _access.CheckOwnerAsync(code, userId.Value);
        if (owner.Result == AccessResult.RoomNotFound)
        {
            return NotFound(new ErrorResponse("Sala não encontrada."));
        }

        if (owner.Result == AccessResult.Allowed)
        {
            var active = await _db.Sessions.FirstOrDefaultAsync(s => s.RoomId == owner.Room!.Id && s.EndedAt == null);
            if (active is null)
            {
                return Conflict(new ErrorResponse("Esta sala não tem uma sessão ativa."));
            }

            sessionId = active.Id;
        }
        else
        {
            var access = await _access.CheckParticipantAsync(code, userId.Value);
            if (access.Result != AccessResult.Allowed)
            {
                return ParticipantAccessError(access.Result);
            }

            sessionId = access.Session!.Id;
            myParticipantId = access.Participant!.Id;
        }

        var rows = await _db.Questions
            .Where(q => q.SessionId == sessionId && q.Status == wanted)
            .OrderByDescending(q => q.Votes.Count)
            .ThenBy(q => q.CreatedAt)
            .Select(q => new
            {
                q.Id,
                q.Text,
                q.Status,
                q.CreatedAt,
                q.AnsweredAt,
                q.NeedsClarification,
                q.IsAnonymous,
                AuthorName = q.Author.User.Name,
                Votes = q.Votes.Count,
                VotedByMe = q.Votes.Any(v => v.ParticipantId == myParticipantId)
            })
            .ToListAsync();

        // O nome só sai da API quando o aluno escolheu ficar visível.
        var items = rows.Select(r => new QuestionItemDto(
            r.Id,
            r.Text,
            StatusText(r.Status),
            r.Votes,
            r.IsAnonymous ? null : r.AuthorName,
            r.CreatedAt,
            r.AnsweredAt,
            r.VotedByMe,
            r.NeedsClarification)).ToList();

        return Ok(items);
    }

    [HttpPatch("api/questions/{id:int}/clarification")]
    [ProducesResponseType(typeof(QuestionClarificationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateClarification(int id, UpdateQuestionClarificationRequest request)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        return await WithDeadlockRetryAsync(() =>
            UpdateClarificationOnceAsync(id, userId.Value, request.NeedsClarification));
    }

    private async Task<IActionResult> UpdateClarificationOnceAsync(int id, int userId, bool needsClarification)
    {
        await using var tx = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable)
            : null;

        var question = await _db.Questions
            .Include(q => q.Session).ThenInclude(s => s.Room)
            .Include(q => q.Author).ThenInclude(p => p.User)
            .FirstOrDefaultAsync(q => q.Id == id);
        if (question is null)
        {
            return NotFound(new ErrorResponse("Dúvida não encontrada."));
        }

        var owner = await _access.CheckOwnerAsync(question.Session.Room.Code, userId);
        if (owner.Result != AccessResult.Allowed)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                new ErrorResponse("Só o dono da sala pode alterar a sinalização de uma dúvida."));
        }

        if (question.Status != QuestionStatus.Pending || question.Session.EndedAt is not null)
        {
            return Conflict(new ErrorResponse("Só é possível sinalizar dúvidas pendentes de uma sessão ativa."));
        }

        var response = new QuestionClarificationResponse(id, needsClarification);
        if (question.NeedsClarification == needsClarification)
        {
            return Ok(response);
        }

        var votes = await _db.Votes.CountAsync(v => v.QuestionId == id);
        question.NeedsClarification = needsClarification;
        await _db.SaveChangesAsync();

        if (tx is not null)
        {
            await tx.CommitAsync();
        }

        await _notifier.QuestionChangedAsync(question.SessionId, new QuestionDto(
            question.Id,
            question.Text,
            StatusText(question.Status),
            votes,
            question.IsAnonymous ? null : question.Author.User.Name,
            question.CreatedAt,
            question.AnsweredAt,
            question.NeedsClarification));

        return Ok(response);
    }

    // O dono da sala marca uma dúvida como respondida (US06): sai das pendentes e passa para as
    // respondidas (US11). Marcar outra vez não faz nada: devolve 200 sem enviar outro evento.
    // A leitura do estado, a verificação do dono e a passagem a Answered correm numa transação
    // Serializable: não se cruza com o último voto a sair (uma respondida nunca fica com 0 votos).
    [HttpPatch("api/questions/{id:int}/status")]
    [ProducesResponseType(typeof(QuestionStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateStatus(int id, UpdateQuestionStatusRequest request)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        return await WithDeadlockRetryAsync(() => UpdateStatusOnceAsync(id, userId.Value));
    }

    private async Task<IActionResult> UpdateStatusOnceAsync(int id, int userId)
    {
        await using var tx = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable)
            : null;

        var question = await _db.Questions
            .Include(q => q.Session).ThenInclude(s => s.Room)
            .Include(q => q.Author).ThenInclude(p => p.User)
            .FirstOrDefaultAsync(q => q.Id == id);
        if (question is null)
        {
            return NotFound(new ErrorResponse("Dúvida não encontrada."));
        }

        var roomCode = question.Session.Room.Code;
        var owner = await _access.CheckOwnerAsync(roomCode, userId);
        if (owner.Result != AccessResult.Allowed)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                new ErrorResponse("Só o dono da sala pode marcar dúvidas como respondidas."));
        }

        if (question.Status == QuestionStatus.Answered)
        {
            return Ok(new QuestionStatusResponse(question.Id, StatusText(question.Status)));
        }

        // UC12: a dúvida ficou sem votos e saiu da lista antes de o professor a marcar.
        if (question.Status == QuestionStatus.Removed)
        {
            return Conflict(new ErrorResponse("Esta dúvida foi removida."));
        }

        if (question.Session.EndedAt is not null)
        {
            return Conflict(new ErrorResponse("A sessão desta dúvida já terminou."));
        }

        // Uma dúvida pendente tem sempre pelo menos o voto do autor. Sem votos (dados antigos ou
        // alterações diretas na BD), não passa a respondida: garante-se a invariante.
        var votes = await _db.Votes.CountAsync(v => v.QuestionId == id);
        if (votes == 0)
        {
            return Conflict(new ErrorResponse("Esta dúvida não tem votos."));
        }

        question.Status = QuestionStatus.Answered;
        question.AnsweredAt = DateTime.UtcNow;
        question.NeedsClarification = false;
        await _db.SaveChangesAsync();

        if (tx is not null)
        {
            await tx.CommitAsync();
        }

        await _notifier.QuestionChangedAsync(question.SessionId, new QuestionDto(
            question.Id,
            question.Text,
            StatusText(question.Status),
            votes,
            question.IsAnonymous ? null : question.Author.User.Name,
            question.CreatedAt,
            question.AnsweredAt,
            question.NeedsClarification));

        return Ok(new QuestionStatusResponse(question.Id, StatusText(question.Status)));
    }

    // O dono remove uma dúvida inadequada (US18): a dúvida sai das listas e os votos são apagados
    // na mesma transação (uma dúvida removida nunca fica com votos). Repetir o DELETE numa dúvida
    // já removida devolve 204 sem enviar outro evento. A sessão tem de estar ativa.
    [HttpDelete("api/questions/{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(int id)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        return await WithDeadlockRetryAsync(() => DeleteOnceAsync(id, userId.Value));
    }

    private async Task<IActionResult> DeleteOnceAsync(int id, int userId)
    {
        await using var tx = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable)
            : null;

        var question = await _db.Questions
            .Include(q => q.Session).ThenInclude(s => s.Room)
            .FirstOrDefaultAsync(q => q.Id == id);
        if (question is null)
        {
            return NotFound(new ErrorResponse("Dúvida não encontrada."));
        }

        var roomCode = question.Session.Room.Code;
        var owner = await _access.CheckOwnerAsync(roomCode, userId);
        if (owner.Result != AccessResult.Allowed)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                new ErrorResponse("Só o dono da sala pode remover dúvidas."));
        }

        if (question.Status == QuestionStatus.Removed)
        {
            return NoContent();
        }

        if (question.Session.EndedAt is not null)
        {
            return Conflict(new ErrorResponse("A sessão desta dúvida já terminou."));
        }

        var votes = await _db.Votes.Where(v => v.QuestionId == id).ToListAsync();
        _db.Votes.RemoveRange(votes);
        question.Status = QuestionStatus.Removed;
        question.NeedsClarification = false;
        await _db.SaveChangesAsync();

        if (tx is not null)
        {
            await tx.CommitAsync();
        }

        await _notifier.QuestionRemovedAsync(question.SessionId, id);

        return NoContent();
    }

    // Os pedidos que escrevem na dúvida repetem depois de um deadlock (1205) e, se o conflito
    // persistir, devolvem 409 em vez de 500. O InMemory dos testes não tem transações nem deadlocks.
    private async Task<IActionResult> WithDeadlockRetryAsync(Func<Task<IActionResult>> action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await action();
            }
            catch (Exception ex) when (SqlServerErrors.IsDeadlock(ex))
            {
                _db.ChangeTracker.Clear();
                if (attempt >= 3)
                {
                    return Conflict(new ErrorResponse(
                        "A sala foi alterada ao mesmo tempo por outro pedido. Atualiza e tenta outra vez."));
                }
            }
        }
    }

    private static string StatusText(QuestionStatus status) => status.ToString().ToLowerInvariant();

    // Mapeamento do docs/permissoes.md: RoomNotFound → 404, NoActiveSession → 409, NotParticipant → 403.
    private IActionResult ParticipantAccessError(AccessResult result) => result switch
    {
        AccessResult.RoomNotFound => NotFound(new ErrorResponse("Sala não encontrada.")),
        AccessResult.NoActiveSession => Conflict(new ErrorResponse("Esta sala não tem uma sessão ativa.")),
        _ => StatusCode(StatusCodes.Status403Forbidden, new ErrorResponse("Entra na sala antes de participares."))
    };
}
