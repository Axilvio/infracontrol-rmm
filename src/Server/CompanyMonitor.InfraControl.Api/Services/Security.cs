using System.Security.Cryptography;
using System.Text;

namespace CompanyMonitor.InfraControl.Api.Services;

public static class Security
{
    public static string NewSecret(int bytes = 32) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes));
    public static string Hash(string secret)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(bytes);
    }
    public static bool FixedEquals(string? secret,string? hash)
    {
        if(string.IsNullOrEmpty(secret)||string.IsNullOrEmpty(hash))return false;
        var a = Encoding.ASCII.GetBytes(Hash(secret));
        var b = Encoding.ASCII.GetBytes(hash);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a,b);
    }
}
