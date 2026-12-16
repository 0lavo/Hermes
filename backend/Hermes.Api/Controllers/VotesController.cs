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

// Votos nas dúvidas (US08, US12). Um participante vota uma vez por dúvida (RNF04) e pode retirar o voto (RF15).
[ApiController]
[Authorize]
[Route("api/questions/{id:int}/votes")]
public class VotesController : ControllerBase
{
    private readonly HermesDbContext _db;
    private readonly IRoomAccessService _access;
    private readonly IRoomNotifier _notifier;

    public VotesController(HermesDbContext db, IRoomAccessService access, IRoomNotifier notifier)
    {
        _db = db;
        _access = access;
        _notifier = notifier;
    }

    // Dá o teu voto à dúvida (RF13). Votar outra vez não faz nada: devolve a contagem atual.
    // O voto entra numa transação Serializable: a dúvida não pode ser respondida nem removida
    // a meio, e o voto não fica gravado numa dúvida que já não aceita votos.
    [HttpPost]
    [EnableRateLimiting(AuthRateLimiting.VotePolicy)]
    [ProducesResponseType(typeof(VoteResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Vote(int id)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await VoteOnceAsync(id, userId.Value);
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
            catch (Exception ex) when (SqlServerErrors.IsUniqueViolation(ex))
            {
                // Duplo clique: a chave primária (QuestionId, ParticipantId) travou o segundo pedido.
                // O voto do primeiro já conta e o primeiro pedido já avisou a sala; devolve-se só a contagem.
                _db.ChangeTracker.Clear();
                var votes = await _db.Votes.CountAsync(v => v.QuestionId == id);
                return Ok(new VoteResponse(id, votes));
            }
        }
    }

    private async Task<IActionResult> VoteOnceAsync(int id, int userId)
    {
        await using var tx = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable)
            : null;

        var (question, participant, error) = await LoadAsync(id, userId);
        if (error is not null)
        {
            return error;
        }

        var alreadyVoted = await _db.Votes.AnyAsync(v => v.QuestionId == id && v.ParticipantId == participant!.Id);
        var inserted = false;
        if (!alreadyVoted)
        {
            _db.Votes.Add(new Vote { QuestionId = id, ParticipantId = participant!.Id });
            await _db.SaveChangesAsync();
            inserted = true;
        }

        var votes = await _db.Votes.CountAsync(v => v.QuestionId == id);
        if (tx is not null)
        {
            await tx.CommitAsync();
        }

        if (inserted)
        {
            await _notifier.QuestionChangedAsync(question!.SessionId, ToDto(question, votes));
        }

        return Ok(new VoteResponse(id, votes));
    }

    // Retira o teu voto (RF15). Sem votos, a dúvida sai da lista ativa (RF16).
    // O delete do voto e a mudança de estado correm na mesma transação: ou ficam os dois aplicados,
    // ou nenhum (nunca uma dúvida com 0 votos ainda "pending"). Serializable para que dois alunos
    // a retirar os últimos votos não leiam ambos "ainda há votos" e deixem a dúvida na lista.
    [HttpDelete]
    // Mesma política do voto: votar e retirar partilham o limite.
    [EnableRateLimiting(AuthRateLimiting.VotePolicy)]
    [ProducesResponseType(typeof(UnvoteResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Unvote(int id)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await UnvoteOnceAsync(id, userId.Value);
            }
            catch (Exception ex) when (SqlServerErrors.IsDeadlock(ex))
            {
                // 1205: dois alunos a retirar os últimos votos ao mesmo tempo, e o SQL Server desfez
                // esta transação. Recarrega-se o estado e repete-se; a repetição vê o estado consolidado.
                _db.ChangeTracker.Clear();
                if (attempt >= 3)
                {
                    return Conflict(new ErrorResponse(
                        "A sala foi alterada ao mesmo tempo por outro pedido. Atualiza e tenta outra vez."));
                }
            }
        }
    }

