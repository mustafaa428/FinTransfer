using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using MediatR;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Reflection;

namespace FinTransfer.Application.Common.Behaviors;

public sealed class ExceptionBehavior<TRequest, TResponse>(
    ILogger<ExceptionBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
    where TResponse : Result
{
    private static readonly ConcurrentDictionary<Type, MethodInfo> FailureMethodCache = new();

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        try
        {
            return await next();
        }
        catch (Exception ex)
        {
            var requestName = typeof(TRequest).Name;
            logger.LogError(ex, "İşlem yürütülürken beklenmeyen bir hata meydana geldi. İstek: {RequestName}", requestName);

            var error = IsInfrastructureException(ex)
                ? AppErrors.ServiceUnavailable()
                : AppErrors.InternalError();

            return CreateFailureResponse(error);
        }
    }

    private static bool IsInfrastructureException(Exception ex) => ex switch
    {
        DbException => true,
        TimeoutException => true,
        OperationCanceledException => true,
        _ when ex.GetType().FullName?.Contains("Redis") == true => true,
        _ => false
    };

    private static TResponse CreateFailureResponse(Error error)
    {
        var responseType = typeof(TResponse);

        if (responseType.IsGenericType && responseType.GetGenericTypeDefinition() == typeof(Result<>))
        {
            var genericArg = responseType.GetGenericArguments()[0];

            var method = FailureMethodCache.GetOrAdd(genericArg, t =>
                typeof(Result)
                    .GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .First(m => m.Name == nameof(Result.Failure) && m.IsGenericMethod)
                    .MakeGenericMethod(t));

            return (TResponse)method.Invoke(null, [error])!;
        }

        if (responseType == typeof(Result))
        {
            return (TResponse)(object)Result.Failure(error);
        }

        throw new InvalidOperationException($"Desteklenmeyen yanıt tipi: {responseType.Name}");
    }
}