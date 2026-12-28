# Frontend — Vue 3 + TypeScript

## Estado atual

O frontend do Hermes está configurado e integrado com o backend .NET para autenticação, gestão e entrada em salas e comunicação em tempo real.

Já permite criar contas, iniciar sessão com email e palavra-passe ou Google, terminar sessão e recuperar a autenticação depois de atualizar a página.

A **US09 — Entrada numa sala e escolha de identidade/anonimato** também está implementada no frontend. Um utilizador autenticado pode introduzir o código de uma sala ativa, escolher como pretende participar e enviar o pedido ao backend.

As páginas de Login e Registo e o modal de entrada numa sala são responsivos e utilizam os componentes visuais do projeto. A página pública apresenta o Hermes e a página **My Rooms** permite listar, criar, iniciar e encerrar salas, bem como aceder ao modal de entrada. A sala do aluno e o dashboard do professor já usam os endpoints de detalhes, dúvidas e votos, com atualização por SignalR.

A **Tarefa 12 — SignalR** disponibiliza um serviço reutilizável para ligação autenticada, gestão de grupos, receção de eventos e reconexão automática. A vista do aluno reutiliza este serviço para acompanhar o encerramento da sessão e atualizar as dúvidas depois de uma reconexão.

A confirmação de e-mail e a recuperação de palavra-passe têm ecrãs próprios (`/verify-email`, `/forgot-password`). O arquivo, restauro, eliminação e exportação CSV de salas arquivadas estão na aba **Archives** de **My Rooms**, e o histórico fica em `/rooms/:code/history`. O dashboard do professor permite marcar dúvidas como respondidas e removê-las. As limitações atuais estão em [docs/limitacoes.md](../docs/limitacoes.md).

## Tecnologias

- Vue 3 + Vite + TypeScript — desenvolvimento do frontend.
- Vue Router — navegação e proteção de rotas.
- Pinia — gestão do estado da autenticação.
- Axios — comunicação HTTP com a API .NET.
- `@microsoft/signalr` — comunicação em tempo real com o backend.
- Tailwind CSS — estilos e responsividade.
- Google Identity Services — autenticação com Google.
- Vitest + Vue Test Utils — testes unitários e de componentes.
- Oxlint, ESLint e Prettier — qualidade e formatação do código.

## Estrutura implementada

| Ficheiro ou pasta | Descrição |
|---|---|
| `src/main.ts` | Inicialização do Vue, Pinia e Router; encerramento do SignalR quando o JWT anterior é removido ou substituído |
| `src/App.vue` | Componente principal da aplicação |
| `src/router/index.ts` | Configuração e proteção de rotas |
| `src/views/HomeHermes.vue` | Página inicial pública |
| `src/views/HomeView.vue` | Página de entrada numa sala e Logout |
| `src/views/MyRooms.vue` | Listagem e gestão de salas, acesso ao modal de entrada e Logout |
| `src/views/StudentRoomView.vue` | Vista do aluno com identidade, tema, lista única e formulário de dúvidas |
| `src/views/SessionEndedView.vue` | Encerramento da sessão e entrada noutra sala |
| `src/views/TeacherDashboardView.vue` | Dashboard do professor, marcação de respostas e remoção de dúvidas |
| `src/views/RoomHistoryView.vue` | Histórico das sessões encerradas de uma sala |
| `src/views/VerifyEmailView.vue` | Confirmação de e-mail por código OTP |
| `src/views/ForgotPasswordView.vue` | Pedido de código e reposição da palavra-passe |
| `src/composables/useRoomQuestions.ts` | Carregamento, ordenação, validação e atualização das dúvidas |
| `src/services/questionService.ts` | Cliente REST de dúvidas e votos, a validar com o backend |
| `src/views/LoginView.vue` | Página de Login |
| `src/views/RegisterView.vue` | Página de Registo |
| `src/views/DesignSystemTest.vue` | Página de testes dos componentes visuais |
| `src/components/ui/` | Componentes reutilizáveis da interface |
| `src/components/auth/GoogleLoginButton.vue` | Botão Google reutilizável |
| `src/components/auth/AccountOtpForm.vue` | Formulário de pedido e confirmação de código OTP |
| `src/components/rooms/JoinRoomModal.vue` | Modal de entrada numa sala e escolha de anonimato (US09) |
| `src/stores/auth.ts` | Estado, recuperação e limpeza da sessão |
| `src/services/api.ts` | Cliente Axios com envio automático do JWT |
| `src/services/authService.ts` | Pedidos aos endpoints de autenticação |
| `src/services/roomService.ts` | Pedidos REST de listagem, criação, início, encerramento e entrada em salas |
| `src/services/signalRService.ts` | Ligação SignalR autenticada, grupos, eventos e recuperação da ligação |
| `src/__tests__/` | Testes unitários e de componentes |
| `.env.example` | Exemplo das variáveis de ambiente |
| `index.html` | HTML principal e carregamento do Google Identity Services |

