# Implantação e instalação (issue #59 / T34)

O Hermes corre num ambiente de teste em contentores, num servidor local (um PC). Não é um ambiente de produção.

## Diagrama de implantação

```mermaid
flowchart LR
    privado["Browser de um equipamento autorizado<br/>LAN privada controlada"]

    subgraph pc["Servidor local: PC com Docker"]
        local["Browser no PC"]
        subgraph compose["Projeto Docker Compose hermes-demo"]
            subgraph proxy["Rede proxy"]
                web["web · Caddy 2 + Vue<br/>172.30.98.2:80"]
            end
            api["api · ASP.NET Core 10<br/>porta 8080 · ligada a ambas as redes"]
            subgraph dados["Rede default"]
                migrate["migrate<br/>efbundle, corre uma vez"]
                db[("db<br/>SQL Server 2022<br/>porta 1433")]
            end
        end
        volume[("volume sqldata")]
    end

    local -- "HTTP e WebSocket · 127.0.0.1:8080 por defeito" --> web
    privado -- "HTTP e WebSocket · IP privado do PC e porta autorizada" --> web
    web -- "proxy · /api e /hubs" --> api
    api -- "default · TCP 1433" --> db
    migrate -- "cria e atualiza as tabelas" --> db
    db --- volume
```

Só o `web` publica uma porta no PC. Na rede `proxy`, a API recebe o tráfego do Caddy e aceita `X-Forwarded-For` e `X-Forwarded-Proto` apenas do seu IP fixo para aplicar os limites por IP de cliente. A API, o serviço de migrações e a base de dados comunicam pela rede `default`. A API e a base de dados não publicam portas no PC.

O Compose aguarda que `db` fique saudável e que `migrate` termine com sucesso antes de iniciar `api`. O `web` inicia depois do arranque da `api`.

## Requisitos

No PC que corre o sistema:

- Docker com `docker compose` (Docker Desktop ou Docker Engine);
- o código do repositório;
- ligação à internet na primeira vez, para descarregar as imagens e os pacotes.

Não é preciso instalar .NET, Node nem SQL Server. As versões vêm das imagens usadas:

| Componente | Imagem |
|---|---|
| Compilação da API | `mcr.microsoft.com/dotnet/sdk:10.0` |
| API e migrações | `mcr.microsoft.com/dotnet/aspnet:10.0` |
| Compilação do frontend | `node:24-slim` |
| Servidor web | `caddy:2-alpine` |
| Base de dados | `mcr.microsoft.com/mssql/server:2022-latest` |

## Configuração

No ficheiro `.env`, na raiz do repositório (modelo em [`.env.example`](../.env.example)). Nunca colocar valores reais no Git.

| Variável | Obrigatória | Para quê |
|---|---|---|
| `MSSQL_SA_PASSWORD` | sim | Password do SQL Server (8 ou mais caracteres, com maiúsculas, minúsculas e números). Fica fixada quando o volume é criado |
| `DEMO_JWT_KEY` | sim | Assina os tokens de sessão (32 ou mais caracteres) |
| `DEMO_OTP_KEY` | sim | Protege os códigos de confirmação (32 ou mais caracteres, diferente da anterior) |
| `HERMES_BIND_IP` | não | IPv4 da interface do PC onde o Caddy publica a porta (`127.0.0.1` por defeito) |
| `HERMES_PORT` | não | Porta da aplicação no PC (8080 por defeito) |
| `VITE_GOOGLE_CLIENT_ID` | não | Ativa o botão de login com Google na compilação do frontend. Usar `localhost` e uma origem autorizada no Google Cloud |

## Acesso local e em rede privada

Por defeito, abrir `http://localhost:8080` no PC que corre o Compose. Se `HERMES_PORT` for alterada, usar a porta configurada.

Para uma demonstração em LAN privada e isolada, definir `HERMES_BIND_IP` no `.env` com o IPv4 privado da interface do PC nessa rede. Os equipamentos autorizados usam `http://<HERMES_BIND_IP>:<HERMES_PORT>`. Restringir na firewall a interface, a porta TCP e as origens autorizadas. Manter a porta sem encaminhamento no router nem túneis públicos. Confirmar o acesso de uma origem autorizada e o bloqueio de uma origem fora da lista antes da sessão. Usar só contas e dados de teste, pois o tráfego usa HTTP e a API corre em `Development`. [Instruções de firewall e verificação](../README.md#acesso-numa-rede-privada-controlada)

## Instalar, usar e parar

Na raiz do repositório, correr `docker compose -f docker-compose.demo.yml up -d --build`. Consultar os códigos de confirmação com `docker compose -f docker-compose.demo.yml logs -f api`. Parar com `docker compose -f docker-compose.demo.yml down`, que mantém o volume `hermes-demo_sqldata`. [Passos completos e limitações](../README.md#ambiente-de-teste-em-contentores-servidor-local)

Depois de atualizar o código, o mesmo comando de arranque reconstrói as imagens e aplica as migrações novas. Antes da atualização, guardar a revisão em funcionamento, a configuração e um backup da base de dados. [Procedimento de rollback](../README.md#rollback-da-demo)
