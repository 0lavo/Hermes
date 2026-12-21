# Diagrama de classes (As Built)

Modelo de domínio da `main`, alinhado com `backend/Hermes.Api/Entities/` e `backend/Hermes.Api/Data/HermesDbContext.cs`.

> **Nota de âmbito:** os campos `EmailConfirmedAt`, `TokensValidAfterUtc` e a entidade `OneTimeCode` (T50) existem no modelo e na base de dados. Os fluxos OTP, e também o arquivo/histórico de salas (T48), estão implementados **apenas no backend**; o frontend ainda não os utiliza.

```mermaid
classDiagram
    direction LR

    class User {
        +int Id
        +string Name
        +string Email
        +string? PasswordHash
        +string? GoogleSubject
        +DateTime? EmailConfirmedAt
        +DateTime? TokensValidAfterUtc
        +DateTime CreatedAt
    }

    class OneTimeCode {
        +int Id
        +int UserId
        +OtpPurpose Purpose
        +string CodeHash
        +DateTime ExpiresAt
        +int Attempts
        +DateTime CreatedAt
        +DateTime? ConsumedAt
    }

    class Room {
        +int Id
        +string Code
        +string Name
        +int OwnerId
        +DateTime CreatedAt
        +DateTime? ArchivedAt
    }

    class Session {
        +int Id
        +int RoomId
        +DateTime StartedAt
        +DateTime? EndedAt
    }

    class Participant {
        +int Id
        +int SessionId
        +int UserId
        +bool IsAnonymous
        +DateTime JoinedAt
    }

    class Question {
        +int Id
        +int SessionId
        +int AuthorId
        +bool IsAnonymous
        +string Text
        +QuestionStatus Status
        +DateTime CreatedAt
        +DateTime? AnsweredAt
    }

    class Vote {
        +int QuestionId
        +int ParticipantId
        +DateTime CreatedAt
    }

    class OtpPurpose {
        <<enumeration>>
        EmailConfirmation
        PasswordReset
    }

    class QuestionStatus {
        <<enumeration>>
        Pending
        Answered
        Removed
    }

    User "1" --> "0..*" OneTimeCode : possui
    User "1" --> "0..*" Room : Owner
    User "1" --> "0..*" Participant : participa
    Room "1" --> "0..*" Session : contem
    Session "1" --> "0..*" Participant : tem
    Session "1" --> "0..*" Question : recebe
    Participant "1" --> "0..*" Question : Author
    Question "1" --> "0..*" Vote : recebe
    Participant "1" --> "0..*" Vote : vota
    OneTimeCode ..> OtpPurpose
    Question ..> QuestionStatus
```

## Regras do modelo

- **Sem papel fixo:** `User` não tem campo professor/aluno. Quem cria a sala é `Room.OwnerId` (professor nessa sala); quem entra fica `Participant` (aluno). O dono nunca é participante.
- **`Room` vs `Session`:** uma sala tem várias sessões (aulas). `Session.EndedAt == null` significa sessão ativa; o índice único filtrado `Sessions(RoomId) WHERE [EndedAt] IS NULL` garante uma só sessão ativa por sala. Reabrir cria uma **nova** `Session`; participantes e dúvidas não transitam.
- **Estado derivado:** `created` (sem sessões), `active` (sessão ativa), `ended` (todas encerradas); `archived` (`Room.ArchivedAt != null`) prevalece sobre os outros.
- **Anonimato por dúvida:** `Participant.IsAnonymous` é a escolha atual do aluno e pode mudar com novo `join`; `Question.IsAnonymous` é uma cópia congelada dessa escolha no momento da submissão.
- **Voto único:** `Vote` não tem `Id`; a PK composta `(QuestionId, ParticipantId)` garante um voto por participante e dúvida. O autor entra como primeiro voto.
- **Participante único por sessão:** índice único `Participants(SessionId, UserId)`.
- **OTP ativo único:** índice único filtrado `OneTimeCodes(UserId, Purpose) WHERE [ConsumedAt] IS NULL`; `CodeHash` guarda apenas HMAC-SHA256 em hex (64 caracteres).
- **Datas:** todas em UTC; `UtcDateTimeConverter` garante o `Z` no JSON.
