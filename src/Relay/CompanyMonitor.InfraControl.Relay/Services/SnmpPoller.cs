using CompanyMonitor.InfraControl.Relay.Models;
using System.Net;
using System.Text.Json;

namespace CompanyMonitor.InfraControl.Relay.Services;

public sealed class SnmpPoller(SnmpClient snmp,ILogger<SnmpPoller> log)
{
    public async Task<PrinterStatusDto?> PollPrinter(ServerDevice d,string community,CancellationToken ct)
    {
        if(!IPAddress.TryParse(d.IpAddress,out var ip))return null;
        try
        {
            var basics=await snmp.GetManyAsync(ip,community,["1.3.6.1.2.1.43.10.2.1.4.1.1","1.3.6.1.2.1.25.3.5.1.1.1","1.3.6.1.2.1.25.3.5.1.2.1"],ct);
            var page=(int?)basics.ElementAtOrDefault(0)?.Number;
            var printerStatus=PrinterStatusName(basics.ElementAtOrDefault(1)?.Number);
            var printerErrors=DecodePrinterErrors(basics.ElementAtOrDefault(2)?.Value);
            var desc=await snmp.WalkAsync(ip,community,"1.3.6.1.2.1.43.11.1.1.6.1",64,ct);
            var max=await snmp.WalkAsync(ip,community,"1.3.6.1.2.1.43.11.1.1.8.1",64,ct);
            var level=await snmp.WalkAsync(ip,community,"1.3.6.1.2.1.43.11.1.1.9.1",64,ct);
            var maxMap=max.ToDictionary(x=>IndexSuffix(x.Oid),x=>x.Number??0);
            var levelMap=level.ToDictionary(x=>IndexSuffix(x.Oid),x=>x.Number??0);
            int? black=null,cyan=null,magenta=null,yellow=null;var supplies=new List<object>();
            foreach(var item in desc)
            {
                var idx=IndexSuffix(item.Oid);var mx=maxMap.GetValueOrDefault(idx);var lv=levelMap.GetValueOrDefault(idx);
                int? pct=mx>0&&lv>=0?(int)Math.Clamp(lv*100/mx,0,100):null;var name=item.Value;
                supplies.Add(new{index=idx,name,maximum=mx,level=lv,percent=pct});var n=name.ToLowerInvariant();
                if(n.Contains("black")||n.Contains("черн")||n.Contains("bk"))black=pct;
                else if(n.Contains("cyan")||n.Contains("голуб"))cyan=pct;
                else if(n.Contains("magenta")||n.Contains("пурпур"))magenta=pct;
                else if(n.Contains("yellow")||n.Contains("желт"))yellow=pct;
            }
            return new PrinterStatusDto(d.Id,page,black,cyan,magenta,yellow,JsonSerializer.Serialize(supplies),JsonSerializer.Serialize(new{status=printerStatus,errors=printerErrors}));
        }
        catch(Exception ex){log.LogDebug(ex,"Printer SNMP failed {Ip}",d.IpAddress);return null;}
    }

    public async Task<List<NetworkInterfaceDto>> PollInterfaces(ServerDevice d,string community,CancellationToken ct)
    {
        if(!IPAddress.TryParse(d.IpAddress,out var ip))return[];
        try
        {
            var descr=await snmp.WalkAsync(ip,community,"1.3.6.1.2.1.2.2.1.2",512,ct);
            var oper=ToNumberMap(await snmp.WalkAsync(ip,community,"1.3.6.1.2.1.2.2.1.8",512,ct));
            var speed=ToNumberMap(await snmp.WalkAsync(ip,community,"1.3.6.1.2.1.2.2.1.5",512,ct));
            var phys=(await snmp.WalkAsync(ip,community,"1.3.6.1.2.1.2.2.1.6",512,ct)).ToDictionary(x=>ParseIndex(x.Oid),x=>NormalizeMac(x.Value));
            var in32=ToNumberMap(await snmp.WalkAsync(ip,community,"1.3.6.1.2.1.2.2.1.10",512,ct));
            var out32=ToNumberMap(await snmp.WalkAsync(ip,community,"1.3.6.1.2.1.2.2.1.16",512,ct));
            Dictionary<int,long> in64=[],out64=[];
            try{in64=ToNumberMap(await snmp.WalkAsync(ip,community,"1.3.6.1.2.1.31.1.1.1.6",512,ct));out64=ToNumberMap(await snmp.WalkAsync(ip,community,"1.3.6.1.2.1.31.1.1.1.10",512,ct));}catch{}

            var rows=new List<NetworkInterfaceDto>();
            foreach(var item in descr)
            {
                var idx=ParseIndex(item.Oid);if(idx<=0)continue;
                rows.Add(new NetworkInterfaceDto(d.Id,idx,item.Value,phys.GetValueOrDefault(idx),oper.GetValueOrDefault(idx)==1,speed.GetValueOrDefault(idx),in64.GetValueOrDefault(idx,in32.GetValueOrDefault(idx)),out64.GetValueOrDefault(idx,out32.GetValueOrDefault(idx)),null));
            }
            return rows;
        }
        catch(Exception ex){log.LogDebug(ex,"Interface SNMP failed {Ip}",d.IpAddress);return[];}
    }

