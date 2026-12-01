namespace FinTransfer.Core.Results
{
    public static class AppErrors
    {
        public static Error BadRequest(string message = "Geçersiz istek gönderildi.") => new("BAD_REQUEST", message, 400);

        public static Error Validation(string message) => new("VALIDATION_ERROR", message, 400);

        public static Error Invalid(string entity) => new($"{entity.ToUpperInvariant()}_INVALID", $"Girdiğiniz {entity.ToLowerInvariant()} hatalı.", 400);

        public static Error ExpiredOrNotFound(string entity) => new($"{entity.ToUpperInvariant()}_EXPIRED_OR_NOT_FOUND", $"{entity} süresi dolmuş veya bulunamadı.", 400);

        public static Error Inactive(string entity) => new($"{entity.ToUpperInvariant()}_INACTIVE", $"{entity} aktif değil.", 400);

        public static Error Unauthorized(string message = "Bu işlemi gerçekleştirmek için giriş yapmanız gerekiyor.") => new("UNAUTHORIZED", message, 401);

        public static Error Forbidden(string message = "Bu işlemi gerçekleştirmek için yetkiniz bulunmuyor.") => new("FORBIDDEN", message, 403);

        public static Error NotFound(string entity) => new($"{entity.ToUpperInvariant()}_NOT_FOUND", $"{entity} bulunamadı.", 404);

        public static Error AlreadyExists(string entity) => new($"{entity.ToUpperInvariant()}_ALREADY_EXISTS", $"{entity} zaten mevcut.", 409);

        public static Error Conflict(string entity) => new($"{entity.ToUpperInvariant()}_CONFLICT", $"{entity} ile ilgili çakışma oluştu.", 409);

        public static Error Deleted(string entity) => new($"{entity.ToUpperInvariant()}_DELETED", $"{entity} silinmiş durumda.", 410);

        public static Error RateLimitExceeded() => new("RATE_LIMIT_EXCEEDED", "Çok fazla istek gönderildi. Lütfen daha sonra tekrar deneyin.", 429);

        public static Error OperationFailed(string operation) => new($"{operation.ToUpperInvariant()}_FAILED", $"{operation} başarısız oldu.", 500);

        public static Error InternalError(string message = "Sistem içerisinde beklenmeyen bir hata oluştu.") => new("INTERNAL_ERROR", message, 500);

        public static Error DatabaseError(string action = "Veritabanı işlemi başarısız oldu.") => new("DATABASE_ERROR", action, 500);

        public static Error ExternalService(string service) => new($"{service.ToUpperInvariant()}_SERVICE_ERROR", $"{service} servisinde hata oluştu.", 502);

        public static Error ServiceUnavailable() => new("SERVICE_UNAVAILABLE", "Servis şu anda kullanılamıyor. Lütfen daha sonra tekrar deneyin.", 503);

        public static Error Timeout() => new("TIMEOUT", "İşlem zaman aşımına uğradı.", 504);

        public static class Auth
        {
            public static readonly Error InvalidCredentials = new("INVALID_CREDENTIALS", "E-posta veya şifre hatalı.", 401);
            public static readonly Error TooManyRequests = new("TOO_MANY_REQUESTS", "Çok fazla başarısız giriş denemesi. Lütfen daha sonra tekrar deneyin.", 429);

            public static readonly Error EmailNotVerified = new("EMAIL_NOT_VERIFIED", "E-posta adresiniz henüz doğrulanmamış. Lütfen doğrulama işlemini tamamlayın.", 403);

            public static readonly Error EmailAlreadyVerified = new("EMAIL_ALREADY_VERIFIED", "E-posta adresi zaten doğrulanmış.", 400);

            public static readonly Error SessionExpired = new("SESSION_EXPIRED", "Oturum süreniz doldu. Lütfen tekrar giriş yapın.", 401);

            public static readonly Error InvalidRefreshToken = new("INVALID_REFRESH_TOKEN", "Geçersiz veya süresi dolmuş oturum anahtarı.", 401);

            public static readonly Error InvalidVerificationCode = new("INVALID_VERIFICATION_CODE", "Girdiğiniz doğrulama kodu hatalı.", 400);

            public static readonly Error VerificationCodeExpiredOrNotFound = new("VERIFICATION_CODE_EXPIRED", "Doğrulama kodunun süresi dolmuş veya kod bulunamadı.", 400);

            public static readonly Error ResetCodeExpiredOrNotFound = new("RESET_CODE_EXPIRED", "Şifre sıfırlama kodunun süresi dolmuş veya kod bulunamadı.", 400);

            public static readonly Error InvalidResetCode = new("INVALID_RESET_CODE", "Girdiğiniz şifre sıfırlama kodu hatalı.", 400);

            public static readonly Error ResetTokenExpiredOrInvalid = new("INVALID_RESET_TOKEN", "Şifre sıfırlama oturumu geçersiz veya süresi dolmuş.", 400);
        }

        public static class User
        {
            public static readonly Error NotFound = new("USER_NOT_FOUND", "Kullanıcı bulunamadı.", 404);

            public static readonly Error EmailAlreadyExists = new("EMAIL_ALREADY_EXISTS", "Bu e-posta adresi ile kayıtlı bir kullanıcı zaten mevcut.", 409);

            public static readonly Error AccountSuspended = new("ACCOUNT_SUSPENDED", "Hesabınız askıya alınmış veya devre dışı bırakılmış.", 403);

            public static readonly Error PasswordMismatch = new("PASSWORD_MISMATCH", "Mevcut şifreniz uyuşmuyor.", 400);

            public static readonly Error NewPasswordSameAsOld = new("PASSWORD_CANNOT_BE_SAME", "Yeni şifreniz eski şifrenizle aynı olamaz.", 400);
            public static readonly Error InvalidEmail = new("INVALID_EMAIL", "Geçersiz e-posta adresi.", 400);
        }
    }
}