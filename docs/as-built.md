# Divergências As Built (issue #58 / T32)

Documento de apoio à secção **As Built** do relatório da T32 (#57). Descreve as diferenças entre o desenho inicial e a implementação final da `main`.

## 1. Pontos identificados na revisão da T32

| # | Ponto da revisão | Estado implementado (As Built) |
|---|---|---|
| 1 | Utilizador sem perfil fixo de professor ou aluno | `User` não tem papel. Qualquer utilizador autenticado pode criar salas e fica `Room.Owner` (professor nessa sala). Quem entra numa sessão fica `Participant` (aluno). O papel é por sala, não por conta. O dono nunca é participante. |
| 2 | Separação entre `Room` e `Session` | `Room` guarda o código de 6 dígitos, nome, dono e `ArchivedAt`. `Session` representa cada aula (`StartedAt`, `EndedAt`). O estado da sala é derivado (`created`, `active`, `ended`, `archived`) e não é persistido. Reabrir cria uma **nova** `Session`; participantes e dúvidas não transitam. Um índice único filtrado garante uma só sessão ativa por sala. |
| 3 | Participante associado à sessão | `Participant` liga `SessionId` e `UserId`, com índice único `(SessionId, UserId)`. Não há participante ligado diretamente à sala. `Participant.IsAnonymous` guarda a escolha atual do aluno e pode mudar com novo `join`. |
| 4 | `IsAnonymous` armazenado individualmente em cada `Question` | `Question.IsAnonymous` é uma cópia congelada de `Participant.IsAnonymous` no momento da submissão e nunca muda. Mudar de opção depois não revela dúvidas antigas. A migração `AnonimatoPorDuvida` adicionou a coluna `Questions.IsAnonymous` (`bit NOT NULL`, valor por defeito `false`). |
| 5 | Unicidade do voto por participante e dúvida | `Vote` não tem `Id`; a chave primária é composta por `(QuestionId, ParticipantId)`, garantindo um voto por participante e dúvida. A migração `AjustesEsquema` fez esta alteração. O autor da dúvida entra como primeiro voto. |
| 6 | Operações de escrita por REST e notificações por SignalR | Todas as escritas de domínio (salas, sessões, participação, dúvidas, votos, respostas, arquivo) são feitas por REST. O SignalR é só servidor → cliente: `RoomNotifier` emite `QuestionChanged`, `QuestionRemoved` e `SessionEnded` **depois do commit**. O hub apenas gere grupos (`JoinRoom`/`LeaveRoom`). `QuestionDto` não inclui `votedByMe`; esse campo só vem no `GET`. |
| 7 | Isolamento dos grupos SignalR por sessão (T05, #30) | O grupo é `session:{sessionId}`, não o código da sala. `JoinRoom` valida o dono ou um participante da sessão ativa. Depois de encerrar e reabrir, as ligações da sessão antiga continuam no grupo antigo e não recebem eventos da sessão nova (SEC-07). Existem também o `JoinRoomRateLimitFilter` (30 chamadas/minuto por utilizador) e o `RevokedTokenHubFilter` (revogação de JWT no handshake e em cada invocação). |
| 8 | Atualizar diagramas de classes, sequência e arquitetura | Diagramas As Built versionados em `docs/diagramas/classes.md`, `docs/diagramas/sequencia.md` e `docs/diagramas/arquitetura.md` (Mermaid), alinhados com a implementação final. |

## 2. Migração `AnonimatoPorDuvida` — nota de dados

A migração `AnonimatoPorDuvida` foi aplicada num ambiente que continha **exclusivamente dados fictícios de teste**. Não foi necessário migrar dados reais para a nova coluna `Questions.IsAnonymous` (os registos existentes receberam o valor por defeito `false`). Esta alteração deve ser registada nas divergências As Built do relatório.

## 3. Outras divergências face ao desenho inicial

### 3.1 Esquema inicial (`AjustesEsquema`)

- `Vote` deixou de ter `Id` próprio e passou a ter chave primária composta `(QuestionId, ParticipantId)`.
- `Session.Status` foi removido: o estado passou a ser derivado (`EndedAt == null` = ativa), com índice único filtrado `Sessions(RoomId) WHERE [EndedAt] IS NULL`.
- `Room.Code` passou de `nvarchar(10)` para `char(6)` fixo e não-unicode.

### 3.2 Arquivo, restauro, eliminação e histórico de salas (T48, #77)

- **Entidade:** `Room.ArchivedAt` (`datetime2 NULL`, migração `ArquivoDeSalas`). O estado `archived` prevalece sobre `created`/`active`/`ended`.
- **Endpoints:** `POST /api/sessions/{code}/archive`, `POST /api/sessions/{code}/restore`, `DELETE /api/sessions/{code}`, `GET /api/sessions/{code}/history` e `GET /api/sessions/{code}/history/{sessionId}`. Também foi acrescentado `GET /api/sessions/joined` (T14) para as salas onde o aluno entrou.
- **Regras:** arquivar exige o dono e nenhuma sessão ativa; com a sala arquivada, `start` e `join` devolvem 409. Restaurar não cria sessão. Só se elimina uma sala arquivada; a eliminação remove votos, dúvidas, participantes, sessões e sala de forma atómica. O histórico lista apenas sessões encerradas e usa `QuestionDto` (autor `null` nas dúvidas anónimas).
- **Concorrência:** `start`, `archive`, `restore` e `DELETE` correm em transação `Serializable`; conflitos devolvem 409.
- **Frontend (T49):** a aba **Archives** em `MyRooms.vue` permite arquivar, restaurar, eliminar e exportar em CSV as salas arquivadas. A rota `/rooms/:code/history` (`RoomHistoryView.vue`) mostra o histórico das sessões encerradas. O tipo de estado inclui `archived` e o serviço `roomService.ts` tem `getJoinedRooms`, `archiveRoom`, `restoreRoom`, `deleteRoomPermanently` e `getRoomHistory`.

### 3.3 Confirmação de e-mail, recuperação de palavra-passe e códigos OTP (T50, #80)

- **Entidade:** `OneTimeCode` (`Id`, `UserId`, `Purpose`, `CodeHash`, `ExpiresAt`, `Attempts`, `CreatedAt`, `ConsumedAt`) e novos campos em `User`: `EmailConfirmedAt` e `TokensValidAfterUtc` (migração `OtpRecuperacaoEmail`).
- **Códigos:** 6 dígitos, validade de 10 minutos, máximo de 5 tentativas, utilização única. Na BD guarda-se apenas `HMAC-SHA256(chave, userId:finalidade:código)` em hex; a comparação é em tempo constante. A chave vem de `Otp:HmacKey` (`Otp__HmacKey` em produção) e tem de ser diferente de `Jwt:Key`.
- **Finalidades separadas:** `EmailConfirmation` e `PasswordReset`; um código de uma finalidade não serve na outra. O índice único filtrado `OneTimeCodes(UserId, Purpose) WHERE [ConsumedAt] IS NULL` garante no máximo um código ativo por utilizador e finalidade.
- **Endpoints (só backend):** `POST /api/auth/email/request`, `POST /api/auth/email/confirm`, `POST /api/auth/password/request`, `POST /api/auth/password/reset` (em `AccountController`).
- **Fluxo dos pedidos:** `email/request` e `password/request` respondem sempre `202` genérico. A pesquisa da conta, a emissão e o envio correm depois, numa fila em memória (`OtpRequestQueue`, capacidade 256); se a fila estiver cheia ou o limite de IP for excedido, a API devolve `429` com `Retry-After`. Um reinício descarta pedidos em fila. Erros de confirmação/reset usam a mesma mensagem genérica `400`.
- **Registo e login:** o registo local já não devolve token; cria a conta por confirmar e envia OTP de confirmação. O login com password correta de conta não confirmada devolve `403`. Contas Google ficam confirmadas só com `EmailVerified = true`; conflito com conta local continua `409`.
- **Revogação de JWT:** o reset consome o código, atualiza `PasswordHash` e avança `TokensValidAfterUtc` na mesma transação. O JWT passa a incluir o claim `password_version`; REST (`OnTokenValidated`), handshake do hub (`RevokedTokenHubFilter`) e cada invocação do hub exigem a versão atual. Após o commit, o `RevokedTokenNotifier` fecha as ligações SignalR da instância que processou o reset.
- **Limites:** políticas por IP para auth/OTP e o `OtpAbuseLimiter` (5 emissões/900 s por e-mail, 120 por IP, 60 s entre reenvios; 10 verificações falhadas/900 s por e-mail, 180 por IP).
- **Envio:** `IEmailSender` tem `ResendEmailSender` (produção exige `Email:Provider=Resend`, `Email:Resend:ApiKey` e `Email:From` válidos) e `ConsoleEmailSender` (regista os códigos OTP em claro na consola da API em Development com `Email:Provider=Console`, incluindo na demo local). Falhas de envio não alteram a resposta HTTP e são registadas apenas com finalidade, e-mail mascarado e tipo/estado de erro.
- **Frontend (T50):** as rotas `/verify-email` e `/forgot-password` e o componente `AccountOtpForm.vue` cobrem o pedido e a confirmação do código OTP de confirmação de e-mail e de recuperação de palavra-passe. O formulário também aparece quando um login local devolve `403` por e-mail por confirmar.

### 3.4 Outras alterações relevantes

- **Rate limiting por utilizador:** `join` (10/min), criar dúvida (5/min) e votar + retirar voto (60/min) são contados pelo `sub` do JWT; auth/OTP por IP. Valores em `appsettings.json` (`RateLimiting`).
- **Moderação de dúvidas (T17):** o dashboard permite marcar dúvidas como respondidas e removê-las (`DELETE /api/questions/{id}`, US18). A remoção marca a dúvida como `Removed`, apaga os votos e retira-a das listas e do histórico; a linha mantém o texto e o autor. Os fluxos de arquivo, histórico, OTP e moderação têm agora ecrãs e testes no frontend.
- **Revisão de privacidade e limitações (#65):** documento [privacidade.md](privacidade.md) e lista [limitacoes.md](limitacoes.md).
- **Concorrência em dúvidas e votos:** transações `Serializable`, retries de deadlock (até 3) e tratamento de violações de unicidade; conflitos persistentes devolvem `409`.
- **Testes SQL Server:** testes `Category=SqlServer` usam uma base descartável criada pelas migrações, incluindo os fluxos OTP, migração de dados e corridas.

## 4. Texto resumido para colar na secção As Built do Google Doc (T32)

> **Divergências As Built — implementação final**
>
> - **Papéis:** não existe perfil fixo de professor ou aluno; o papel é por sala (`Room.OwnerId` para o dono, `Participant` para alunos). O dono nunca é participante.
> - **`Room` e `Session`:** a sala representa a disciplina/contexto e a sessão representa cada aula. O estado da sala é derivado (`created`, `active`, `ended`, `archived`). Reabrir cria uma nova sessão, sem transitar participantes nem dúvidas. Uma sala tem no máximo uma sessão ativa.
> - **`Participant` por sessão:** cada entrada de um aluno pertence a uma `Session` (único por `(SessionId, UserId)`). `Participant.IsAnonymous` é a escolha atual e pode mudar com novo `join`.
> - **Anonimato por dúvida:** `Question.IsAnonymous` guarda uma cópia congelada da escolha no momento da submissão. A migração `AnonimatoPorDuvida` adicionou a coluna `Questions.IsAnonymous`. Esta migração correu apenas num ambiente com dados fictícios de teste, pelo que não houve migração de dados reais.
> - **Voto único:** `Vote` usa chave primária composta `(QuestionId, ParticipantId)` (migração `AjustesEsquema`), garantindo um voto por participante e dúvida.
> - **REST vs SignalR:** todas as escritas vão por REST; o SignalR é apenas servidor → cliente (`QuestionChanged`, `QuestionRemoved`, `SessionEnded`), emitido depois do commit.
> - **Grupos SignalR por sessão:** o grupo é `session:{sessionId}` (T05). Depois de encerrar e reabrir, as ligações da sessão antiga não recebem eventos da nova.
> - **Arquivo e histórico (T48/T49):** acrescentados `Room.ArchivedAt` e os endpoints de arquivar, restaurar, eliminar e histórico (`archive`, `restore`, `DELETE`, `history`). A eliminação só é permitida em salas arquivadas e remove todos os dados associados. O frontend tem a aba Archives, as ações de arquivo e o ecrã de histórico.
> - **OTP, e-mail e revogação de JWT (T50):** acrescentados a entidade `OneTimeCode` e os campos `User.EmailConfirmedAt` e `User.TokensValidAfterUtc` (migração `OtpRecuperacaoEmail`), os endpoints de confirmação de e-mail e recuperação de palavra-passe, envio por Resend (consola só em desenvolvimento), limites de OTP e revogação de JWT através do claim `password_version`. O frontend tem os ecrãs de confirmação de e-mail e de recuperação de palavra-passe.
> - **Atualização dos diagramas:** diagramas de classes, sequência e arquitetura atualizados para a implementação final em `docs/diagramas/`.
