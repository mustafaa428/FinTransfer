namespace FinTransfer.Application.Services.Abstract
{
    public interface IRedisCacheService
    {
        Task<bool> SetAsync(string key, string value, TimeSpan expiry);
        Task<bool> SetAsync<T>(string key, T value, TimeSpan expiry);
        Task<string?> GetAsync(string key);
        Task<T?> GetAsync<T>(string key);
        Task<bool> ExistsAsync(string key);
        Task<long> IncrementAsync(string key, TimeSpan expiry);

        Task RemoveAsync(string key);
        Task RemoveAsync(params string[] keys);

        Task<bool> SetAddAsync(string key, string value);
        Task<bool> SetRemoveAsync(string key, string value);
        Task<string[]> SetMembersAsync(string key);
        Task<bool> SetContainsAsync(string key, string value);
        Task<long> ListRightPushAsync(string key, string value);
        Task<string?> ListLeftPopAsync(string key);
        Task<string?> ListRightPopLeftPushAsync(string sourceKey, string destinationKey);
        Task<long> ListRemoveAsync(string key, string value);
        Task<long> ListLengthAsync(string key);
        Task<bool> ExpireAsync(string key, TimeSpan expiry);
    }
}
