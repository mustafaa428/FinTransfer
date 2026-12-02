using FinTransfer.Core.Results;

namespace FinTransfer.Application.Errors;

public static class AppErrors
{
    public static Error AccountNotFound(Guid accountId) =>
        new("Account.NotFound", $"Hesap bulunamadı. (Id: {accountId})", 404);

    public static Error SourceAccountNotFound(Guid accountId) =>
        new("Account.SourceNotFound", $"Gönderici hesap bulunamadı. (Id: {accountId})", 404);

    public static Error TargetAccountNotFound(Guid accountId) =>
        new("Account.TargetNotFound", $"Alıcı hesap bulunamadı. (Id: {accountId})", 404);

    public static Error AccountInactive(string accountNumber) =>
        new("Account.Inactive", $"Hesap aktif değil, işlem yapılamaz. ({accountNumber})", 422);

    public static Error InsufficientBalance(decimal currentBalance, decimal requestedAmount, string currency) =>
        new("Account.InsufficientBalance", $"Yetersiz bakiye. Mevcut: {currentBalance:N2} {currency}, İstenen: {requestedAmount:N2} {currency}", 422);

    public static Error CannotDeactivateAccountWithBalance(string accountNumber, decimal balance, string currency) =>
        new("Account.NonZeroBalance", $"{accountNumber} numaralı hesapta {balance:N2} {currency} bakiye bulunduğu için pasife alınamaz.", 422);

    public static Error CurrencyMismatch(string sourceCurrency, string targetCurrency) =>
        new("Transfer.CurrencyMismatch", $"Para birimleri uyuşmuyor. Gönderici: {sourceCurrency}, Alıcı: {targetCurrency}", 422);

    public static Error TransactionNotFound(Guid transactionId) =>
        new("Transaction.NotFound", $"İşlem kaydı bulunamadı. (Id: {transactionId})", 404);

    public static Error TransactionReferenceNotFound(string referenceNumber) =>
        new("Transaction.ReferenceNotFound", $"İşlem kaydı bulunamadı. (Referans: {referenceNumber})", 404);

    public static Error CustomerNotFound() =>
        new("Customer.NotFound", "Müşteri bulunamadı.", 404);

    public static Error CustomerNotFound(Guid customerId) =>
        new("Customer.NotFound", $"Müşteri bulunamadı. (Id: {customerId})", 404);

    public static Error DuplicateEmail(string email) =>
        new("Customer.DuplicateEmail", $"Bu e-posta adresi zaten kayıtlı. ({email})", 409);

    public static Error DuplicateIdentityNumber(string identityNumber) =>
        new("Customer.DuplicateIdentityNumber", $"Bu kimlik numarası zaten kayıtlı. ({identityNumber})", 409);

    public static Error InvalidCredentials() =>
        new("Auth.InvalidCredentials", "E-posta veya şifre hatalı.", 401);

    public static Error SessionCreationFailed() =>
        new("Auth.SessionCreationFailed", "Oturum başlatılamadı, lütfen tekrar deneyin.", 500);

    public static Error UnauthorizedAccountAccess() =>
        new("Auth.ForbiddenAccountAccess", "Bu hesap üzerinde işlem yapma yetkiniz bulunmuyor.", 403);

    public static Error TooManyRequests(int retryAfterSeconds) =>
        new("RateLimit.Exceeded", $"Çok fazla istek gönderdiniz. Lütfen {retryAfterSeconds} saniye sonra tekrar deneyin.", 429);

    public static Error ServiceUnavailable() =>
        new("Service.Unavailable", "Hizmet geçici olarak kullanılamıyor. Lütfen daha sonra tekrar deneyin.", 503);

    public static Error InternalError() =>
        new("Internal.Error", "Sunucu tarafında bir hata oluştu. Lütfen daha sonra tekrar deneyin.", 500);

    public static Error SameAccountTransfer() =>
        new("Transfer.SameAccount", "Aynı hesaba transfer yapılamaz.", 422);

    public static Error InvalidAmount() =>
        new("Transfer.InvalidAmount", $"Geçersiz tutar.", 422);
}