using System.Data;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Application.Services.Concrate;
using FinTransfer.Hangfire.Jobs;
using FinTransfer.Infrastructure.Logging;
using Hangfire;
using Hangfire.Dashboard;
using Hangfire.PostgreSql;
using Npgsql;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

#region Configuration & Logging
builder.Configuration.Sources.Clear();
builder.Configuration
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: false)
    .AddEnvironmentVariables();

builder.AddFinTransferSerilog("hangfire");

var defaultConnection = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("DefaultConnection bağlantı dizesi bulunamadı!");

var hangfireConnection = builder.Configuration.GetConnectionString("HangfireConnection")
    ?? throw new InvalidOperationException("HangfireConnection bağlantı dizesi bulunamadı!");
#endregion

#region Persistence, Services, HealthChecks & Jobs
builder.Services.AddHealthChecks();

builder.Services.AddScoped<IDbConnection>(_ => new NpgsqlConnection(defaultConnection));
builder.Services.AddScoped<IEmailSender, EmailSender>();

builder.Services.AddScoped<BalanceReconciliationJob>();
builder.Services.AddScoped<DailySummaryReportJob>();
#endregion

#region Hangfire Server & Storage
builder.Services.AddHangfire(config => config
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(options => options.UseNpgsqlConnection(hangfireConnection)));

builder.Services.AddHangfireServer();
#endregion

try
{
    var app = builder.Build();

    #region Dashboard, HealthCheck & Recurring Jobs
    app.MapHealthChecks("/health");
    app.MapGet("/", () => Results.Redirect("/hangfire"));

    app.UseHangfireDashboard("/hangfire", new DashboardOptions
    {
        Authorization = [new AllowAllDashboardAuthorizationFilter()]
    });

    using (var scope = app.Services.CreateScope())
    {
        var recurringJobManager = scope.ServiceProvider.GetRequiredService<IRecurringJobManager>();

        recurringJobManager.AddOrUpdate<BalanceReconciliationJob>(
            recurringJobId: "balance-reconciliation",
            methodCall: job => job.ExecuteAsync(CancellationToken.None),
            cronExpression: "*/15 * * * *",
            options: new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });

        recurringJobManager.AddOrUpdate<DailySummaryReportJob>(
            recurringJobId: "daily-summary-report",
            methodCall: job => job.ExecuteAsync(CancellationToken.None),
            cronExpression: "55 23 * * *",
            options: new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
    }
    #endregion

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "FinTransfer.Hangfire başlatılırken kritik hata oluştu!");
    Environment.ExitCode = 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}

file sealed class AllowAllDashboardAuthorizationFilter : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context) => true;
}