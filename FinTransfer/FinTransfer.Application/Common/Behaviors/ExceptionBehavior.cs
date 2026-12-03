using System.Collections.Concurrent;
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;
using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using MediatR;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace FinTransfer.Application.Common.Behaviors;

public sealed class ExceptionBehavior<TRequest, TResponse>(
    ILogger<ExceptionBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
    where TResponse : Result
{
    private static readonly ConcurrentDictionary<Type, Func<Error, TResponse>> FailureFactoryCache = new();

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        try
        {
            return await next();
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "İstek istemci tarafından iptal edildi. İstek: {RequestName}", typeof(TRequest).Name);
            return CreateFailureResponse(AppErrors.ServiceUnavailable());
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            logger.LogWarning(
                ex,
                "Veritabanı benzersizlik kısıtı ihlali. İstek: {RequestName}, Constraint: {Constraint}",
                typeof(TRequest).Name,
                ex.ConstraintName);

            var error = ex.ConstraintName?.Contains("IdentityNumber", StringComparison.OrdinalIgnoreCase) == true
                ? AppErrors.DuplicateIdentityNumber(string.Empty)
                : AppErrors.DuplicateEmail(string.Empty);

            return CreateFailureResponse(error);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "İşlem yürütülürken beklenmeyen bir hata meydana geldi. İstek: {RequestName}", typeof(TRequest).Name);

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
        _ when ex.GetType().FullName?.Contains("Redis", StringComparison.OrdinalIgnoreCase) == true => true,
        _ when ex.InnerException is not null => IsInfrastructureException(ex.InnerException),
        _ => false
    };

    private static TResponse CreateFailureResponse(Error error)
    {
        var factory = FailureFactoryCache.GetOrAdd(typeof(TResponse), static responseType =>
        {
            var errorParam = Expression.Parameter(typeof(Error), "error");

            if (responseType.IsGenericType && responseType.GetGenericTypeDefinition() == typeof(Result<>))
            {
                var genericArg = responseType.GetGenericArguments()[0];
                var method = typeof(Result)
                    .GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .First(m => m.Name == nameof(Result.Failure) && m.IsGenericMethod)
                    .MakeGenericMethod(genericArg);

                var call = Expression.Call(method, errorParam);
                return Expression.Lambda<Func<Error, TResponse>>(call, errorParam).Compile();
            }

            if (responseType == typeof(Result))
            {
                var method = typeof(Result)
                    .GetMethod(nameof(Result.Failure), BindingFlags.Public | BindingFlags.Static, [typeof(Error)])!;

                var call = Expression.Call(method, errorParam);
                return Expression.Lambda<Func<Error, TResponse>>(call, errorParam).Compile();
            }

            throw new InvalidOperationException($"Desteklenmeyen yanıt tipi: {responseType.Name}");
        });

        return factory(error);
    }
}