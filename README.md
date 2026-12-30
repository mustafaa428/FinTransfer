# FinTransfer

.NET 10 ile geliştirdiğim hesap, defter (ledger) ve para transferi backend projesi (ve bağımsız WebUI arayüzü). Çift taraflı muhasebe kaydı, yarış durumlarına (race condition) karşı deterministik satır kilitleme, MassTransit ile transactional outbox/inbox mesajlaşması ve merkezi loglama gibi finansal sistemlerde kritik desenleri yerel ortamda uçtan uca doğrulamak için kurguladım.

> Mimari kararların, veritabanı tasarımının ve eşzamanlılık mantığının detayları için [ARCHITECTURE.md](./ARCHITECTURE.md) dosyasına bakabilirsin.

## Veritabanı Şeması

![FinTransfer Veritabanı Şeması](docs/database-diagram.png)

## Projede Neler Var?

Solution toplam **9 projeden** ve bağımsız **1 WebUI arayüzünden** oluşuyor:

* **FinTransfer.Domain:** Entity'ler (`Customer`, `Account`, `Transaction`, `LedgerEntry`, `DailySummaryReport`), enum'lar, event'ler (`TransactionCompletedEvent`) ve DTO'lar.
* **FinTransfer.Core:** Exception fırlatmak yerine akışı kontrol eden `Result` / `Result<T>` yapısı, `BaseValidator<T>` ve Türkçe karakter (`İ/I/ı`) aramalarını normalize eden `TurkishTextHelper`.
* **FinTransfer.Application:** MediatR CQRS handler'ları, validasyonlar, rol/sahiplik kontrolleri (`ICurrentUserService`) ve hata tanımları (`AppErrors`).
* **FinTransfer.Infrastructure:** `AppDbContext` (EF Core + PostgreSQL + MassTransit Outbox/Inbox tabloları), Dapper bağlantısı, Redis session işlemleri ve SMTP e-posta servisi.
* **FinTransfer.Migration:** Veritabanı tablolarını oluşturan ve test için örnek müşteri/hesap verilerini üreten bağımsız konsol uygulaması.
* **FinTransfer.WebAPI:** Ana API projesi (`8090` portu). Swagger, health check, rate limiting, CORS yapılandırması ve Redis session yönetimi.
* **FinTransfer.WebUI:** Backend'den bağımsız, HTML5, CSS3 ve modüler ES6 JavaScript ile geliştirilmiş tek sayfa (SPA) kullanıcı ve yönetici arayüzü.
* **FinTransfer.Consumer:** MassTransit + RabbitMQ üzerinden gelen `TransactionCompletedEvent` mesajlarını işleyip MailHog üzerinden işlem dekontu gönderen worker servisi.
* **FinTransfer.Hangfire:** Kendi izole PostgreSQL veritabanını kullanan Hangfire sunucusu (`8091` portu).
  * `BalanceReconciliationJob`: Hesap bakiyeleri ile `LedgerEntries` defterindeki `Credit - Debit` toplamını karşılaştırır; uyuşmazlıkta kritik log üretir.
  * `DailySummaryReportJob`: Son 24 saatteki işlemleri para birimi ve işlem tipine göre gruplayıp yöneticiye HTML tablo olarak gönderir.
* **FinTransfer.Test:** İzole PostgreSQL ve Redis üzerinde çalışan xUnit entegrasyon testleri ve k6 yük testi senaryoları.

## Neyi Neden Kullandım?