## Como executar

Antes de iniciar o frontend, é necessário ter:

- Node.js e npm instalados.
- SQL Server em execução através do Docker.
- Backend .NET em execução.

As instruções para iniciar o Docker e a API estão no [README principal](../README.md). Depois de alterações ao esquema da base de dados, pode ser necessário aplicar as migrations do Entity Framework Core.

Na pasta `frontend`:

```bash
npm install
```

Criar o ficheiro `.env` a partir de `.env.example` (em PowerShell, pode utilizar `Copy-Item .env.example .env`) e configurar as variáveis de ambiente.

Iniciar o frontend:

```bash
npm run dev
```

Abrir no navegador:

`http://localhost:5173`

## Configuração das variáveis de ambiente

O ficheiro `frontend/.env` deve conter:

```env
VITE_API_BASE_URL=http://localhost:5187/api
VITE_GOOGLE_CLIENT_ID=COLOCAR_CLIENT_ID_GOOGLE
```

### VITE_API_BASE_URL

Define o endereço da API .NET. Em desenvolvimento, utilizamos `http://localhost:5187/api`.

Se a variável não estiver configurada, o Axios utiliza `/api` como endereço base. Nesse caso, é necessário configurar um proxy ou servir a API no mesmo domínio. O serviço SignalR utiliza o mesmo endereço base, removendo o sufixo `/api` para aceder a `/hubs/rooms`. Se for usado um proxy, este também deve encaminhar `/hubs/rooms` e suportar WebSocket.

### VITE_GOOGLE_CLIENT_ID

Identifica a aplicação Hermes perante o Google. O Client ID utilizado pelo backend encontra-se em `backend/Hermes.Api/appsettings.json` e deve corresponder ao utilizado no frontend.

O Client ID não é um segredo, mas passwords, Client Secrets e outros dados privados nunca devem ser colocados no frontend.

Para a autenticação Google funcionar:

- Utilizar exatamente `http://localhost:5173`.
- Incluir esse endereço nas origens JavaScript autorizadas da Google Cloud.
- Enquanto a aplicação estiver em modo de teste, autorizar a conta Google utilizada.
- Evitar utilizar `127.0.0.1:5173` ou outra porta sem a configurar previamente na Google Cloud.

**Importante:** o ficheiro `.env` está no `.gitignore` e não deve ser enviado para o GitHub.

## Autenticação

### Funcionalidades implementadas

- Login com email e palavra-passe.
- Registo com confirmação de e-mail por código.
- Recuperação de palavra-passe por código.
- Autenticação com Google.
- Logout.
- Proteção de rotas privadas através do Vue Router.
- Persistência do JWT no `sessionStorage`.
- Recuperação dos dados do utilizador através de `GET /api/auth/me`.
- Validação da sessão junto do backend.
- Tratamento de erros de autenticação.
- Páginas de Login e Registo responsivas.

### Páginas disponíveis

