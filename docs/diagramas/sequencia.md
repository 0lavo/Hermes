# Diagramas de sequência (As Built)

Sequências principais da `main`. Os fluxos marcados com **T50** e **T48** existem apenas no backend; o frontend ainda não os apresenta.

## 1. Registo, confirmação de e-mail e login (T50)

```mermaid
sequenceDiagram
    autonumber
    actor U as Utilizador
    participant FE as Frontend (SPA)
    participant AC as AuthController
    participant OC as AccountController
    participant Q as OtpRequestQueue
    participant OD as OtpDeliveryService
    participant OS as OtpService
    participant EM as IEmailSender
    participant DB as SQL Server

    U->>FE: Registo (nome, email, password)
    FE->>AC: POST /api/auth/register
    AC->>DB: Verifica email unico e grava User (EmailConfirmedAt = null)
    AC->>OD: IssueAndSendAsync(EmailConfirmation)
    OD->>OS: IssueAsync
    OS->>DB: Invalida OTP ativos e grava novo OneTimeCode (HMAC-SHA256)
    OD->>EM: SendOtpAsync(codigo de 6 digitos)
    AC-->>FE: 201 MessageResponse (sem token)

    U->>FE: Pede/reenvia confirmacao (email)
    FE->>OC: POST /api/auth/email/request
    OC->>OC: OtpAbuseLimiter.TryAdmitIssue
    OC->>Q: TryEnqueue(email, EmailConfirmation)
    OC-->>FE: 202 generico (com Retry-After se limite)
    Q->>OD: IssueAndSendAsync fora do pedido HTTP
    OD->>OS: IssueAsync
    OS->>DB: Invalida anterior e grava novo OneTimeCode
    OD->>EM: Envia email com o codigo

    U->>FE: Introduz codigo
    FE->>OC: POST /api/auth/email/confirm (email, code)
    OC->>OS: ConfirmEmailAsync
    OS->>DB: Consome OTP e grava EmailConfirmedAt (transacao ReadCommitted)
    OC-->>FE: 200 MessageResponse

    U->>FE: Login (email, password)
    FE->>AC: POST /api/auth/login
    AC->>AC: FailedLoginTracker.TryRegisterAttempt (bloqueio por conta+IP)
    AC->>DB: Le User e verifica BCrypt
    alt EmailConfirmedAt null
        AC-->>FE: 403 Forbidden
    else Confirmado
        AC->>AC: Emite JWT com claim password_version
        AC-->>FE: 200 AuthResponse (user, token)
    end
```

## 2. Recuperação de palavra-passe e revogação de JWT (T50)

```mermaid
sequenceDiagram
    autonumber
    actor U as Utilizador
    participant FE as Frontend (SPA)
    participant OC as AccountController
    participant OS as OtpService
    participant DB as SQL Server
    participant RN as RevokedTokenNotifier
    participant MW as JwtBearer / OnTokenValidated
    participant HF as RevokedTokenHubFilter
    participant HUB as SignalR ligacoes abertas

    U->>FE: Pede codigo de recuperacao
    FE->>OC: POST /api/auth/password/request
    OC-->>FE: 202 generico (enfileira emissao e envio)
    Note over OC,OS: O tipo de conta Google sem password e ignorado sem revelar

    U->>FE: Introduz codigo e nova password
    FE->>OC: POST /api/auth/password/reset (email, code, newPassword)
    OC->>OS: ResetPasswordAsync
    OS->>DB: Consome OTP, atualiza PasswordHash e avanca TokensValidAfterUtc
    OS->>DB: Commit da transacao
    OS->>RN: Publish(userId, novaVersao)
    RN->>HUB: Abort nas ligacoes com password_version antiga
    OC-->>FE: 200 MessageResponse (sem token)

    Note over U,MW: Pedido REST seguinte com JWT antigo
    U->>MW: Authorization Bearer [token antigo]
    MW->>DB: TokenRevocationService compara password_version com TokensValidAfterUtc
    MW-->>U: 401 Unauthorized (token revogado)

    Note over U,HF: Handshake ou invocacao no hub com JWT antigo
    U->>HF: JoinRoom com token antigo
    HF->>DB: Le TokensValidAfterUtc
    HF->>HUB: Abort e HubException "Sessao expirada. Entra novamente."
```

## 3. Criar sala, iniciar sessão e entrar com anonimato

```mermaid
sequenceDiagram
    autonumber
    actor P as Professor (dono)
    actor A as Aluno
    participant API as SessionsController
    participant ACC as IRoomAccessService
    participant DB as SQL Server
    participant HUB as RoomHub

    P->>API: POST /api/sessions {name?}
    API->>DB: Gera codigo de 6 digitos e cria Room (created)
    API-->>P: 201 RoomDto

    P->>API: POST /api/sessions/{code}/start
    API->>ACC: CheckOwnerAsync
    API->>DB: Transacao Serializable + nova Session (EndedAt null)
    API-->>P: 200 RoomDto (active)

    A->>API: POST /api/sessions/{code}/join {anonymous: true}
    API->>DB: Le sala, verifica dono/arquivo/sessao ativa
    API->>DB: Cria/atualiza Participant (IsAnonymous = true)
    API-->>A: 200 JoinResponse {anonymous: true}

    P->>HUB: JoinRoom(code)
    HUB->>ACC: CheckParticipantAsync + CheckOwnerAsync
    HUB->>HUB: AddToGroup session:{sessionId}
    A->>HUB: JoinRoom(code)
    HUB->>ACC: CheckParticipantAsync
    HUB->>HUB: AddToGroup session:{sessionId}

    Note over A,DB: Novo join muda Participant.IsAnonymous, mas nao altera Question.IsAnonymous ja gravado

    P->>API: POST /api/sessions/{code}/end
    API->>DB: Grava Session.EndedAt
    API->>HUB: RoomNotifier.SessionEndedAsync(sessionId, code) apos commit
    HUB-->>P: SessionEnded {code}
    HUB-->>A: SessionEnded {code}
```