* **EF Core + Dapper (Hibrit Kullanım):** Şema ve migration yönetimini EF Core'a; kritik yazma işlemlerini ve rapor sorgularını ise performans/kontrol için ham SQL + Dapper'a bıraktım.
* **Satır Kilitleme (`SELECT ... FOR UPDATE`):** Eşzamanlı transferlerde bakiye yarışını önlemek için PostgreSQL satır kilitleme; deadlock riskini azaltmak içinse deterministik hesap kilitleme sırası kullandım.
* **UUIDv7:** `Guid.CreateVersion7()` ile sıralı anahtar üreterek klasik rastgele GUID'lerin yol açtığı indeks parçalanmasını (fragmentation) azalttım.
* **Çift Taraflı Defter (Ledger):** Tek bakiye kolonu yerine her hareketi `LedgerEntries` tablosunda `Credit` / `Debit` ve `BalanceAfter` ile tutarak denetlenebilir kayıt geçmişi oluşturdum.
* **MassTransit (Transactional Outbox / Inbox):** Bakiye güncellemesi ile `TransactionCompletedEvent` kaydını aynı transaction içinde yazarak mesaj kaybını önledim; consumer tarafında Inbox ve retry ile tekrar işlemeyi engelledim.
* **Redis Session (5 Dakika TTL):** Tarayıcıda JWT taşımak yerine Redis tabanlı session + `HttpOnly` cookie kullandım; 5 dakika hareketsizlikte oturum düşer.
* **Rate Limiting:** Health ve Swagger hariç; yazma isteklerine dakikada **20**, okuma isteklerine dakikada **100** istek sınırı uyguladım.
* **MailHog:** Yerel doğrulamada dekont ve günlük rapor maillerini (`8025` portu) yakalamak için ücretli/gerçek SMTP yerine MailHog tercih ettim.
* **Grafana + Loki + Promtail:** Serilog JSON logları Promtail ile toplanıp Loki'ye aktarılır, Grafana (`3000` portu) üzerinden izlenir.

## Klasör Yapısı

```text
FinTransfer/
├── observability/               # Loki, Promtail ve Grafana ayarları
├── FinTransfer.Domain/          # Entity, Enum, DTO ve Event'ler
├── FinTransfer.Core/            # Result pattern, BaseValidator ve yardımcılar
├── FinTransfer.Application/     # CQRS Command & Query handler'ları
├── FinTransfer.Infrastructure/  # EF Core, Dapper, Redis ve SMTP altyapısı
├── FinTransfer.Migration/       # DB migration ve seed uygulaması
├── FinTransfer.WebAPI/          # REST API (Port: 8090)
├── FinTransfer.WebUI/           # Bağımsız Vanilla JS/HTML/CSS Web Arayüzü
├── FinTransfer.Consumer/        # MassTransit RabbitMQ consumer
├── FinTransfer.Hangfire/        # Hangfire dashboard ve periyodik job'lar (Port: 8091)
├── FinTransfer.Test/            # xUnit testleri ve k6 yük testi scripti
│   ├── Fakes/
│   ├── Fixture/
│   ├── LoadTests/               # heavy-load-test.js
│   └── Tests/                   # Account, Auth, Customers, Deposit, Jobs, Reports, Transfer, Withdraw
├── .env.example                 # Örnek ortam değişkenleri ve port şablonu
├── docker-compose.yml           # Profil bazlı servis tanımları
├── deploy.sh                    # Yerel ortam başlatma scripti
└── deploy-test.sh               # İzole test ortamı scripti
```

## Kurulum ve Çalıştırma

### 1. Backend Servislerini Ayağa Kaldırma

Önce `.env.example` dosyasını `.env` olarak kopyalayıp değerleri doldurun; ardından tüm servisleri kendi izole ağında (`fintransfer-net`) ayağa kaldırın:

```bash
cp .env.example .env
chmod +x deploy.sh
./deploy.sh
```

### 2. Web Arayüzünü (FinTransfer.WebUI) Başlatma

1. `FinTransfer.WebAPI/Program.cs` (veya `appsettings.json` içindeki `Cors:AllowedOrigins`) bölümünde arayüz origin'inin (`http://localhost:5500`, `http://127.0.0.1:5500`) tanımlı olduğunu doğrulayın.
2. `FinTransfer.WebUI/index.html` (veya `login.html`) dosyasını statik sunucu (ör. VS Code Live Server) ile açın.
3. **Host Eşleşmesi:** `HttpOnly` + `SameSite=Lax` cookie politikası nedeniyle tarayıcı adresi ile `FinTransfer.WebUI/js/config.js` içindeki API host'u aynı olmalıdır (`localhost` ↔ `localhost` veya `127.0.0.1` ↔ `127.0.0.1`).

### Servisler ve Portlar

