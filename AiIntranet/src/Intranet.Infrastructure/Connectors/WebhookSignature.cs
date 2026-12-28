using System.Security.Cryptography;
using System.Text;

namespace Intranet.Infrastructure.Connectors;

public static class WebhookSignature
{
    public static string Create(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> secret, long unixTimestamp)
    {
        var timestamp = Encoding.UTF8.GetBytes(unixTimestamp.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
        var signed = new byte[timestamp.Length + payload.Length];
        timestamp.CopyTo(signed, 0);
        payload.CopyTo(signed.AsSpan(timestamp.Length));
        var digest = HMACSHA256.HashData(secret, signed);
        CryptographicOperations.ZeroMemory(signed);
        return $"t={unixTimestamp},v1={Convert.ToHexString(digest).ToLowerInvariant()}";
    }
}
