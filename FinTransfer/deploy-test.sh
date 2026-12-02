#!/usr/bin/env bash
set -euo pipefail

set -a
source .env
set +a

cleanup() {
  echo "=== Test containerlari temizleniyor ==="
  docker compose --profile test down -v --remove-orphans >/dev/null 2>&1 || true
  docker rm -f fintransfer-postgres-test fintransfer-redis-test >/dev/null 2>&1 || true
}
trap cleanup EXIT

echo "=== [0/3] Onceki test ortami ve port cakismalari temizleniyor ==="
docker compose --profile test down -v --remove-orphans >/dev/null 2>&1 || true
docker rm -f fintransfer-postgres-test fintransfer-redis-test >/dev/null 2>&1 || true

echo "=== [1/3] Izole test altyapisi baslatiliyor (postgres-test, redis-test) ==="
docker compose --profile test up -d --force-recreate postgres-test redis-test --wait

echo "=== [2/3] Test veritabani migration & seed calistiriliyor ==="
docker compose --profile test build migration-test
docker compose --profile test run --rm --no-deps migration-test

echo "=== [3/3] Unit & Integration Testler Docker icinde calistiriliyor ==="
docker compose --profile test build test-runner
docker compose --profile test run --rm --no-deps test-runner

echo "=== Tum testler basariyla tamamlandi ==="