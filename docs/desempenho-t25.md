# T25 — Testes de carga e desempenho (issue #50)

Registo dos testes de carga e desempenho do Hermes, com os objetivos revistos na T32 (issue #57):

- **RNF01:** atualização em tempo real até 2 segundos.
- **RNF07:** pelo menos 200 utilizadores simultâneos por sala.
- **RNF08:** carregamento inicial inferior a 3 segundos em rede 4G, se viável.

A execução completa foi feita no ambiente de teste em contentores `docker-compose.demo.yml`. Os testes de carga não alteram o esquema nem o comportamento da aplicação; usam apenas os endpoints REST, o hub SignalR e contas locais semeadas na base de dados descartável do ambiente demo.

## Ambiente

Execução de 22 de dezembro de 2026.

| Componente | Versão / valor |
|---|---|
| Máquina | WSL2, Linux 6.18.58.1-microsoft-standard-WSL2, 8 vCPU, 7,8 GiB de RAM |
| Docker | Docker Engine 29.10.2 (Docker Desktop 4.103.0) |
| Docker Compose | v5.8.1 |
| API | ASP.NET Core / .NET 10.0.16 (`backend/Dockerfile`) |
| Base de dados | Microsoft SQL Server 2022 RTM-CU28 (16.0.4325.4), contentor `hermes-demo-db-1` |
| Proxy e frontend | Caddy 2.11.9 (`caddy:2-alpine` com o build de produção do Vue) |
| Cliente de carga | Node.js v24.15.0, script `scripts/carga/carga.mjs` sem dependências externas |
| Rede | loopback, `http://127.0.0.1:8080` (cliente, API e SQL Server na mesma máquina) |
| Configuração | Valores por defeito do `appsettings.json`; sem alterações aos limites de pedidos |

## Metodologia

1. **Contas de teste.** `scripts/carga/preparar-contas.sh 200` cria `dono.carga@hermes.pt` e 200 contas `carga0@hermes.pt` a `carga199@hermes.pt`, já confirmadas, com a password de teste `HermesCarga2026` (hash BCrypt fixo, só para o ambiente demo). As contas são inseridas diretamente na base de dados descartável para não gastar o limite de registos/OTP.
2. **Login.** Cada aluno faz login normal (`POST /api/auth/login`) com concorrência 20. O limite por IP é 120 logins por 60 s; os pedidos que recebem `429` esperam pelo `Retry-After` e repetem, tal como um cliente real. O login do dono é feito antes dos alunos. Na execução registada, 20 alunos precisaram de esperar pelo limite.
3. **Sala.** O dono cria uma sala e inicia a sessão (`POST /api/sessions` e `POST /api/sessions/{code}/start`).
4. **Entrada dos alunos (RNF07).** Os 200 alunos fazem `POST /api/sessions/{code}/join` em simultâneo, com concorrência 20. Como o `join` corre numa transação `Serializable` e devolve `409` quando perde um deadlock, o script repete o pedido até 8 vezes, com 200 ms entre tentativas. As tentativas e os conflitos são contados no relatório.
5. **Hub SignalR.** O dono e os 200 alunos abrem um WebSocket para `/hubs/rooms` e invocam `JoinRoom(code)`. O cliente SignalR do script é mínimo: handshake JSON e invocações pelo protocolo do hub, sobre o `WebSocket` nativo do Node.js.
6. **Perguntas (RNF01).** Cada aluno cria uma dúvida em simultâneo (`POST /api/sessions/{code}/questions`), concorrência 20. Para cada uma das 200 dúvidas, mede-se o tempo desde o início do pedido REST até à receção do evento `QuestionChanged` em cada um dos 201 clientes ligados (dono + 200 alunos).
7. **Votos (RNF01).** Cada aluno vota na dúvida do aluno seguinte (`POST /api/questions/{id}/votes`), concorrência 20, e mede-se o mesmo intervalo até ao `QuestionChanged` do voto.
8. **Carga inicial (RNF08).** O script obtém o `index.html` e os ficheiros locais referenciados pelo Caddy, mede os bytes reais e calcula uma estimativa para 4G com 10 Mbps de débito e 50 ms de RTT (dois RTT: HTML e restantes ficheiros, mais a transferência de todos os bytes). Não há browser nem Chrome neste ambiente, por isso não há parse, execução de JavaScript nem render.

O relatório JSON completo é gravado em `test-results/carga-200.json` (pasta ignorada pelo Git). Os números principais estão abaixo.

## Carga efetiva e resultados

### Resumo dos objetivos

| Requisito | Objetivo | Resultado | Estado |
|---|---|---|---|
| RNF01 | Atualização em tempo real até 2 s | Perguntas: p95 151,2 ms, máx. 169,3 ms. Votos: p95 1832,1 ms, p99 3286,4 ms, máx. 3303,6 ms | **Não cumprido** no máximo dos votos |
| RNF07 | Pelo menos 200 utilizadores simultâneos por sala | 200 alunos + dono ligados ao hub (201 clientes); 200/200 joins concluídos | **Cumprido** |
| RNF08 | Carregamento inicial inferior a 3 s em 4G | 377 939 bytes (369,1 KiB); estimativa 4G: 402 ms | **Cumprido (estimativa)** |

### RNF07 — 200 utilizadores em simultâneo

| Métrica | Valor |
|---|---|
| Alunos que entraram na sala | 200/200 |
| Clientes ligados ao hub | 201/201 (200 alunos + dono) |
| Tentativas de `join` | 471 |
| Conflitos `409` em `join` (repetidos) | 271 |
| Latência `join` (todas as tentativas) | p50 152,5 ms; p95 3594,3 ms; máx. 7526,1 ms |
| Latência de ligação ao hub | p50 41,4 ms; p95 100,0 ms; máx. 106,2 ms |
| Latência de `JoinRoom` | p50 12,1 ms; p95 41,7 ms; máx. 48,1 ms |

Os 200 alunos ficaram ligados em simultâneo ao mesmo grupo da sessão. O custo principal foi a entrada concorrente: 271 dos 471 pedidos de `join` perderam deadlocks na transação `Serializable` e receberam `409`; com repetição, todos acabaram por entrar. O tempo máximo de uma tentativa de `join` (7,5 s) reflete a deteção de deadlocks e a espera de locks, não a ligação ao hub.

### RNF01 — Atualização em tempo real

| Fase | Escritas REST | Entregas SignalR | p50 | p95 | p99 | Máx. |
|---|---|---|---|---|---|---|
| Criar dúvidas | 200/200 em 82,5 ms (média); p95 169,1 ms | 40 200 (200 eventos × 201 clientes) | 68,3 ms | 151,2 ms | 164,5 ms | 169,3 ms |
| Votar | 200/200; p95 1825,4 ms; máx. 3300,8 ms | 40 200 (200 eventos × 201 clientes) | 29,4 ms | 1832,1 ms | 3286,4 ms | 3303,6 ms |

Todas as 40 200 entregas de cada fase chegaram a todos os clientes. As dúvidas cumpriram o limite de 2 s com folga. Nos votos, a mediana ficou em 29,4 ms e o p95 em 1832,1 ms, mas o p99 (3286,4 ms) e o máximo (3303,6 ms) ultrapassaram 2 s. O código dos votos repete deadlocks até 3 vezes; em carga concorrente, algumas transações `Serializable` esperam pela deteção de deadlock antes de repetir e concluir. O objetivo não é dado como cumprido porque a especificação fala em atualização até 2 s e houve eventos acima desse limite.

### RNF08 — Carregamento inicial

| Ficheiro | Bytes |
|---|---|
| `index.html` | 796 |
| `/assets/index-CRe4-cxU.js` | 338 867 |
| `/assets/index-D06YHJXw.css` | 33 990 |
| `/favicon.ico` | 4 286 |
| **Total** | **377 939 (369,1 KiB)** |

- Transferência real em loopback (sem simulação): 51 ms.
- Estimativa para 4G (10 Mbps, 50 ms de RTT): **402 ms**, abaixo dos 3 s.

Esta medição é uma estimativa de rede e transferência. Não inclui tempo de parse do HTML/CSS/JavaScript, execução do Vue, hidratação, chamadas à API nem render. Validar num browser real com throttling 4G continua por fazer e exige Chrome/Chromium; fica registado como limitação.

## Limitações

- Cliente, API, proxy e SQL Server correm na mesma máquina, em loopback. Os tempos não incluem latência real de rede, TLS, DNS nem dispositivos dos alunos.
- Os 201 clientes são processos do mesmo Node.js; o custo de CPU do cliente de carga compete com o servidor no mesmo host.
- Os dados são de uma execução única. O resultado varia com a carga da máquina e do Docker Desktop.
- Os alunos entram com repetição de `409` até 8 tentativas. Sem repetição, o comportamento observado no `join` concorrente é de conflitos frequentes.
- O limite de login por IP obriga a esperas quando se autenticam mais de 120 contas no mesmo minuto; isso faz parte do comportamento atual e está refletido no script.
- RNF08 é estimado a partir dos bytes servidos; não substitui uma medição de browser (Lighthouse ou DevTools) em 4G.
- O problema de desempenho dos votos concorrentes (ultrapassagem de 2 s por retries de deadlock) e os conflitos `409` no `join` ficam registados como riscos a tratar noutra issue; a issue #50 só mede e documenta.

## Como repetir

Na raiz do repositório, com Docker ativo:

1. Garantir que o `.env` tem `MSSQL_SA_PASSWORD`, `DEMO_JWT_KEY` e `DEMO_OTP_KEY` (ver `README.md` e `docs/implantacao.md`).
2. Arrancar o ambiente demo:

   ```bash
   docker compose -f docker-compose.demo.yml up -d --build
   ```

3. Criar as contas de carga (só no ambiente demo; a base de dados é descartável):

   ```bash
   ./scripts/carga/preparar-contas.sh 200
   ```

4. Correr o teste de carga:

   ```bash
   node scripts/carga/carga.mjs --estudantes 200
   ```

   O relatório fica em `test-results/carga.json`. O script termina com código 0 se RNF01, RNF07 e RNF08 forem cumpridos e com código 1 caso contrário. Para uma verificação rápida, usar `--estudantes 5`.
5. Parar o ambiente quando terminar:

   ```bash
   docker compose -f docker-compose.demo.yml down
   ```

O `preparar-contas.sh` insere contas com a password de teste `HermesCarga2026`. Não usar estas contas nem este procedimento em produção nem na base de dados de desenvolvimento.
