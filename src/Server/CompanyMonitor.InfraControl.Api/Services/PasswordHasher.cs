using System.Security.Cryptography;

namespace CompanyMonitor.InfraControl.Api.Services;
public static class PasswordHasher
{
    // Fixed valid hash used for unknown usernames so login timing does not reveal whether an account exists.
    public const string DummyHash = "pbkdf2-sha256$200000$VYI5PITWbZ1fWjSl9ATZSw==$aRrsrTxE9JqQzEdRBnpl2XGjR9rVp+lxGcSVw5K1M0M=";
    public static string Hash(string password)
    {
        var salt=RandomNumberGenerator.GetBytes(16);
        var hash=Rfc2898DeriveBytes.Pbkdf2(password,salt,200_000,HashAlgorithmName.SHA256,32);
        return $"pbkdf2-sha256$200000${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }
    public static bool Verify(string password,string encoded)
    {
        var p=encoded.Split('$'); if(p.Length!=4||!int.TryParse(p[1],out var iterations))return false;
        try{var salt=Convert.FromBase64String(p[2]);var expected=Convert.FromBase64String(p[3]);var actual=Rfc2898DeriveBytes.Pbkdf2(password,salt,iterations,HashAlgorithmName.SHA256,expected.Length);return CryptographicOperations.FixedTimeEquals(actual,expected);}catch{return false;}
    }
}
