using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using FinTransfer.Application.Services.Abstract;
using System.Text.Json;

namespace FinTransfer.Application.Services.Concrate
{
    public class RedisCacheService : IRedisCacheService
    {
        private readonly IDatabase _db;
        private readonly JsonSerializerOptions _jsonOptions;
        private readonly ILogger<RedisCacheService> _logger;

        public RedisCacheService(IConnectionMultiplexer connectionMultiplexer, ILogger<RedisCacheService> logger)
        {
            _db = connectionMultiplexer.GetDatabase();
            _logger = logger;
            _jsonOptions = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true
            };
        }

        public async Task<bool> SetAsync(string key, string value, TimeSpan expiry)
        {
            return await _db.StringSetAsync(key, value, expiry);
        }

        public async Task<bool> SetAsync<T>(string key, T value, TimeSpan expiry)
        {
            try
            {
                var json = JsonSerializer.Serialize(value, _jsonOptions);
                return await _db.StringSetAsync(key, json, expiry);
            }
            catch (Exception ex)
            {
                // Hata yutulmamalı, loglanmalı
                _logger.LogError(ex, "Redis SetAsync serialization error for key: {Key}", key);
                return false;
            }
        }

        public async Task<string?> GetAsync(string key)
        {
            var value = await _db.StringGetAsync(key);
            return value.IsNullOrEmpty ? null : value.ToString();
        }

        public async Task<T?> GetAsync<T>(string key)
        {
            var value = await _db.StringGetAsync(key);

            if (value.IsNullOrEmpty)
                return default;

            try
            {
                return JsonSerializer.Deserialize<T>(value.ToString(), _jsonOptions);
            }
            catch (Exception ex)
            {
                // KRİTİK NOKTA: Veri çekildi ama modele dönüştürülemediyse hatayı logla
                _logger.LogError(ex, "Redis GetAsync deserialization error for key: {Key}. Raw Value: {Value}", key, value.ToString());
                return default;
            }
        }

        public async Task<bool> ExistsAsync(string key)
        {
            try
            {
                return await _db.KeyExistsAsync(key);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking existence of key: {Key}", key);
                return false;
            }
        }

        public async Task<long> IncrementAsync(string key, TimeSpan expiry)
        {
            var count = await _db.StringIncrementAsync(key);

            if (count == 1)
                await _db.KeyExpireAsync(key, expiry);

            return count;
        }

        public async Task RemoveAsync(string key)
        {
            await _db.KeyDeleteAsync(key);
        }

        public async Task RemoveAsync(params string[] keys)
        {
            if (keys == null || keys.Length == 0)
                return;

            var redisKeys = keys.Select(k => (RedisKey)k).ToArray();
            await _db.KeyDeleteAsync(redisKeys);
        }

        public async Task<bool> SetAddAsync(string key, string value)
        {
            return await _db.SetAddAsync(key, value);
        }

        public async Task<bool> SetRemoveAsync(string key, string value)
        {
            return await _db.SetRemoveAsync(key, value);
        }

        public async Task<string[]> SetMembersAsync(string key)
        {
            var values = await _db.SetMembersAsync(key);

            if (values == null || values.Length == 0)
                return Array.Empty<string>();

            return values.Select(v => v.ToString()).ToArray();
        }

        public async Task<bool> SetContainsAsync(string key, string value)
        {
            return await _db.SetContainsAsync(key, value);
        }

        public async Task<bool> ExpireAsync(string key, TimeSpan expiry)
        {
            return await _db.KeyExpireAsync(key, expiry);
        }

        public async Task<long> ListRightPushAsync(string key, string value)
        {
            return await _db.ListRightPushAsync(key, value);
        }

        public async Task<string?> ListLeftPopAsync(string key)
        {
            var value = await _db.ListLeftPopAsync(key);
            return value.IsNullOrEmpty ? null : value.ToString();
        }

        public async Task<string?> ListRightPopLeftPushAsync(string sourceKey, string destinationKey)
        {
            var value = await _db.ListRightPopLeftPushAsync(sourceKey, destinationKey);
            return value.IsNull ? null : value.ToString();
        }

        public async Task<long> ListRemoveAsync(string key, string value)
        {
            return await _db.ListRemoveAsync(key, value, 1);
        }

        public async Task<long> ListLengthAsync(string key)
        {
            return await _db.ListLengthAsync(key);
        }
    }
}
