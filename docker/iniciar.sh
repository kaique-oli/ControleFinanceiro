#!/usr/bin/env bash
# Sobe PostgreSQL e, quando ele estiver pronto, a API (que serve também o front).
# Se qualquer um dos dois terminar, encerra o outro e sai — o "restart" do Docker recomeça tudo.
set -euo pipefail

: "${POSTGRES_DB:?defina POSTGRES_DB}"
: "${POSTGRES_USER:?defina POSTGRES_USER}"
: "${POSTGRES_PASSWORD:?defina POSTGRES_PASSWORD}"
export ConnectionStrings__Postgres="${ConnectionStrings__Postgres:-Host=127.0.0.1;Port=5432;Database=${POSTGRES_DB};Username=${POSTGRES_USER};Password=${POSTGRES_PASSWORD}}"

encerrar() {
  echo "[iniciar] encerrando…"
  [[ -n "${API_PID:-}" ]] && kill -TERM "$API_PID" 2>/dev/null || true
  [[ -n "${PG_PID:-}" ]] && kill -TERM "$PG_PID" 2>/dev/null || true   # SIGTERM = smart shutdown do Postgres
  wait 2>/dev/null || true
}
trap 'encerrar; exit 0' TERM INT

# 1) PostgreSQL pelo entrypoint oficial (inicializa o volume na primeira vez, roda como usuário postgres)
docker-entrypoint.sh postgres &
PG_PID=$!

echo "[iniciar] aguardando PostgreSQL…"
until pg_isready -h 127.0.0.1 -p 5432 -U "$POSTGRES_USER" -d "$POSTGRES_DB" -q; do
  kill -0 "$PG_PID" 2>/dev/null || { echo "[iniciar] PostgreSQL terminou durante a inicialização"; exit 1; }
  sleep 1
done
echo "[iniciar] PostgreSQL pronto"

# 2) API sem privilégios (aplica migrations pendentes e serve o front em :8080)
cd /app
gosu app dotnet ControleFinanceiro.Api.dll &
API_PID=$!

# 3) o primeiro que cair derruba o container
set +e
wait -n "$PG_PID" "$API_PID"
codigo=$?
echo "[iniciar] um dos processos terminou (código $codigo)"
encerrar
exit "$codigo"
