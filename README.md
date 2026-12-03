# FinTransfer

.NET 10 ile geliştirdiğim hesap ve para transferi backend projesi (ve bağımsız WebUI arayüzü). Çift taraflı muhasebe defteri (ledger), yarış durumlarına (race condition) karşı satır kilitleme, MassTransit ile asenkron mesajlaşma ve log takibi gibi finansal sistemlerde kritik olan yapıları uçtan uca kurgulamak için yazdım.

> Mimari kararların, veritabanı tasarımının ve eşzamanlılık mantığının detayları için [ARCHITECTURE.md](./ARCHITECTURE.md) dosyasına bakabilirsin.


## Veritabanı Şeması

![FinTransfer Veritabanı Şeması](docs/database-diagram.png)


## Projede Neler Var?

Solution toplam **9 projeden** ve bağımsız **1 WebUI arayüzünden** oluşuyor:

* **FinTransfer.Domain:** Entity'ler (`Customer`, `Account`, `Transaction`, `LedgerEntry`, `DailySummaryReport`), enum'lar, event'ler (`TransactionCompletedEvent`) ve DTO'lar.
* **FinTransfer.Core:** Exception fırlatmak yerine akışı kontrol etmek için yazdığım `Result` / `Result<T>` yapısı, `BaseValidator<T>` ve Türkçe karakter (`İ/I/ı`) aramalarını düzgün çalıştıran `TurkishTextHelper`.
* **FinTransfer.Application:** MediatR CQRS handler'ları, validasyonlar, rol/sahiplik kontrolleri (`ICurrentUserService`) ve hata tanımları (`AppErrors`).
* **FinTransfer.Infrastructure:** `AppDbContext` (EF Core + PostgreSQL + MassTransit Outbox/Inbox tabloları), Dapper bağlantısı, Redis session işlemleri ve SMTP e-posta servisi.
* **FinTransfer.Migration:** Veritabanı tablolarını oluşturan ve test için hazır örnek müşteri/hesap verilerini basan bağımsız konsol uygulaması.
* **FinTransfer.WebAPI:** Ana API projesi (`8090` portu). Swagger, health check, rate limiting, CORS yapılandırması ve Redis session yönetimi burada.
* **FinTransfer.WebUI:** Backend'den bağımsız olarak HTML5, CSS3 ve modüler ES6 JavaScript ile geliştirilmiş tek sayfa (SPA) kullanıcı ve yönetici arayüzü.
* **FinTransfer.Consumer:** MassTransit + RabbitMQ üzerinden gelen `TransactionCompletedEvent` mesajlarını dinleyip MailHog üzerinden işlem dekontu maili atan bağımsız worker servisi.
* **FinTransfer.Hangfire:** Arka plan işlerini çalıştıran ve kendi izole PostgreSQL veritabanını kullanan Hangfire sunucusu (`8091` portu).
  * `BalanceReconciliationJob`: Hesap bakiyeleri ile `LedgerEntries` defterindeki `Credit - Debit` toplamını karşılaştırır, uyuşmazlık varsa kritik log basar.
  * `DailySummaryReportJob`: Son 24 saatteki işlemleri para birimi ve işlem tipine göre gruplayıp yöneticiye HTML tablo olarak mail atar.
* **FinTransfer.Test:** İzole PostgreSQL ve Redis üzerinde çalışan xUnit entegrasyon testleri ve k6 yük testi scripti.


## Neyi Neden Kullandım?

