using System.Data;
using Dapper;
using FinTransfer.Application.Features.Commands.Auth.Login;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Constans;
using FinTransfer.Domain.Dtos.Auth;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fakes;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Auth;

[Collection("Pg")]
public class LoginCommandHandlerTests
{
    private readonly PostgresFixture _fixture;

    public LoginCommandHandlerTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed class StubPasswordHasher : IPasswordHasher
    {
        public string HashPassword(string password) => $"HASH::{password}";

        public bool VerifyPassword(string password, string passwordHash) =>
            passwordHash == $"HASH::{password}";
    }

    private sealed class FailingRedisCacheService : IRedisCacheService
    {
        public Task<bool> SetAsync(string key, string value, TimeSpan expiry) => Task.FromResult(false);
        public Task<bool> SetAsync<T>(string key, T value, TimeSpan expiry) => Task.FromResult(false);
        public Task<string?> GetAsync(string key) => Task.FromResult<string?>(null);
        public Task<T?> GetAsync<T>(string key) => Task.FromResult<T?>(default);
        public Task<bool> ExistsAsync(string key) => Task.FromResult(false);
        public Task<long> IncrementAsync(string key, TimeSpan expiry) => Task.FromResult(0L);
        public Task RemoveAsync(string key) => Task.CompletedTask;
        public Task RemoveAsync(params string[] keys) => Task.CompletedTask;
        public Task<bool> SetAddAsync(string key, string value) => Task.FromResult(false);
        public Task<bool> SetRemoveAsync(string key, string value) => Task.FromResult(false);
        public Task<string[]> SetMembersAsync(string key) => Task.FromResult(Array.Empty<string>());
        public Task<bool> SetContainsAsync(string key, string value) => Task.FromResult(false);
        public Task<bool> ExpireAsync(string key, TimeSpan expiry) => Task.FromResult(false);
        public Task<long> ListRightPushAsync(string key, string value) => Task.FromResult(0L);
        public Task<string?> ListLeftPopAsync(string key) => Task.FromResult<string?>(null);
        public Task<string?> ListRightPopLeftPushAsync(string sourceKey, string destinationKey) => Task.FromResult<string?>(null);
        public Task<long> ListRemoveAsync(string key, string value) => Task.FromResult(0L);
        public Task<long> ListLengthAsync(string key) => Task.FromResult(0L);
    }

    private static async Task ResetDatabase(IDbConnection conn)
    {
        await conn.ExecuteAsync("""
            TRUNCATE TABLE "LedgerEntries", "Transactions", "Accounts", "Customers" CASCADE;
            """);
    }

    private static async Task<Guid> InsertCustomer(
        IDbConnection conn,
        string fullName,
        string email,
        string passwordHash,
        UserRole role = UserRole.Customer)
    {
        var id = Guid.CreateVersion7();
        var identityNumber = Random.Shared.NextInt64(10000000000, 99999999999).ToString();

        await conn.ExecuteAsync("""
            INSERT INTO "Customers" ("Id", "FullName", "Email", "IdentityNumber", "PasswordHash", "Role", "CreatedAt")
            VALUES (@Id, @FullName, @Email, @IdentityNumber, @PasswordHash, @Role, NOW());
            """, new
        {
            Id = id,
            FullName = fullName,
            Email = email,
            IdentityNumber = identityNumber,
            PasswordHash = passwordHash,
            Role = (int)role
        });

        return id;
    }

    [Fact]
    public async Task Handle_ValidCredentials_ShouldCreateSessionInRedisSetCookieAndReturnCurrentUserDto()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var hasher = new StubPasswordHasher();
        var fakeRedis = new FakeRedisCacheService();
        var fakeCookie = new FakeSessionCookieService();
        var customerId = await InsertCustomer(
            conn,
            fullName: "Mustafa Arslan",
            email: "mustafa@fintransfer.com",
            passwordHash: hasher.HashPassword("StrongPass123!"),
            role: UserRole.Admin);

        var handler = new LoginCommandHandler(
            conn,
            hasher,
            fakeRedis,
            fakeCookie,
            NullLogger<LoginCommandHandler>.Instance);

        var command = new LoginCommand("  MUSTAFA@FinTransfer.com  ", "StrongPass123!");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(customerId, result.Data.CustomerId);
        Assert.Equal("Mustafa Arslan", result.Data.FullName);
        Assert.Equal("mustafa@fintransfer.com", result.Data.Email);
        Assert.Equal(nameof(UserRole.Admin), result.Data.Role);

        // Cookie doğrulaması
        Assert.Equal(1, fakeCookie.SetCallCount);
        Assert.NotNull(fakeCookie.CurrentSessionId);
        Assert.Equal(64, fakeCookie.CurrentSessionId.Length);

        // Redis oturum kaydı doğrulaması
        var storedSession = await fakeRedis.GetAsync<UserSessionDto>(
            RedisKeys.SetSessionKey(fakeCookie.CurrentSessionId));
        Assert.NotNull(storedSession);
        Assert.Equal(customerId, storedSession.CustomerId);
        Assert.Equal("Mustafa Arslan", storedSession.FullName);
        Assert.Equal("mustafa@fintransfer.com", storedSession.Email);
        Assert.Equal(nameof(UserRole.Admin), storedSession.Role);
    }

    [Fact]
    public async Task Handle_WrongPassword_ShouldReturnInvalidCredentialsErrorWithoutCreatingSession()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var hasher = new StubPasswordHasher();
        var fakeRedis = new FakeRedisCacheService();
        var fakeCookie = new FakeSessionCookieService();
        await InsertCustomer(
            conn,
            fullName: "Ahmet Yılmaz",
            email: "ahmet@fintransfer.com",
            passwordHash: hasher.HashPassword("CorrectPass123!"));

        var handler = new LoginCommandHandler(
            conn,
            hasher,
            fakeRedis,
            fakeCookie,
            NullLogger<LoginCommandHandler>.Instance);

        var command = new LoginCommand("ahmet@fintransfer.com", "WrongPass999!");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(401, result.Error.StatusCode);
        Assert.Equal(0, fakeCookie.SetCallCount);
        Assert.Null(fakeCookie.CurrentSessionId);
    }

    [Fact]
    public async Task Handle_NonExistentEmail_ShouldReturnInvalidCredentialsError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var fakeCookie = new FakeSessionCookieService();
        var handler = new LoginCommandHandler(
            conn,
            new StubPasswordHasher(),
            new FakeRedisCacheService(),
            fakeCookie,
            NullLogger<LoginCommandHandler>.Instance);

        var command = new LoginCommand("unknown@fintransfer.com", "AnyPass123!");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(401, result.Error.StatusCode);
        Assert.Equal(0, fakeCookie.SetCallCount);
        Assert.Null(fakeCookie.CurrentSessionId);
    }

    [Fact]
    public async Task Handle_WhenRedisSaveFails_ShouldReturnSessionCreationFailedError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var hasher = new StubPasswordHasher();
        var fakeCookie = new FakeSessionCookieService();
        await InsertCustomer(
            conn,
            fullName: "Zeynep Kaya",
            email: "zeynep@fintransfer.com",
            passwordHash: hasher.HashPassword("SecretPass123!"));

        var handler = new LoginCommandHandler(
            conn,
            hasher,
            new FailingRedisCacheService(),
            fakeCookie,
            NullLogger<LoginCommandHandler>.Instance);

        var command = new LoginCommand("zeynep@fintransfer.com", "SecretPass123!");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(0, fakeCookie.SetCallCount);
        Assert.Null(fakeCookie.CurrentSessionId);
    }
}