| Rota | Descrição | Acesso |
|---|---|---|
| `/login` | Login com email/password ou Google | Público |
| `/register` | Registo com email/password ou Google | Público |
| `/forgot-password` | Pedido de código e redefinição da palavra-passe | Público |
| `/verify-email` | Pedido de código e confirmação do e-mail | Público |
| `/` | Página inicial pública do Hermes | Público |
| `/MyRooms` | Listagem e gestão de salas, aba Archives e modal da US09 | Autenticado |
| `/dashboard/:code` | Dashboard do professor | Autenticado (dono da sala) |
| `/app` | Página de entrada numa sala | Autenticado |
| `/rooms/:code` | Vista do aluno para um código de seis dígitos | Autenticado |
| `/rooms/:code/history` | Histórico de sessões encerradas | Autenticado (dono da sala) |
| `/session-ended` | Sessão encerrada e entrada noutra sala | Autenticado |
| `/test` | Página de testes do Design System | Público, durante o desenvolvimento |

Se um utilizador sem sessão tentar aceder a uma rota privada, será redirecionado para `/login`. As quatro vistas de autenticação encaminham utilizadores com sessão iniciada para `/MyRooms`.

### Endpoints utilizados

| Método | Endpoint | Funcionalidade |
|---|---|---|
| POST | `/api/auth/register` | Criar conta |
| POST | `/api/auth/login` | Iniciar sessão |
| POST | `/api/auth/google` | Autenticar com Google |
| POST | `/api/auth/email/request` | Pedir ou reenviar o código de confirmação |
| POST | `/api/auth/email/confirm` | Confirmar o e-mail |
| POST | `/api/auth/password/request` | Pedir ou reenviar o código de recuperação |
| POST | `/api/auth/password/reset` | Redefinir a palavra-passe |
| GET | `/api/auth/me` | Validar sessão e obter dados do utilizador |

Os pedidos estão centralizados em `src/services/authService.ts`. O cliente Axios, definido em `src/services/api.ts`, acrescenta o cabeçalho `Authorization: Bearer <token>` aos pedidos autenticados quando existe um token. Os pedidos públicos de autenticação seguem sem JWT.

### Login e Registo

As páginas utilizam os componentes reutilizáveis do frontend.

O Registo valida a confirmação da palavra-passe e o comprimento de 8 a 100 caracteres. Após o `201`, abre a vista de confirmação de e-mail sem iniciar sessão. Um login local com credenciais válidas numa conta por confirmar devolve `403` e abre a mesma vista. Nesse caso, é possível pedir um código ou introduzir um código já recebido.

Após a confirmação, o utilizador volta ao Login. Um login bem-sucedido devolve uma resposta semelhante a esta:

```json
{
  "user": {
    "id": 1,
    "name": "Utilizador Exemplo",
    "email": "exemplo@email.com"
  },
  "token": "JWT_DEVOLVIDO_PELO_BACKEND"
}
```

O exemplo é ilustrativo. Os dados do utilizador e o JWT são guardados na store do Pinia; o JWT é também colocado no `sessionStorage`. Depois da autenticação, o utilizador é redirecionado para `/MyRooms`.

### Demonstração local de confirmação e recuperação

