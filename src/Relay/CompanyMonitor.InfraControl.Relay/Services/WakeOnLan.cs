using System.Net;
using System.Net.Sockets;
namespace CompanyMonitor.InfraControl.Relay.Services;
public static class WakeOnLan
{
    public static async Task SendAsync(string mac,string? broadcast,int port=9,CancellationToken ct=default)
    {
        var bytes=mac.Replace(":","").Replace("-","");if(bytes.Length!=12)throw new ArgumentException("Invalid MAC");
        var macBytes=Enumerable.Range(0,6).Select(i=>Convert.ToByte(bytes.Substring(i*2,2),16)).ToArray();
        var packet=new byte[102];for(var i=0;i<6;i++)packet[i]=0xff;for(var i=1;i<=16;i++)Buffer.BlockCopy(macBytes,0,packet,i*6,6);
        using var udp=new UdpClient();udp.EnableBroadcast=true;var ip=IPAddress.Parse(string.IsNullOrWhiteSpace(broadcast)?"255.255.255.255":broadcast);await udp.SendAsync(packet,new IPEndPoint(ip,port),ct);
    }
}
