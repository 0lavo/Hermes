# Limitações conhecidas

Lista única das limitações funcionais, de segurança, operacionais e de desempenho do Hermes no estado da `main` em dezembro de 2026. Os detalhes de privacidade e segurança estão em [privacidade.md](privacidade.md). Os testes de carga estão em [desempenho-t25.md](desempenho-t25.md).

## Funcionalidades

- Registo local e login com Google. O Google exige o endereço `http://localhost:5173` nas origens autorizadas e, em modo de teste, só entram as contas autorizadas. Se já existir conta local com o mesmo e-mail, o login Google devolve 409 e não associa as contas.
- O registo local não devolve token. A conta só entra depois de confirmar o e-mail com um código OTP de 6 dígitos. Um login com a palavra-passe correta numa conta por confirmar devolve 403.
- A confirmação de e-mail e a reposição da palavra-passe dependem do envio de e-mail. Em Development com `Email:Provider=Console`, o código OTP é registado em claro na consola da API. A resposta 202 confirma a aceitação do pedido e não a entrega. Um reinício da API descarta pedidos ainda em fila.
- A demo usa o remetente de consola. Os códigos OTP podem ser consultados com `docker compose -f docker-compose.demo.yml logs -f api`. Registar um participante de cada vez para não trocar códigos.
- Não há ecrã para alterar nome ou e-mail, nem para eliminar a conta ou exportar dados pessoais. A palavra-passe só se altera pelo fluxo de recuperação.
- O anonimato esconde o nome de colegas e professor na API e na interface. A base de dados mantém a ligação entre dúvida, voto e conta. Ver [privacidade.md](privacidade.md).
- O código da sala tem 6 dígitos. O limite de `join` é 10 pedidos por minuto por utilizador, mas o código não deve ser tratado como segredo forte.
- O formulário de criação de salas tem o campo opcional **Subject / Description**. O frontend mostra o valor temporariamente após a criação. O backend ainda não o guarda nem o devolve, pelo que a descrição desaparece ao recarregar a lista a partir da API.
- Reabrir uma sala cria uma sessão nova. Participantes e dúvidas da sessão anterior não passam para a nova e o aluno tem de fazer `join` outra vez.
- O histórico mostra só sessões encerradas e só ao dono. A sessão ativa aparece no dashboard.
- Arquivar exige que a sala não tenha sessão ativa. Eliminar exige que a sala esteja arquivada. A eliminação apaga a sala e os dados associados; as contas não são tocadas.
- Uma dúvida removida pelo professor (US18) sai das listas, do dashboard e do histórico. A linha fica na base de dados com `Status = Removed`, o texto e o autor. Não é possível restaurar uma dúvida removida.
- O CSV dos Archives exporta as salas arquivadas listadas. Não existe exportação de uma sessão isolada.
- Salas onde entrei apresenta uma linha por sala e não uma linha por sessão.
- O botão de copiar o código da sala exige `localhost` ou HTTPS por causa da Clipboard API.
- A rota `/test` do design system continua pública e só deve ser retirada quando deixar de ser necessária.

## Segurança e privacidade