1. Arranca o SQL Server e a API em `Development` com a migração `OtpRecuperacaoEmail` aplicada e `Email:Provider=Console`. Segue a configuração do [README da raiz](../README.md#confirmação-de-e-mail-recuperação-de-palavra-passe-e-códigos-otp-issue-80) e arranca o frontend com `npm run dev`.
2. Cria uma conta de teste em `/register`. Na vista de confirmação, introduz o código de seis dígitos que aparece na consola local da API. Confirma que regressas ao Login e só entras nas salas depois de introduzir as credenciais.
3. Termina a sessão. No Login, escolhe «Esqueceste-te da palavra-passe?», pede o código e verifica a mensagem genérica. Lê o código de recuperação na consola local da API, introduz a nova palavra-passe duas vezes e confirma. Verifica que a vista regressa ao Login e que consegues entrar com a nova palavra-passe.
4. Repete um pedido após o intervalo de reenvio e usa o código mais recente emitido pela API. A resposta `202` indica aceitação do pedido. A emissão depende dos limites do servidor e a entrega depende do remetente.

Na demonstração, os códigos aparecem apenas na consola da API. O frontend não os inclui em URLs, armazenamento do navegador ou logs. A T23 repete os dois fluxos no ambiente atualizado.

### Autenticação com Google

O componente `GoogleLoginButton.vue` utiliza Google Identity Services para apresentar o botão oficial Google.

Quando o utilizador escolhe uma conta, o Google devolve um ID token. O frontend envia esse token à API:

```http
POST /api/auth/google
Content-Type: application/json
```

```json
{
  "idToken": "TOKEN_RECEBIDO_DO_GOOGLE"
}
```

O backend valida o token e devolve `{ user, token }`, tal como no Login normal.

O componente Google é reutilizado nas páginas de Login e Registo. O botão adapta a largura ao espaço disponível através de `ResizeObserver`, respeitando os limites do botão oficial Google.

**Nota:** se já existir uma conta com o mesmo email criada através de email/password, a API pode devolver `409 Conflict`. Atualmente, a associação automática entre contas Google e contas existentes não está implementada.

### Gestão da sessão

A autenticação é gerida pela store `useAuthStore`, em `src/stores/auth.ts`.

A store disponibiliza:

- `token` — JWT atual.
- `user` — dados do utilizador autenticado.
- `isAuthenticated` — indica se existe uma sessão validada.
- `setSession(data)` — guarda os dados após autenticação.
- `restoreSession()` — recupera e valida a sessão.
- `logout()` — limpa os dados da sessão.

O JWT é guardado no `sessionStorage`, permitindo manter a sessão após atualizar a página com `F5`.

Quando a aplicação é atualizada:

1. A store recupera o JWT do `sessionStorage`.
2. O Vue Router chama `restoreSession()`, quando necessário.
3. O frontend envia `GET /api/auth/me`.
4. O backend valida o JWT.
5. Se for válido, os dados do utilizador são recuperados.
6. Se o backend devolver `401 Unauthorized`, a sessão é limpa.

Em caso de falha temporária de rede, o token é mantido, mas as rotas privadas ficam bloqueadas até a sessão poder ser validada novamente.

### Logout

O Logout está disponível na interface autenticada. Ao terminar sessão, a store limpa o JWT e os dados do utilizador, remove o token do `sessionStorage` e a interface redireciona para `/login`. O observador em `main.ts` encerra a ligação SignalR e limpa os grupos e subscrições quando o JWT anterior é removido ou substituído.

O endpoint `/api/auth/logout` existe no backend, mas a implementação atual do frontend termina a sessão localmente. O JWT não é revogado no servidor.

## US09 — Entrada numa sala e anonimato

### Funcionalidades implementadas

Na interface autenticada, o botão **Entrar numa sala** abre o componente `JoinRoomModal.vue`, que reutiliza `BaseModal`, `BaseInput` e `BaseButton`.

O formulário permite:

- Introduzir o código numérico de **6 dígitos** (entre `100000` e `999999`).
- Selecionar explicitamente **Mostrar o meu nome** ou **Participar anonimamente**, sem escolha predefinida.
- Validar os campos antes de enviar o pedido.
- Bloquear submissões repetidas enquanto o pedido está pendente.
- Apresentar mensagens de erro para respostas da API e falhas de comunicação.

O `BaseInput` suporta `maxlength` e `inputmode="numeric"`, o que facilita a introdução do código em mobile. A validação do formato é feita no formulário; a API é responsável pela validação efetiva da entrada.

O modal foi ajustado para permitir deslocamento vertical em ecrãs baixos, sem cortar o conteúdo na parte superior. Também reutiliza o comportamento de fecho e gestão de foco do `BaseModal`.

### Endpoint utilizado

O pedido está centralizado em `src/services/roomService.ts`:

```http
POST /api/sessions/{code}/join
Authorization: Bearer <token>
Content-Type: application/json
```

Exemplo de corpo:

```json
{
  "anonymous": true
}
```

Resposta de sucesso:

```json
{
  "anonymous": true
}
```

A resposta contém a opção de anonimato guardada pelo backend. Cada dúvida guarda a escolha ativa no momento da submissão. Alunos e professor veem os nomes dos autores visíveis. As dúvidas anónimas aparecem como **Anonymous** para ambos, mesmo que o autor altere a preferência mais tarde.

Todas as entradas, incluindo a participação anónima, exigem uma conta autenticada.

O dono não pode entrar na própria sala como participante e apenas é possível entrar quando existe uma sessão ativa.

### Tratamento de erros

| Código HTTP | Comportamento no frontend |
|---|---|
| `400` | Indica que os dados enviados são inválidos |
| `401` | Termina a sessão local e redireciona para `/login` |
| `403` | Indica que o dono não pode entrar como participante |
| `404` | Indica que a sala não foi encontrada |
| `409` | Indica que a sala não tem sessão ativa |
| Outros / sem resposta | Apresenta uma mensagem genérica e permite tentar novamente |

Após uma entrada bem-sucedida em **My Rooms**, em **Home** ou na página de sessão encerrada, o aluno segue para `/rooms/:code`. A vista consulta `GET /api/sessions/{code}` para obter o nome da sala, o estado e a identidade guardada, incluindo ao aceder diretamente à rota. O botão **Change** reutiliza o formulário de entrada para atualizar explicitamente a identidade. A mudança aplica-se às próximas dúvidas.

A vista do aluno permite submeter dúvidas até 500 caracteres, votar nas pendentes e retirar votos. O estado individual do voto vem em `votedByMe`. As dúvidas que ficam com zero votos são removidas. Mudar de código reinicia o rascunho e as dúvidas.

`GET /api/sessions` lista as salas de que o utilizador é dono. **My Rooms** ordena-as por `lastActivityAt`, da atividade mais recente para a mais antiga, e apresenta três salas inicialmente após aplicar a ordenação e o filtro, com a opção de expandir a lista. O filtro **Live** exclui salas terminadas.

**Joined Rooms** apresenta as salas onde o utilizador entrou como aluno, obtidas de `GET /api/sessions/joined` e ordenadas por `lastJoinedAt`, da entrada mais recente para a mais antiga. Ambas as listas mantêm a ordenação ao recarregar a página com base nos dados devolvidos pela API.

## Dashboard do professor

A rota `/dashboard/:code` verifica a propriedade da sala com `GET /api/sessions/{code}`, que devolve `anonymous: null` ao dono. O professor pode marcar uma dúvida pendente como respondida com `PATCH /api/questions/{id}/status` e o estado atualiza-se após confirmação. Se a dúvida tiver sido removida entretanto, a lista é atualizada e é apresentado um aviso.

As duas vistas partilham o cabeçalho e o cartão de dúvidas. Cada vista tem uma lista única que apresenta primeiro as pendentes e depois as respondidas. Em cada estado, a ordem é por votos decrescentes e, em caso de empate, pelas mais antigas. Os cartões respondidos têm um fundo cinzento, uma barra verde e um indicador **Answered**.

## Comunicação em tempo real — SignalR (Tarefa 12)

O serviço `src/services/signalRService.ts` centraliza a comunicação em tempo real com o Hub autenticado `/hubs/rooms` do backend. Em desenvolvimento, o endereço é `http://localhost:5187/hubs/rooms`.

### Funcionalidades implementadas

- Autenticação através do JWT existente na store de autenticação.
- Gestão centralizada da ligação e execução sequencial das operações.
- Entrada e saída dos grupos das salas através de `JoinRoom` e `LeaveRoom`.
- Subscrição e cancelamento de subscrições a `SessionEnded`, `QuestionChanged` e `QuestionRemoved`.
- Saída automática do grupo quando é recebido o evento `SessionEnded`.
- Reconexão automática e recuperação dos grupos anteriormente associados.
- Notificação do resultado da recuperação para permitir ressincronização por REST.
- Encerramento automático da ligação no Logout ou substituição do JWT anterior.
- Registo de avisos e erros, sem os logs informativos da ligação que podem apresentar o JWT.

### Interface do serviço

| Função | Descrição |
|---|---|
| `connect()` | Estabelece a ligação autenticada |
| `disconnect()` | Encerra a ligação e limpa grupos e subscrições |
| `joinRoomGroup(code)` | Liga, se necessário, e entra no grupo da sala |
| `leaveRoomGroup(code)` | Sai do grupo da sala |
| `onSessionEnded(handler)` | Subscreve o encerramento de uma sessão e devolve uma função de cancelamento |
| `onRoomQuestionsChanged(handler)` | Subscreve alterações e remoções de dúvidas e devolve uma função de cancelamento |
| `onRoomRecovery(handler)` | Notifica o sucesso ou a falha da recuperação de um grupo e devolve uma função de cancelamento |
| `getConnectionState()` | Devolve o estado atual da ligação |

A entrada no grupo SignalR não substitui a entrada na sessão por REST. O aluno deve primeiro entrar na sessão ativa através de `joinRoom(code, anonymous)`. O backend verifica se o utilizador é dono da sala ou participante da sessão ativa antes de autorizar a entrada no grupo.

### Reconexão e ressincronização

Quando a ligação é interrompida, o serviço tenta reconectar-se e voltar a entrar nos grupos anteriores. O evento de recuperação indica o resultado através de `code`, `recovered` e, em caso de falha, `error`.

As vistas do aluno e do professor removem as subscrições ao sair. Os eventos de dúvidas acionam uma nova consulta REST, incluindo uma leitura adicional quando chegam durante um pedido em curso. Ao recuperar a ligação, as vistas consultam os detalhes e as dúvidas para recuperar alterações ocorridas durante a interrupção. Se a recuperação do grupo falhar, as vistas verificam primeiro o acesso e o estado com `GET /api/sessions/{code}` antes de tentar voltar ao grupo. Uma nova participação na sala exige entrada explícita.

Ao receber `SessionEnded`, o aluno segue para `/session-ended` e pode entrar noutra sala ou voltar a **My Rooms**. O professor regressa a **My Rooms**, com o encerramento registado na atividade recente.

### Teste manual

Com o Docker, backend e frontend em execução, iniciar sessão e utilizar uma sala existente. No caso de um aluno, entrar primeiro na sessão ativa através da interface.

Na consola do navegador (F12), após atualizar a página:

```javascript
const sr = await import('/src/services/signalRService.ts')
const unsubscribeEnded = sr.onSessionEnded(event => console.log('SessionEnded:', event))
const unsubscribeRecovery = sr.onRoomRecovery(event => console.log('Recovery:', event))
await sr.joinRoomGroup('CODIGO_DA_SALA')
sr.getConnectionState()
```

Substituir `CODIGO_DA_SALA` pelo código real. A ligação deverá apresentar `Connected`.

Para testar a reconexão, parar e reiniciar apenas o backend, sem atualizar a página. Confirmar a recuperação do grupo (`recovered: true`) e o estado `Connected`. Para testar o encerramento da sessão, utilizar uma segunda conta e terminar a sessão no professor; o aluno deverá receber `SessionEnded`. Ao fazer Logout, o estado deverá passar para `Disconnected`.

Se o Vite tiver recarregado o serviço por HMR, reiniciar o frontend e atualizar a página antes dos testes, para evitar importar pela consola uma instância diferente da utilizada pela aplicação. Não partilhar logs de rede que contenham JWT.

## Segurança

A autenticação utiliza JWT e proteção de rotas no frontend. A proteção do Vue Router melhora a navegação, mas não substitui as verificações de autenticação e autorização realizadas pelo backend.

No caso da US09, o servidor confirma a existência da sala, a existência de uma sessão ativa, a identidade do participante e a escolha de anonimato guardada. O código de 6 dígitos não deve ser considerado um segredo forte; o backend já aplica limite de 10 pedidos de `join` por minuto por utilizador.

O `sessionStorage` é utilizado nesta fase do desenvolvimento. Como pode ser acedido por JavaScript, não elimina o risco de exposição do token em caso de XSS. O logout limpa a sessão no cliente mas não revoga o JWT no servidor.

A revisão de privacidade e segurança está em [docs/privacidade.md](../docs/privacidade.md). Antes de disponibilizar a aplicação em produção, deverão ser revistas a estratégia de armazenamento dos tokens, a revogação no logout, a CSP e os restantes cabeçalhos de segurança.

## Testes realizados

### Testes manuais

Foram confirmados os seguintes comportamentos:

- Registo de utilizadores através da API e do frontend.
- Login com email/password e com Google.
- Validação das passwords no Registo e tratamento de email já registado.
- Redirecionamento após autenticação e proteção das rotas privadas.
- Logout e bloqueio de acesso após terminar sessão.
- Persistência do JWT após `F5` e recuperação através de `/api/auth/me`.
- Responsividade das páginas de Login e Registo em mobile e desktop.
- Abertura e fecho do modal de entrada numa sala.
- Validação do código e da escolha de identidade no modal.
- Entrada numa sala ativa com uma conta diferente da conta do dono.
- Correção do deslocamento vertical do modal em ecrãs de altura reduzida.
- Ligação WebSocket autenticada e entrada num grupo SignalR.
- Rejeição da entrada num grupo de uma sala inexistente.
- Receção do evento `SessionEnded` na conta do aluno.
- Reconexão automática e recuperação do grupo do professor após reiniciar o backend.
- Desconexão automática no Logout e rejeição de uma nova entrada num grupo sem autenticação.

### Testes automáticos

Os testes do frontend utilizam Vitest e Vue Test Utils. Cobrem a autenticação, o modal de entrada e alteração de identidade, as rotas privadas, a navegação entre salas, o ciclo de vida SignalR, a recuperação REST, o carregamento de dúvidas e a ordenação em **My Rooms**. Os testes usam respostas simuladas da API e uma ligação SignalR simulada e podem correr sem o backend ou o Docker.

### Comandos de verificação

Na pasta `frontend`:

```bash
npx oxlint .
npx eslint . --no-cache
npm run type-check
npm run test:unit -- --run
npm run build
```

## Funcionalidades ainda por melhorar

- Rever a inicialização repetida do Google Identity Services e a configuração das origens autorizadas.
- Alargar os testes aos formulários de Login/Registo e aos Navigation Guards.
- Rever o armazenamento e a renovação dos tokens antes de produção.
- Atualizar `axios` quando o code freeze terminar (aviso `GHSA-26pv-57r2-4g6r`).
- Remover ou restringir a rota `/test` quando deixar de ser necessária.
- Fazer pequenos ajustes de responsividade em larguras extremamente reduzidas.
- Avaliar a eliminação de conta e a exportação de dados pessoais, que ainda não existem.

A lista completa está em [docs/limitacoes.md](../docs/limitacoes.md).

## Notas para a equipa

- A autenticação com email/password e Google está integrada com a API .NET.
- Para executar o frontend, configurar primeiro o ficheiro `.env` e iniciar o backend.
- O Google Client ID deve corresponder ao utilizado pelo backend.
- A página inicial é pública; My Rooms disponibiliza a gestão de salas, o modal de entrada e o Logout.
- As novas páginas privadas devem utilizar `meta: { requiresAuth: true }` no Vue Router.
- Os pedidos à API devem utilizar o cliente Axios de `src/services/api.ts`.
- A comunicação em tempo real deve reutilizar `src/services/signalRService.ts`, sem criar novas ligações independentes nos componentes.
- O backend continua responsável pela validação dos JWT e pelas permissões de acesso.
- O endpoint de entrada numa sala recebe `{ anonymous: boolean }` e devolve a escolha guardada.
- Novas funcionalidades devem reutilizar os componentes existentes sempre que possível.
