using FinTransfer.Core.Results;

namespace FinTransfer.Application.Errors;

public static class ValidationErrors
{
    // Genel & Kimlik Doğrulamaları
    public static Error Required(string fieldName) =>
        new("Validation.Required", $"{fieldName} alanı zorunludur.", 400);

    public static Error InvalidCustomerId(string fieldName = "CustomerId") =>
        new("Validation.InvalidCustomerId", $"{fieldName} boş olamaz.", 400);

    public static Error InvalidAccountId(string fieldName = "AccountId") =>
        new("Validation.InvalidAccountId", $"{fieldName} boş olamaz.", 400);

    public static Error InvalidTransactionId(string fieldName = "TransactionId") =>
        new("Validation.InvalidTransactionId", $"{fieldName} boş olamaz.", 400);

    public static Error InvalidPagination =>
        new("Validation.InvalidPagination", "Sayfa numarası en az 1, sayfa boyutu 1 ile 100 arasında olmalıdır.", 400);

    public static Error InvalidDateRange =>
        new("Validation.InvalidDateRange", "Başlangıç tarihi bitiş tarihinden büyük olamaz.", 400);

    public static Error InvalidAmountRange =>
        new("Validation.InvalidAmountRange", "Minimum tutar maksimum tutardan büyük olamaz.", 400);

    // Müşteri Doğrulamaları
    public static Error InvalidFullNameLength =>
        new("Validation.InvalidFullNameLength", "Ad soyad 2 ile 150 karakter arasında olmalıdır.", 400);

    public static Error InvalidEmail =>
        new("Validation.InvalidEmail", "Geçerli bir e-posta adresi giriniz.", 400);

    public static Error InvalidIdentityNumber =>
        new("Validation.InvalidIdentityNumber", "Kimlik numarası 5 ile 20 karakter arasında olmalıdır.", 400);

    public static Error PasswordTooShort =>
        new("Validation.PasswordTooShort", "Şifre en az 8 karakter olmalıdır.", 400);

    // Hesap Doğrulamaları
    public static Error InvalidCurrency =>
        new("Validation.InvalidCurrency", "Geçersiz para birimi seçildi.", 400);

    public static Error InvalidAccountStatus =>
        new("Validation.InvalidAccountStatus", "Geçersiz hesap durumu. Sadece Active veya Passive seçilebilir.", 400);

    public static Error AccountNameTooLong =>
        new("Validation.AccountNameTooLong", "Hesap adı en fazla 100 karakter olabilir.", 400);

    // İşlem Doğrulamaları
    public static Error SameAccountTransfer =>
        new("Validation.SameAccountTransfer", "Gönderici ve alıcı hesap aynı olamaz.", 400);

    public static Error InvalidAmount =>
        new("Validation.InvalidAmount", "İşlem tutarı sıfırdan büyük olmalıdır.", 400);

    public static Error AmountPrecisionExceeded =>
        new("Validation.AmountPrecisionExceeded", "İşlem tutarı en fazla 2 ondalık basamak içerebilir.", 400);

    public static Error DescriptionTooLong =>
        new("Validation.DescriptionTooLong", "Açıklama en fazla 250 karakter olabilir.", 400);
}