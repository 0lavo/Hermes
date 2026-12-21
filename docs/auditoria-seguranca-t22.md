# T22 — Auditoria de dependências e segurança

Registo da [issue #47](https://github.com/0lavo/Hermes/issues/47). A auditoria inicial usou o commit `d1ab00f` como referência. Esta fase corrige as dependências de desenvolvimento que admitem uma atualização compatível e fecha as ligações SignalR na expiração do JWT.

## Alterações

- **`cross-spawn` 7.0.6 → 7.1.2.** O lockfile resolve a versão corrigida para ESLint e `npm-run-all2`, que declaram `^7.0.6`. Os avisos identificados afetam a criação de processos em Windows, em ferramentas de desenvolvimento. [CVE-2026-137199](https://github.com/advisories/GHSA-ghv9-86vm-4v8m), [CVE-2026-137198](https://github.com/advisories/GHSA-m6qr-m48x-3xhh), [CVE-2026-137197](https://github.com/advisories/GHSA-w3gc-668g-rf8f).
- **`typescript-eslint` 8.72.2 → 8.77.0 e `minimatch` 11.0.21 no lint.** A atualização respeita o intervalo `^8.60.0` de `@vue/eslint-config-typescript`. O parser passa a aceitar a série 11 de `minimatch`, que já era aceite pelo ESLint e por `@eslint/config-array`. A alteração foi feita no lockfile, mantendo os intervalos do manifesto.
- **SignalR.** O endpoint `/hubs/rooms` ativa `CloseOnAuthenticationExpiration`. Os testes de integração verificam o fecho de um WebSocket com JWT expirado e a entrega do evento de fim de sessão a clientes válidos por WebSocket e long polling. [Documentação SignalR](https://learn.microsoft.com/aspnet/core/signalr/authn-and-authz).

## Validação

O ambiente local de validação foi atualizado para o SDK .NET 10.0.405 e para os runtimes .NET e ASP.NET Core 10.0.16.

| Comando | Resultado |
|---|---|
| `npm ci` | Instalação concluída a partir do lockfile em Windows, com Node.js 26.13.1 e npm 11.20.0. |
| `npm audit --package-lock-only` | 5 entradas moderadas no grafo completo. A auditoria inicial tinha 12 entradas, incluindo 1 crítica. |
| `npm audit --package-lock-only --omit=dev` | 0 avisos no grafo de produção. |
| `oxlint .` e `eslint .` | Ambos concluídos com sucesso, em modo de verificação. |
| `npm run type-check` | Concluído com sucesso. |
| `npm run test:unit -- --run` | 117 testes aprovados em 10 ficheiros. |
| `npm run build` | Build de produção concluído em Windows, incluindo o type-check. |
| `dotnet package list --project Hermes.slnx --vulnerable --include-transitive --no-restore` | 0 avisos diretos ou transitivos em `Hermes.Api` e `Hermes.Tests`, após um restore com `NuGetAuditMode=all`. |
| `dotnet build Hermes.slnx -c Release --no-restore` | Concluído com 0 avisos e 0 erros. |
| `dotnet test Hermes.Tests/Hermes.Tests.csproj -c Release --no-build` | 266 testes aprovados e 0 ignorados, incluindo SignalR e as integrações com bases descartáveis no SQL Server Express 2022 local. |
| `dotnet test Hermes.Tests/Hermes.Tests.csproj -c Release --no-restore --filter FullyQualifiedName~RoomHubTests` | 6 testes aprovados, 0 falhas e 0 ignorados. O diagnóstico do processo de testes confirmou .NET e ASP.NET Core 10.0.16. |

A primeira execução dos testes no Windows encontrou uma restrição de escrita no Event Log. A execução completa e a reexecução dos `RoomHubTests` usaram `Logging__EventLog__LogLevel__Default=None` no processo de testes.

## Riscos em aberto

- **Dependências de testes, gravidade moderada.** A cadeia `@vue/test-utils@2.5.1 → js-beautify@2.0.3` continua a usar `glob@13.0.7` e, através de `glob` e `editorconfig@3.0.2`, `minimatch@10.2.6`. O primeiro `glob` corrigido para o aviso identificado é o 14.0.6, fora de `^13.0.6`. O `editorconfig` declara `~10.2.4`, e a série 10 de `minimatch` disponível continua afetada. Aguardar uma versão compatível da cadeia de testes e reavaliar o lockfile nessa altura. O impacto identificado é local ao processamento de padrões pelas ferramentas de teste. [Aviso glob](https://github.com/advisories/GHSA-qxr8-q827-836c), [avisos minimatch](https://github.com/advisories/GHSA-g3hv-75wg-m249), [correspondência de literais](https://github.com/advisories/GHSA-c859-jr93-m5j4).
- **Runtime .NET em produção, gravidade alta.** A versão do runtime na instalação ou na imagem usada em produção continua por confirmar. A auditoria NuGet cobre os pacotes da solução. [Atualizações da Microsoft](https://devblogs.microsoft.com/dotnet/dotnet-and-dotnet-framework-december-2026-servicing-updates/).
- **Autenticação e publicação.** Ficam para seguimento a ativação por OTP de um registo iniciado por terceiros, a enumeração de contas, a duração do JWT e a revogação no logout. Na publicação, confirmar cabeçalhos e CORS efetivos, confiança do proxy, origem WebSocket e filtragem de `access_token` em logs e telemetria. A análise passiva com ZAP não foi realizada e fica como trabalho futuro num ambiente descartável, para verificar o tráfego e os cabeçalhos que chegam ao cliente.
