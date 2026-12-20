# Diagrama de arquitetura (As Built)

Visão dos componentes da `main`. O frontend consome REST e SignalR; o hub só envia eventos (servidor → cliente). O arquivo/histórico (T48) e o OTP/e-mail/revogação de JWT (T50) estão implementados apenas no backend.

```mermaid
flowchart TB
    subgraph Client["Cliente (browser)"]
        subgraph FE["Frontend Vue 3 + TypeScript SPA"]
            Views["Views: Login, Registo, MyRooms, StudentRoom, TeacherDashboard, SessionEnded"]
            Composables["Composables + Stores Pinia"]
            ApiClient["services/api.ts (Axios, Bearer JWT)"]
            SignalRClient["services/signalRService.ts (singleton @microsoft/signalr)"]
            Views --> Composables
            Composables --> ApiClient
            Composables --> SignalRClient
        end
        GoogleId["Google Identity Services (idToken)"]
        Views --> GoogleId
    end

    subgraph Backend["Backend ASP.NET Core 10 (Hermes.Api)"]
        CORS["CORS + auth JWT<br/>OnMessageReceived ?access_token em /hubs<br/>OnTokenValidated valida revogacao"]
        RateLimit["RateLimiter<br/>politicas por IP e por utilizador"]
        Rest["Controllers REST<br/>AuthController + AccountController<br/>SessionsController<br/>QuestionsController + VotesController"]
        Access["IRoomAccessService<br/>CheckOwnerAsync / CheckParticipantAsync"]
        Notifier["IRoomNotifier -> RoomNotifier<br/>grupo session:{sessionId}"]
        Hub["RoomHub /hubs/rooms<br/>JoinRoom / LeaveRoom<br/>JoinRoomRateLimitFilter<br/>RevokedTokenHubFilter"]
        Otp["OtpService + OtpDeliveryService<br/>OtpRequestQueue (fila 256)<br/>OtpAbuseLimiter"]
        Revocation["TokenRevocationService<br/>RevokedTokenNotifier"]
        Email["IEmailSender<br/>ResendEmailSender (producao/Dev)<br/>ConsoleEmailSender (so Dev)"]
        DbContext["HermesDbContext (EF Core 10)"]

        CORS --> RateLimit --> Rest
        Rest --> Access
        Rest --> DbContext
        Rest --> Notifier
        Rest --> Otp
        Rest --> Revocation
        Otp --> Email
        Notifier --> Hub
        Hub --> DbContext
        Hub --> Revocation
        Access --> DbContext
        Otp --> DbContext
        Revocation --> DbContext
        CORS --> Hub
    end

    subgraph Data["Dados e servicos externos"]
        SqlServer[("SQL Server 2022<br/>Users, OneTimeCodes, Rooms, Sessions,<br/>Participants, Questions, Votes")]
        Resend["API Resend (e-mail OTP)"]
        GoogleApi["Google token validation"]
    end

    ApiClient -- "HTTP REST /api/*" --> CORS
    SignalRClient -- "WebSocket/SSE /hubs/rooms<br/>(token ?access_token=)" --> CORS
    Rest -- "valida idToken" --> GoogleApi
    Email -- "HTTPS POST /emails" --> Resend
    DbContext --> SqlServer
    Views -. "sem ecras para OTP, arquivo<br/>ou historico (so backend)" .-> Rest
```

## Camadas e responsabilidades

| Camada | Componentes principais | Papel |
|---|---|---|
| Frontend | Vue 3, Pinia, Router, `services/api.ts`, `services/signalRService.ts` | UI, sessão JWT em `sessionStorage`, REST e subscrição SignalR. Não tem ecrãs de OTP/confirmação/reset, arquivo/restauro/eliminação nem histórico. |
| API REST | `AuthController`, `AccountController`, `SessionsController`, `QuestionsController`, `VotesController` | Única camada de escrita de domínio; validação, autorização e mapeamento HTTP (401/403/404/409/429). |
| Autorização | `IRoomAccessService` | Decide acesso por sala/sessão; o dono nunca é participante; nunca confia na UI. |
| Tempo real | `RoomHub`, `RoomNotifier`, filtros do hub | Só servidor → cliente (`QuestionChanged`, `QuestionRemoved`, `SessionEnded`); grupos por sessão (`session:{id}`); eventos saem depois do commit. |
| OTP / autenticação | `OtpService`, `OtpDeliveryService`, `OtpRequestQueue`, `OtpAbuseLimiter`, `IEmailSender`, `TokenRevocationService`, `RevokedTokenNotifier` | Códigos de 6 dígitos com HMAC-SHA256, envio assíncrono, limites e revogação de JWT (`password_version`). |
| Persistência | `HermesDbContext`, SQL Server 2022 | 7 tabelas, índices únicos e filtrados, conversor UTC, migrações EF Core. |

## Pontos de integração externos

- **Google Identity Services:** o frontend obtém `idToken`; a API valida com `Google:ClientId` e exige `EmailVerified = true`.
- **Resend:** envio real de e-mails OTP por HTTPS; em produção é obrigatório (`Email:Provider=Resend`, `Email:Resend:ApiKey`, `Email:From`). Em Development pode usar-se consola com `Email:Provider=Console`.
- **SQL Server 2022:** contentor `hermes-db` em `127.0.0.1:1433` (`docker-compose.yml`).