* **EF Core + Dapper (Hibrit Kullanım):** Tablo şemalarını, migration'ları ve MassTransit Outbox/Inbox tablolarını EF Core yönetiyor. Para yatırma, çekme, transfer gibi kritik yazma işlemlerini ve rapor sorgularını ise performans ve tam kontrol için ham SQL + Dapper ile yazdım.
* **Satır Kilitleme (`SELECT ... FOR UPDATE`):** Aynı hesaba aynı anda birden fazla transfer isteği gelirse bakiye şaşmasın diye PostgreSQL satır kilitleme kullandım. Transferlerde deadlock oluşmaması için hesapları her zaman deterministik bir sırayla kilitliyorum.
* **UUIDv7:** Tüm tablolarda `Guid.CreateVersion7()` kullandım. Klasik rastgele GUID'lerin veritabanı indekslerini parçalamasını (fragmentation) önleyip sıralı kayıt atmak için bu yolu seçtim.
* **Çift Taraflı Defter (Ledger):** Bakiyeyi tek bir kolonda tutup geçmek yerine her hareketi `LedgerEntries` tablosuna `Credit` / `Debit` ve `BalanceAfter` bilgisiyle işliyorum. Böylece geçmişe dönük silinmeyen tam bir denetim izi kalıyor.
* **MassTransit (Transactional Outbox / Inbox):** Para transferi veritabanına yazıldığı an RabbitMQ'ya mesaj gitmezse veri tutarsızlığı oluşur. Bunu önlemek için MassTransit EF Core Outbox kullandım; bakiye güncellemesi ve `TransactionCompletedEvent` kaydı aynı transaction içinde atılıyor. Consumer tarafında da aynı mesajın iki kere işlenmemesi için Inbox ve retry mekanizması var.
* **Redis Session (5 Dakika TTL):** JWT'yi tarayıcıda saklamak yerine sunucu taraflı Redis Session + `HttpOnly` Cookie kullandım. Kullanıcı 5 dakika boyunca hiçbir işlem yapmazsa session Redis'ten otomatik siliniyor ve oturum düşüyor.
* **Rate Limiting:** Health ve Swagger uçları hariç; para hareketi içeren yazma isteklerine dakikada **20**, okuma isteklerine ise dakikada **100** istek sınırı koydum.
* **Neden MailHog?** Gerçek bir SMTP sunucusu veya ücretli mail/SMS servisi bağlamak yerine, transfer sonrası oluşan dekont maillerini ve Hangfire günlük raporlarını yerel ortamda arayüzden (`8025` portu) kolayca yakalayıp test edebilmek için MailHog kullandım.
* **Grafana + Loki + Promtail:** Tüm servisler Serilog ile JSON formatında log basıyor. Promtail bu logları Docker container'larından toplayıp Loki'ye aktarıyor, Grafana (`3000` portu) üzerinden de tek ekrandan takip edebiliyorum.


## Klasör Yapısı

```text
FinTransfer/
├── observability/               # Loki, Promtail ve Grafana ayar dosyaları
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
├── .env                         # Ortam değişkenleri ve port ayarları
├── docker-compose.yml           # Tüm servislerin profil bazlı tanımı
├── deploy.sh                    # Sistemi ayağa kaldıran script
└── deploy-test.sh               # İzole test ortamını çalıştıran script
```


## Kurulum ve Çalıştırma

### 1. Backend Servislerini Ayağa Kaldırma

Projeyi doğrudan Docker Compose üzerinden ayağa kaldırıyorum. `.env` dosyasındaki varsayılan ayarlarla tüm servisler kendi izole ağında (`fintransfer-net`) çalışıyor. Bu şekilde projeyi ayağa kaldırmak proje henüz sunucuya gitmeden localde olası hataları erken tespit edip çözüme kavuşturmayı sağlıyor.

Sistemi başlatmak için:

```bash
chmod +x deploy.sh
./deploy.sh
```

### 2. Web Arayüzünü (FinTransfer.WebUI) Başlatma

`FinTransfer.WebUI` backend projesinden bağımsız bir klasör olarak yapılandırılmıştır ve yerel ortamda **VS Code Live Server** (veya benzeri statik HTTP sunucusu) üzerinden çalıştırılır:

1. Çalıştırmadan önce `FinTransfer.WebAPI/Program.cs` (veya `appsettings.json` içindeki `Cors:AllowedOrigins`) bölümünde arayüzün çalışacağı portların (`http://localhost:5500`, `http://127.0.0.1:5500` vb.) tanımlı olduğunu kontrol edin.
2. `FinTransfer.WebUI/index.html` (veya `login.html`) dosyası üzerinden **Live Server** başlatın.
3. **Host Eşleşmesi (Cookie Kuralı):** Oturum yönetimi `HttpOnly` + `SameSite=Lax` cookie ile çalıştığı için tarayıcıda açılan arayüz adresi ile `FinTransfer.WebUI/js/config.js` içindeki API adresi aynı hostu (`localhost` → `localhost` veya `127.0.0.1` → `127.0.0.1`) kullanacak şekilde dinamik olarak eşleştirilmiştir.

