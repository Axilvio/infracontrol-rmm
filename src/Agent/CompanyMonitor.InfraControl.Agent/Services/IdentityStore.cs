using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CompanyMonitor.InfraControl.Agent.Models;
namespace CompanyMonitor.InfraControl.Agent.Services;

public sealed class IdentityStore(AgentSettings settings)
{
    public AgentIdentity? Load()
    {
        try
        {
            if(!File.Exists(settings.IdentityFile))return null;
            var bytes=ReadProtected(settings.IdentityFile);
            return JsonSerializer.Deserialize<AgentIdentity>(bytes);
        }
        catch{return null;}
    }

    public void Save(AgentIdentity id)=>WriteProtected(settings.IdentityFile,JsonSerializer.SerializeToUtf8Bytes(id));

    public string? LoadEnrollmentToken()
    {
        try
        {
            if(!File.Exists(settings.BootstrapTokenFile))return null;
            return Encoding.UTF8.GetString(ReadProtected(settings.BootstrapTokenFile));
        }
        catch{return null;}
    }

    public void SaveEnrollmentToken(string token)
    {
        if(string.IsNullOrWhiteSpace(token))throw new ArgumentException("Enrollment token is empty",nameof(token));
        WriteProtected(settings.BootstrapTokenFile,Encoding.UTF8.GetBytes(token));
    }

    public void Delete(){try{if(File.Exists(settings.IdentityFile))File.Delete(settings.IdentityFile);}catch{}}

    byte[] ReadProtected(string path)
    {
        var bytes=File.ReadAllBytes(path);
        return OperatingSystem.IsWindows()?ProtectedData.Unprotect(bytes,null,DataProtectionScope.LocalMachine):bytes;
    }

    void WriteProtected(string path,byte[] clear)
    {
        var dir=Path.GetDirectoryName(path);if(!string.IsNullOrWhiteSpace(dir))Directory.CreateDirectory(dir);
        var bytes=OperatingSystem.IsWindows()?ProtectedData.Protect(clear,null,DataProtectionScope.LocalMachine):clear;
        var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(tmp,bytes);File.Move(tmp,path,true);}
        finally{try{if(File.Exists(tmp))File.Delete(tmp);}catch{}}
    }
}
