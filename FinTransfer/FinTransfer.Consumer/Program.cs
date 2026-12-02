using FinTransfer.Application.Services.Abstract;
using FinTransfer.Application.Services.Concrate;
using FinTransfer.Consumer.Consumers;
using FinTransfer.Infrastructure.Context;
using FinTransfer.Infrastructure.Logging;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Serilog;

var builder = Host.CreateApplicationBuilder(args);

#region Configuration & Logging
builder.Configuration.Sources.Clear();
builder.Configuration
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: false)
    .AddEnvironmentVariables();

builder.AddFinTransferSerilog("consumer");

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("DefaultConnection bağlantı dizesi bulunamadı!");
#endregion

#region Persistence & Services
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.AddScoped<IEmailSender, EmailSender>();
#endregion

#region MassTransit & Inbox
builder.Services.AddMassTransit(x =>
{
    x.SetKebabCaseEndpointNameFormatter();

    x.AddConsumer<TransactionCompletedConsumer>(cfg =>
    {
        cfg.UseMessageRetry(r => r.Interval(3, TimeSpan.FromSeconds(2)));
    });

    x.AddEntityFrameworkOutbox<AppDbContext>(outbox =>
    {
        outbox.UsePostgres();
    });

    x.AddConfigureEndpointsCallback((context, _, cfg) =>
    {
        cfg.UseEntityFrameworkOutbox<AppDbContext>(context);
    });

    x.UsingRabbitMq((context, cfg) =>
    {
        var host = builder.Configuration["RabbitMQ:Host"] ?? "localhost";
        var virtualHost = builder.Configuration["RabbitMQ:VirtualHost"] ?? "/";
        var user = builder.Configuration["RabbitMQ:User"] ?? builder.Configuration["RabbitMQ:Username"] ?? "guest";
        var pass = builder.Configuration["RabbitMQ:Pass"] ?? builder.Configuration["RabbitMQ:Password"] ?? "guest";

        cfg.Host(host, virtualHost, h =>
        {
            h.Username(user);
            h.Password(pass);
        });

        cfg.ConfigureEndpoints(context);
    });
});
#endregion

try
{
    var host = builder.Build();
    await host.RunAsync();
}
catch (Exception ex)
{
    Log.Fatal(ex, "FinTransfer.Consumer başlatılırken kritik hata oluştu!");
    Environment.ExitCode = 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}