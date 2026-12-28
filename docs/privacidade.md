# Privacidade, segurança e conformidade (issue #65 / S3-T40)

Revisão de privacidade de dados, segurança e conformidade da aplicação Hermes. O documento descreve os dados guardados, quem lhes pode aceder, durante quanto tempo ficam, as medidas de proteção que já existem e as lacunas encontradas na `main` em dezembro de 2026 (revisão `ff0b249`).

A revisão foi feita apenas por leitura do código, da configuração e das dependências. Não houve acesso a dados reais, testes de intrusão nem análise dinâmica com ZAP. As limitações funcionais e operacionais estão consolidadas em [limitacoes.md](limitacoes.md).

## Âmbito

O Hermes é um projeto da unidade curricular Laboratório de Programação (22356), ISLA Gaia, 2026/2027. Não existe ambiente de produção publicada. A demo em contentores corre na rede local com contas e dados de teste, conforme descrito em [implantacao.md](implantacao.md).

Este documento não constitui parecer jurídico. Se a aplicação passar a ser usada com alunos reais, as obrigações de proteção de dados têm de ser revistas por quem for responsável pelo tratamento.

## Dados tratados

| Entidade | Dados | Para que serve |
|---|---|---|
| `User` | `Id`, `Name`, `Email`, `PasswordHash` (BCrypt), `GoogleSubject`, `EmailConfirmedAt`, `TokensValidAfterUtc`, `CreatedAt` | Criar e autenticar a conta; revogar sessões antigas após reposição da palavra-passe |
| `Room` | `Id`, `Code` (6 dígitos), `Name`, `OwnerId`, `CreatedAt`, `ArchivedAt` | Sala criada pelo professor |
| `Session` | `Id`, `RoomId`, `StartedAt`, `EndedAt` | Cada aula dentro da sala |
| `Participant` | `Id`, `SessionId`, `UserId`, `IsAnonymous`, `JoinedAt` | Entrada do aluno numa sessão e escolha atual de anonimato |
| `Question` | `Id`, `SessionId`, `AuthorId`, `IsAnonymous`, `Text`, `Status`, `NeedsClarification`, `CreatedAt`, `AnsweredAt` | Dúvida submetida, com cópia congelada do anonimato |
| `Vote` | `QuestionId`, `ParticipantId`, `CreatedAt` | Voto de um participante numa dúvida |
| `OneTimeCode` | `Id`, `UserId`, `Purpose`, `CodeHash` (HMAC-SHA256), `ExpiresAt`, `Attempts`, `CreatedAt`, `ConsumedAt` | Código OTP de confirmação de e-mail ou de reposição da palavra-passe |

O frontend não usa cookies nem ferramentas de análise. O JWT fica em `sessionStorage` durante a sessão do separador. O `index.html` carrega o Google Identity Services e tipos de letra externos; esses pedidos partem do navegador do utilizador e expõem o endereço IP ao Google.

O servidor não guarda endereços IP em base de dados. Os contadores de limites de pedidos e de falhas de login ficam em memória, por processo.

## Quem vê o quê

Todos os endpoints exigem sessão, exceto registo, login, login com Google e os pedidos de código OTP. A autorização é decidida no servidor por `IRoomAccessService`; a proteção de rotas no Vue Router serve só para navegação.

O dono vê as suas salas, os participantes, as dúvidas, os votos, o histórico das sessões encerradas e o estado de arquivo. Vê o nome dos autores das dúvidas visíveis e vê `Anonymous` nas dúvidas anónimas.

O aluno vê os detalhes da sala em que entrou, a lista de dúvidas e votos, e as salas onde já entrou. Vê os nomes dos autores das dúvidas visíveis e `Anonymous` nas anónimas. A API não devolve e-mails nem identificadores de utilizador de terceiros nas respostas de salas, dúvidas ou histórico.

O anonimato é uma regra de apresentação. A base de dados guarda `Question.AuthorId` e `Vote.ParticipantId`, pelo que o dono da base de dados, o administrador do servidor ou quem tenha uma cópia da base de dados consegue ligar uma dúvida anónima ao aluno que a escreveu e os votos a quem votou. Uma pessoa com acesso ao servidor ou ao volume `sqldata` também consegue. O mesmo se aplica aos dados de teste no volume de carga.

