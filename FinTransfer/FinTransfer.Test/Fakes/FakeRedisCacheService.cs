using System.Collections.Concurrent;
using System.Text.Json;
using FinTransfer.Application.Services.Abstract;

namespace FinTransfer.Test.Fakes;

public sealed class FakeRedisCacheService : IRedisCacheService
{
    private sealed class CacheItem
    {
        public string Value { get; set; } = default!;
        public DateTime? ExpireAt { get; set; }
    }

    private readonly ConcurrentDictionary<string, CacheItem> _store = new();
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static bool IsExpired(CacheItem item) =>
        item.ExpireAt.HasValue && DateTime.UtcNow > item.ExpireAt.Value;

    private static CacheItem CreateItem(string value, TimeSpan expiry) => new()
    {
        Value = value,
        ExpireAt = expiry == TimeSpan.Zero ? null : DateTime.UtcNow.Add(expiry)
    };

    public Task<bool> SetAsync(string key, string value, TimeSpan expiry)
    {
        _store[key] = CreateItem(value, expiry);
        return Task.FromResult(true);
    }

    public Task<bool> SetAsync<T>(string key, T value, TimeSpan expiry)
    {
        var json = JsonSerializer.Serialize(value, _jsonOptions);
        _store[key] = CreateItem(json, expiry);
        return Task.FromResult(true);
    }

    public Task<string?> GetAsync(string key)
    {
        if (!_store.TryGetValue(key, out var item) || IsExpired(item))
        {
            _store.TryRemove(key, out _);
            return Task.FromResult<string?>(null);
        }

        return Task.FromResult<string?>(item.Value);
    }

    public Task<T?> GetAsync<T>(string key)
    {
        if (!_store.TryGetValue(key, out var item) || IsExpired(item))
        {
            _store.TryRemove(key, out _);
            return Task.FromResult<T?>(default);
        }

        try
        {
            var obj = JsonSerializer.Deserialize<T>(item.Value, _jsonOptions);
            return Task.FromResult(obj);
        }
        catch
        {
            return Task.FromResult<T?>(default);
        }
    }

    public Task<bool> ExistsAsync(string key)
    {
        if (_store.TryGetValue(key, out var item) && !IsExpired(item))
            return Task.FromResult(true);

        _store.TryRemove(key, out _);
        return Task.FromResult(false);
    }

    public Task<long> IncrementAsync(string key, TimeSpan expiry)
    {
        if (_store.TryGetValue(key, out var item) && !IsExpired(item))
        {
            var val = long.TryParse(item.Value, out var existing) ? existing + 1 : 1;
            item.Value = val.ToString();
            if (val == 1)
                item.ExpireAt = expiry == TimeSpan.Zero ? null : DateTime.UtcNow.Add(expiry);
            return Task.FromResult(val);
        }

        _store[key] = CreateItem("1", expiry);
        return Task.FromResult(1L);
    }

    public Task RemoveAsync(string key)
    {
        _store.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(params string[] keys)
    {
        if (keys is null || keys.Length == 0)
            return Task.CompletedTask;

        foreach (var key in keys)
            _store.TryRemove(key, out _);

        return Task.CompletedTask;
    }

    public Task<bool> SetAddAsync(string key, string value)
    {
        if (!_store.TryGetValue(key, out var item) || IsExpired(item))
        {
            _store[key] = CreateItem(JsonSerializer.Serialize(new[] { value }, _jsonOptions), TimeSpan.Zero);
            return Task.FromResult(true);
        }

        var existing = JsonSerializer.Deserialize<string[]>(item.Value, _jsonOptions) ?? [];
        if (existing.Contains(value))
            return Task.FromResult(false);

        item.Value = JsonSerializer.Serialize(existing.Append(value).ToArray(), _jsonOptions);
        return Task.FromResult(true);
    }

    public Task<bool> SetRemoveAsync(string key, string value)
    {
        if (!_store.TryGetValue(key, out var item) || IsExpired(item))
            return Task.FromResult(false);

        var existing = JsonSerializer.Deserialize<string[]>(item.Value, _jsonOptions) ?? [];
        if (!existing.Contains(value))
            return Task.FromResult(false);

        item.Value = JsonSerializer.Serialize(existing.Where(x => x != value).ToArray(), _jsonOptions);
        return Task.FromResult(true);
    }

    public Task<string[]> SetMembersAsync(string key)
    {
        if (!_store.TryGetValue(key, out var item) || IsExpired(item))
            return Task.FromResult(Array.Empty<string>());

        var existing = JsonSerializer.Deserialize<string[]>(item.Value, _jsonOptions) ?? [];
        return Task.FromResult(existing);
    }

    public Task<bool> SetContainsAsync(string key, string value)
    {
        if (!_store.TryGetValue(key, out var item) || IsExpired(item))
            return Task.FromResult(false);

        var existing = JsonSerializer.Deserialize<string[]>(item.Value, _jsonOptions) ?? [];
        return Task.FromResult(existing.Contains(value));
    }

    public Task<bool> ExpireAsync(string key, TimeSpan expiry)
    {
        if (!_store.TryGetValue(key, out var item) || IsExpired(item))
            return Task.FromResult(false);

        item.ExpireAt = expiry == TimeSpan.Zero ? null : DateTime.UtcNow.Add(expiry);
        return Task.FromResult(true);
    }

    public Task<long> ListRightPushAsync(string key, string value)
    {
        var list = GetOrCreateList(key);
        list.Add(value);
        SaveList(key, list);
        return Task.FromResult((long)list.Count);
    }

    public Task<string?> ListLeftPopAsync(string key)
    {
        var list = GetOrCreateList(key);
        if (list.Count == 0)
            return Task.FromResult<string?>(null);

        var first = list[0];
        list.RemoveAt(0);
        SaveList(key, list);
        return Task.FromResult<string?>(first);
    }

    public Task<string?> ListRightPopLeftPushAsync(string sourceKey, string destinationKey)
    {
        var sourceList = GetOrCreateList(sourceKey);
        if (sourceList.Count == 0)
            return Task.FromResult<string?>(null);

        var last = sourceList[^1];
        sourceList.RemoveAt(sourceList.Count - 1);
        SaveList(sourceKey, sourceList);

        var destList = GetOrCreateList(destinationKey);
        destList.Insert(0, last);
        SaveList(destinationKey, destList);

        return Task.FromResult<string?>(last);
    }

    public Task<long> ListRemoveAsync(string key, string value)
    {
        var list = GetOrCreateList(key);
        var removed = list.Remove(value) ? 1L : 0L;
        SaveList(key, list);
        return Task.FromResult(removed);
    }

    public Task<long> ListLengthAsync(string key)
    {
        var list = GetOrCreateList(key);
        return Task.FromResult((long)list.Count);
    }

    private List<string> GetOrCreateList(string key)
    {
        if (!_store.TryGetValue(key, out var item) || IsExpired(item))
            return [];

        return JsonSerializer.Deserialize<List<string>>(item.Value, _jsonOptions) ?? [];
    }

    private void SaveList(string key, List<string> list)
    {
        var expiry = _store.TryGetValue(key, out var existing) ? existing.ExpireAt : null;
        _store[key] = new CacheItem
        {
            Value = JsonSerializer.Serialize(list, _jsonOptions),
            ExpireAt = expiry
        };
    }
}