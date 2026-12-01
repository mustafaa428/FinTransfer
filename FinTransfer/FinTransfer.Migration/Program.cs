using FinTransfer.Domain.Entities;
using FinTransfer.Domain.Enums;
using FinTransfer.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

var builder = Host.CreateApplicationBuilder(args);

builder.Configuration.Sources.Clear();
builder.Configuration
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: false)
    .AddEnvironmentVariables();

var defaultConnectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("DefaultConnection bağlantı dizesi bulunamadı!");

var hangfireConnectionString = builder.Configuration.GetConnectionString("HangfireConnection")
    ?? throw new InvalidOperationException("HangfireConnection bağlantı dizesi bulunamadı!");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(defaultConnectionString));

using var host = builder.Build();

using var scope = host.Services.CreateScope();
var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

try
{
    logger.LogInformation("Hangfire veritabanı kontrol ediliyor...");
    await EnsureHangfireDatabaseExistsAsync(hangfireConnectionString, logger);

    logger.LogInformation("Ana veritabanı migration işlemleri başlatılıyor...");
    await dbContext.Database.MigrateAsync();
    logger.LogInformation("Migration başarıyla tamamlandı.");

    await SeedDatabaseAsync(dbContext, logger);
}
catch (Exception ex)
{
    logger.LogCritical(ex, "Migration veya Seed işlemi sırasında kritik hata oluştu!");
    Environment.ExitCode = 1;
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

static async Task SeedDatabaseAsync(AppDbContext dbContext, ILogger logger)
{
    if (await dbContext.Customers.AnyAsync())
    {
        logger.LogInformation("Veritabanında zaten müşteri verisi mevcut, seed adımı atlandı.");
        return;
    }

    logger.LogInformation("Örnek senaryolar için başlangıç (seed) verileri oluşturuluyor...");

    var ahmet = new Customer("Ahmet Yılmaz", "ahmet.yilmaz@example.com", "11111111110");
    var ahmetTryAccount = new Account(ahmet.Id, "TR100001000000000000000001", "Vadesiz TL Ana Hesap", Currency.TRY);
    ahmetTryAccount.Deposit(25000.00m);

    var ahmetUsdAccount = new Account(ahmet.Id, "TR100001000000000000000002", "Dolar Birikim Hesabı", Currency.USD);
    ahmetUsdAccount.Deposit(1500.00m);

    var zeynep = new Customer("Zeynep Kaya", "zeynep.kaya@example.com", "22222222220");
    var zeynepTryActive = new Account(zeynep.Id, "TR100001000000000000000003", "Günlük Harcama TL", Currency.TRY);
    zeynepTryActive.Deposit(5000.00m);

    var zeynepTryPassive = new Account(zeynep.Id, "TR100001000000000000000004", "Eski Kapalı TL Hesabı", Currency.TRY);
    zeynepTryPassive.Deposit(1000.00m);
    zeynepTryPassive.Deactivate();

    var mehmet = new Customer("Mehmet Demir", "mehmet.demir@example.com", "33333333330");
    var mehmetTryEmpty = new Account(mehmet.Id, "TR100001000000000000000005", "Yeni Açılan TL Hesabı", Currency.TRY);

    var elif = new Customer("Elif Şahin", "elif.sahin@example.com", "44444444440");
    var elifEurAccount = new Account(elif.Id, "TR100001000000000000000006", "Euro Seyahat Hesabı", Currency.EUR);
    elifEurAccount.Deposit(800.00m);

    await dbContext.Customers.AddRangeAsync(ahmet, zeynep, mehmet, elif);
    await dbContext.Accounts.AddRangeAsync(
        ahmetTryAccount,
        ahmetUsdAccount,
        zeynepTryActive,
        zeynepTryPassive,
        mehmetTryEmpty,
        elifEurAccount);

    var initialTransactions = new List<Transaction>();
    var initialLedgerEntries = new List<LedgerEntry>();

    void AddInitialDeposit(Account account, decimal amount, string desc)
    {
        var tx = new Transaction(TransactionType.Deposit, amount, account.Currency, null, account.Id, desc);
        tx.MarkCompleted();
        var entry = new LedgerEntry(tx.Id, account.Id, LedgerEntryDirection.Credit, amount, account.Balance);
        tx.AddLedgerEntry(entry);

        initialTransactions.Add(tx);
        initialLedgerEntries.Add(entry);
    }

    AddInitialDeposit(ahmetTryAccount, 25000.00m, "Açılış Bakiyesi Yatırma");
    AddInitialDeposit(ahmetUsdAccount, 1500.00m, "USD Açılış Bakiyesi Yatırma");
    AddInitialDeposit(zeynepTryActive, 5000.00m, "Açılış Bakiyesi Yatırma");
    AddInitialDeposit(zeynepTryPassive, 1000.00m, "Hesap Pasife Alınmadan Önceki Açılış Bakiyesi");
    AddInitialDeposit(elifEurAccount, 800.00m, "EUR Açılış Bakiyesi Yatırma");

    await dbContext.Transactions.AddRangeAsync(initialTransactions);
    await dbContext.LedgerEntries.AddRangeAsync(initialLedgerEntries);

    await dbContext.SaveChangesAsync();
    logger.LogInformation("Seed işlemi tamamlandı: 4 müşteri, 6 hesap (TRY/USD/EUR, aktif/pasif/sıfır bakiye) eklendi.");
}