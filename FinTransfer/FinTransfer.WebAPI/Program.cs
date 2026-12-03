using FinTransfer.Application.Common.Behaviors;
using FinTransfer.Application.Features.Commands.Deposit;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Application.Services.Concrate;
using FinTransfer.Application.Validation;
using FinTransfer.Infrastructure.Context;
using FinTransfer.Infrastructure.Logging;
using FinTransfer.WebAPI.Authentication;
using FinTransfer.WebAPI.Extensions;
using FinTransfer.WebAPI.Services.Concrate;
using MassTransit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Serilog;
using StackExchange.Redis;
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
#endregion

#region Logging (Serilog)
builder.AddFinTransferSerilog("webapi");
#endregion

#region Controllers, Swagger & HealthChecks
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.CustomSchemaIds(type => type.FullName?.Replace("+", "."));
});
builder.Services.AddHealthChecks();
#endregion

#region CORS
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? [
        "http://localhost:5500",
        "http://127.0.0.1:5500",
        "http://localhost:3000",
        "http://127.0.0.1:3000",
        "http://localhost:5173",
        "http://127.0.0.1:5173",
        "http://localhost:8080",
        "http://127.0.0.1:8080"
    ];

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});
#endregion

#region Persistence (EF Core & Dapper)
builder.Services.AddScoped<IDbConnection>(sp =>
{
    var configuration = sp.GetRequiredService<IConfiguration>();
    var connectionString = configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("DefaultConnection bağlantı dizesi bulunamadı!");

    return new NpgsqlConnection(connectionString);
});

builder.Services.AddDbContext<AppDbContext>((sp, options) =>
    options.UseNpgsql((DbConnection)sp.GetRequiredService<IDbConnection>()));
#endregion

#region Redis & Cache
var redisConnectionString = builder.Configuration.GetConnectionString("Redis")
    ?? throw new InvalidOperationException("Redis bağlantı dizesi bulunamadı!");

builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
    ConnectionMultiplexer.Connect(redisConnectionString));

builder.Services.AddScoped<IRedisCacheService, RedisCacheService>();
#endregion

#region Authentication, Authorization & Rate Limiting
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = RedisSessionAuthenticationHandler.SchemeName;
        options.DefaultChallengeScheme = RedisSessionAuthenticationHandler.SchemeName;
    })
    .AddScheme<AuthenticationSchemeOptions, RedisSessionAuthenticationHandler>(
        RedisSessionAuthenticationHandler.SchemeName,
        _ => { });

builder.Services.AddAuthorization();
builder.Services.AddFinTransferRateLimiting();
#endregion

builder.Services.AddHttpContextAccessor();

#region Service Registration
builder.Services.AddScoped<IPasswordHasher, PasswordHasher>();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<ISessionCookieService, SessionCookieService>();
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
        var configuration = context.GetRequiredService<IConfiguration>();
        var rabbitSection = configuration.GetSection("RabbitMQ");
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
app.UseSerilogRequestLogging(options =>
{
    options.GetLevel = (httpContext, _, ex) =>
        ex is not null || httpContext.Response.StatusCode >= 500
            ? Serilog.Events.LogEventLevel.Error
            : httpContext.Request.Path.StartsWithSegments("/health")
                ? Serilog.Events.LogEventLevel.Verbose
                : Serilog.Events.LogEventLevel.Information;
});

app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "FinTransfer API v1");
    options.RoutePrefix = "swagger";
});

app.UseCors("AllowFrontend");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health");
app.MapControllers();
#endregion

app.Run();