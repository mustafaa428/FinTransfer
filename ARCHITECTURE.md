# FinTransfer — Mimari Tasarım ve Teknik Tercihler

Bu doküman, FinTransfer projesinde alınan temel mimari kararları, veri tutarlılığı yaklaşımlarını ve teknoloji tercihlerinin nedenlerini özetler.

## 1. Genel Mimari Yaklaşım

Projeyi tek bir monolit içinde her şeyi barındırmak yerine, sorumlulukları ayrılmış ve bağımsız ölçeklenebilir **9 ayrı proje** halinde kurguladım:

* **Katmanlı Yapı ve CQRS:** `Domain`, `Core`, `Application` ve `Infrastructure` katmanları ile iş kurallarını altyapı bağımlılıklarından ayırdım. Uygulama katmanında okuma (Query) ve yazma (Command) işlemlerini birbirinden ayırmak için **MediatR** kullandım.

* **İzole Çalıştırılabilir Servisler:** Ana API (`WebAPI`), **MassTransit** kuyruk dinleyicisi (`Consumer`), arka plan zamanlanmış görevleri (`Hangfire`) ve veritabanı geçişleri (`Migration`) ayrı birer konteyner/süreç olarak çalışır. Böylece mail gönderimi veya periyodik raporlama gibi işler ana API'nin yanıt sürelerini etkilemez.

```
[ İstemci / Swagger ]
         │
         ▼
[ FinTransfer.WebAPI (8090) ] ────► [ Redis (Session - 5 dk TTL) ]
         │
         ├──► [ PostgreSQL (Ana DB) ] (EF Core + Dapper & Row-Level Lock)
         │            │
         │            └──► (MassTransit Transactional Outbox) ──► [ RabbitMQ ]
         │                                                             │
         │                                                             ▼
         │                                                [ FinTransfer.Consumer ]
         │                                                (MassTransit + Inbox)
         │                                                             │
         │                                                             ▼
         │                                                     [ MailHog (SMTP) ]
         │
[ FinTransfer.Hangfire (8091) ] ──► [ PostgreSQL (Hangfire DB & Ana DB) ]
```

## 2. Veri Tutarlılığı ve Eşzamanlılık (Concurrency)

Finansal bir sistemde en kritik konu, aynı hesaba aynı anda gelen işlemlerde bakiyenin bozulmamasıdır. Bunu çözmek için birkaç katmanlı bir koruma kurdum:

### Satır Seviyesinde Kilitleme (`SELECT ... FOR UPDATE`)

Para yatırma (`Deposit`), çekme (`Withdrawal`) ve transfer (`Transfer`) işlemlerinde PostgreSQL satır kilitleme mekanizmasını kullandım. İşlem başladığında ilgili hesap satırları veritabanı transaction'ı bitene kadar kilitlenir; eşzamanlı gelen diğer istekler sırasını bekler.

### Deadlock Önleme

İki hesap arasındaki transferlerde, iki kullanıcının aynı anda birbirine para göndermesi (`A -> B` ve `B -> A`) klasik bir deadlock sebebidir. Bunu engellemek için transfer işlemlerinde hesap ID'lerini deterministik bir sıraya sokup her zaman aynı sırayla kilitliyorum.

### Çift Taraflı Muhasebe Defteri (Double-Entry Ledger)

Hesap bakiyesini sadece `Accounts.Balance` alanında güncelleyip bırakmadım. Gerçekleşen her başarılı hareket `LedgerEntries` tablosuna **silinmeyecek (immutable)** şekilde; işlemin yönü (`Credit` veya `Debit`), tutarı ve işlem sonrası oluşan bakiye (`BalanceAfter`) bilgisiyle kaydedilir.

* Tüm parasal tutarlar hassasiyet kaybını önlemek için C# tarafında `decimal`, PostgreSQL tarafında `numeric(18,2)` olarak tutulur.

* Hangfire üzerinde çalışan `BalanceReconciliationJob`, periyodik olarak hesap bakiyeleri ile `LedgerEntries` defterindeki `Credit - Debit` toplamını karşılaştırarak olası bir sapmayı otomatik denetler.

## 3. Veritabanı ve Veri Erişim Tercihleri

