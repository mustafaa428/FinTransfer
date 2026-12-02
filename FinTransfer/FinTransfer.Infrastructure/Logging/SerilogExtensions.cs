using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace FinTransfer.Infrastructure.Logging;

public static class SerilogExtensions
{
    public static IHostApplicationBuilder AddFinTransferSerilog(
        this IHostApplicationBuilder builder,
        string serviceName)
    {
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Warning)
            .MinimumLevel.Override("MassTransit", LogEventLevel.Information)
            .Enrich.FromLogContext()
            .Enrich.WithMachineName()
            .Enrich.WithProperty("Service", serviceName)
            .Enrich.WithProperty("Environment", builder.Environment.EnvironmentName)
            .WriteTo.Console(new CompactJsonFormatter())
            .CreateLogger();

        builder.Services.AddSerilog(Log.Logger, dispose: true);
        return builder;
    }
}