### Servisler ve Portlar

| Servis / Araç | Adres / Port | Açıklama |
| :--- | :--- | :--- |
| **WebUI (Live Server)** | `http://localhost:5500` | Kullanıcı ve yönetici arayüzü (`FinTransfer.WebUI`) |
| **WebAPI (Swagger)** | `http://localhost:8090/swagger` | Ana API ve uç nokta dokümantasyonu |
| **Hangfire Dashboard** | `http://localhost:8091` | Arka plan işleri takip paneli |
| **MailHog Arayüzü** | `http://localhost:8025` | Gelen işlem dekontu ve rapor mailleri |
| **Grafana** | `http://localhost:3000` | Log izleme paneli (`admin` / `admin_fintransfer_2026`) |
| **RabbitMQ Panel** | `http://localhost:15672` | Kuyruk yönetimi (`guest` / `guest`) |
| **PostgreSQL (Ana)** | `localhost:5432` | Ana uygulama ve Hangfire veritabanları |
| **Redis (Ana)** | `localhost:6379` | Session yönetimi (5 dk TTL) |
| **Loki** | `http://localhost:3100` | Log toplama servisi |

### Hızlı API Akışı

1. **Müşteri Kaydı:** `POST /api/Customers` ile yeni müşteri oluşturulur (veya `FinTransfer.Migration` ile gelen hazır seed kullanıcılar kullanılır).
2. **Giriş (Session):** `POST /api/Auth/login` isteği atıldığında sunucu Redis'te 5 dakikalık oturum açar ve tarayıcıya/istemciye `HttpOnly` session cookie döner.
3. **Hesap ve İşlemler:** Açılan oturum üzerinden `POST /api/Accounts` ile hesap açılır; `/api/Transactions/deposit`, `/withdraw` ve `/transfer` uçlarıyla para hareketleri yapılır.
4. **Geçmiş ve Raporlar:** `GET /api/Accounts/{id}/ledger` ile tarih, tutar, işlem tipi filtreli ve sayfalı defter kayıtları; `/api/Reports` altındaki uçlarla da günlük, periyodik ve hesap bazlı özetler çekilir.


## Testler

### Entegrasyon ve Birim Testleri

Testler canlı veritabanına dokunmaz. `deploy-test.sh` çalıştırıldığında Docker üzerinden geçici bir PostgreSQL (`5433` portu, `tmpfs` üzerinde RAM'de çalışır) ve geçici bir Redis (`6380` portu) ayağa kalkar, test migration'ı atılır ve xUnit testleri koşulur.

```bash
chmod +x deploy-test.sh
./deploy-test.sh
```

### Yük ve Eşzamanlılık Testleri (k6)

`FinTransfer.Test/LoadTests/heavy-load-test.js` scripti ile sadece iki hesap arasında aynı anda yüksek hacimli karşılıklı transfer ve okuma istekleri atarak satır kilitleme (`SELECT ... FOR UPDATE`), deadlock önleme ve bakiye tutarlılığını farklı yük seviyelerinde test ettim:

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

* **Değerlendirme:** Npgsql bağlantı havuzu `Maximum Pool Size=200` (ve PostgreSQL `max_connections=300`) olarak yapılandırılıp Dapper sorgu yaşam döngüsü tek açık bağlantı (`EnsureOpenAsync`) standardına geçirildikten sonra; **100 VU** testinde hata oranı `%1.06`'dan **`%0.00`'a** düştü. **500 VU** stres testinde ise başarılı karşılıklı transfer kapasitesi **476'dan 1.364'e (%186 artış)** çıkarken toplam hata oranı **`%0.04`** (6.886 istekte yalnızca 3 adet kontrollü `503` zaman aşımı) seviyesinde kaldı. Tüm testlerde toplam bakiye kuruşu kuruşuna korundu ve sıfır deadlock gözlemlendi. *(Not: Yüksek VU senaryolarında tüm eşzamanlı işlemler yalnızca 2 sıcak hesap — hot account — üzerinde `SELECT ... FOR UPDATE` satır kilidi beklediği için `p(95)` süresi seri kilit kuyruğuna bağlı olarak yükselmektedir.)*