* **Hibrit Veri Erişimi (EF Core + Dapper):** Tablo şemaları, migration'lar ve **MassTransit** Outbox/Inbox tabloları için **EF Core** kullandım. Yüksek hız ve kilitleme kontrolü gerektiren finansal yazma işlemlerinde ve çok kriterli filtreleme/sayfalama içeren rapor sorgularında ise doğrudan SQL yazabilmek için **Dapper** tercih ettim.

* **UUIDv7 Birincil Anahtarlar:** Tüm tablolarda `Guid.CreateVersion7()` kullandım. Zaman sıralı (time-ordered) olduğu için klasik rastgele UUIDv4'lerin aksine PostgreSQL B-Tree indekslerinde parçalanmaya (fragmentation) yol açmaz ve insert performansını korur.

## 4. Asenkron Mesajlaşma (MassTransit + RabbitMQ)

Para transferi tamamlandığında kullanıcıya bilgilendirme dekontu gönderilmesi gerekir. Bu işlem API isteğini bekletmemeli ama veritabanına yazılan bir işlemin bildirimi de asla kaybolmamalıdır. Bunun için mesajlaşma altyapısını **MassTransit** üzerine kurdum:

* **MassTransit Transactional Outbox:** Para transferi veritabanına işlenirken `IPublishEndpoint` üzerinden yayınlanan `TransactionCompletedEvent`, doğrudan RabbitMQ'ya gitmek yerine aynı EF Core veritabanı transaction'ı içinde Outbox tablolarına yazılır. MassTransit'in arka plan delivery servisi bu kayıtları okuyup güvenli şekilde RabbitMQ'ya iletir; böylece dual-write problemi önlenir.

* **MassTransit Transactional Inbox & Retry:** `FinTransfer.Consumer` servisi, RabbitMQ'dan gelen mesajları **MassTransit Consumer** ve Transactional Inbox mekanizması ile işler. Ağ kesintisi veya geçici hatalarda MassTransit'in retry politikaları devreye girer, Inbox tablosu sayesinde ise aynı mesajın iki kez işlenip müşteriye mükerrer dekont maili gitmesi engellenir.

* **MailHog:** Yerel geliştirme ve test ortamında gerçek SMTP sunucusuna ihtiyaç duymadan giden dekont ve günlük rapor e-postalarını `8025` portu üzerinden görsel olarak doğrulamak için MailHog kullandım.

## 5. Güvenlik, Oturum ve Hata Yönetimi

* **Redis Session (5 Dakika TTL):** Token'ların tarayıcı tarafında çalınma riskini azaltmak için sunucu taraflı Redis Session + `HttpOnly` Cookie mimarisini tercih ettim. Kullanıcı 5 dakika boyunca işlem yapmazsa oturum Redis'ten otomatik silinir.

* **Yetkilendirme ve IDOR Koruması:** Tüm CQRS handler'larında `ICurrentUserService` üzerinden kullanıcının rolü (`Admin` / `Customer`) ve işlem yapmak istediği hesabın kendisine ait olup olmadığı kontrol edilir.

* **Rate Limiting:** Sistemi ani istek patlamalarına karşı korumak için yazma işlemlerine dakikada **20**, okuma işlemlerine dakikada **100** istek sınırı uyguladım.

* **Deterministik Hata Yönetimi (`Result` Pattern):** İş kuralı ihlallerini (yetersiz bakiye, pasif hesap vb.) maliyetli `Exception` fırlatarak değil, `FinTransfer.Core` içindeki `Result<T>` yapısı ve merkezi `AppErrors` tanımları ile yönettim.

## 6. Gözlemlenebilirlik ve Test Altyapısı

* **Merkezi Loglama:** Tüm servisler **Serilog** ile yapısal JSON log üretir. **Promtail**, Docker konteynerlerinden bu logları toplayıp **Loki**'ye aktarır; **Grafana** (`3000` portu) üzerinden tüm sistem tek ekrandan izlenebilir.

* **İzole Test Ortamı:** `FinTransfer.Test` projesi mock veritabanı yerine doğrudan gerçek PostgreSQL 16 ve Redis üzerinde çalışır. `deploy-test.sh` betiği ile RAM (`tmpfs`) üzerinde çalışan geçici bir veritabanı ve izole Redis ayağa kaldırılarak tüm testler canlı veriye dokunmadan çalıştırılır.