    public async Task<List<NetworkLinkDto>> PollLldp(ServerDevice d,string community,CancellationToken ct)
    {
        if(!IPAddress.TryParse(d.IpAddress,out var ip))return[];
        try
        {
            var names=await snmp.WalkAsync(ip,community,"1.0.8802.1.1.2.1.4.1.1.9",512,ct);
            var ports=await snmp.WalkAsync(ip,community,"1.0.8802.1.1.2.1.4.1.1.8",512,ct);
            var chassis=await snmp.WalkAsync(ip,community,"1.0.8802.1.1.2.1.4.1.1.5",512,ct);
            var pmap=ports.ToDictionary(x=>LldpSuffix(x.Oid),x=>x.Value);var cmap=chassis.ToDictionary(x=>LldpSuffix(x.Oid),x=>x.Value);var rows=new List<NetworkLinkDto>();
            foreach(var n in names)
            {
                var suffix=LldpSuffix(n.Oid);var parts=suffix.Split('.');int? local=parts.Length>=2&&int.TryParse(parts[^2],out var lp)?lp:null;
                rows.Add(new NetworkLinkDto(d.Id,local,cmap.GetValueOrDefault(suffix),pmap.GetValueOrDefault(suffix),n.Value,"LLDP"));
            }
            return rows;
        }
        catch(Exception ex){log.LogDebug(ex,"LLDP SNMP failed {Ip}",d.IpAddress);return[];}
    }

    static string PrinterStatusName(long? value)=>value switch{1=>"Other",2=>"Unknown",3=>"Idle",4=>"Printing",5=>"Warmup",_=>"Unknown"};
    static string[] DecodePrinterErrors(string? raw)
    {
        if(string.IsNullOrWhiteSpace(raw)||raw.Length%2!=0||raw.Any(c=>!Uri.IsHexDigit(c)))return[];
        byte[] bytes;try{bytes=Convert.FromHexString(raw);}catch{return[];}
        var names=new[]{"Low paper","No paper","Low toner","No toner","Door open","Jammed","Offline","Service requested","Input tray missing","Output tray missing","Marker supply missing","Output near full","Output full","Input tray empty","Preventive maintenance overdue"};
        var errors=new List<string>();
        for(var bit=0;bit<names.Length;bit++){var index=bit/8;if(index>=bytes.Length)break;var mask=1<<(7-(bit%8));if((bytes[index]&mask)!=0)errors.Add(names[bit]);}
        return errors.ToArray();
    }

    static Dictionary<int,long> ToNumberMap(IEnumerable<SnmpValue> rows)=>rows.Select(x=>(Index:ParseIndex(x.Oid),Value:x.Number??0)).Where(x=>x.Index>0).GroupBy(x=>x.Index).ToDictionary(x=>x.Key,x=>x.Last().Value);
    static string LldpSuffix(string oid){var p=oid.Split('.');return p.Length>=3?string.Join('.',p[^3..]):oid;}
    static string IndexSuffix(string oid)=>oid.Split('.').LastOrDefault()??oid;
    static int ParseIndex(string oid)=>int.TryParse(oid.Split('.').LastOrDefault(),out var i)?i:0;
    static string? NormalizeMac(string? value)
    {
        if(string.IsNullOrWhiteSpace(value))return null;var hex=new string(value.Where(Uri.IsHexDigit).ToArray());if(hex.Length!=12)return null;return string.Join(':',Enumerable.Range(0,6).Select(i=>hex.Substring(i*2,2).ToUpperInvariant()));
    }
}