- O anonimato é uma regra de apresentação na API e na interface. Quem tem acesso à base de dados consegue identificar autores e votantes.
- O JWT fica em `sessionStorage`, acessível a JavaScript. O logout limpa a sessão no cliente mas não revoga o token no servidor; um token copiado continua válido até expirar (8 horas). Só a reposição da palavra-passe revoga tokens anteriores.
- O SignalR envia o token no URL (`?access_token=`), porque o WebSocket do navegador não aceita cabeçalhos. Esse URL pode aparecer em logs de proxy ou histórico de rede.
- O Caddyfile não define CSP nem cabeçalhos de segurança adicionais. O frontend carrega scripts e tipos de letra externos do Google.
- A demo e o desenvolvimento usam o utilizador `sa` do SQL Server. Não existe login SQL dedicado com permissões mínimas.
- `POST /api/sessions` não tem limite de pedidos. Os limites de `join`, criação de dúvida e votos são por utilizador; os de autenticação e OTP são por IP.
- Os contadores de limites, o bloqueio de login e a fila de pedidos OTP vivem em memória, por processo. Reiniciar a API limpa os contadores e descarta pedidos em fila. Várias instâncias da API não partilham estes estados, e a revogação de JWT fecha ligações SignalR apenas na instância que processou o reset.
- Em Development/demo, o `ConsoleEmailSender` imprime o código OTP nos logs. Em produção a API recusa a consola e exige Resend.
- A API não guarda registo de auditoria das ações do professor (marcar como respondida, remover dúvida).
- Há 1 aviso moderado em dependência de produção do frontend (`axios` 1.21.1, `GHSA-26pv-57r2-4g6r`). O backend não tem avisos NuGet na revisão. Os avisos em dependências de teste do frontend estão descritos em [auditoria-seguranca-t22.md](auditoria-seguranca-t22.md).
- Não há eliminação de conta nem exportação de dados pessoais, nem política de retenção automática. Os códigos OTP expirados ou consumidos ficam na tabela `OneTimeCodes`.
- A demo corre em `Development` e por HTTP. As passwords e os tokens circulam em claro na rede e os erros internos podem mostrar detalhes técnicos. Só deve ser usada em LAN privada com contas e dados de teste.
- O estado dos alertas de secret scanning, Dependabot e code scanning do GitHub ficou por confirmar na revisão. O CI não corre auditoria de vulnerabilidades. As actions e imagens do CI não estão fixadas por SHA nem digest.

## Operação

- O procedimento de teste em contentores não é uma implantação de produção. Não há terminação TLS no Compose, nem HTTPS por defeito.
- A stack demo foi pensada para um PC com Docker. A API corre como instância única; não há escala horizontal nem estado partilhado entre instâncias.
- Não há monitorização, alertas nem recolha centralizada de logs. Os registos ficam nos logs dos contentores.
- A cópia de segurança do rollback fica num ficheiro local do PC e contém a base de dados completa. A proteção desse ficheiro é responsabilidade de quem administra a demo.
- O volume `hermes_sqldata` e o volume `hermes-demo_sqldata` guardam os dados entre arranques. `docker compose down -v` apaga-os.
- A password do `sa` fica fixada na criação do volume. Mudá-la num volume existente exige o procedimento T-SQL do `README.md`.
- A primeira execução precisa de internet para descarregar imagens e pacotes.
- A versão exata do runtime .NET na imagem de produção continua por confirmar, conforme registado em [auditoria-seguranca-t22.md](auditoria-seguranca-t22.md).

## Desempenho

- RNF01 (atualização em tempo real até 2 s). No ensaio histórico com 200 alunos simulados, as latências observadas nas dúvidas ficaram abaixo de 2 s. O script original contou as entregas em agregado, sem validar que cada destinatário recebeu cada evento uma única vez. Nos votos, o p99 (3286 ms) e o máximo (3304 ms) ultrapassaram o limiar. O teste de fumo posterior verificou entregas únicas com cinco alunos. A validação com o script atualizado para 200 alunos continua pendente.
- RNF07 (200 utilizadores simultâneos por sala): 200 alunos simulados e o dono ficaram ligados ao hub, com 271 conflitos 409 em 471 tentativas de `join`. A validação integral com atividade de browser está pendente.
- RNF08 (carregamento inicial abaixo de 3 s em 4G): apenas estimado por bytes transferidos (402 ms). Não houve medição em browser com rede 4G.
- Os ensaios correram em loopback, na mesma máquina e com clientes simulados. Não incluem latência real, TLS, DNS nem renderização no browser.
- O limite de login de 120 pedidos por 60 s por IP obriga a esperas quando mais de 120 contas entram no mesmo minuto a partir do mesmo IP.

## Processo e documentação

- Este documento e o de privacidade resultam de uma revisão estática. Não houve teste de intrusão, análise dinâmica com ZAP nem auditoria jurídica.
- Os itens de código identificados na revisão da issue #65 não foram alterados durante o code freeze. O comentário da issue #65 lista os itens que devem passar para issues separadas no backlog.
- O `docs/openapi.json` é gerado pela API. Alterações ao contrato REST têm de ser acompanhadas da regeneração do ficheiro.
