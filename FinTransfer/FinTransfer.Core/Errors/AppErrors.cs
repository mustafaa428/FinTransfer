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

    public static Error CurrencyMismatch(string sourceCurrency, string targetCurrency) =>
        new("Transfer.CurrencyMismatch", $"Para birimleri uyuşmuyor. Gönderici: {sourceCurrency}, Alıcı: {targetCurrency}", 422);

    public static Error InsufficientBalance(decimal currentBalance, decimal requestedAmount, string currency) =>
        new("Account.InsufficientBalance", $"Yetersiz bakiye. Mevcut: {currentBalance:N2} {currency}, İstenen: {requestedAmount:N2} {currency}", 422);

    public static Error TransactionNotFound(Guid transactionId) =>
        new("Transaction.NotFound", $"İşlem kaydı bulunamadı. (Id: {transactionId})", 404);

    public static Error ServiceUnavailable() =>
        new("Service.Unavailable", $"Hizmet geçici olarak kullanılamıyor. Lütfen daha sonra tekrar deneyin.", 503);

    public static Error InternalError() =>
        new("Internal.Error", $"Sunucu tarafında bir hata oluştu. Lütfen daha sonra tekrar deneyin.", 500);
}