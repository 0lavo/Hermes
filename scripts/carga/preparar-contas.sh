#!/usr/bin/env bash
# Prepara contas locais já confirmadas para os testes de carga (T25 / issue #50).
# Só deve ser usado na base de dados descartável do ambiente demo (docker-compose.demo.yml).
# Não toca na base de dados de desenvolvimento nem em produção.
#
# Uso: scripts/carga/preparar-contas.sh [numero_alunos]
# Cria dono.carga@hermes.pt e carga0@hermes.pt ... carga[N-1]@hermes.pt
# com a password HermesCarga2026 (hash BCrypt fixo, só para testes).

set -euo pipefail

ALUNOS="${1:-200}"
if ! [[ "$ALUNOS" =~ ^[0-9]+$ ]] || (( ALUNOS < 1 )); then
  echo "O número de alunos tem de ser um inteiro positivo." >&2
  exit 1
fi

RAIZ="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$RAIZ"

if [[ -f .env ]]; then
  set -a
  # shellcheck disable=SC1091
  . ./.env
  set +a
fi

if [[ -z "${MSSQL_SA_PASSWORD:-}" ]]; then
  echo "MSSQL_SA_PASSWORD em falta. Define-o no .env da raiz." >&2
  exit 1
fi

# O Compose interpola estas variáveis em qualquer comando; os contentores já em execução
# mantêm os valores com que arrancaram, por isso aqui só servem para a interpolação passar.
export DEMO_JWT_KEY="${DEMO_JWT_KEY:-interpolacao-apenas-para-exec-32-caracteres-0001}"
export DEMO_OTP_KEY="${DEMO_OTP_KEY:-interpolacao-apenas-para-exec-32-caracteres-0002}"

# Hash BCrypt (work factor 11) de "HermesCarga2026". É uma password de testes, não é segredo.
HASH='$2a$11$bffsqWmzYkdhKiUNNKDWZOkZ5V9oqx7wrU9H.IDHx7Fb6BwAFT0Xa'

sql() {
  docker compose -f docker-compose.demo.yml exec -T db \
    sh -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -d Hermes'
}

{
  echo "SET NOCOUNT ON;"
  echo "SET QUOTED_IDENTIFIER ON;"
  for email in "dono.carga@hermes.pt" $(seq 0 $((ALUNOS - 1)) | sed 's/.*/carga&@hermes.pt/'); do
    nome="Aluno Carga ${email%%@*}"
    [[ "$email" == "dono.carga@hermes.pt" ]] && nome="Dono Carga"
    echo "IF NOT EXISTS (SELECT 1 FROM Users WHERE Email = N'${email}') INSERT INTO Users (Name, Email, PasswordHash, EmailConfirmedAt, CreatedAt) VALUES (N'${nome}', N'${email}', N'${HASH}', SYSUTCDATETIME(), SYSUTCDATETIME());"
  done
  echo "SELECT COUNT(*) AS ContasCarga FROM Users WHERE Email = N'dono.carga@hermes.pt' OR Email LIKE N'carga%@hermes.pt';"
} | sql

echo "Contas de carga prontas (${ALUNOS} alunos + dono)."
