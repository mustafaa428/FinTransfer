using FinTransfer.Application.Services.Abstract;
using FinTransfer.Application.Services.Concrate;
using FinTransfer.Domain.Entities;
using FinTransfer.Domain.Enums;
using FinTransfer.Infrastructure.Context;
using FinTransfer.Infrastructure.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Serilog;
using ILogger = Microsoft.Extensions.Logging.ILogger;

var builder = Host.CreateApplicationBuilder(args);

builder.Configuration.Sources.Clear();
builder.Configuration
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: false)
    .AddEnvironmentVariables()
    .AddCommandLine(args);

builder.AddFinTransferSerilog("migration");

var defaultConnectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("DefaultConnection bağlantı dizesi bulunamadı!");

var isTestDatabase = new NpgsqlConnectionStringBuilder(defaultConnectionString).Database?
    .Contains("test", StringComparison.OrdinalIgnoreCase) == true;

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(defaultConnectionString));

builder.Services.AddScoped<IPasswordHasher, PasswordHasher>();

try
{
    using var host = builder.Build();

    using var scope = host.Services.CreateScope();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();

    if (!isTestDatabase)
    {
        var hangfireConnectionString = builder.Configuration.GetConnectionString("HangfireConnection")
            ?? throw new InvalidOperationException("HangfireConnection bağlantı dizesi bulunamadı!");

        logger.LogInformation("Hangfire veritabanı kontrol ediliyor...");
        await EnsureHangfireDatabaseExistsAsync(hangfireConnectionString, logger);
    }

    logger.LogInformation("Ana veritabanı migration işlemleri başlatılıyor...");
    await dbContext.Database.MigrateAsync();
    logger.LogInformation("Migration başarıyla tamamlandı.");

    if (isTestDatabase)
    {
        logger.LogInformation("Test veritabanı tespit edildi; seed adımı atlandı.");
    }
    else
    {
        await SeedDatabaseAsync(dbContext, passwordHasher, logger);
    }
}
catch (Exception ex)
{
    Log.Fatal(ex, "Migration veya Seed işlemi sırasında kritik hata oluştu!");
    Environment.ExitCode = 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}

static async Task EnsureHangfireDatabaseExistsAsync(string hangfireConnectionString, ILogger logger)
{
    var csBuilder = new NpgsqlConnectionStringBuilder(hangfireConnectionString);
    var targetDatabase = csBuilder.Database;

    if (string.IsNullOrWhiteSpace(targetDatabase))
        throw new InvalidOperationException("HangfireConnection içinde Database adı belirtilmemiş!");

    csBuilder.Database = "postgres";

    await using var connection = new NpgsqlConnection(csBuilder.ConnectionString);
    await connection.OpenAsync();

    await using var checkCmd = new NpgsqlCommand(
        "SELECT 1 FROM pg_database WHERE datname = @dbName", connection);
    checkCmd.Parameters.AddWithValue("dbName", targetDatabase);

    var exists = await checkCmd.ExecuteScalarAsync() is not null;

    if (!exists)
    {
        logger.LogInformation("'{Database}' veritabanı oluşturuluyor...", targetDatabase);
        await using var createCmd = new NpgsqlCommand($"CREATE DATABASE \"{targetDatabase}\"", connection);
        await createCmd.ExecuteNonQueryAsync();
        logger.LogInformation("'{Database}' veritabanı başarıyla oluşturuldu.", targetDatabase);
    }
    else
    {
        logger.LogInformation("'{Database}' veritabanı zaten mevcut.", targetDatabase);
    }
}

