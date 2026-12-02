using System.Text.Json;
using System.Threading.RateLimiting;
using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;

namespace FinTransfer.WebAPI.Extensions;

public static class RateLimitingExtensions
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static IServiceCollection AddFinTransferRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                var path = httpContext.Request.Path.Value?.ToLowerInvariant() ?? string.Empty;

                // Health ve Swagger isteklerini limit dışı bırak
                if (path.StartsWith("/health") || path.StartsWith("/swagger"))
                    return RateLimitPartition.GetNoLimiter("bypass");

                var ip = GetClientIp(httpContext);
                var isWriteOperation = HttpMethods.IsPost(httpContext.Request.Method)
                                       || HttpMethods.IsPut(httpContext.Request.Method)
                                       || HttpMethods.IsDelete(httpContext.Request.Method);

                // Para yatırma / çekme / transfer gibi yazma uçları (IP + endpoint bazlı daha sıkı limit)
                if (isWriteOperation)
                {
                    return RateLimitPartition.GetSlidingWindowLimiter(
                        partitionKey: $"{ip}:write",
                        factory: _ => new SlidingWindowRateLimiterOptions
                        {
                            PermitLimit = 20,
                            Window = TimeSpan.FromMinutes(1),
                            SegmentsPerWindow = 4,
                            QueueLimit = 0
                        });
                }

                // GET (okuma/listeleme) uçları (IP bazlı daha geniş limit)
                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"{ip}:read",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 100,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    });
            });

            options.OnRejected = async (context, cancellationToken) =>
            {
                var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retrySpan)
                    ? (int)Math.Ceiling(retrySpan.TotalSeconds)
                    : 60;

                context.HttpContext.Response.Headers.RetryAfter = retryAfter.ToString();
                context.HttpContext.Response.ContentType = "application/json";

                var error = AppErrors.TooManyRequests(retryAfter);

                var failureResult = Result.Failure(error);
                await context.HttpContext.Response.WriteAsJsonAsync(failureResult, JsonOptions, cancellationToken);
            };
        });

        return services;
    }

    private static string GetClientIp(HttpContext context)
    {
        var forwardedFor = context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(forwardedFor))
            return forwardedFor.Split(',')[0].Trim();

        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }
}