# Implantação e instalação (issue #59 / T34)

O Hermes corre num ambiente de teste em contentores, num servidor local (um PC). Não é um ambiente de produção.

## Diagrama de implantação

```mermaid
flowchart LR
    subgraph rede["Rede local"]
        browser["Browser<br/>professor e alunos"]
    end

    subgraph pc["Servidor local: PC com Docker"]
        subgraph compose["Projeto Docker Compose hermes-demo"]
            web["web<br/>Caddy 2 + frontend Vue<br/>porta 80"]
            api["api<br/>ASP.NET Core 10<br/>porta 8080"]
            migrate["migrate<br/>efbundle, corre uma vez"]
            db[("db<br/>SQL Server 2022<br/>porta 1433")]
        end
        volume[("volume sqldata")]
    end

    browser -- "HTTP e WebSocket, porta 8080 do PC" --> web
    web -- "/api e /hubs" --> api
    api -- "TCP 1433" --> db
    migrate -- "cria e atualiza as tabelas" --> db
    db --- volume
```

Só o `web` tem uma porta aberta no PC. A API e a base de dados só são acessíveis dentro da rede do Compose.

Ordem de arranque: `db` fica saudável, `migrate` termina com sucesso, arranca a `api` e depois o `web`.

## Requisitos

No PC que corre o sistema:

- Docker com `docker compose` (Docker Desktop ou Docker Engine);
- o código do repositório;
- ligação à internet na primeira vez, para descarregar as imagens e os pacotes.

Não é preciso instalar .NET, Node nem SQL Server. As versões vêm das imagens usadas:

| Componente | Imagem |
|---|---|
| Compilação da API | `mcr.microsoft.com/dotnet/sdk:10.0` |
| API | `mcr.microsoft.com/dotnet/aspnet:10.0` |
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
| `HERMES_PORT` | não | Porta da aplicação no PC (8080 por defeito) |
| `VITE_GOOGLE_CLIENT_ID` | não | Mostra o login com Google, que só funciona em `localhost` |

## Instalar, usar e parar

Os passos, os códigos de confirmação, as limitações e a firewall estão no [README](../README.md#ambiente-de-teste-em-contentores-servidor-local).

Depois de atualizar o código, o mesmo comando de arranque reconstrói as imagens e aplica as migrações novas.
