using System.Security.Cryptography;

namespace Intranet.Infrastructure.Secrets;

internal static class EnvelopeMasterKey
{
    public static byte[] Load()
    {
        var configuredKey = Environment.GetEnvironmentVariable("SECRETS_MASTER_KEY");
        if (string.IsNullOrWhiteSpace(configuredKey))
        {
            throw new SecretProviderException();
        }

        try
        {
            var key = Convert.FromBase64String(configuredKey);
            if (key.Length != 32)
            {
                CryptographicOperations.ZeroMemory(key);
                throw new SecretProviderException();
            }

            return key;
        }
        catch (FormatException)
        {
            throw new SecretProviderException();
        }
    }
}
