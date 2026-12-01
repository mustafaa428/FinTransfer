#!/usr/bin/env bash
set -euo pipefail

if [ -f .env ]; then
  set -a
  source .env
  set +a
fi

export DOCKER_BUILDKIT=1
export COMPOSE_DOCKER_CLI_BUILD=1

echo "=== 1. Altyapı Servisleri Başlatılıyor (PostgreSQL, RabbitMQ, MailHog) ==="
docker compose --profile infra up -d

echo "=== 2. Uygulama İmajları Paralel Derleniyor ==="
docker compose --profile infra --profile migration --profile api --profile hangfire --profile consumer build --parallel

echo "=== 3. Veritabanı (Hangfire DB + Ana DB + Seed) Migration Çalıştırılıyor ==="
docker compose --profile infra --profile migration run --rm --no-deps migration

echo "=== 4. Uygulama Servisleri Başlatılıyor (WebAPI, Hangfire, Consumer) ==="
docker compose --profile infra --profile api --profile hangfire --profile consumer up -d --no-deps webapi hangfire consumer

echo "=== Tamamlandı! Aktif Konteyner Durumu ==="
docker compose --profile infra --profile api --profile hangfire --profile consumer ps