O conteúdo de uma dúvida (texto, hora, estilo de escrita e a informação de que o aluno entrou naquela sessão) pode revelar a autoria aos colegas, mesmo quando a API devolve `author: null`. Isto não é controlável apenas pelo código.

## Retenção e eliminação

Não existe prazo de retenção nem limpeza automática. Os dados ficam na base de dados até serem eliminados por ação manual.

Uma sala arquivada fica guardada até o dono a eliminar no ecrã Archives. A eliminação de uma sala arquivada remove, numa transação, os votos, as dúvidas, os participantes, as sessões e a sala. As contas dos utilizadores não são tocadas. Uma sala ativa ou encerrada não pode ser eliminada sem passar pelo arquivo.

Uma dúvida removida pelo professor (US18) sai das listas e do histórico, mas a linha não é apagada: passa a `Status = Removed` e mantém o texto e `AuthorId`. Os votos dessa dúvida são apagados.

Não existe endpoint nem ecrã para eliminar a conta, para pedir a exportação dos dados pessoais ou para alterar nome e e-mail. A reposição da palavra-passe é o único fluxo de alteração de credenciais e exige um código OTP por e-mail.

Os códigos OTP ficam em `OneTimeCodes` depois de expirarem ou de serem consumidos. Não há tarefa de limpeza. Na base de dados, cada código é guardado apenas sob a forma de HMAC-SHA256.

A cópia de segurança do procedimento de rollback da demo (`hermes-pre-update.bak`) fica no PC que corre a stack e contém a base de dados completa. A proteção e a eliminação desse ficheiro são responsabilidade de quem administra a demo.

## Medidas de segurança implementadas

As palavras-passe são guardadas com BCrypt. O JWT dura 8 horas e é assinado com `Jwt:Key`, que vem dos user secrets em desenvolvimento e de `Jwt__Key` em produção, com mínimo de 32 caracteres.

O reset de palavra-passe avança `User.TokensValidAfterUtc` e obriga a versão do claim `password_version` a coincidir em REST, no handshake do hub e em cada invocação SignalR. A instância que processa o reset fecha as ligações SignalR antigas.

Os códigos OTP têm 6 dígitos, validade de 10 minutos, no máximo 5 tentativas e uso único. Na base de dados fica apenas `HMAC-SHA256(chave, userId:finalidade:código)` e a comparação é feita em tempo constante. As finalidades `EmailConfirmation` e `PasswordReset` são separadas. Pedidos e confirmações devolvem mensagens genéricas para não revelar se a conta existe.

Há limites de pedidos por IP nos endpoints de autenticação e OTP, limites por utilizador em `join`, criação de dúvida e votos, limite de 30 chamadas por minuto no `JoinRoom` e bloqueio temporário de login por par conta e IP.

O acesso às salas passa sempre por `IRoomAccessService` e os grupos SignalR são criados por sessão (`session:{sessionId}`). O hub valida que o utilizador é o dono ou um participante da sessão ativa. O CORS só aceita as origens de `Cors:AllowedOrigins`. Fora de Development, a API redireciona HTTP para HTTPS e envia HSTS.

Em produção, os registos omitem tokens, palavras-passe, códigos OTP, e-mails completos e segredos. Em Development com `Email:Provider=Console`, incluindo na demo local, o `ConsoleEmailSender` regista os códigos OTP em claro na consola da API. Em falhas de envio fica apenas a finalidade, o e-mail mascarado e o tipo de erro.

Os segredos ficam fora do repositório. `.env` e `frontend/.env` são ignorados pelo Git. O `appsettings.json` tem `Jwt:Key` vazio. O commit `169cb4d` retirou os segredos que tinham estado em `appsettings.Development.json`.

O frontend não usa `v-html` nem `innerHTML` em código de produção. No logout limpa o token, os dados do utilizador e a ligação SignalR. Os contratos REST usam DTOs explícitos e as datas são sempre UTC.

## Riscos e lacunas