| Servis / Araç | Adres / Port | Açıklama |
| :--- | :--- | :--- |
| **WebUI (Live Server)** | `http://localhost:5500` | Kullanıcı ve yönetici arayüzü (`FinTransfer.WebUI`) |
| **WebAPI (Swagger)** | `http://localhost:8090/swagger` | Ana API ve dokümantasyon |
| **Hangfire Dashboard** | `http://localhost:8091` | Arka plan işleri paneli |
| **MailHog Arayüzü** | `http://localhost:8025` | Dekont ve rapor mailleri |
| **Grafana** | `http://localhost:3000` | Log izleme paneli (`.env` üzerinden tanımlı admin hesabı) |
| **RabbitMQ Panel** | `http://localhost:15672` | Kuyruk yönetimi (varsayılan yerel geliştirme kimlik bilgileri) |
| **PostgreSQL (Ana)** | `localhost:5432` | Ana uygulama ve Hangfire veritabanları |
| **Redis (Ana)** | `localhost:6379` | Session yönetimi (5 dk TTL) |
| **Loki** | `http://localhost:3100` | Log toplama servisi |

### Hızlı API Akışı

1. **Müşteri Kaydı:** `POST /api/Customers` (veya `FinTransfer.Migration` seed verileri).
2. **Giriş (Session):** `POST /api/Auth/login` → Redis'te 5 dakikalık oturum + `HttpOnly` session cookie.
3. **Hesap ve İşlemler:** `POST /api/Accounts` ardından `/api/Transactions/deposit`, `/withdraw` ve `/transfer`.
4. **Geçmiş ve Raporlar:** `GET /api/Accounts/{id}/ledger` ve `/api/Reports` uçları.

## Testler

### Entegrasyon ve Birim Testleri

`deploy-test.sh` canlı veritabanına dokunmadan `tmpfs` üzerinde geçici PostgreSQL (`5433`) ve Redis (`6380`) başlatır, migration uygular ve xUnit testlerini koşar:

```bash
chmod +x deploy-test.sh
./deploy-test.sh
```

### Yük ve Eşzamanlılık Testleri (k6)

```bash
k6 run FinTransfer.Test/LoadTests/heavy-load-test.js
```

| Test Senaryosu | Toplam İstek | Başarılı Transfer | Hata / Deadlock | Medyan / p(95) Süre | Bakiye Doğrulaması |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **25 VU (Normal Yük — 40 sn)** | 3.697 (`88.25 req/s`) | 737 | `%0.00` (0 hata) | `13.76 ms` / `171.84 ms` | `200.000 TRY == 200.000 TRY` (0 sapma) |
| **50 VU (Yüksek Kilitleme — 40 sn)** | 5.122 (`125.7 req/s`) | 1.022 | `%0.00` (0 hata) | `29.28 ms` / `604.15 ms` | `200.000 TRY == 200.000 TRY` (0 sapma) |
| **100 VU (Optimizasyon Öncesi — Pool 100)** | 6.117 (`133.0 req/s`) | 1.211 | `%1.06` (`503`, 0 deadlock) | `34.88 ms` / `1.75 s` | `2.000.000 TRY == 2.000.000 TRY` (0 sapma) |
| **100 VU (Optimizasyon Sonrası — Pool 200)** | 4.497 (`96.25 req/s`) | 897 | `%0.00` (0 hata, 0 deadlock) | `50.01 ms` / `2.73 s` | `2.000.000 TRY == 2.000.000 TRY` (0 sapma) |
| **500 VU (Optimizasyon Öncesi — Pool 100)** | 8.196 (`165.5 req/s`) | 476 | `503` Backpressure (0 deadlock) | `963.05 ms` / `4.01 s` | `2.000.000 TRY == 2.000.000 TRY` (0 sapma) |
| **500 VU (Optimizasyon Sonrası — Pool 200)** | 6.886 (`131.29 req/s`) | 1.364 | `%0.04` (3 `503`, 0 deadlock) | `924.87 ms` / `8.71 s` | `2.000.000 TRY == 2.000.000 TRY` (0 sapma) |

* **Değerlendirme:** Npgsql `Maximum Pool Size=200` (PostgreSQL `max_connections=300`) ve Dapper tarafında `EnsureOpenAsync` standardına geçişten sonra **100 VU** hata oranı `%1.06`'dan **`%0.00`'a** indi; **500 VU** senaryosunda başarılı transfer **476'dan 1.364'e (%186 artış)** çıktı ve toplam hata `%0.04` seviyesinde kaldı. Tüm koşullarda toplam bakiye korundu ve deadlock görülmedi. *(İki sıcak hesapta seri `SELECT ... FOR UPDATE` kuyruğu oluştuğu için yüksek VU'da `p(95)` yükselmektedir.)*
