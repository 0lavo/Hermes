# T25 — Testes de carga e desempenho (issue #50)

Registo dos testes de carga e desempenho do Hermes, com os objetivos revistos na T32 (issue #57):

- **RNF01:** atualização em tempo real até 2 segundos.
- **RNF07:** pelo menos 200 utilizadores simultâneos por sala.
- **RNF08:** carregamento inicial inferior a 3 segundos em rede 4G, se viável.

A execução histórica com 200 alunos usou a configuração demo. Para repetir o ensaio, a stack `hermes-carga` usa a mesma aplicação, com redes, imagens da aplicação e volume SQL próprios. As contas são semeadas exclusivamente na base de dados `HermesCarga`.

## Ambiente

Execução histórica de 22 de dezembro de 2026, com a versão inicial do script.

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

1. **Contas de teste.** `scripts/carga/preparar-contas.sh 200` cria `dono.carga@hermes.pt` e 200 contas `carga0@hermes.pt` a `carga199@hermes.pt`, já confirmadas, com a password de teste `HermesCarga2026`. A inserção direta na base de dados descartável `HermesCarga` evita consumir o limite de registos/OTP.
2. **Login.** Cada aluno faz login normal (`POST /api/auth/login`) com concorrência 20. O limite por IP é 120 logins por 60 s; os pedidos que recebem `429` esperam pelo `Retry-After` e repetem, tal como um cliente real. O login do dono é feito antes dos alunos. Na execução registada, 20 alunos precisaram de esperar pelo limite.
3. **Sala.** O dono cria uma sala e inicia a sessão (`POST /api/sessions` e `POST /api/sessions/{code}/start`).
4. **Entrada dos alunos (RNF07).** Os 200 alunos fazem `POST /api/sessions/{code}/join` em simultâneo, com concorrência 20. Como o `join` corre numa transação `Serializable` e devolve `409` quando perde um deadlock, o script repete o pedido até 8 vezes, com 200 ms entre tentativas. As tentativas e os conflitos são contados no relatório.
5. **Hub SignalR.** O dono e os 200 alunos abrem um WebSocket para `/hubs/rooms` e invocam `JoinRoom(code)`. O cliente simulado implementa o handshake JSON, as invocações e os pings do hub sobre o `WebSocket` nativo do Node.js. O script conta os alunos ligados em simultâneo após o fim desta fase.
6. **Perguntas e votos (RNF01).** Cada aluno cria uma dúvida (`POST /api/sessions/{code}/questions`) e vota na dúvida do aluno seguinte (`POST /api/questions/{id}/votes`), com concorrência 20 em cada fase. Se a dúvida desse aluno faltar, o voto fica por executar e é registado como falha. O script mede o tempo desde o início da escrita REST até à primeira receção do respetivo `QuestionChanged` por cliente. Usa o texto único da dúvida no primeiro evento (um voto) e o ID no segundo (dois votos).
7. **Critério do RNF01.** Todos os alunos têm de concluir a entrada na sala, todas as escritas previstas têm de ter sucesso e todas as ligações têm de se manter abertas até ao fim. Para cada escrita bem-sucedida, espera-se uma entrega única a cada destinatário previsto (dono e todos os alunos), em até 2 s. Entregas repetidas são ignoradas e eventos de escritas falhadas são excluídos. O relatório distingue falhas REST, entregas em falta, entregas fora do limiar e ligações perdidas.
8. **Carga inicial (RNF08).** O script obtém o HTML e os ficheiros locais referenciados diretamente, mede o tamanho dos conteúdos e estima a transferência em 4G a 10 Mbps e 50 ms de RTT. O modelo usa dois RTT mais o tempo de transferência dos bytes obtidos. A estimativa fica indisponível se algum desses ficheiros devolver erro HTTP.

Os números abaixo vêm do relatório histórico `test-results/carga-200.json` (pasta ignorada pelo Git).

## Carga efetiva e resultados

### Resumo dos objetivos

| Requisito | Objetivo | Resultado | Estado |
|---|---|---|---|
| RNF01 | Atualização em tempo real até 2 s | Perguntas: p95 151,2 ms, máx. 169,3 ms. Votos: p95 1832,1 ms, p99 3286,4 ms, máx. 3303,6 ms | **Não cumprido** no máximo dos votos |
| RNF07 | Pelo menos 200 utilizadores simultâneos por sala | 200 alunos simulados + dono ligados ao hub; 200/200 joins concluídos | **Capacidade de ligação demonstrada no cenário simulado. Validação integral pendente.** |
| RNF08 | Carregamento inicial inferior a 3 s em 4G | 377 939 bytes (369,1 KiB); estimativa de transferência em 4G: 402 ms | **Estimativa abaixo de 3 s. Validação em browser pendente.** |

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

Esta execução demonstrou que uma sala aceitou 200 alunos simulados e o dono, com entradas concluídas após repetições. A validação integral do RNF07 requer um cenário representativo da atividade simultânea do frontend.

### RNF01 — Atualização em tempo real

| Fase | Escritas REST | Entregas SignalR | p50 | p95 | p99 | Máx. |
|---|---|---|---|---|---|---|
| Criar dúvidas | 200/200 em 82,5 ms (média); p95 169,1 ms | 40 200 (200 eventos × 201 clientes) | 68,3 ms | 151,2 ms | 164,5 ms | 169,3 ms |
| Votar | 200/200; p95 1825,4 ms; máx. 3300,8 ms | 40 200 (200 eventos × 201 clientes) | 29,4 ms | 1832,1 ms | 3286,4 ms | 3303,6 ms |

O script original reportou 40 200 entregas por fase sem validar a unicidade por cliente. As latências observadas nas dúvidas ficaram abaixo de 2 s. Nos votos, a mediana foi de 29,4 ms e o p95 de 1832,1 ms. O p99 (3286,4 ms) e o máximo (3303,6 ms) ultrapassaram 2 s, pelo que o RNF01 falhou nesta execução. O código dos votos repete deadlocks até 3 vezes. Em carga concorrente, algumas transações `Serializable` esperam pela deteção de deadlock antes de repetir e concluir.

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

A estimativa cobre a transferência dos recursos medidos. A validação do RNF08 exige medir o carregamento inicial num browser com rede 4G ou um perfil equivalente, incluindo recursos carregados indiretamente, chamadas à API, execução de JavaScript e renderização.

## Limitações

- Cliente, API, proxy e SQL Server correm na mesma máquina, em loopback. Os tempos não incluem latência real de rede, TLS, DNS nem dispositivos dos alunos.
- Os 201 clientes são ligações num único processo Node.js, que partilha o host com o servidor.
- Os clientes simulados cobrem login, entrada, perguntas, votos e receção de eventos. O frontend também verifica o estado da sala, carrega e volta a consultar as dúvidas ao receber eventos e volta a sincronizar após recuperar a ligação. O script omite esses pedidos REST e a atividade do browser, incluindo renderização, pelo que a carga exercida é parcial.
- Os dados são de uma execução única. O resultado varia com a carga da máquina e do Docker Desktop.
- Os alunos entram com repetição de `409` até 8 tentativas. Sem repetição, o comportamento observado no `join` concorrente é de conflitos frequentes.
- O limite de login por IP obriga a esperas quando se autenticam mais de 120 contas no mesmo minuto; isso faz parte do comportamento atual e está refletido no script.
- RNF08 é estimado a partir dos bytes servidos; não substitui uma medição de browser (Lighthouse ou DevTools) em 4G.
- O problema de desempenho dos votos concorrentes (ultrapassagem de 2 s por retries de deadlock) e os conflitos `409` no `join` ficam registados como riscos a tratar noutra issue; a issue #50 só mede e documenta.

## Como repetir

Na raiz do repositório, com Docker ativo, Compose v2.24.4 ou posterior (suporte a `!override`), Bash e Node.js 22 ou posterior:

1. Garantir que o `.env` tem `MSSQL_SA_PASSWORD`, `DEMO_JWT_KEY` e `DEMO_OTP_KEY` (ver `README.md` e `docs/implantacao.md`).
2. Arrancar a stack isolada. A base de dados fica no volume `hermes-carga_sqldata`, sem porta SQL publicada. A aplicação usa `127.0.0.1:8081`. Para mudar a porta, definir `HERMES_CARGA_PORT` e passar a URL correspondente ao script com `--url`.

   ```bash
   docker compose -p hermes-carga -f docker-compose.demo.yml -f docker-compose.carga.yml up -d --build
   ```

3. Criar as contas de carga na base de dados isolada:

   ```bash
   ./scripts/carga/preparar-contas.sh 200
   ```

4. Correr o teste de carga:

   ```bash
   node scripts/carga/carga.mjs --estudantes 200
   ```

   O relatório fica em `test-results/carga.json`. O código de saída é 0 quando o RNF01 passa no cenário, 200 alunos simulados se ligam em simultâneo e a estimativa para 4G fica abaixo de 3 s. Um erro de execução ou um critério em falta devolve código 1. O relatório regista a validação integral dos RNF07 e RNF08 como pendente.
5. Parar a stack quando terminar:

   ```bash
   docker compose -p hermes-carga -f docker-compose.demo.yml -f docker-compose.carga.yml down
   ```

### Teste de fumo

Com a stack de carga ativa, executar:

```bash
./scripts/carga/preparar-contas.sh 5
node scripts/carga/carga.mjs --estudantes 5 --saida test-results/carga-fumo.json
```

Uma execução de fumo bem-sucedida mostra cinco entradas, seis clientes ligados até ao fim, cinco perguntas e cinco votos com 30 entregas únicas em cada fase, e RNF01 cumprido no cenário. O código de saída esperado é 1, correspondente ao limiar de 200 alunos do RNF07. Confirmar os resultados no JSON.

No fumo de 23 de dezembro de 2026, ambas as fases tiveram 30/30 entregas únicas e a maior latência foi de 1857,8 ms. A medição de capacidade com 200 alunos na nova stack e o carregamento em browser sob condições de 4G continuam por validar.
