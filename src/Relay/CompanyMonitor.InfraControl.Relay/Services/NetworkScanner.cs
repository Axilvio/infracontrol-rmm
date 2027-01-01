using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using CompanyMonitor.InfraControl.Relay.Models;

namespace CompanyMonitor.InfraControl.Relay.Services;
public sealed class NetworkScanner(SnmpClient snmp)
{
    public async Task<List<RelayDiscoveryDevice>> ScanAsync(IEnumerable<string> cidrs,string community,int maxHosts,int concurrency,CancellationToken ct)
    {
        var targets=cidrs.SelectMany(c=>ExpandCidr(c).Select(ip=>new ScanTarget(ip,c,GetBroadcast(c)))).DistinctBy(x=>x.Ip).Take(maxHosts+1).ToList();if(targets.Count>maxHosts)throw new InvalidOperationException($"Discovery target set contains {targets.Count} hosts, limit is {maxHosts}. Narrow Relay:Subnets or raise Relay:MaxDiscoveryHosts deliberately.");var bag=new System.Collections.Concurrent.ConcurrentBag<RelayDiscoveryDevice>();
        await Parallel.ForEachAsync(targets,new ParallelOptions{MaxDegreeOfParallelism=Math.Clamp(concurrency,1,256),CancellationToken=ct},async(target,token)=>
        {
            var ip=target.Ip;if(!await IsAlive(ip,token))return;
            string? host=null;try{host=(await Dns.GetHostEntryAsync(ip).WaitAsync(token)).HostName;}catch{}
            var mac=TryArp(ip);
            string? descr=null,name=null;try{var vals=await snmp.GetManyAsync(ip,community,["1.3.6.1.2.1.1.1.0","1.3.6.1.2.1.1.5.0"],token);descr=vals.ElementAtOrDefault(0)?.Value;name=vals.ElementAtOrDefault(1)?.Value;}catch{}
            var printer=await Tcp(ip,9100,250,token);var kind=Classify(descr,printer);var vendor=GuessVendor(descr);
            bag.Add(new RelayDiscoveryDevice(ip.ToString(),mac,name??host,vendor,descr,null,kind,true,new Dictionary<string,string>{{"snmp",descr is null?"false":"true"},{"port9100",printer?"true":"false"},{"subnet",target.Cidr},{"broadcast",target.Broadcast}}));
        });
        return bag.OrderBy(x=>IPAddress.Parse(x.IpAddress).GetAddressBytes(),ByteArrayComparer.Instance).ToList();
    }
    static async Task<bool> IsAlive(IPAddress ip,CancellationToken ct)
    {
        try{using var p=new Ping();var r=await p.SendPingAsync(ip,TimeSpan.FromMilliseconds(500),[],new PingOptions(64,true),ct);if(r.Status==IPStatus.Success)return true;}catch{}
        foreach(var port in new[]{22,80,443,445,9100,3389})if(await Tcp(ip,port,150,ct))return true;return false;
    }
    static async Task<bool> Tcp(IPAddress ip,int port,int ms,CancellationToken ct){try{using var c=new TcpClient();using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(ms);await c.ConnectAsync(ip,port,timeout.Token);return true;}catch{return false;}}
    static DeviceKind Classify(string? d,bool printer){if(printer)return DeviceKind.Printer;var s=d?.ToLowerInvariant()??"";if(s.Contains("access point")||s.Contains("unifi ap")||s.Contains("wireless ap"))return DeviceKind.AccessPoint;if(s.Contains("ups")||s.Contains("uninterruptible"))return DeviceKind.Ups;if(s.Contains("router")||s.Contains("routeros")||s.Contains("mikrotik"))return DeviceKind.Router;if(s.Contains("switch")||s.Contains("cisco")||s.Contains("procurve")||s.Contains("aruba"))return DeviceKind.Switch;if(s.Contains("printer")||s.Contains("laserjet")||s.Contains("xerox"))return DeviceKind.Printer;if(s.Contains("nas")||s.Contains("synology")||s.Contains("qnap"))return DeviceKind.Nas;if(s.Contains("vmware")||s.Contains("esxi")||s.Contains("hyper-v"))return DeviceKind.Hypervisor;if(s.Contains("linux"))return DeviceKind.LinuxServer;if(s.Contains("windows"))return DeviceKind.WindowsPc;return DeviceKind.Other;}
    static string? GuessVendor(string? d){if(string.IsNullOrWhiteSpace(d))return null;foreach(var v in new[]{"Cisco","MikroTik","HP","HPE","Aruba","Canon","Xerox","Brother","Epson","Kyocera","Synology","QNAP","Ubiquiti","D-Link","TP-Link"})if(d.Contains(v,StringComparison.OrdinalIgnoreCase))return v;return null;}
    static string? TryArp(IPAddress ip){try{var psi=new System.Diagnostics.ProcessStartInfo{FileName=OperatingSystem.IsWindows()?"arp":"ip",Arguments=OperatingSystem.IsWindows()?$"-a {ip}":$"neigh show {ip}",RedirectStandardOutput=true,UseShellExecute=false,CreateNoWindow=true};using var p=System.Diagnostics.Process.Start(psi);if(p is null)return null;var t=p.StandardOutput.ReadToEnd();p.WaitForExit(500);var m=Regex.Match(t,@"(?i)([0-9a-f]{2}[:-]){5}[0-9a-f]{2}");return m.Success?m.Value.Replace('-',':').ToUpperInvariant():null;}catch{return null;}}
    static IEnumerable<IPAddress> ExpandCidr(string cidr){var p=cidr.Split('/');if(p.Length!=2||!IPAddress.TryParse(p[0],out var baseIp)||!int.TryParse(p[1],out var prefix)||baseIp.AddressFamily!=AddressFamily.InterNetwork||prefix<16||prefix>30)yield break;var b=baseIp.GetAddressBytes();uint x=((uint)b[0]<<24)|((uint)b[1]<<16)|((uint)b[2]<<8)|b[3];uint mask=uint.MaxValue<<(32-prefix);var network=x&mask;var broadcast=network|~mask;for(var i=network+1;i<broadcast;i++)yield return new IPAddress(new[]{(byte)(i>>24),(byte)(i>>16),(byte)(i>>8),(byte)i});}

    static string GetBroadcast(string cidr){var p=cidr.Split('/');if(p.Length!=2||!IPAddress.TryParse(p[0],out var baseIp)||!int.TryParse(p[1],out var prefix)||baseIp.AddressFamily!=AddressFamily.InterNetwork||prefix<0||prefix>32)return "255.255.255.255";var b=baseIp.GetAddressBytes();uint x=((uint)b[0]<<24)|((uint)b[1]<<16)|((uint)b[2]<<8)|b[3];uint mask=prefix==0?0:uint.MaxValue<<(32-prefix);uint broadcast=(x&mask)|~mask;return new IPAddress(new[]{(byte)(broadcast>>24),(byte)(broadcast>>16),(byte)(broadcast>>8),(byte)broadcast}).ToString();}
    sealed record ScanTarget(IPAddress Ip,string Cidr,string Broadcast);
    sealed class ByteArrayComparer:IComparer<byte[]>{public static readonly ByteArrayComparer Instance=new();public int Compare(byte[]? a,byte[]? b){if(a is null)return -1;if(b is null)return 1;for(var i=0;i<Math.Min(a.Length,b.Length);i++){var c=a[i].CompareTo(b[i]);if(c!=0)return c;}return a.Length.CompareTo(b.Length);}}
}
