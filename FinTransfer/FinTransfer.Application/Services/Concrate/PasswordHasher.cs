using FinTransfer.Application.Services.Abstract;
using Microsoft.Extensions.Configuration;
using Konscious.Security.Cryptography;
using System.Security.Cryptography;
using System.Text;

namespace FinTransfer.Application.Services.Concrate
{
    public sealed class PasswordHasher(IConfiguration configuration) : IPasswordHasher
    {
        private const int SaltLength = 16;
        private const int HashLength = 32;
        private const int MemoryKiB = 19456;
        private const int Iterations = 2;
        private const int Parallelism = 1;

        private readonly string? _pepper = configuration["Security:PasswordPepper"];

        public string HashPassword(string password)
        {
            ArgumentNullException.ThrowIfNull(password);

            var input = string.IsNullOrEmpty(_pepper) ? password : $"{password}|{_pepper}";

            var salt = new byte[SaltLength];
            RandomNumberGenerator.Fill(salt);

            using var argon = new Argon2id(Encoding.UTF8.GetBytes(input))
            {
                Salt = salt,
                DegreeOfParallelism = Parallelism,
                Iterations = Iterations,
                MemorySize = MemoryKiB
            };

            var hash = argon.GetBytes(HashLength);

            return $"$argon2id$v=19$m={MemoryKiB},t={Iterations},p={Parallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
        }

        public bool VerifyPassword(string password, string encodedHash)
        {
            ArgumentNullException.ThrowIfNull(password);
            if (string.IsNullOrWhiteSpace(encodedHash)) return false;

            try
            {
                var parts = encodedHash.Trim('$').Split('$');
                if (parts.Length != 5) return false;

                if (!parts[0].Equals("argon2id", StringComparison.OrdinalIgnoreCase) || !parts[1].StartsWith("v=19"))
                    return false;

                int mem = MemoryKiB, iters = Iterations, paral = Parallelism;
                foreach (var tok in parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (tok.StartsWith("m=") && int.TryParse(tok[2..], out var m)) mem = m;
                    else if (tok.StartsWith("t=") && int.TryParse(tok[2..], out var t)) iters = t;
                    else if (tok.StartsWith("p=") && int.TryParse(tok[2..], out var p)) paral = p;
                }

                var salt = Convert.FromBase64String(parts[3]);
                var expectedHash = Convert.FromBase64String(parts[4]);

                var input = string.IsNullOrEmpty(_pepper) ? password : $"{password}|{_pepper}";

                using var argon = new Argon2id(Encoding.UTF8.GetBytes(input))
                {
                    Salt = salt,
                    DegreeOfParallelism = paral,
                    Iterations = iters,
                    MemorySize = mem
                };

                var computedHash = argon.GetBytes(expectedHash.Length);
                return CryptographicOperations.FixedTimeEquals(computedHash, expectedHash);
            }
            catch
            {
                return false;
            }
        }
    }
}