    // Retira o voto e, se a dúvida ficar sem votos, passa-a a Removed na mesma transação (tudo ou nada).
    // A dúvida é lida dentro da transação: nunca se grava por cima de um estado que outro pedido mudou.
    private async Task<IActionResult> UnvoteOnceAsync(int id, int userId)
    {
        // A transação só existe nos providers relacionais (SQL Server); o InMemory dos testes ignora-a,
        // e lá não há escritas concorrentes para serializar.
        await using var tx = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable)
            : null;

        var (question, participant, error) = await LoadAsync(id, userId);
        if (error is not null)
        {
            return error;
        }

        var vote = await _db.Votes.FirstOrDefaultAsync(v => v.QuestionId == id && v.ParticipantId == participant!.Id);
        if (vote is not null)
        {
            _db.Votes.Remove(vote);
            await _db.SaveChangesAsync();
        }

        var votes = await _db.Votes.CountAsync(v => v.QuestionId == id);
        var removed = votes == 0;
        if (removed && question!.Status != QuestionStatus.Removed)
        {
            question.Status = QuestionStatus.Removed;
            await _db.SaveChangesAsync();
        }

        if (tx is not null)
        {
            await tx.CommitAsync();
        }

        // Os eventos só saem depois do commit: ninguém é avisado de um estado que a BD não gravou.
        if (vote is not null)
        {
            if (removed)
            {
                await _notifier.QuestionRemovedAsync(question!.SessionId, id);
            }
            else
            {
                await _notifier.QuestionChangedAsync(question!.SessionId, ToDto(question, votes));
            }
        }

        return Ok(new UnvoteResponse(id, votes, removed));
    }

    // O mesmo payload que a API devolve e que o hub envia (QuestionChanged): igual para todos os clientes.
    private static QuestionDto ToDto(Question q, int votes) => new(
        q.Id,
        q.Text,
        q.Status.ToString().ToLowerInvariant(),
        votes,
        q.IsAnonymous ? null : q.Author.User.Name,
        q.CreatedAt,
        q.AnsweredAt);

    // Carrega a dúvida e valida que o utilizador é participante da sessão ativa a que ela pertence.
    private async Task<(Question? Question, Participant? Participant, IActionResult? Error)> LoadAsync(int id, int userId)
    {
        var question = await _db.Questions
            .Include(q => q.Session).ThenInclude(s => s.Room)
            .Include(q => q.Author).ThenInclude(p => p.User)
            .FirstOrDefaultAsync(q => q.Id == id);

        if (question is null || question.Status == QuestionStatus.Removed)
        {
            return (null, null, NotFound(new ErrorResponse("Dúvida não encontrada.")));
        }

        var access = await _access.CheckParticipantAsync(question.Session.Room.Code, userId);
        if (access.Result != AccessResult.Allowed)
        {
            return (null, null, ParticipantAccessError(access.Result));
        }

        // Uma dúvida de uma sessão anterior já não existe para quem está na sessão atual.
        if (access.Session!.Id != question.SessionId)
        {
            return (null, null, NotFound(new ErrorResponse("Dúvida não encontrada.")));
        }

        if (question.Status == QuestionStatus.Answered)
        {
            return (null, null, Conflict(new ErrorResponse("Esta dúvida já foi respondida.")));
        }

        return (question, access.Participant, null);
    }

    // Mapeamento do docs/permissoes.md: RoomNotFound → 404, NoActiveSession → 409, NotParticipant → 403.
    private IActionResult ParticipantAccessError(AccessResult result) => result switch
    {
        AccessResult.RoomNotFound => NotFound(new ErrorResponse("Sala não encontrada.")),
        AccessResult.NoActiveSession => Conflict(new ErrorResponse("Esta sala não tem uma sessão ativa.")),
        _ => StatusCode(StatusCodes.Status403Forbidden, new ErrorResponse("Entra na sala antes de participares."))
    };
}