static async Task SeedDatabaseAsync(
    AppDbContext dbContext,
    IPasswordHasher passwordHasher,
    ILogger logger)
{
    if (await dbContext.Customers.AnyAsync())
    {
        logger.LogInformation("Veritabanında zaten müşteri verisi mevcut, seed adımı atlandı.");
        return;
    }

    logger.LogInformation("Örnek senaryolar için başlangıç (seed) verileri oluşturuluyor...");

    var adminHash = passwordHasher.HashPassword("Admin123!");
    var defaultCustomerHash = passwordHasher.HashPassword("Test1234!");

    var admin = new Customer("Sistem Yöneticisi", "admin@fintransfer.com", "99999999990", adminHash, UserRole.Admin);

    var ahmet = new Customer("Ahmet Yılmaz", "ahmet.yilmaz@example.com", "11111111110", defaultCustomerHash);
    var ahmetTryAccount = new Account(ahmet.Id, "TR100001000000000000000001", "Vadesiz TL Ana Hesap", Currency.TRY);
    ahmetTryAccount.Deposit(25000.00m);

    var ahmetUsdAccount = new Account(ahmet.Id, "TR100001000000000000000002", "Dolar Birikim Hesabı", Currency.USD);
    ahmetUsdAccount.Deposit(1500.00m);

    var ahmetTrySecondary = new Account(ahmet.Id, "TR100001000000000000000007", "TL Yatırım / Ek Hesap", Currency.TRY);
    ahmetTrySecondary.Deposit(10000.00m);

    var zeynep = new Customer("Zeynep Kaya", "zeynep.kaya@example.com", "22222222220", defaultCustomerHash);
    var zeynepTryActive = new Account(zeynep.Id, "TR100001000000000000000003", "Günlük Harcama TL", Currency.TRY);
    zeynepTryActive.Deposit(5000.00m);

    var zeynepTryPassive = new Account(zeynep.Id, "TR100001000000000000000004", "Eski Kapalı TL Hesabı", Currency.TRY);
    zeynepTryPassive.Deposit(1000.00m);
    zeynepTryPassive.Deactivate();

    var zeynepUsdActive = new Account(zeynep.Id, "TR100001000000000000000008", "Zeynep USD Hesabı", Currency.USD);
    zeynepUsdActive.Deposit(3200.00m);

    var mehmet = new Customer("Mehmet Demir", "mehmet.demir@example.com", "33333333330", defaultCustomerHash);
    var mehmetTryEmpty = new Account(mehmet.Id, "TR100001000000000000000005", "Yeni Açılan TL Hesabı", Currency.TRY);

    var elif = new Customer("Elif Şahin", "elif.sahin@example.com", "44444444440", defaultCustomerHash);
    var elifEurAccount = new Account(elif.Id, "TR100001000000000000000006", "Euro Seyahat Hesabı", Currency.EUR);
    elifEurAccount.Deposit(800.00m);

    var elifEurPassive = new Account(elif.Id, "TR100001000000000000000009", "Kapalı Euro Hesabı", Currency.EUR);
    elifEurPassive.Deposit(250.00m);
    elifEurPassive.Deactivate();

    var caner = new Customer("Caner Öztürk", "caner.ozturk@example.com", "55555555550", defaultCustomerHash);
    var canerTryHighBalance = new Account(caner.Id, "TR100001000000000000000010", "Yüksek Hacimli TL Hesabı", Currency.TRY);
    canerTryHighBalance.Deposit(150000.00m);

    var selin = new Customer("Selin Arslan", "selin.arslan@example.com", "66666666660", defaultCustomerHash);
    var selinTryAccount = new Account(selin.Id, "TR100001000000000000000011", "Selin Vadesiz TL", Currency.TRY);
    selinTryAccount.Deposit(12500.00m);

    var selinEurAccount = new Account(selin.Id, "TR100001000000000000000012", "Selin Birikim EUR", Currency.EUR);
    selinEurAccount.Deposit(4500.00m);

    var burak = new Customer("Burak Yıldız", "burak.yildiz@example.com", "77777777770", defaultCustomerHash);

    await dbContext.Customers.AddRangeAsync(admin, ahmet, zeynep, mehmet, elif, caner, selin, burak);
    await dbContext.Accounts.AddRangeAsync(
        ahmetTryAccount,
        ahmetUsdAccount,
        ahmetTrySecondary,
        zeynepTryActive,
        zeynepTryPassive,
        zeynepUsdActive,
        mehmetTryEmpty,
        elifEurAccount,
        elifEurPassive,
        canerTryHighBalance,
        selinTryAccount,
        selinEurAccount);

    var initialTransactions = new List<Transaction>();
    var initialLedgerEntries = new List<LedgerEntry>();

    void AddInitialDeposit(Account account, decimal amount, string desc)
    {
        var tx = new Transaction(TransactionType.Deposit, amount, account.Currency, null, account.Id, desc);
        tx.MarkCompleted();
        var entry = new LedgerEntry(tx.Id, account.Id, EntryDirection.Credit, amount, account.Balance);
        tx.AddLedgerEntry(entry);

        initialTransactions.Add(tx);
        initialLedgerEntries.Add(entry);
    }

    AddInitialDeposit(ahmetTryAccount, 25000.00m, "Açılış Bakiyesi Yatırma");
    AddInitialDeposit(ahmetUsdAccount, 1500.00m, "USD Açılış Bakiyesi Yatırma");
    AddInitialDeposit(ahmetTrySecondary, 10000.00m, "Ek TL Hesabı Açılış Bakiyesi");
    AddInitialDeposit(zeynepTryActive, 5000.00m, "Açılış Bakiyesi Yatırma");
    AddInitialDeposit(zeynepTryPassive, 1000.00m, "Hesap Pasife Alınmadan Önceki Açılış Bakiyesi");
    AddInitialDeposit(zeynepUsdActive, 3200.00m, "USD Açılış Bakiyesi Yatırma");
    AddInitialDeposit(elifEurAccount, 800.00m, "EUR Açılış Bakiyesi Yatırma");
    AddInitialDeposit(elifEurPassive, 250.00m, "Kapalı EUR Hesabı Açılış Bakiyesi");
    AddInitialDeposit(canerTryHighBalance, 150000.00m, "Yüksek Bakiye Açılış Yatırma");
    AddInitialDeposit(selinTryAccount, 12500.00m, "Açılış Bakiyesi Yatırma");
    AddInitialDeposit(selinEurAccount, 4500.00m, "EUR Açılış Bakiyesi Yatırma");

    await dbContext.Transactions.AddRangeAsync(initialTransactions);
    await dbContext.LedgerEntries.AddRangeAsync(initialLedgerEntries);

    await dbContext.SaveChangesAsync();
    logger.LogInformation("Seed işlemi tamamlandı: 1 Admin + 7 müşteri, 12 hesap (TRY/USD/EUR, aktif/pasif/sıfır bakiye/hesapsız müşteri) eklendi.");
}