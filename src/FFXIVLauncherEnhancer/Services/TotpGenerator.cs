using System.Security.Cryptography;

namespace FFXIVLauncherEnhancer.Services;

public static class TotpGenerator
{
    public static string Generate(string base32Secret, DateTimeOffset? timestamp = null)
    {
        var key = DecodeBase32(base32Secret);
        var counter = (timestamp ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds() / 30;
        Span<byte> counterBytes = stackalloc byte[8];
        for (var i = 7; i >= 0; i--)
        {
            counterBytes[i] = (byte)(counter & 0xff);
            counter >>= 8;
        }

        var hash = HMACSHA1.HashData(key, counterBytes);
        var offset = hash[^1] & 0x0f;
        var binary = ((hash[offset] & 0x7f) << 24)
            | ((hash[offset + 1] & 0xff) << 16)
            | ((hash[offset + 2] & 0xff) << 8)
            | (hash[offset + 3] & 0xff);
        CryptographicOperations.ZeroMemory(key);
        CryptographicOperations.ZeroMemory(hash);
        return (binary % 1_000_000).ToString("D6");
    }

    private static byte[] DecodeBase32(string value)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var input = value.Trim().Replace(" ", string.Empty).TrimEnd('=').ToUpperInvariant();
        var output = new List<byte>();
        var buffer = 0;
        var bitsLeft = 0;

        foreach (var c in input)
        {
            var index = alphabet.IndexOf(c);
            if (index < 0)
                throw new FormatException("The OTP secret is not valid Base32.");

            buffer = (buffer << 5) | index;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                output.Add((byte)((buffer >> bitsLeft) & 0xff));
            }
        }

        if (output.Count == 0)
            throw new FormatException("The OTP secret is too short.");
        return output.ToArray();
    }
}
