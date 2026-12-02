using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Core.Constans
{
    public static class RedisKeys
    {
        public const string RateLimitKeyPrefix = "ratelimit:";
        public static string GetRateLimitKey(string ipAddress) => $"{RateLimitKeyPrefix}{ipAddress}";
        public static string GetSessionKey(string sessionId) => $"{SessionConstants.RedisKeyPrefix}{sessionId}";
        public static string SetSessionKey(string sessionId) => $"{SessionConstants.RedisKeyPrefix}{sessionId}";
    }
}