## 4. Dúvida, voto, retirar voto e marcar respondida

```mermaid
sequenceDiagram
    autonumber
    actor A as Aluno
    actor P as Professor (dono)
    participant QC as QuestionsController
    participant VC as VotesController
    participant DB as SQL Server
    participant N as RoomNotifier
    participant HUB as SignalR grupo session:{id}

    A->>QC: POST /api/sessions/{code}/questions {text}
    QC->>DB: Transacao Serializable: check participante + Question (IsAnonymous copiado) + Vote do autor
    QC->>DB: Commit
    QC->>N: QuestionChangedAsync(sessionId, QuestionDto) apos commit
    N->>HUB: QuestionChanged (author null se anonima)
    QC-->>A: 201 QuestionDto

    A->>VC: POST /api/questions/{id}/votes
    VC->>DB: Transacao Serializable: valida sessao/duda e insere Vote se ainda nao existir
    VC->>DB: Commit
    VC->>N: QuestionChangedAsync (so se inseriu)
    VC-->>A: 200 VoteResponse {id, votes}

    A->>VC: DELETE /api/questions/{id}/votes
    VC->>DB: Transacao Serializable: remove Vote; se votos = 0, Question.Status = Removed
    VC->>DB: Commit
    alt Duda ficou sem votos
        VC->>N: QuestionRemovedAsync(sessionId, id)
    else Ainda tem votos
        VC->>N: QuestionChangedAsync
    end
    VC-->>A: 200 UnvoteResponse {id, votes, removed}

    P->>QC: PATCH /api/questions/{id}/status {status: "answered"}
    QC->>DB: Transacao Serializable: check dono, status pendente, sessao ativa e votos > 0
    QC->>DB: Grava Status = Answered e AnsweredAt; Commit
    QC->>N: QuestionChangedAsync
    QC-->>P: 200 QuestionStatusResponse
```

Notas:
- `QuestionDto` não leva `votedByMe`; os clientes aplicam o evento e pedem `GET /api/sessions/{code}/questions` para obter `votedByMe`.
- Os pedidos que escrevem em dúvidas/votos repetem após deadlock (1205), até 3 tentativas; se persistir devolvem 409.

## 5. Encerrar, reabrir, isolamento por sessão e reconexão

```mermaid
sequenceDiagram
    autonumber
    actor P as Professor (dono)
    participant API as SessionsController
    participant DB as SQL Server
    participant N as RoomNotifier
    participant OLD as Ligacao da sessao antiga
    participant NEW as Ligacao da sessao nova
    participant FE as Frontend

    P->>API: POST /api/sessions/{code}/end
    API->>DB: Session 1.EndedAt = agora
    API->>N: SessionEndedAsync(session 1)
    N->>OLD: SessionEnded {code}
    OLD->>OLD: Sai do grupo session:1

    P->>API: POST /api/sessions/{code}/start
    API->>DB: Nova Session 2 (EndedAt null)
    API-->>P: 200 RoomDto (active)

    P->>NEW: JoinRoom(code)
    NEW->>DB: CheckParticipantAsync/CheckOwnerAsync devolve Session 2
    NEW->>NEW: AddToGroup session:2
    Note over OLD,NEW: Ligacao da Session 1 continua no grupo session:1 e nao recebe eventos da Session 2 (SEC-07)

    FE->>FE: withAutomaticReconnect e onreconnected
    FE->>NEW: JoinRoom(code) outra vez
    FE->>API: GET /api/sessions/{code} (deteta ended/reaberta)
    FE->>API: GET /api/sessions/{code}/questions (ressincroniza Pending e Answered)
```

## 6. Arquivo, restauro, eliminação e histórico (T48, apenas backend)

```mermaid
sequenceDiagram
    autonumber
    actor P as Professor (dono)
    participant API as SessionsController
    participant ACC as IRoomAccessService
    participant DB as SQL Server

    P->>API: POST /api/sessions/{code}/archive
    API->>ACC: CheckOwnerAsync
    API->>DB: Transacao Serializable: exige sem sessao ativa e grava ArchivedAt
    API-->>P: 200 RoomDto (archived)
    Note over API,DB: Com a sala arquivada, start e join devolvem 409

    P->>API: POST /api/sessions/{code}/restore
    API->>DB: Transacao Serializable: ArchivedAt = null (nao cria sessao)
    API-->>P: 200 RoomDto (created ou ended)

    P->>API: GET /api/sessions/{code}/history
    API->>DB: Sessoes encerradas da sala (contagens)
    API-->>P: 200 SessionSummaryDto[]

    P->>API: GET /api/sessions/{code}/history/{sessionId}
    API->>DB: Duvidas nao removidas, autor null se anonima
    API-->>P: 200 SessionHistoryDto

    P->>API: DELETE /api/sessions/{code}
    API->>DB: Transacao Serializable: exige archived; apaga votos, duvidas, participantes, sessoes e sala
    API-->>P: 204 No Content
```

> O frontend ainda não tem ecrãs para os endpoints desta sequência (T48); estão disponíveis apenas na API.
