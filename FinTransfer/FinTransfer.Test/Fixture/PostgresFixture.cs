using Npgsql;
using System.Data;

namespace FinTransfer.Test.Fixture;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly string _cs;

    public PostgresFixture()
    {

        // docker run -d --name fintransfer_postgres_test -e POSTGRES_DB=fintransfer_test_db -e POSTGRES_USER=postgres -e POSTGRES_PASSWORD=postgres_test_2026 -p 5433:5432 postgres:17-alpine
         // dotnet run --project FinTransfer.Migration -- --ConnectionStrings:DefaultConnection="Host=localhost;Port=5433;Database=fintransfer_test_db;Username=postgres;Password=postgres_test_2026"


        //_cs = Environment.GetEnvironmentVariable("ConnectionStrings__TestDb")
        //      ?? throw new InvalidOperationException("ConnectionStrings__TestDb env var is missing.");

        _cs = "Host=localhost;Port=5433;Database=fintransfer_test_db;Username=postgres;Password=postgres_test_2026";

        var b = new NpgsqlConnectionStringBuilder(_cs);
        var dbName = b.Database ?? "";

        if (!dbName.Contains("test", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Refusing to run tests on non-test database: '{dbName}'.");
    }

    public IDbConnection CreateConnection()
        => new NpgsqlConnection(_cs);

    public async Task InitializeAsync()
    {
        for (int i = 0; i < 20; i++)
        {
            try
            {
                await using var conn = new NpgsqlConnection(_cs);
                await conn.OpenAsync();
                return;
            }
            catch
            {
                await Task.Delay(1000);
            }
        }

        throw new Exception("Test database is not available.");
    }

    public Task DisposeAsync() => Task.CompletedTask;
}