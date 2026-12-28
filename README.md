# Hermes — Radar de Dúvidas em Tempo Real

Aplicação web para os alunos sinalizarem dúvidas durante a aula em tempo real, com a opção de participar anonimamente. O professor cria uma sala, os alunos entram com o código, submetem dúvidas e votam, e o professor acompanha tudo num dashboard.

**Equipa:** João Borges, Olavo Moreira, Diogo Pimenta, Maria Giulia Barbosa

Projeto da UC Laboratório de Programação (22356), ISLA Gaia, 2026/2027.

> Estado: Sprint 3 (documentação, revisão de privacidade e preparação da entrega). Limitações conhecidas em [docs/limitacoes.md](docs/limitacoes.md) e revisão de privacidade em [docs/privacidade.md](docs/privacidade.md).

## Tecnologias

- Frontend: Vue 3 + TypeScript + Vite, Pinia, Vue Router e Tailwind CSS
- Backend: C# + .NET 10 (API REST + SignalR para o tempo real)
- Base de dados: SQL Server (em Docker), com Entity Framework Core 10
- Controlo de versões: Git + GitHub

## Estrutura do repositório

```text
Hermes/
├── backend/
│   ├── Hermes.Api/         API (Entities, Data, Migrations, Controllers)
│   ├── Hermes.Tests/       testes
│   └── dotnet-tools.json   ferramentas do projeto (dotnet-ef)
├── frontend/               aplicação Vue + TypeScript
├── docs/                   documentação (modelo de dados, API, testes)
├── docker-compose.yml      SQL Server para desenvolvimento
├── docker-compose.demo.yml aplicação completa em contentores (ambiente de teste)
└── .env.example            modelo das variáveis de ambiente
```

## Pré-requisitos

- Git (com acesso ao repositório)
- .NET SDK 10
- Node.js 22.18 ou superior (para o frontend)
- Docker (Docker Desktop ou Docker Engine) com `docker compose`

## Como arrancar

1. Clonar o repositório:

   ```bash
   git clone git@github.com:0lavo/Hermes.git
   cd Hermes
   ```

2. Criar o ficheiro de ambiente e arrancar a base de dados:

   ```bash
   cp .env.example .env
   # editar o .env e definir MSSQL_SA_PASSWORD=...
   docker compose up -d
   ```

   Definir `MSSQL_SA_PASSWORD` no `.env` **antes** de arrancar o contentor: a password tem de cumprir a política do SQL Server (8 ou mais caracteres, com maiúsculas, minúsculas e números) e ser só desta máquina. O ficheiro `.env` não vai para o Git. A base de dados fica disponível em `127.0.0.1:1433`.

   Não colocar passwords reais em commits.

3. Guardar os segredos do backend fora do repositório (user secrets):

   ```bash
   dotnet user-secrets set "ConnectionStrings:Default" "Server=127.0.0.1,1433;Database=Hermes;User Id=sa;Password=<password do .env>;TrustServerCertificate=True" --project backend/Hermes.Api
   dotnet user-secrets set "Jwt:Key" "$(openssl rand -base64 48)" --project backend/Hermes.Api
   dotnet user-secrets set "Otp:HmacKey" "$(openssl rand -base64 48)" --project backend/Hermes.Api
   dotnet user-secrets set "Email:Provider" "Console" --project backend/Hermes.Api
   ```

   No Windows o `openssl` pode não estar instalado. Em Git Bash já vem incluído; em PowerShell, gerar a chave com o .NET:

   ```powershell
   $key = New-Object byte[] 48
   [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($key)
   dotnet user-secrets set "Jwt:Key" ([Convert]::ToBase64String($key)) --project backend/Hermes.Api
   ```

   Os valores ficam em `~/.microsoft/usersecrets/`, fora do repositório; o `appsettings.Development.json` não guarda segredos e a API não arranca sem eles. A chave JWT e a chave HMAC dos códigos OTP são geradas por cada developer: nunca reutilizar uma chave que já tenha estado no Git. Para outra configuração de base de dados existe também a variável de ambiente `ConnectionStrings__Default`. `Otp:HmacKey` tem de ter no mínimo 32 caracteres; `Email:Provider=Console` ativa explicitamente o remetente de consola (só em Development/demo local; imprime o código OTP na consola, sem serviço de e-mail externo). Para usar envio real em desenvolvimento, definir `Email:Provider=Resend`, `Email:Resend:ApiKey` e `Email:From` nos user secrets.

4. Instalar as ferramentas do projeto e criar as tabelas:

   ```bash
   cd backend
   dotnet tool restore
   dotnet ef database update --project Hermes.Api
   ```

   O primeiro comando instala o `dotnet-ef` na versão fixada no repositório. O segundo cria a base de dados `Hermes` e as respetivas tabelas.

   Repetir o segundo comando sempre que alguém acrescentar uma migração (depois de um `git pull`).

5. Compilar e correr a API (dentro de `backend/`):

   ```bash
   dotnet build
   dotnet run --project Hermes.Api --launch-profile http
   ```

   O endereço da API aparece no terminal.

   A interface Swagger (apenas em desenvolvimento) fica em http://localhost:5187/swagger.

6. Correr os testes (dentro de `backend/`):

   ```bash
   dotnet test
   ```

7. Iniciar o frontend (a partir da raiz do repositório):

   ```bash
   cd frontend
   cp .env.example .env
   npm install
   npm run dev
   ```

   Antes de iniciar, configurar o Google Client ID no ficheiro `frontend/.env`.

   O frontend fica disponível em http://localhost:5173.

## Ambiente de teste em contentores (servidor local)

Corre a aplicação completa num PC para testes com utilizadores e demonstrações. Basta ter Docker com `docker compose`. O diagrama de implantação, as versões e as variáveis estão no [guia de implantação](docs/implantacao.md).

```text
browser ──HTTP──> web (Caddy, porta 8080) ──/api e /hubs──> api (.NET 10) ──> db (SQL Server 2022)
                  └─ serve o frontend                        migrate: cria e atualiza as tabelas antes de a API arrancar
```

1. Criar o `.env` (ver `.env.example`) com `MSSQL_SA_PASSWORD`, `DEMO_JWT_KEY` e `DEMO_OTP_KEY`. As duas chaves são diferentes uma da outra e têm 32 ou mais caracteres (por exemplo, `openssl rand -base64 48`).

