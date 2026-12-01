using System.Data;
using System.Data.Common;

namespace FinTransfer.Infrastructure.Extensions
{
    public static class DbConnectionExtensions
    {
        public static void EnsureOpen(this IDbConnection connection)
        {
            if (connection.State != ConnectionState.Open)
            {
                connection.Open();
            }
        }

        public static async Task EnsureOpenAsync(this IDbConnection connection, CancellationToken cancellationToken = default)
        {
            if (connection.State != ConnectionState.Open)
            {
                if (connection is DbConnection dbConnection)
                {
                    await dbConnection.OpenAsync(cancellationToken);
                }
                else
                {
                    connection.Open();
                }
            }
        }
    }
}