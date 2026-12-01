using FinTransfer.Application.Services;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Application.Services.Concrate;
using FinTransfer.Consumer.Consumers;
using MassTransit;
using Npgsql;
using System.Data;

var builder = Host.CreateApplicationBuilder(args);

#region Configuration
builder.Configuration.Sources.Clear();
builder.Configuration
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: false)
    .AddEnvironmentVariables();

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("DefaultConnection bağlantı dizesi bulunamadı!");
#endregion

#region Persistence & Services
builder.Services.AddScoped<IDbConnection>(_ => new NpgsqlConnection(connectionString));
builder.Services.AddScoped<IEmailSender, EmailSender>();
#endregion

#region MassTransit
builder.Services.AddMassTransit(x =>
{
    x.SetKebabCaseEndpointNameFormatter();
    x.AddConsumer<TransactionCompletedConsumer>();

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

        cfg.UseMessageRetry(r => r.Interval(3, TimeSpan.FromSeconds(2)));
        cfg.ConfigureEndpoints(context);
    });
});
#endregion

var host = builder.Build();
host.Run();