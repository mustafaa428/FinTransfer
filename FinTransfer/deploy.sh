#!/usr/bin/env bash
set -euo pipefail

set -a
source .env
set +a

MODE="${1:-deploy}"

cleanup_test() {
  echo "=== Test ortami ve containerlar temizleniyor ==="
  docker compose --profile test rm -fsv postgres-test redis-test migration-test test-runner >/dev/null 2>&1 || true
  docker compose --profile test down -v --remove-orphans >/dev/null 2>&1 || true
}

if [[ "$MODE" == "test" ]]; then
  trap cleanup_test EXIT

  echo "=== [1/3] Test altyapisi baslatiliyor (postgres-test, redis-test) ==="
  docker compose --profile test up -d --wait postgres-test redis-test

  echo "=== [2/3] Test veritabani migration & seed calistiriliyor ==="
  docker compose --profile test build migration-test
  docker compose --profile test run --rm --no-deps migration-test

  echo "=== [3/3] Entegrasyon ve birim testleri calistiriliyor (test-runner) ==="
  docker compose --profile test build test-runner
  docker compose --profile test run --rm --no-deps test-runner

  exit 0
fi

echo "=== [1/5] Altyapi servisleri baslatiliyor (postgres, redis, rabbitmq, mailhog) ==="
docker compose --profile infra up -d --wait

echo "=== [2/5] Observability servisleri baslatiliyor (grafana, loki, promtail) ==="
docker compose --profile observability up -d --wait

echo "=== [3/5] Hangfire veritabani kontrol ediliyor ($HANGFIRE_DB) ==="
docker exec fintransfer-postgres psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -tc \
  "SELECT 1 FROM pg_database WHERE datname = '$HANGFIRE_DB'" | grep -q 1 || \
  docker exec fintransfer-postgres psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c \
  "CREATE DATABASE \"$HANGFIRE_DB\";"

echo "=== [4/5] Veritabani migration & seed calistiriliyor ==="
docker compose --profile infra --profile migration build migration
docker compose --profile infra --profile migration run --rm --no-deps migration

echo "=== [5/5] Uygulama servisleri baslatiliyor (webapi, hangfire, consumer) ==="
docker compose --profile infra --profile observability --profile api --profile hangfire --profile consumer up -d --build --wait

echo "=== Tum servisler ayakta ==="
docker compose --profile infra --profile observability --profile api --profile hangfire --profile consumer ps