using System.Net;
using System.Net.Sockets;

namespace CompanyMonitor.InfraControl.Api.Services;

public static class NotificationNetworkPolicy
{
    public static SocketsHttpHandler CreateHandler(bool allowPrivateTargets)=>new()
    {
        AllowAutoRedirect=false,
        ConnectTimeout=TimeSpan.FromSeconds(8),
        PooledConnectionLifetime=TimeSpan.FromMinutes(5),
        ConnectCallback=async(context,ct)=>
        {
            IPAddress[] addresses;
            try{addresses=await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host,ct);}catch(Exception ex) when(ex is SocketException or ArgumentException){throw new HttpRequestException("Unable to resolve notification target",ex);}
            var allowed=addresses.Where(ip=>IsAllowed(ip,allowPrivateTargets)).ToArray();
            if(allowed.Length==0)throw new HttpRequestException("Notification target resolves only to blocked local/private addresses");
            Exception? last=null;
            foreach(var address in allowed)
            {
                var socket=new Socket(address.AddressFamily,SocketType.Stream,ProtocolType.Tcp){NoDelay=true};
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(address,context.DnsEndPoint.Port),ct);
                    return new NetworkStream(socket,ownsSocket:true);
                }
                catch(Exception ex) when(ex is SocketException or OperationCanceledException)
                {
                    socket.Dispose();last=ex;if(ex is OperationCanceledException&&ct.IsCancellationRequested)throw;
                }
            }
            throw new HttpRequestException("Unable to connect to notification target",last);
        }
    };

    static bool IsAllowed(IPAddress ip,bool allowPrivate)
    {
        if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
        if(IPAddress.IsLoopback(ip)||ip.IsIPv6LinkLocal||ip.IsIPv6Multicast)return false;
        if(ip.AddressFamily==AddressFamily.InterNetworkV6)
        {
            var b=ip.GetAddressBytes();
            if(ip.Equals(IPAddress.IPv6Any)||ip.Equals(IPAddress.IPv6None)||(b[0]&0xFE)==0xFC)return allowPrivate&& !ip.Equals(IPAddress.IPv6Any)&&!ip.Equals(IPAddress.IPv6None);
            return true;
        }
        if(ip.AddressFamily!=AddressFamily.InterNetwork)return false;
        var x=ip.GetAddressBytes();
        if(x[0]==0||x[0]>=224)return false;
        if(x[0]==127||(x[0]==169&&x[1]==254))return false;
        var privateV4=x[0]==10||(x[0]==172&&x[1]>=16&&x[1]<=31)||(x[0]==192&&x[1]==168)||(x[0]==100&&x[1]>=64&&x[1]<=127);
        return !privateV4||allowPrivate;
    }
}
