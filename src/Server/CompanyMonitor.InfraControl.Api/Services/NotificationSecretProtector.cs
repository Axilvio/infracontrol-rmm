using System.Security.Cryptography;
using System.Text;

namespace CompanyMonitor.InfraControl.Api.Services;

/// <summary>
/// Encrypts notification channel credentials stored in PostgreSQL. The current master
/// key is external to the database. During planned key rotation a previous key can be
/// supplied temporarily so existing rows can be decrypted and re-encrypted in-place.
/// </summary>
public sealed class NotificationSecretProtector
{
    static readonly byte[] AssociatedData=Encoding.UTF8.GetBytes("InfraControl.NotificationChannel.v1");
    readonly byte[]? key;
    readonly byte[]? previousKey;
    public bool IsConfigured => key is not null;
    public bool HasPreviousKey => previousKey is not null;

    public NotificationSecretProtector(IConfiguration configuration)
    {
        key=ParseKey(Environment.GetEnvironmentVariable("NOTIFICATION_MASTER_KEY")??configuration["Notifications:MasterKey"],"NOTIFICATION_MASTER_KEY",required:false);
        previousKey=ParseKey(Environment.GetEnvironmentVariable("NOTIFICATION_PREVIOUS_MASTER_KEY")??configuration["Notifications:PreviousMasterKey"],"NOTIFICATION_PREVIOUS_MASTER_KEY",required:false);
        if(previousKey is not null&&key is null)throw new InvalidOperationException("NOTIFICATION_PREVIOUS_MASTER_KEY requires NOTIFICATION_MASTER_KEY.");
        if(key is not null&&previousKey is not null&&CryptographicOperations.FixedTimeEquals(key,previousKey))throw new InvalidOperationException("Notification current and previous master keys must be different.");
    }

    public string Protect(string plaintext)
    {
        if(key is null)throw new InvalidOperationException("Notification secret encryption is not configured.");
        var nonce=RandomNumberGenerator.GetBytes(12);var plain=Encoding.UTF8.GetBytes(plaintext);var cipher=new byte[plain.Length];var tag=new byte[16];
        try{using(var aes=new AesGcm(key,16))aes.Encrypt(nonce,plain,cipher,tag,AssociatedData);}
        finally{CryptographicOperations.ZeroMemory(plain);}
        var blob=new byte[1+nonce.Length+tag.Length+cipher.Length];blob[0]=1;Buffer.BlockCopy(nonce,0,blob,1,nonce.Length);Buffer.BlockCopy(tag,0,blob,13,tag.Length);Buffer.BlockCopy(cipher,0,blob,29,cipher.Length);return Convert.ToBase64String(blob);
    }

    public string Unprotect(string protectedValue)
    {
        if(key is null)throw new InvalidOperationException("Notification secret encryption is not configured.");
        byte[] blob;try{blob=Convert.FromBase64String(protectedValue);}catch(FormatException ex){throw new CryptographicException("Notification channel secret is not valid Base64.",ex);}
        if(blob.Length<30||blob[0]!=1)throw new CryptographicException("Unsupported notification secret format.");
        if(TryDecrypt(blob,key,out var plain))return plain!;
        if(previousKey is not null&&TryDecrypt(blob,previousKey,out plain))return plain!;
        throw new CryptographicException("Notification channel secret cannot be decrypted with the configured current/previous keys.");
    }

    static bool TryDecrypt(byte[] blob,byte[] candidate,out string? value)
    {
        var plain=new byte[blob.Length-29];
        try
        {
            using(var aes=new AesGcm(candidate,16))aes.Decrypt(blob.AsSpan(1,12),blob.AsSpan(29),blob.AsSpan(13,16),plain,AssociatedData);
            value=Encoding.UTF8.GetString(plain);return true;
        }
        catch(CryptographicException){value=null;return false;}
        finally{CryptographicOperations.ZeroMemory(plain);}
    }

    static byte[]? ParseKey(string? raw,string name,bool required)
    {
        if(string.IsNullOrWhiteSpace(raw)){if(required)throw new InvalidOperationException($"{name} is required.");return null;}
        try{var decoded=Convert.FromBase64String(raw.Trim());if(decoded.Length!=32)throw new InvalidOperationException($"{name} must decode to exactly 32 bytes.");return decoded;}
        catch(FormatException ex){throw new InvalidOperationException($"{name} must be Base64 for exactly 32 random bytes.",ex);}
    }
}
