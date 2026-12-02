using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Core.Constans
{
    public static class SessionConstants
    {
        public const string CookieName = "fintransfer_sid";
        public const string RedisKeyPrefix = "session:";
        public static readonly TimeSpan SessionDuration = TimeSpan.FromMinutes(5);

    }
}