| # | Risco | Efeito | Ação sugerida |
|---|---|---|---|
| P1 | O anonimato só existe na apresentação | Quem acede à base de dados consegue identificar autores e votantes | Documentar a garantia como âmbito escolar; se for necessário anonimato forte, separar identidade e conteúdo na base de dados |
| P2 | Sem eliminação de conta nem exportação de dados | Um utilizador não consegue exercer direitos de eliminação ou acesso | Criar fluxo de eliminação/anonimização de conta e exportação; rever FKs `Restrict` |
| P3 | Sem retenção nem limpeza de `OneTimeCodes` | Dados e códigos expirados acumulam indefinidamente | Definir política de retenção e tarefa de purga de códigos expirados/consumidos |
| P4 | Dúvidas removidas mantêm texto e `AuthorId` | A remoção não apaga o conteúdo da base de dados | Decidir se a remoção deve apagar texto ou anonimizar o autor |
| P5 | Cópia de segurança da demo sem proteção adicional | Quem aceda ao PC obtém a base de dados completa | Guardar em local protegido e apagar quando já não for necessária |
| S1 | JWT de 8 horas não é revogado no logout | Um token copiado continua válido até expirar | Adicionar revogação no logout ou reduzir a validade e usar renovação |
| S2 | JWT com e-mail e nome e token no URL do SignalR (`?access_token=`) | O URL pode aparecer em logs de proxy, histórico ou telemetria | Evitar dados pessoais nos claims e filtrar o parâmetro `access_token` nos registos |
| S3 | API ligada ao SQL Server com `sa` na demo e no desenvolvimento | Um erro na API dá acesso total à base de dados | Criar login SQL dedicado com permissões mínimas para a API |
| S4 | Sem CSP nem cabeçalhos de segurança no Caddyfile | XSS tem mais impacto; faltam `X-Content-Type-Options`, `Referrer-Policy`, `frame-ancestors` | Definir CSP compatível com Google Identity Services e cabeçalhos no Caddy |
| S5 | `POST /api/sessions` sem limite de pedidos | Um utilizador autenticado pode criar salas em massa | Aplicar limite por utilizador |
| S6 | Limites, bloqueios e fila OTP em memória, por processo | Reiniciar a API limpa os contadores e descarta pedidos; várias instâncias não partilham estado | Documentar como limitação de instância única ou mover para armazenamento partilhado |
| S7 | OTP em claro nos logs com `Email:Provider=Console` | Em Development/demo, quem lê os logs obtém os códigos | Manter a consola apenas em demonstração local e não partilhar logs |
| S8 | Sem registo de auditoria das ações de moderação | Não fica registado quem removeu ou respondeu, nem quando | Criar registo de auditoria se for necessário para a escola |
| D1 | `axios` 1.21.1 com aviso moderado `GHSA-26pv-57r2-4g6r` | Dependência de produção com aviso conhecido | Atualizar `axios` quando o code freeze terminar |
| D2 | CI sem auditoria de vulnerabilidades | Novas vulnerabilidades podem passar sem aviso no CI | Juntar `npm audit --omit=dev` e `dotnet list package --vulnerable` ao CI |
| D3 | Actions e imagens do CI sem SHA/digest fixo | Cadeia de fornecimento exposta a alterações de tags | Fixar actions por SHA e imagens por digest |
| O1 | Demo corre em `Development` e por HTTP | Passwords e tokens circulam em claro na rede; erros podem mostrar detalhes | Manter a demo só em LAN privada com dados de teste; para uso real, usar HTTPS e `Production` |
| O2 | Estado dos alertas do GitHub por confirmar | As consultas devolveram 404 para secret scanning e code scanning e 403 para Dependabot. Estas respostas não permitiram confirmar o estado dos alertas | Confirmar o estado dos alertas com acesso de administrador do repositório |

## Conformidade

O repositório segue boas práticas de gestão de segredos: nenhum segredo versionado, `appsettings.json` sem chave JWT, `.env` fora do Git e user secrets para desenvolvimento. As passwords antigas que tenham estado no histórico do Git devem ser consideradas expostas e rodadas: `Jwt:Key`, `Otp:HmacKey` e, se aplicável, a password do SQL Server. O procedimento de rotação está no `README.md`.

Se a aplicação for usada com alunos reais, é necessário definir a base legal do tratamento, informar os alunos sobre os dados recolhidos, o anonimato limitado e os prazos de retenção, e cobrir os prestadores envolvidos (Google, Resend, alojamento). A demo com dados fictícios não requer esse conjunto, mas não deve receber dados pessoais reais.

A revisão de dependências encontrou 0 avisos NuGet e 1 aviso moderado em produção no frontend (`axios`). Os avisos de desenvolvimento em `@vue/test-utils → js-beautify → glob/minimatch` estão descritos em [auditoria-seguranca-t22.md](auditoria-seguranca-t22.md).