2. Arrancar:

   ```bash
   docker compose -f docker-compose.demo.yml up -d --build
   ```

3. Abrir `http://localhost:8080` no próprio PC. Por defeito, só o Caddy publica uma porta e fica ligado a `127.0.0.1`. Para acesso de outros equipamentos, seguir os passos abaixo antes de arrancar.

4. Não são enviados e-mails: o código de confirmação sai nos logs, com o e-mail mascarado (`a***@exemplo.pt`). Registar um participante de cada vez para não trocar códigos.

   ```bash
   docker compose -f docker-compose.demo.yml logs -f api
   ```

5. Parar com `docker compose -f docker-compose.demo.yml down`. O volume `hermes-demo_sqldata` mantém os dados.

A API corre em `Development` e usa HTTP, pelo que as passwords circulam em claro na rede e os erros internos podem mostrar detalhes técnicos. Usar só contas e dados de teste. O login com Google está disponível em `localhost` com `VITE_GOOGLE_CLIENT_ID`. Em **My Rooms**, o botão de copiar o código da sala exige `localhost` ou HTTPS. Para publicação real, ver [Produção](#produção).

### Acesso numa rede privada controlada

Usar uma LAN privada e isolada, com apenas os equipamentos autorizados. Manter a porta sem encaminhamento no router e sem túneis públicos. No `.env`, definir `HERMES_BIND_IP` com o IPv4 privado da interface do PC nessa rede (ver `ipconfig`). Manter `127.0.0.1` para testes locais e evitar `0.0.0.0`, que publica em todas as interfaces.

No Windows com Docker Desktop, confirmar que a interface está no perfil `Private`, com bloqueio de ligações de entrada por defeito, e que nenhuma regra mais abrangente permite essa porta ou o processo do Docker Desktop. Remover a regra antiga `Hermes demo` se tiver sido criada. Criar a regra num PowerShell como administrador, substituindo os endereços, a interface e a porta pelos valores da rede e do `.env`:

```powershell
New-NetFirewallRule -Name 'HermesDemoPrivate' -DisplayName 'Hermes demo (rede privada)' `
  -Direction Inbound -Action Allow -Protocol TCP -Profile Private `
  -InterfaceAlias 'Ethernet' -LocalAddress 192.168.50.10 -LocalPort 8080 `
  -RemoteAddress 192.168.50.21,192.168.50.22
```

Usar os IPs dos equipamentos autorizados ou o CIDR da rede isolada, se todos os seus equipamentos estiverem autorizados. Em Linux, aplicar a restrição de origem também ao tráfego encaminhado para o Docker (`DOCKER-USER` quando se usa iptables). O Docker pode encaminhar a porta publicada antes de as regras do UFW se aplicarem. [Firewall no Windows](https://learn.microsoft.com/powershell/module/netsecurity/new-netfirewallrule) · [Firewall no Docker](https://docs.docker.com/engine/network/packet-filtering-firewalls/)

Antes da sessão, confirmar que o URL `http://<HERMES_BIND_IP>:<HERMES_PORT>` abre num equipamento autorizado e fica inacessível a partir de uma origem fora da lista. No fim, executar `docker compose -f docker-compose.demo.yml down`, remover a regra com `Remove-NetFirewallRule -Name 'HermesDemoPrivate'` e repor `HERMES_BIND_IP=127.0.0.1`.

A API aceita `X-Forwarded-For` e `X-Forwarded-Proto` apenas do IP do Caddy na rede Docker `proxy`. O Caddy usa o IP da ligação que recebe para encaminhar o pedido. Se o host ou o Docker Desktop agregar os clientes sob um único IP, esses clientes partilham o limite. Confirmar a distinção de IPs no host escolhido antes de depender de limites separados numa sessão em rede. Se a sub-rede `172.30.98.0/29` colidir com uma rede do host, ajustar no Compose a sub-rede, o intervalo de atribuição dinâmica e o endereço fixo do Caddy, que deve ficar fora desse intervalo. [Cabeçalhos no Caddy](https://caddyserver.com/docs/caddyfile/directives/reverse_proxy#headers) · [Rede no Docker Desktop](https://docs.docker.com/desktop/features/networking/)

### Rollback da demo

1. Antes de atualizar, registar a revisão a funcionar (`git rev-parse HEAD`) e guardar o `.env` e o backup em local protegido. Numa shell Bash (por exemplo, Git Bash no Windows), parar `web` e `api`, mantendo `db` em execução, para que o backup inclua todas as escritas da sessão:

   ```bash
   docker compose -f docker-compose.demo.yml stop web api
   docker compose -f docker-compose.demo.yml exec -T db sh -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b' <<'SQL'
   BACKUP DATABASE [Hermes] TO DISK = N'/var/opt/mssql/hermes-pre-update.bak' WITH COPY_ONLY, INIT, CHECKSUM;
   GO
   SQL
   docker compose -f docker-compose.demo.yml cp db:/var/opt/mssql/hermes-pre-update.bak ./hermes-pre-update.bak
   ```

2. Se a atualização falhar, executar `docker compose -f docker-compose.demo.yml down` na revisão atual para parar a stack e preservar o volume. Abrir a revisão anterior num checkout separado, copiar para lá o `.env` guardado e manter o nome de projeto Compose `hermes-demo` para voltar a usar o mesmo volume.
3. Se a atualização tiver aplicado migrações incompatíveis, arrancar só a BD na revisão anterior (`docker compose -f docker-compose.demo.yml up -d --wait db`). O backup deve estar em `/var/opt/mssql/hermes-pre-update.bak` no volume preservado. Se necessário, copiá-lo de volta com `docker compose -f docker-compose.demo.yml cp` e confirmar que o SQL Server tem permissão de leitura. Numa sessão `sqlcmd` ligada à base `master`, executar o SQL abaixo. A reposição substitui a base de dados e perde as alterações posteriores ao backup. Se a base de dados já for compatível com a revisão anterior, manter os dados existentes.

   ```sql
   ALTER DATABASE [Hermes] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
   RESTORE DATABASE [Hermes] FROM DISK = N'/var/opt/mssql/hermes-pre-update.bak' WITH REPLACE, CHECKSUM;
   ALTER DATABASE [Hermes] SET MULTI_USER;
   ```

4. Na revisão anterior, executar `docker compose -f docker-compose.demo.yml up -d --build`. Verificar com `docker compose -f docker-compose.demo.yml ps -a` que `migrate` terminou com código 0 e confirmar o carregamento da página, o login e a abertura de uma sala. Se a revisão anterior preceder a demo em contentores, retomar o procedimento de arranque dessa revisão e manter a stack da demo parada. Remover a regra de firewall da demo se o acesso em rede deixar de ser necessário.

## Base de dados e migrações

As tabelas são geradas a partir das classes em `backend/Hermes.Api/Entities`, com as regras definidas em `Data/HermesDbContext.cs`.

Para alterar a base de dados (a partir de `backend/`):

```bash
dotnet ef migrations add NomeDaMigracao --project Hermes.Api
dotnet ef database update --project Hermes.Api
```

Regras:

- Fazer `git pull` antes de criar uma migração e avisar a equipa, porque duas migrações criadas ao mesmo tempo podem gerar conflitos.
- Nunca editar uma migração que já foi para a `main`. Cria-se uma nova.
- Se houver conflito no `HermesDbContextModelSnapshot.cs`: remover a própria migração com `dotnet ef migrations remove --project Hermes.Api`, fazer `git pull` e criá-la novamente.
- Fazer commit da migração juntamente com o código que a necessita.

Migrações anteriores: `ArquivoDeSalas` (T48) acrescenta `Rooms.ArchivedAt`.

Migração mais recente: `OtpRecuperacaoEmail` (T50, issue #80), que acrescenta `Users.EmailConfirmedAt` e `Users.TokensValidAfterUtc` (`datetime2 NULL`) e a tabela `OneTimeCodes` (códigos OTP com hash HMAC-SHA256, finalidade, expiração, tentativas e consumo; índice único filtrado `(UserId, Purpose) WHERE [ConsumedAt] IS NULL`; FK para `Users` com `ON DELETE CASCADE`). **Dados existentes:** as contas Google (`GoogleSubject` preenchido e sem `PasswordHash`) ficam com `EmailConfirmedAt = CreatedAt`, porque só foram criadas com o token validado a comprovar `EmailVerified = true`. As contas locais antigas ficam com `EmailConfirmedAt = NULL` e têm de confirmar o e-mail no próximo login (não são marcadas como verificadas sem prova). Quem já tem a base de dados local só precisa de correr `dotnet ef database update --project Hermes.Api`.

## Autenticação (API)

Não há perfil Professor/Aluno: qualquer utilizador autenticado pode criar salas.

| Método | Caminho | Descrição | Respostas |
|---|---|---|---|
| POST | `/api/auth/register` | Registo com nome, email e password (mínimo 8 caracteres). Cria a conta por confirmar e envia código OTP de confirmação; não devolve token | 201, 400, 409, 429 |
| POST | `/api/auth/login` | Login com email e password. Conta local sem e-mail confirmado devolve 403 | 200, 401, 403, 429 |
| POST | `/api/auth/google` | Login com Google (`{ "idToken": "..." }`). Só fica confirmada com `EmailVerified` do token; conflito com conta local continua 409 | 200, 201, 400, 401, 409, 429 |
| GET | `/api/auth/me` | Obtém os dados do utilizador autenticado | 200, 401 |
| POST | `/api/auth/logout` | Termina a sessão do lado do cliente; exige token | 204, 401 |
| POST | `/api/auth/email/request` | Pede/reenvia código OTP de confirmação de e-mail (`{ email }`); resposta genérica 202, sem sessão | 202, 400, 429 |
| POST | `/api/auth/email/confirm` | Confirma o e-mail com `{ email, code }`; consome o código e não devolve token | 200, 400, 429 |
| POST | `/api/auth/password/request` | Pede código OTP de recuperação de palavra-passe (`{ email }`); resposta genérica 202 | 202, 400, 429 |
| POST | `/api/auth/password/reset` | Conclui o reset com `{ email, code, newPassword }`; não autentica, não confirma o e-mail e revoga JWT anteriores | 200, 400, 429 |

As respostas de sucesso do Login e do login Google trazem `{ user, token }`. O Registo responde `{ "message": "..." }` sem token: as contas locais só obtêm acesso normal depois de confirmar o e-mail (o login com a password correta devolve `403` até lá). O JWT segue nos pedidos seguintes no cabeçalho `Authorization: Bearer <token>` e dura 8 horas.

O endpoint `/api/auth/me` permite ao frontend validar o JWT e recuperar os dados do utilizador.

O Logout atual limpa a sessão no cliente, mas não revoga o JWT no servidor.

### Confirmação de e-mail, recuperação de palavra-passe e códigos OTP (issue #80)

- **Código:** 6 dígitos gerados com `RandomNumberGenerator.GetInt32` (uniforme, inclui zeros à esquerda), validade de 10 minutos, máximo de 5 tentativas por código e utilização única. Na BD guarda-se apenas `HMAC-SHA256(chave, userId:finalidade:código)` em hex; o código em claro nunca é gravado nem registado em produção. A comparação é feita em tempo constante (`CryptographicOperations.FixedTimeEquals`). A chave vem de `Otp:HmacKey` (user secrets) / `Otp__HmacKey` (produção), mínimo 32 caracteres.
- **Finalidades separadas:** `EmailConfirmation` e `PasswordReset`. Um código de uma finalidade não serve na outra. Reenviar um código invalida o anterior; o consumo e a invalidação usam transações e updates condicionais no SQL Server (no InMemory as mesmas regras com o change tracker).
- **Pedidos de código.** `email/request` e `password/request` devolvem o mesmo `202` para contas elegíveis, inexistentes e inelegíveis. Uma fila em memória, com capacidade para 256 pedidos, executa a pesquisa da conta, a emissão e o envio depois da admissão HTTP. O `202` indica aceitação do pedido, sem garantia de entrega. Se a fila estiver cheia, a API devolve `429` com `Retry-After`. Um reinício descarta os pedidos que ainda estiverem em fila. Código errado, conta inexistente, expiração e tentativas esgotadas devolvem o mesmo `400` com `"Código inválido ou expirado."`.
- **Limites de OTP.** O middleware permite por IP 120 pedidos de emissão e 180 de verificação por 300 s. O `OtpAbuseLimiter` permite por 900 s até 5 emissões por e-mail e 120 por IP, incluindo o código inicial do registo, com 60 s entre emissões para o mesmo e-mail. A verificação admite 10 tentativas por e-mail e 180 por IP nessa janela, mesmo com reenvios. Exceder o limite do IP devolve `429` com `Retry-After`. Exceder o limite de emissão de um e-mail mantém o `202` genérico e suprime o envio. Uma turma de 60 alunos pode pedir e reenviar um código por aluno e fazer três verificações por aluno a partir do mesmo IP.
- **Contas Google vs locais:** contas Google ficam confirmadas só quando o token validado comprova `EmailVerified` (`EmailVerified = false` → 401). O conflito e-mail já registado por password continua `409`, sem associação automática. Contas exclusivamente Google nunca pedem/concluem reset por password nem ganham `PasswordHash`. O reset não confirma o e-mail implicitamente.
- **Revogação de JWT após reset.** A transação consome o código de recuperação, atualiza a palavra-passe e avança a versão das credenciais em `User.TokensValidAfterUtc`. REST, o handshake e cada invocação SignalR exigem uma conta confirmada e o claim `password_version` correspondente à versão atual na base de dados. A versão avança mesmo com dois resets no mesmo instante. Após o commit, a instância que processou o reset fecha as ligações SignalR de versões anteriores. Uma ligação aberta noutra instância é recusada na próxima invocação, mas o fecho imediato de ligações passivas exige revogação distribuída. A atualização obriga quem tem um JWT anterior à introdução do claim a iniciar sessão novamente.
- **Envio de e-mail:** `IEmailSender` tem duas implementações. `ConsoleEmailSender` só é registado em Development com ativação explícita (`Email:Provider=Console`) e nunca em produção. `ResendEmailSender` usa `IHttpClientFactory` (cliente `resend`, timeout explícito `Email:Resend:TimeoutSeconds`, default 10 s) e a API Resend (`Email:Resend:BaseUrl`, default `https://api.resend.com`). Em falhas de envio, o erro é registado em log só com a finalidade, e-mail mascarado (`a***@dominio`) e estado/tipo de erro — nunca o código OTP, o e-mail completo ou chaves — e a resposta HTTP mantém-se genérica (`202`/`201`). Os testes usam um remetente simulado.
- **Configuração de produção:** `Email:Provider` tem de ser `Resend`, com `Email:Resend:ApiKey` e `Email:From` (remetente verificado no domínio do Resend) válidos; caso contrário a API não arranca (sem fallback para consola). O envio real depende dessa configuração e do domínio verificado.

**Limite de tentativas:** os três endpoints de autenticação usam as políticas de rate limiting nativas do ASP.NET Core, uma partição por IP do cliente e limite por endpoint: `auth-login` 120 pedidos por 60 s, `auth-register` 120 por 300 s e `auth-google` 150 por 60 s — o suficiente para uma turma inteira (50+ alunos) a entrar em simultâneo pelo mesmo IP público da escola. Acima do limite a resposta é `429 Too Many Requests` com `{ "message": "..." }` e o cabeçalho `Retry-After`. Esgotar o limite de um endpoint não afeta os outros (nem `/api/auth/me`). Os valores estão na secção `RateLimiting` do `appsettings.json`.

**Tentativas falhadas de login:** além do teto geral por IP, o login conta as falhas por **e-mail + IP** (`RateLimiting:LoginFailures`: 10 falhas em 300 s). Não existe um lockout global por conta (ao estilo do `Microsoft.AspNetCore.Identity`), porque num IP partilhado como o da escola um contador global por conta serviria para trancar a conta de terceiros. O que existe é um bloqueio temporário por par conta + IP:

- **Avaliado antes do BCrypt:** um pedido já bloqueado responde logo `429` com `Retry-After`, sem ir à base de dados e sem gastar CPU a validar a password.
- **Não se prolonga:** as tentativas recebidas durante o bloqueio não são contabilizadas nem reiniciam a janela, por isso o bloqueio abre sempre no máximo 300 s depois da última falha contabilizada.
- **Durante o bloqueio recusa todas as tentativas dessa conta nesse IP**, incluindo com a password correta — é a contrapartida de recusar sem hashing. O dono da conta pode ficar até 300 s sem entrar a partir desse IP, mas nunca fica trancado de forma permanente nem a partir de outros IPs. Fora do bloqueio, a password correta entra (`200`) e limpa as falhas anteriores.
- **Sem enumeração de contas:** um e-mail inexistente segue exatamente a mesma sequência de respostas (401, depois 429).

Os contadores vivem em memória, por processo (reiniciar a API limpa-os). As salas, as dúvidas e os votos têm limites próprios, por utilizador (ver "Salas (API)"). Atrás de um proxy reverso, todos os clientes aparecem com o IP do proxy, a menos que se defina `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` (ver "Produção").

Configuração (`backend/Hermes.Api`):

- `Jwt:Key`: em desenvolvimento vem dos user secrets do projeto (`dotnet user-secrets`, ver passo 3). Em produção tem de ser definida pela variável de ambiente `Jwt__Key` (mínimo 32 caracteres), senão a API não arranca.
- `Google:ClientId` (em `appsettings.json`): Client ID do projeto Hermes no Google Cloud. Não é um segredo. Enquanto a aplicação estiver em modo de teste, apenas as contas autorizadas podem entrar com Google.
- CORS: só aceita as origens de `Cors:AllowedOrigins`. Em desenvolvimento é `http://localhost:5173` (no `appsettings.Development.json`). Em produção, ver "Produção".

## Produção

Fora de Development, a API lê a configuração das variáveis de ambiente. Sem as primeiras (incluindo `Otp__HmacKey` e a configuração válida do Resend), não arranca.

| Variável | Para quê |
|---|---|
| `ConnectionStrings__Default` | Ligação ao SQL Server, com a password. Nunca nos appsettings |
| `Jwt__Key` | Chave que assina os tokens (mínimo 32 caracteres) |
| `Cors__AllowedOrigins__0` | URL do frontend, sem `/` no fim (ex.: `https://hermes.exemplo.pt`). Se houver mais: `__1`, `__2`… |
| `Otp__HmacKey` | Chave HMAC-SHA256 dos códigos OTP (mínimo 32 caracteres). Nunca nos appsettings |
| `Email__Provider` | Em produção tem de ser `Resend` (a consola é recusada) |
| `Email__From` | Remetente verificado no Resend (ex.: `Hermes <no-reply@hermes.exemplo.pt>`) |
| `Email__Resend__ApiKey` | Chave da API Resend. Nunca nos appsettings |
| `Email__Resend__BaseUrl` | URL HTTPS opcional, por defeito `https://api.resend.com` |
| `Email__Resend__TimeoutSeconds` | Opcional; timeout do cliente HTTP Resend (por defeito 10 s) |
| `AllowedHosts` | Domínios aceites para a API (ex.: `api.hermes.exemplo.pt`). Por defeito, `*` |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | `true` se a API estiver atrás de um proxy reverso (nginx, Azure, Render…). A API passa a ler o IP real do `X-Forwarded-For` (usado pelo rate limit) e o `https` do `X-Forwarded-Proto`. ⚠ Só se a API não for acessível diretamente, sem passar pelo proxy. Se for, qualquer cliente pode falsificar o IP e fugir ao rate limit |

- **HTTPS:** fora de Development, a API redireciona HTTP para HTTPS e envia o cabeçalho HSTS.
- **Logs:** em `Information`, com o ASP.NET Core e o EF Core em `Warning` (o SQL não fica nos logs). Em produção, os logs da API omitem tokens, passwords, códigos OTP, e-mails completos e segredos. Em Development, incluindo na demo local, `Email:Provider=Console` regista os códigos OTP em claro na consola da API. Em falhas de envio, a API regista apenas a finalidade, o e-mail mascarado e o estado ou tipo de erro.
- **Runtime:** .NET 10.0.16 ou mais recente (CVE-2026-128145).

## Testes

A partir de `backend/`:

```bash
cd backend
dotnet test
```

Os testes de integração usam uma base de dados em memória, uma Google simulada e um remetente de e-mail simulado (`FakeEmailSender`, que guarda os códigos OTP), pelo que não precisam do Docker nem de internet. Os testes marcados com `Category=SqlServer` correm contra o SQL Server real e ficam em `skip` enquanto a variável `HERMES_TESTS_SQLSERVER` não existir; incluem os fluxos OTP, migração de dados e corridas (consumo/reenvio concorrentes, tentativas em paralelo, reset e revogação de JWT).

### Testes de integração com SQL Server real

Estes testes validam o que o InMemory não reproduz: o esquema criado pelas migrações (índices únicos, índice filtrado da sessão ativa, chaves compostas, cascatas das chaves estrangeiras), o fluxo completo da API persistido na base de dados, a corrida de dois `start` simultâneos e as datas em UTC.

Antes de correr, confirma que o contentor do SQL Server está ativo (a partir da raiz):

```bash
docker compose ps   # hermes-db tem de aparecer com o estado "running"
```

Depois, a partir de `backend/`, define `HERMES_TESTS_SQLSERVER` com uma connection string em que a password é o valor de `MSSQL_SA_PASSWORD` no `.env` da raiz:

```bash
cd backend
HERMES_TESTS_SQLSERVER="Server=127.0.0.1,1433;Database=HermesTests;User Id=sa;Password=a-password-do-.env;TrustServerCertificate=True" \
  dotnet test --filter Category=SqlServer
```

Em Windows, a mesma coisa em PowerShell:

```powershell
cd backend
$env:HERMES_TESTS_SQLSERVER = "Server=127.0.0.1,1433;Database=HermesTests;User Id=sa;Password=a-password-do-.env;TrustServerCertificate=True"
dotnet test --filter Category=SqlServer
Remove-Item Env:HERMES_TESTS_SQLSERVER
```

Substitui `a-password-do-.env` pelo valor de `MSSQL_SA_PASSWORD`. Cada classe de testes cria a sua própria base de dados descartável (com as migrações aplicadas) e elimina-a no fim. O catálogo indicado na variável nunca é usado tal como está e a base de dados de desenvolvimento fica intacta. Sem a variável, `dotnet test` corre a suíte normal e apresenta estes testes como `skipped`.

Se uma execução for interrompida a meio (Ctrl+C, timeout), a base de dados da classe pode ficar para trás. Lista as que sobraram e apaga-as por script:

```bash
docker exec hermes-db /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C \
  -Q "SELECT name FROM sys.databases WHERE name LIKE 'HermesTests%'"

docker exec hermes-db /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C \
  -Q "ALTER DATABASE [HermesTests_00000000000000000000000000000000] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [HermesTests_00000000000000000000000000000000]"
```

### Testes de carga e desempenho (T25)

Os scripts em `scripts/carga/` usam a stack `hermes-carga`, com volume SQL próprio e acesso em `http://127.0.0.1:8081`. A configuração, o teste de fumo e os resultados estão em [docs/desempenho-t25.md](docs/desempenho-t25.md).

```bash
docker compose -p hermes-carga -f docker-compose.demo.yml -f docker-compose.carga.yml up -d --build
./scripts/carga/preparar-contas.sh 200
node scripts/carga/carga.mjs --estudantes 200
```

O último comando recebe o número de alunos em `--estudantes` e escreve o relatório em `test-results/carga.json`.

## Integração contínua (CI)

O [workflow CI](.github/workflows/ci.yml) corre em cada pull request para `main` e em cada push na `main`. Executa três tarefas em paralelo no Ubuntu:

- **Frontend** — verifica o código com Oxlint e ESLint, valida os tipos, executa o Vitest e gera o build de produção.
- **Backend** — compila a solução em Release e executa os testes que dispensam o SQL Server.
- **SQL Server** — inicia o SQL Server 2022 em Docker com uma palavra-passe temporária, executa os testes de integração e verifica no relatório TRX se algum ficou por executar. No fim, remove o contentor.

No GitHub, abre **Actions → CI** e seleciona uma execução para consultar os resultados e os registos de cada tarefa. Para iniciar uma execução manual, escolhe **Run workflow**. Nos pull requests, os resultados também aparecem no separador **Checks**.

## Salas (API)

Qualquer utilizador autenticado pode criar salas e fica dono delas: na sua sala é o professor, nas dos outros entra como aluno. Todos os endpoints exigem token.

| Método | Caminho | Descrição | Respostas |
|---|---|---|---|
| POST | `/api/sessions` | Cria uma sala. Corpo opcional `{ "name": "..." }` (máximo 100 caracteres); sem nome, fica `Sala <código>` | 201, 400, 401 |
| GET | `/api/sessions` | Lista as salas de que o utilizador é dono, das mais recentes para as mais antigas | 200, 401 |
| GET | `/api/sessions/joined` | Salas onde o utilizador entrou como aluno, da entrada mais recente para a mais antiga: `[{ code, name, status, ownerName, anonymous, lastJoinedAt }]`. As arquivadas não aparecem | 200, 401 |
| GET | `/api/sessions/{code}` | Detalhes de uma sala: `{ code, name, status, ownerName, anonymous }`. Vê o dono ou um participante da sessão mais recente, ativa ou encerrada | 200, 401, 403, 404 |
| POST | `/api/sessions/{code}/start` | Inicia uma sessão nova (só o dono). Uma sala encerrada pode ser reaberta; se já houver uma sessão ativa, dá 409 | 200, 401, 403, 404, 409 |
| POST | `/api/sessions/{code}/end` | Encerra a sessão ativa (só o dono). A sala pode ser reaberta com o `start` | 200, 401, 403, 404, 409 |
| POST | `/api/sessions/{code}/join` | Entra na sessão ativa. Corpo obrigatório `{ "anonymous": true \| false }` | 200, 400, 401, 403, 404, 409, 429 |
| POST | `/api/sessions/{code}/archive` | Arquiva a sala (só o dono e só sem sessão ativa). Guarda todas as sessões, dúvidas e votos. Repetir dá 200 | 200, 401, 403, 404, 409 |
| POST | `/api/sessions/{code}/restore` | Restaura a sala sem criar sessão: volta a `created` ou `ended`. Repetir dá 200 | 200, 401, 403, 404, 409 |
| DELETE | `/api/sessions/{code}` | Elimina de vez uma sala **arquivada** (só o dono), com as sessões, os participantes, as dúvidas e os votos. As contas não são tocadas | 204, 401, 403, 404, 409 |
| GET | `/api/sessions/{code}/history` | Sessões encerradas (só o dono): `[{ id, startedAt, endedAt, participants, questions, answeredQuestions }]` | 200, 401, 403, 404 |
| GET | `/api/sessions/{code}/history/{sessionId}` | Uma sessão encerrada (só o dono): `{ id, startedAt, endedAt, questions: [dúvida] }` | 200, 401, 403, 404 |

- **Código da sala:** 6 dígitos (100000 a 999999). No frontend, usar `inputmode="numeric"` e `maxlength="6"` no campo do código.
- **Estados:** `created` (ainda não foi iniciada) → `active` → `ended`, e uma sala `ended` volta a `active` com o `start`. Cada reabertura é uma sessão nova: os participantes e as dúvidas da sessão anterior não passam para a nova. O estado é calculado a partir das sessões. Uma sala arquivada tem o estado `archived`, que prevalece sobre os outros. `POST /api/sessions`, `GET`, `start`, `end`, `archive` e `restore` devolvem `{ code, name, status, createdAt, archivedAt, lastActivityAt }`, com as datas em UTC (ISO 8601, com `Z`); o `archivedAt` é `null` fora do arquivo e o `lastActivityAt` é o início ou fim de sessão mais recente (sem sessões, igual ao `createdAt`). O frontend ordena "As minhas salas" por ele, por isso a ordem não se perde ao recarregar a página.
- **Entrar (`join`):** o dono não pode entrar como participante (403). Uma sala arquivada, uma sala sem sessão ativa ou um conflito de concorrência devolvem 409. A escolha de anonimato é obrigatória sempre que o aluno entra e pode mudar durante a sessão: chamar o `join` outra vez grava a escolha nova e devolve-a em `{ anonymous }`. Cada dúvida guarda a escolha que estava ativa quando foi criada, por isso mudar de opção não altera as dúvidas antigas.
- **Detalhes (`GET /api/sessions/{code}`):** para a vista do aluno e o dashboard. O `anonymous` é a escolha atual do aluno e vem a `null` para o dono. Depois do `end`, o aluno continua a ver a sala, com `status: "ended"`. Se a sala foi reaberta, quem estava na sessão anterior leva 403 até voltar a fazer o `join`.
- **Arquivo e eliminação (T48):** arquivar não é encerrar: a sala sai de "As minhas salas" (o `GET /api/sessions` continua a devolvê-la, com `status: "archived"`, para o ecrã "Archives"), e o `start` e o `join` dão 409 até ser restaurada. Só se elimina uma sala arquivada; a eliminação é atómica (ou desaparece tudo, ou nada) e não toca nas contas nem nas outras salas. **Retenção:** uma sala arquivada fica guardada até o dono a eliminar; depois de eliminada não fica nada, e o código fica livre para uma sala nova, que não herda nenhum histórico. Pedidos ao mesmo tempo sobre a mesma sala (`start`, `archive`, `restore`, `DELETE`) correm numa transação Serializable: quem perde leva 409 e nunca fica uma sala arquivada com uma sessão ativa.
- **Histórico (T48, US21):** só o dono, com a sala normal ou arquivada. Lista só as sessões encerradas (a ativa vê-se no dashboard), das mais recentes para as mais antigas. Cada sessão mostra as dúvidas com o formato do hub (`{ id, text, status, votes, author, createdAt, answeredAt }`), ordenadas por votos, sem as que ficaram sem votos (`removed`). O `author` é `null` nas dúvidas anónimas e não há emails nem ids de utilizador. Um `sessionId` de outra sala, ou de uma sessão ainda ativa, dá 404.
- **Salas onde entrei (T14):** o `GET /api/sessions/joined` mostra uma linha por sala, mesmo que o aluno tenha entrado em várias sessões dela. O `status` é `active` ou `ended`; o `anonymous` e o `lastJoinedAt` são os da sessão mais recente em que entrou (voltar a fazer `join` na mesma sessão não muda o `lastJoinedAt`). Se a sala foi reaberta e o aluno ainda não entrou na sessão nova, aparece como `active` e ele tem de fazer o `join` outra vez. O dono não aparece nas próprias salas e não sai nenhum dado dos outros alunos.
- **Erros:** 403, 404 e 409 trazem `{ "message": "..." }`; 400 traz os erros de validação.
- **Limite de pedidos (T04):** contado **por utilizador** (o `sub` do JWT), e não por IP, porque a turma inteira sai pelo mesmo IP da escola. Por minuto: `join` 10 (os códigos de 6 dígitos são fáceis de adivinhar, e um código que não existe também conta), criar dúvida 5, e votar + retirar o voto 60 em conjunto. O `JoinRoom` do hub tem um limite próprio (ver "Tempo real"). Acima do limite: `429` com `{ "message": "..." }` e `Retry-After` (segundos). Os valores estão na secção `RateLimiting` do `appsettings.json` (`Join`, `CreateQuestion`, `Vote`, `HubJoinRoom`). Os pedidos sem token levam `401` e não gastam o limite.

## Tempo real (SignalR)

O hub só envia avisos do servidor para os clientes. Criar, votar e encerrar continua a ser feito pela API REST.

- **URL:** `http://localhost:5187/hubs/rooms` (o `VITE_API_BASE_URL` sem o `/api`).
- **Token:** o mesmo JWT da API. No cliente JS: `accessTokenFactory: () => auth.token`. O browser não manda cabeçalhos no WebSocket, por isso o token vai no URL (`?access_token=`), e isso só é aceite em `/hubs`.
- **Pacote do frontend:** `@microsoft/signalr`.

| Método (cliente → servidor) | O que faz | Erros (`HubException`) |
|---|---|---|
| `JoinRoom(code)` | Entra no grupo da **sessão ativa** da sala. Só para o dono ou para um participante dessa sessão (fazer primeiro o `join` por REST). O dono também precisa de uma sessão ativa. Máximo de 30 chamadas por minuto por utilizador | Sala não encontrada · sem sessão ativa · não entrou na sala · demasiadas tentativas |
| `LeaveRoom(code)` | Sai do grupo em que esta ligação entrou por essa sala | |

| Evento (servidor → cliente) | Payload | Quando |
|---|---|---|
| `SessionEnded` | `{ code }` | O dono encerra a sala |
| `QuestionChanged` | dúvida: `{ id, text, status, votes, author, createdAt, answeredAt }` | Dúvida criada, votada, com o voto retirado ou marcada como respondida (com `status: "answered"`, sai das pendentes e passa para as respondidas) |
| `QuestionRemoved` | `{ id }` | A dúvida ficou sem votos ou foi removida pelo dono e saiu da lista |

- **Anonimato:** alunos e professor veem o nome dos autores visíveis. O servidor devolve `author: null` para dúvidas anónimas em todos os clientes. A escolha fica registada no momento da submissão.
- **Reconexão (RNF17):** os grupos perdem-se quando a ligação cai. Usar `withAutomaticReconnect()` e, no `onreconnected`, chamar o `JoinRoom` outra vez e voltar a pedir o `GET /api/sessions/{code}` (se vier `ended`, a sala encerrou durante a quebra) e o `GET /api/sessions/{code}/questions`: os eventos enviados durante a quebra não são repetidos.
- **Limite do `JoinRoom` (T04):** a partir da 31.ª chamada num minuto, o `JoinRoom` dá `HubException` ("Demasiadas tentativas...") até a janela abrir de novo; a ligação não cai. A reconexão normal (um `JoinRoom` por reconexão) fica muito abaixo do limite.
- **Revogação de token (issue #80):** depois de um reset de palavra-passe, o JWT antigo é recusado no handshake do hub (`OnTokenValidated`) e em cada invocação (`RevokedTokenHubFilter`); as ligações abertas desse utilizador são fechadas pelo kick em processo após o commit.
- Os eventos das dúvidas já são enviados: `QuestionChanged` ao criar, votar, retirar o voto e marcar como respondida, e `QuestionRemoved` quando a dúvida fica sem votos ou é removida pelo dono. O payload é igual para todos (sem `votedByMe`, que só vem no `GET`).
- **Marcar como respondida (US06):** `PATCH /api/questions/{id}/status` com `{ "status": "answered" }`, só o dono. Devolve 200 `{ id, status }`, e marcar outra vez também dá 200. 403 se não for o dono, 404 se a dúvida não existe, 409 se foi removida ou a sessão terminou. As respondidas listam-se com `GET /api/sessions/{code}/questions?status=answered` (US11).
- **Remover dúvida (US18):** `DELETE /api/questions/{id}`, só o dono. Devolve 204 e apaga a dúvida e os respetivos votos; a dúvida sai das listas e do histórico, e a sala recebe `QuestionRemoved`. Repetir o pedido numa dúvida já removida devolve 204 sem enviar outro evento. 403 se não for o dono, 404 se a dúvida não existe, 409 se a sessão terminou.

## Frontend

O frontend utiliza Vue 3, TypeScript, Vite, Pinia, Vue Router, Axios e Tailwind CSS.

Já estão implementadas as seguintes funcionalidades:

- Login com email e palavra-passe e autenticação com Google Identity Services.
- Registo de utilizadores e confirmação de e-mail por código OTP (`/verify-email`).
- Recuperação de palavra-passe por código OTP (`/forgot-password`).
- Logout e proteção de rotas privadas.
- Persistência do JWT no `sessionStorage` e validação da sessão com `GET /api/auth/me`.
- My Rooms, salas do aluno, dashboard do professor e histórico de sessões encerradas.
- Arquivo, restauro, eliminação e exportação CSV de salas arquivadas.
- Moderação de dúvidas (marcar como respondida e remover).
- Atualização em tempo real por SignalR com reconexão.

Para iniciar o frontend:

```bash
cd frontend
npm install
npm run dev
```

É necessário configurar previamente o ficheiro `frontend/.env` com o endereço da API e o Google Client ID.

Para consultar a estrutura do frontend, as instruções de configuração e os testes, ver o [README do frontend](frontend/README.md).

### Sala do aluno e dashboard do professor

- Em **My Rooms**, **Start** inicia a sessão e abre o dashboard no mesmo separador. **Open live dashboard** abre uma sessão já ativa. A rota autenticada `/dashboard/:code` confirma a propriedade através de `GET /api/sessions/{code}`. A API devolve `anonymous: null` ao dono da sala.
- As duas vistas usam o mesmo cabeçalho com o nome real da sala e o subtítulo **Classroom · código**. A vista do aluno recupera a identidade guardada em `GET /api/sessions/{code}`. A alteração de identidade é explícita e aplica-se às próximas dúvidas.
- O aluno pode submeter dúvidas, votar nas pendentes e retirar o próprio voto. O voto atual vem de `votedByMe`. As dúvidas que ficam com zero votos são removidas.
- As duas vistas apresentam uma lista única, com as dúvidas pendentes primeiro e as respondidas depois. Dentro de cada estado, a ordem é por votos decrescentes, com as mais antigas primeiro em caso de empate. Os nomes dos autores visíveis aparecem perante alunos e professor. As dúvidas anónimas aparecem como **Anonymous** perante ambos.
- **Mark as Answered** envia `PATCH /api/questions/{id}/status` com `{ "status": "answered" }`. O cartão atualiza o estado após confirmação. Se a dúvida tiver sido removida entretanto, o dashboard mostra um aviso e atualiza a lista.
- Os eventos `QuestionChanged` e `QuestionRemoved` atualizam a lista. Após reconexão, ambas as vistas recuperam o grupo SignalR e consultam os detalhes e as dúvidas. Se a sala tiver sido reaberta, o aluno precisa de entrar explicitamente na nova sessão.
- **End session** pede confirmação. O encerramento encaminha o professor para **My Rooms** e o aluno para a página de sessão encerrada. O evento `SessionEnded` mantém esse comportamento quando a sessão é encerrada noutra janela.

**My Rooms** ordena as salas próprias por `lastActivityAt` e **Joined Rooms** lista as salas onde o utilizador entrou como aluno, ordenadas por `lastJoinedAt`. Ambas as listas apresentam as datas mais recentes primeiro e mantêm a ordenação ao recarregar a página com base nos dados da API.

**Limitações.** A página de sessão encerrada apresenta uma mensagem genérica. A lista completa de limitações atuais está em [docs/limitacoes.md](docs/limitacoes.md).

## Documentação

- [Privacidade, segurança e conformidade (#65)](docs/privacidade.md): dados tratados, anonimato, retenção, medidas de segurança e lacunas.
- [Limitações conhecidas](docs/limitacoes.md): limitações funcionais, de segurança, operacionais e de desempenho.
- [Permissões no servidor (US15)](docs/permissoes.md): como validar se um utilizador pode agir numa sala.
- [Testes de carga e desempenho (T25)](docs/desempenho-t25.md): ambiente, metodologia e resultados dos testes de carga.
- [Contrato da API (OpenAPI)](docs/openapi.json): especificação gerada pela API (`/openapi/v1.json`).
- [Divergências As Built](docs/as-built.md): diferenças face ao desenho inicial.
- [Diagrama de classes](docs/diagramas/classes.md), [diagramas de sequência](docs/diagramas/sequencia.md) e [diagrama de arquitetura](docs/diagramas/arquitetura.md): diagramas As Built em Mermaid.

Para atualizar o contrato OpenAPI, arrancar a API e executar na raiz do repositório:

```bash
curl -s http://localhost:5187/openapi/v1.json -o docs/openapi.json
```

## Ligar à base de dados com um cliente (DBeaver, etc.)

- Servidor: `localhost`, porta `1433`
- Autenticação: SQL Server Authentication, utilizador `sa`
- Password: a configurada no `.env`
- Base de dados: `Hermes` (aparece depois de aplicar a migração)
- Se der erro de certificado, ativar `Trust server certificate`

## Comandos úteis (base de dados)

- Parar: `docker compose down` (os dados mantêm-se)
- Alterar a password do `sa` num contentor já criado, sem perder dados: mudar `MSSQL_SA_PASSWORD` no `.env` só tem efeito quando o volume de dados é criado pela primeira vez. Num volume existente a password altera-se por T-SQL (e depois atualiza-se o `.env` e a connection string dos user secrets):

  ```bash
  docker exec -it hermes-db /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P '<password atual>' -C -Q "ALTER LOGIN sa WITH PASSWORD='<password nova>'"
  ```

  Em imagens anteriores ao SQL Server 2022 CU14, o `sqlcmd` fica em `/opt/mssql-tools/bin/sqlcmd`.
- Apagar tudo, incluindo os dados: `docker compose down -v` (depois, voltar a correr `dotnet ef database update`)
- Ver os logs: `docker logs hermes-db --tail 20`

## Como trabalhar em equipa

- Nunca fazer commit direto na `main`. Cada funcionalidade deve ser desenvolvida numa branch própria.
- Commits curtos e com prefixo: `feat:`, `fix:`, `chore:`, `docs:`, `test:`.
- Abrir Pull Request para a `main`; só se faz merge depois de outra pessoa da equipa rever.
- Cada pessoa escreve os testes do que implementa.
- Nunca fazer commit de segredos (`.env`, passwords, tokens, etc.).

## Problemas comuns

- **O contentor não arranca:** verificar os logs. A password do `.env` tem de ter pelo menos 8 caracteres e cumprir os requisitos de complexidade do SQL Server.
- **A porta 1433 está ocupada:** parar o outro serviço que a utiliza ou alterar a porta no `docker-compose.yml`.
- **Erro de ligação à base de dados:** confirmar com `docker compose ps` que o `hermes-db` está em execução e que a password do backend coincide com a do SQL Server.
- **Base de dados Hermes não existe:** executar `dotnet ef database update --project Hermes.Api` a partir de `backend/`.
- **`dotnet ef` não é reconhecido:** executar `dotnet tool restore` dentro de `backend/`.
- **Erro no Google Login:** confirmar que o Client ID está correto, que o endereço é exatamente `http://localhost:5173` e que a conta Google está autorizada para testes.
- **Frontend não comunica com a API:** confirmar que o backend está em execução e que `VITE_API_BASE_URL` aponta para `http://localhost:5187/api`.
