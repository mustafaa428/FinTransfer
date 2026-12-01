using FinTransfer.Application.Common.Behaviors;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Features.Commands.Deposit;
using FinTransfer.Application.Validation;
using FinTransfer.Infrastructure.Context;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Data;
using System.Data.Common;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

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

#region Controllers & Swagger
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
#endregion

#region Persistence (EF Core & Dapper)
builder.Services.AddScoped<IDbConnection>(_ => new NpgsqlConnection(connectionString));

builder.Services.AddDbContext<AppDbContext>((sp, options) =>
    options.UseNpgsql((DbConnection)sp.GetRequiredService<IDbConnection>()));
#endregion

#region MediatR, Behaviors & Manual Validators
var applicationAssembly = typeof(DepositCommandHandler).Assembly;

builder.Services.AddMediatR(cfg =>
{
    cfg.RegisterServicesFromAssembly(applicationAssembly);
    cfg.AddOpenBehavior(typeof(ExceptionBehavior<,>));
    cfg.AddOpenBehavior(typeof(ValidationBehavior<,>));
});

var validatorTypes = applicationAssembly.GetTypes()
    .Where(t => t is { IsAbstract: false, IsInterface: false })
    .SelectMany(t => t.GetInterfaces()
        .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IValidator<>))
        .Select(i => new { Service = i, Implementation = t }));

foreach (var validator in validatorTypes)
{
    builder.Services.AddScoped(validator.Service, validator.Implementation);
}
#endregion

#region MassTransit & Outbox
builder.Services.AddMassTransit(busConfig =>
{
    busConfig.SetKebabCaseEndpointNameFormatter();

    busConfig.AddEntityFrameworkOutbox<AppDbContext>(outbox =>
    {
        outbox.UsePostgres();
        outbox.UseBusOutbox();
    });

    busConfig.UsingRabbitMq((context, cfg) =>
    {
        var rabbitSection = builder.Configuration.GetSection("RabbitMQ");
        var host = rabbitSection["Host"] ?? "localhost";
        var virtualHost = rabbitSection["VirtualHost"] ?? "/";
        var username = rabbitSection["Username"] ?? "guest";
        var password = rabbitSection["Password"] ?? "guest";

        cfg.Host(host, virtualHost, h =>
        {
            h.Username(username);
            h.Password(password);
        });

        cfg.ConfigureEndpoints(context);
    });
});
#endregion

var app = builder.Build();

#region Middleware Pipeline
app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "FinTransfer API v1");
    options.RoutePrefix = "swagger";
});

app.UseAuthorization();

app.MapControllers();
#endregion

app.Run();