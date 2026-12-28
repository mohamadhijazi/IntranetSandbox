using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;

namespace Intranet.Infrastructure.Secrets;

public sealed class DatabaseEnvelopeXmlEncryptor : IXmlEncryptor
{
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private static readonly byte[] AssociatedData = Encoding.UTF8.GetBytes("Intranet.DataProtectionKeys.v1");

    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        var key = EnvelopeMasterKey.Load();
        var plaintext = Encoding.UTF8.GetBytes(plaintextElement.ToString(SaveOptions.DisableFormatting));
        var nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSizeBytes];
        try
        {
            using var aes = new AesGcm(key, TagSizeBytes);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, AssociatedData);
            var encryptedElement = new XElement("encryptedData",
                new XAttribute("version", "1"),
                new XElement("nonce", Convert.ToBase64String(nonce)),
                new XElement("tag", Convert.ToBase64String(tag)),
                new XElement("ciphertext", Convert.ToBase64String(ciphertext)));
            return new EncryptedXmlInfo(encryptedElement, typeof(DatabaseEnvelopeXmlDecryptor));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}

public sealed class DatabaseEnvelopeXmlDecryptor : IXmlDecryptor
{
    private const int TagSizeBytes = 16;
    private static readonly byte[] AssociatedData = Encoding.UTF8.GetBytes("Intranet.DataProtectionKeys.v1");

    public XElement Decrypt(XElement encryptedElement)
    {
        var key = EnvelopeMasterKey.Load();
        byte[] plaintext = [];
        try
        {
            var nonce = Convert.FromBase64String(encryptedElement.Element("nonce")?.Value ?? string.Empty);
            var tag = Convert.FromBase64String(encryptedElement.Element("tag")?.Value ?? string.Empty);
            var ciphertext = Convert.FromBase64String(encryptedElement.Element("ciphertext")?.Value ?? string.Empty);
            if (nonce.Length != 12 || tag.Length != TagSizeBytes)
            {
                throw new SecretProviderException();
            }

            plaintext = new byte[ciphertext.Length];
            using var aes = new AesGcm(key, TagSizeBytes);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, AssociatedData);
            return XElement.Parse(Encoding.UTF8.GetString(plaintext));
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException or XmlException)
        {
            throw new SecretProviderException();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            if (plaintext.Length > 0)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }
}
