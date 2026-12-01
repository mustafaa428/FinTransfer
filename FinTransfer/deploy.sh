#!/usr/bin/env bash
set -euo pipefail

GREEN='\033[0;32m'
YELLOW='\033[1;33m'
RED='\033[0;31m'
NC='\033[0m'

if [ ! -f .env ]; then
  if [ -f .env.example ]; then
    echo -e "${YELLOW}[INFO] .env bulunamadı, .env.example kopyalanıyor...${NC}"
    cp .env.example .env
  else
    echo -e "${RED}[ERROR] .env veya .env.example bulunamadı!${NC}"
    exit 1
  fi
fi

set -a
source .env
set +a

ENABLE_MONITORING=false
for arg in "$@"; do
  case $arg in
    --monitoring)
      ENABLE_MONITORING=true
      shift
      ;;
  esac
done

echo -e "${GREEN}=== 1. Altyapı Servisleri Başlatılıyor (PostgreSQL, RabbitMQ, MailHog) ===${NC}"
docker compose --profile infra up -d

echo -e "${YELLOW}PostgreSQL sağlığı bekleniyor...${NC}"
until docker exec fintransfer-postgres pg_isready -U "$POSTGRES_USER" -d "$POSTGRES_DB" >/dev/null 2>&1; do
  sleep 2
done

echo -e "${GREEN}=== 2. Hangfire Veritabanı Kontrol Ediliyor ($HANGFIRE_DB) ===${NC}"
DB_EXISTS=$(docker exec fintransfer-postgres psql -U "$POSTGRES_USER" -d postgres -tAc "SELECT 1 FROM pg_database WHERE datname='${HANGFIRE_DB}'")
if [ "$DB_EXISTS" != "1" ]; then
  echo -e "${YELLOW}$HANGFIRE_DB oluşturuluyor...${NC}"
  docker exec fintransfer-postgres psql -U "$POSTGRES_USER" -d postgres -c "CREATE DATABASE \"${HANGFIRE_DB}\";"
else
  echo -e "${GREEN}$HANGFIRE_DB zaten mevcut.${NC}"
fi

echo -e "${GREEN}=== 3. Veritabanı Migration Çalıştırılıyor ===${NC}"
docker compose --profile migration up --build --abort-on-container-exit migration
MIGRATION_EXIT_CODE=$(docker inspect fintransfer-migration --format='{{.State.ExitCode}}')

if [ "$MIGRATION_EXIT_CODE" -ne 0 ]; then
  echo -e "${RED}[ERROR] Migration başarısız oldu! Exit Code: $MIGRATION_EXIT_CODE${NC}"
  exit 1
fi
docker rm -f fintransfer-migration >/dev/null 2>&1 || true

echo -e "${GREEN}=== 4. Uygulama Servisleri Başlatılıyor (WebAPI, Hangfire, Consumer) ===${NC}"
docker compose --profile app up -d --build

if [ "$ENABLE_MONITORING" = true ]; then
  echo -e "${GREEN}=== 5. Monitoring Servisleri Başlatılıyor (Grafana, Loki, Promtail) ===${NC}"
  docker compose --profile monitoring up -d
fi

echo -e "\n${GREEN}====================================================${NC}"
echo -e "${GREEN}FinTransfer Başarıyla Ayağa Kalktı!${NC}"
echo -e "  WebAPI & Swagger : http://localhost:${WEBAPI_PORT}/swagger"
echo -e "  Hangfire Panel   : http://localhost:${HANGFIRE_PORT}/hangfire"
echo -e "  MailHog (Dekont) : http://localhost:${MAILHOG_UI_PORT}"
echo -e "  RabbitMQ Panel   : http://localhost:${RABBITMQ_MGMT_PORT} (${RABBITMQ_USER}/${RABBITMQ_PASS})"
if [ "$ENABLE_MONITORING" = true ]; then
  echo -e "  Grafana Panel    : http://localhost:${GRAFANA_PORT} (${GRAFANA_ADMIN_USER}/${GRAFANA_ADMIN_PASSWORD})"
fi
echo -e "${GREEN}====================================================${NC}"