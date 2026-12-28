namespace Intranet.Infrastructure.Secrets;

public sealed class SecretProviderException : Exception
{
    public SecretProviderException() : base("The secret operation could not be completed.")
    {
    }
}
