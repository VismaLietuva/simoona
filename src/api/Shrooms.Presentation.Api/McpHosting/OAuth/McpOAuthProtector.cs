using System;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Shrooms.Contracts.Infrastructure;

namespace Shrooms.Presentation.Api.McpHosting.OAuth
{
    /// <summary>
    /// Seals the OAuth flow's small, self-contained values (registered client ids, pending authorization
    /// requests, authorization codes) with AES-GCM. Every purpose has its own key, derived from JwtSecret with
    /// HKDF, so a value made for one purpose never opens as another and needs no database before the user's
    /// organization is known. Each value carries its own expiry.
    /// </summary>
    public sealed class McpOAuthProtector
    {
        public const string ClientPurpose = "client";
        public const string RequestPurpose = "authorization-request";
        public const string CodePurpose = "authorization-code";

        private const int NonceSize = 12;
        private const int TagSize = 16;

        private readonly byte[] _secret;
        private readonly ISystemClock _clock;

        public McpOAuthProtector(IConfiguration configuration, ISystemClock clock)
        {
            var secret = configuration["JwtSecret"];
            if (string.IsNullOrWhiteSpace(secret) || Encoding.UTF8.GetByteCount(secret) < 32)
            {
                throw new InvalidOperationException("JwtSecret must be configured (at least 32 bytes) for the MCP OAuth sign-in.");
            }

            _secret = Encoding.UTF8.GetBytes(secret);
            _clock = clock;
        }

        public string Protect<T>(string purpose, T payload, TimeSpan lifetime)
        {
            var envelope = new Envelope<T> { Exp = new DateTimeOffset(_clock.UtcNow + lifetime).ToUnixTimeSeconds(), Data = payload };
            var plaintext = JsonSerializer.SerializeToUtf8Bytes(envelope);

            var output = new byte[NonceSize + TagSize + plaintext.Length];
            var nonce = output.AsSpan(0, NonceSize);
            RandomNumberGenerator.Fill(nonce);
            using (var aes = new AesGcm(Key(purpose), TagSize))
            {
                aes.Encrypt(nonce, plaintext, output.AsSpan(NonceSize + TagSize), output.AsSpan(NonceSize, TagSize), Encoding.UTF8.GetBytes(purpose));
            }

            return Base64Url.EncodeToString(output);
        }

        public bool TryUnprotect<T>(string purpose, string value, out T payload)
        {
            payload = default;
            if (string.IsNullOrEmpty(value) || value.Length > 16384)
            {
                return false;
            }

            byte[] input;
            try
            {
                input = Base64Url.DecodeFromChars(value);
            }
            catch (FormatException)
            {
                return false;
            }

            if (input.Length <= NonceSize + TagSize)
            {
                return false;
            }

            var plaintext = new byte[input.Length - NonceSize - TagSize];
            try
            {
                using var aes = new AesGcm(Key(purpose), TagSize);
                aes.Decrypt(input.AsSpan(0, NonceSize), input.AsSpan(NonceSize + TagSize), input.AsSpan(NonceSize, TagSize), plaintext, Encoding.UTF8.GetBytes(purpose));
            }
            catch (CryptographicException)
            {
                return false;
            }

            Envelope<T> envelope;
            try
            {
                envelope = JsonSerializer.Deserialize<Envelope<T>>(plaintext);
            }
            catch (JsonException)
            {
                return false;
            }

            if (envelope == null || envelope.Exp <= new DateTimeOffset(_clock.UtcNow).ToUnixTimeSeconds())
            {
                return false;
            }

            payload = envelope.Data;
            return payload != null;
        }

        private byte[] Key(string purpose)
        {
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, _secret, 32, Encoding.UTF8.GetBytes("simoona-mcp-oauth"), Encoding.UTF8.GetBytes(purpose));
        }

        private sealed class Envelope<T>
        {
            public long Exp { get; set; }

            public T Data { get; set; }
        }
    }
}
