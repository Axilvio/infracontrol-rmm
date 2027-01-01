namespace CompanyMonitor.InfraControl.Api.Services;

public static class PackageFileValidator
{
    static readonly byte[] MsiMagic=[0xD0,0xCF,0x11,0xE0,0xA1,0xB1,0x1A,0xE1];

    public static async Task<bool> ValidateAsync(string path,string packageType,CancellationToken ct)
    {
        var buffer=new byte[8];
        await using var stream=File.OpenRead(path);
        var read=await stream.ReadAsync(buffer,ct);
        if(packageType.Equals("EXE",StringComparison.OrdinalIgnoreCase))return read>=2&&buffer[0]==0x4D&&buffer[1]==0x5A;
        if(packageType.Equals("MSI",StringComparison.OrdinalIgnoreCase))return read>=8&&buffer.SequenceEqual(MsiMagic);
        return false;
    }
}
