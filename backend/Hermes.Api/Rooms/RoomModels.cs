using System.ComponentModel.DataAnnotations;
using Hermes.Api.Questions;

namespace Hermes.Api.Rooms;

// Corpo de POST /api/sessions. O nome é opcional: o contrato não o exige, mas ajuda o ecrã "As minhas salas".
public class CreateRoomRequest
{
    [StringLength(100, ErrorMessage = "O nome pode ter no máximo 100 caracteres.")]
    public string? Name { get; set; }
}

// Corpo de POST /api/sessions/{code}/join.
// bool? + [Required]: se "anonymous" não vier no pedido, a API devolve 400 sozinha (RF06: sem valor por defeito).
public class JoinRequest
{
    [Required(ErrorMessage = "Escolhe se queres ficar anónimo ou visível para os colegas.")]
    public bool? Anonymous { get; set; }
}

// Estado da sala como o contrato da API o mostra: "created", "active", "ended" ou "archived" (T48).
// CreatedAt é a data de criação da sala; ArchivedAt é null fora do arquivo.
// LastActivityAt (T14) é o início ou fim de sessão mais recente (sem sessões, a criação): o frontend
// ordena "As minhas salas" por ele, em vez de guardar a atividade em memória.
public record RoomDto(
    string Code, string Name, string Status, DateTime CreatedAt, DateTime? ArchivedAt, DateTime LastActivityAt);

// Item de GET /api/sessions/joined (T14): uma sala onde o utilizador entrou como aluno.
// Status é "active" ou "ended" (uma sala onde alguém entrou já teve sessões). Anonymous é a escolha
// da última sessão em que entrou; LastJoinedAt é quando entrou nessa sessão.
public record JoinedRoomDto(
    string Code, string Name, string Status, string OwnerName, bool Anonymous, DateTime LastJoinedAt);

public record JoinResponse(bool Anonymous);

// Resposta de GET /api/sessions/{code}: o que a vista do aluno e o dashboard precisam para carregar
// a sala e para a ressincronizar depois de uma reconexão. Anonymous é a escolha atual do aluno;
// para o dono vem null, porque ele nunca é participante.
public record RoomDetailsDto(string Code, string Name, string Status, string OwnerName, bool? Anonymous);

// Item de GET /api/sessions/{code}/history (T48): uma sessão encerrada, só com datas e contagens.
// Questions não conta as removidas (sem votos ou removidas pelo dono); AnsweredQuestions conta as respondidas.
public record SessionSummaryDto(
    int Id, DateTime StartedAt, DateTime EndedAt, int Participants, int Questions, int AnsweredQuestions);

// GET /api/sessions/{code}/history/{sessionId} (T48): as dúvidas de uma sessão encerrada, no mesmo
// formato do QuestionDto (author a null nas anónimas). As removidas não entram.
public record SessionHistoryDto(int Id, DateTime StartedAt, DateTime EndedAt, List<QuestionDto> Questions);
