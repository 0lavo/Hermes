using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Hermes.Api.Questions;

// Corpo de POST /api/sessions/{code}/questions.
public class CreateQuestionRequest
{
    [Required(ErrorMessage = "Escreve a tua dúvida.")]
    [StringLength(500, ErrorMessage = "A dúvida pode ter no máximo 500 caracteres.")]
    public string Text { get; set; } = string.Empty;
}

// Corpo de PATCH /api/questions/{id}/status. Por agora só se pode marcar como respondida (US06).
public class UpdateQuestionStatusRequest
{
    [Required(ErrorMessage = "Indica o novo estado da dúvida.")]
    [RegularExpression("answered", ErrorMessage = "O estado só pode ser answered.")]
    public string Status { get; set; } = string.Empty;
}

// Uma dúvida como a API a devolve e como o hub a vai enviar (QuestionChanged). É igual para todos os
// clientes da sala, por isso não tem "votedByMe" (esse campo é por utilizador).
// Author vem a null quando a dúvida é anónima.
public record QuestionDto(int Id, string Text, string Status, int Votes, string? Author, DateTime CreatedAt, DateTime? AnsweredAt, bool NeedsClarification);

// Item de GET /api/sessions/{code}/questions: o QuestionDto mais "votedByMe".
public record QuestionItemDto(int Id, string Text, string Status, int Votes, string? Author, DateTime CreatedAt, DateTime? AnsweredAt, bool VotedByMe, bool NeedsClarification);

public class UpdateQuestionClarificationRequest
{
    [JsonRequired]
    public bool NeedsClarification { get; set; }
}

public record QuestionClarificationResponse(int Id, bool NeedsClarification);

// Resposta de PATCH /api/questions/{id}/status: { id, status }, como no contrato.
public record QuestionStatusResponse(int Id, string Status);

// Respostas dos votos: POST devolve { id, votes }; DELETE acrescenta "removed"
// (true quando a dúvida ficou sem votos e saiu da lista).
public record VoteResponse(int Id, int Votes);

public record UnvoteResponse(int Id, int Votes, bool Removed);
