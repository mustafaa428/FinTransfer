using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FinTransfer.Infrastructure.Extensions;

public static class MassTransitRegistrationExtensions
{
    public static IServiceCollection AddMassTransitPublisher(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMassTransit(x =>
        {
            x.UsingRabbitMq((context, cfg) =>
            {
                ConfigureRabbitMqHost(cfg, configuration);
            });
        });

        return services;
    }

    public static IServiceCollection AddMassTransitConsumer(this IServiceCollection services, IConfiguration configuration, params Type[] consumerAssemblyMarkers)
    {
        services.AddMassTransit(x =>
        {
            x.AddConsumers(consumerAssemblyMarkers.Select(t => t.Assembly).ToArray());

            x.UsingRabbitMq((context, cfg) =>
            {
                ConfigureRabbitMqHost(cfg, configuration);

                cfg.UseMessageRetry(r => r.Interval(3, TimeSpan.FromSeconds(1)));
                cfg.ConfigureEndpoints(context);
            });
        });

        return services;
    }

    private static void ConfigureRabbitMqHost(IRabbitMqBusFactoryConfigurator cfg, IConfiguration configuration)
    {
        var host = configuration["RabbitMQ:Host"] ?? "localhost";
        var user = configuration["RabbitMQ:User"] ?? configuration["RabbitMQ:UserName"] ?? "guest";
        var pass = configuration["RabbitMQ:Pass"] ?? configuration["RabbitMQ:Password"] ?? "guest";

        cfg.Host(host, "/", h =>
        {
            h.Username(user);
            h.Password(pass);
        });
    }
}