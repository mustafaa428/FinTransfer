using FinTransfer.Core.Results;

namespace FinTransfer.Application.Errors;

public static class ValidationErrors
{
    public static Error Required(string fieldName) =>
        new("Validation.Required", $"{fieldName} alanı zorunludur.", 400);
    public static Error InvalidAccountId(string fieldName = "AccountId") =>
        new("Validation.InvalidAccountId", $"{fieldName} boş olamaz.", 400);

    public static Error SameAccountTransfer =>
        new("Validation.SameAccountTransfer", "Gönderici ve alıcı hesap aynı olamaz.", 400);

    public static Error InvalidAmount =>
        new("Validation.InvalidAmount", "İşlem tutarı sıfırdan büyük olmalıdır.", 400);

    public static Error AmountPrecisionExceeded =>
        new("Validation.AmountPrecisionExceeded", "İşlem tutarı en fazla 2 ondalık basamak içerebilir.", 400);

    public static Error DescriptionTooLong =>
        new("Validation.DescriptionTooLong", "Açıklama en fazla 250 karakter olabilir.", 400);

    public static Error InvalidPagination =>
        new("Validation.InvalidPagination", "Sayfa numarası en az 1, sayfa boyutu 1 ile 100 arasında olmalıdır.", 400);
}