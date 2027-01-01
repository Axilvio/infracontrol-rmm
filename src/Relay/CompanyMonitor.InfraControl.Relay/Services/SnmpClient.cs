using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CompanyMonitor.InfraControl.Relay.Services;

public sealed record SnmpValue(string Oid,string Value,long? Number,byte Type);

public sealed class SnmpClient
{
    public async Task<List<SnmpValue>> GetManyAsync(IPAddress ip,string community,IReadOnlyList<string> oids,CancellationToken ct)
        => await Request(ip,community,0xA0,oids,ct);

    public async Task<List<SnmpValue>> WalkAsync(IPAddress ip,string community,string rootOid,int maxRows,CancellationToken ct)
    {
        var list=new List<SnmpValue>();var current=rootOid;
        for(var i=0;i<maxRows;i++)
        {
            var row=await Request(ip,community,0xA1,[current],ct);if(row.Count==0)break;var v=row[0];
            if(!(v.Oid==rootOid||v.Oid.StartsWith(rootOid+".",StringComparison.Ordinal)))break;
            if(v.Oid==current)break;list.Add(v);current=v.Oid;
        }
        return list;
    }

    async Task<List<SnmpValue>> Request(IPAddress ip,string community,byte pduType,IReadOnlyList<string> oids,CancellationToken ct)
    {
        var requestId=Random.Shared.Next(1,int.MaxValue);
        var varBinds=new List<byte>();
        foreach(var oid in oids)
        {
            var vb=Seq(Tlv(0x06,EncodeOid(oid)).Concat(Tlv(0x05,[])).ToArray());
            varBinds.AddRange(vb);
        }
        var pdu=Tlv(pduType,
            Int(requestId).Concat(Int(0)).Concat(Int(0)).Concat(Seq(varBinds.ToArray())).ToArray());
        var msg=Seq(Int(1).Concat(Tlv(0x04,Encoding.ASCII.GetBytes(community))).Concat(pdu).ToArray());
        using var udp=new UdpClient();udp.Client.ReceiveTimeout=1500;udp.Connect(ip,161);
        await udp.SendAsync(msg,ct);
        var receive=udp.ReceiveAsync(ct).AsTask();var timeout=Task.Delay(1800,ct);var done=await Task.WhenAny(receive,timeout);if(done!=receive)throw new TimeoutException("SNMP timeout");
        var data=(await receive).Buffer;return DecodeResponse(data,requestId);
    }

    static List<SnmpValue> DecodeResponse(byte[] data,int requestId)
    {
        var r=new BerReader(data);var top=r.Read();if(top.Type!=0x30)throw new InvalidDataException("SNMP sequence expected");var m=new BerReader(top.Value);
        _=m.Read();_=m.Read();var pdu=m.Read();if(pdu.Type!=0xA2)throw new InvalidDataException("SNMP response expected");var pr=new BerReader(pdu.Value);
        var rid=ReadInt(pr.Read().Value);if(rid!=requestId)throw new InvalidDataException("SNMP request id mismatch");var err=ReadInt(pr.Read().Value);_=pr.Read();if(err!=0)throw new InvalidOperationException($"SNMP error {err}");
        var listNode=pr.Read();var lr=new BerReader(listNode.Value);var result=new List<SnmpValue>();
        while(lr.Remaining>0)
        {
            var vb=lr.Read();var vr=new BerReader(vb.Value);var oid=DecodeOid(vr.Read().Value);var val=vr.Read();
            result.Add(new SnmpValue(oid,Format(val.Type,val.Value),Numeric(val.Type,val.Value),val.Type));
        }
        return result;
    }

    static string Format(byte type,byte[] v)=>type switch
    {
        0x02 or 0x41 or 0x42 or 0x43 or 0x46 => (Numeric(type,v)??0).ToString(),
        0x04 => SafeText(v),
        0x06 => DecodeOid(v),
        0x40 when v.Length==4 => new IPAddress(v).ToString(),
        0x05 => "null",
        0x80 or 0x81 or 0x82 => "",
        _ => Convert.ToHexString(v)
    };
    static string SafeText(byte[] v){try{var s=Encoding.UTF8.GetString(v);return s.All(c=>!char.IsControl(c)||c is '\r' or '\n' or '\t')?s:Convert.ToHexString(v);}catch{return Convert.ToHexString(v);}}
    static long? Numeric(byte type,byte[] v)
    {
        if(type is not (0x02 or 0x41 or 0x42 or 0x43 or 0x46))return null;
        if(v.Length==0||v.Length>8)return null;ulong n=0;foreach(var b in v)n=(n<<8)|b;
        if(type==0x02&&(v[0]&0x80)!=0&&v.Length<8){var bits=v.Length*8;var signed=(long)n-(1L<<bits);return signed;}
        return n>long.MaxValue?long.MaxValue:(long)n;
    }
    static int ReadInt(byte[] v){int n=0;foreach(var b in v)n=(n<<8)|b;return n;}
    static byte[] Int(int value){var b=BitConverter.GetBytes(IPAddress.HostToNetworkOrder(value));var i=0;while(i<b.Length-1&&b[i]==0&&(b[i+1]&0x80)==0)i++;return Tlv(0x02,b[i..]);}
    static byte[] Seq(byte[] inner)=>Tlv(0x30,inner);
    static byte[] Tlv(byte type,byte[] value)=>[type,..Len(value.Length),..value];
    static byte[] Len(int n){if(n<128)return[(byte)n];var bytes=new List<byte>();while(n>0){bytes.Insert(0,(byte)(n&0xff));n>>=8;}return[(byte)(0x80|bytes.Count),..bytes];}
    static byte[] EncodeOid(string oid)
    {
        var p=oid.Trim('.').Split('.').Select(uint.Parse).ToArray();if(p.Length<2)throw new ArgumentException("OID");var r=new List<byte>{(byte)(p[0]*40+p[1])};
        for(var i=2;i<p.Length;i++){var n=p[i];var stack=new Stack<byte>();stack.Push((byte)(n&0x7f));n>>=7;while(n>0){stack.Push((byte)((n&0x7f)|0x80));n>>=7;}r.AddRange(stack);}return r.ToArray();
    }
    static string DecodeOid(byte[] b)
    {
        if(b.Length==0)return"";var nums=new List<uint>{(uint)(b[0]/40),(uint)(b[0]%40)};uint n=0;for(var i=1;i<b.Length;i++){n=(n<<7)|(uint)(b[i]&0x7f);if((b[i]&0x80)==0){nums.Add(n);n=0;}}return string.Join('.',nums);
    }
    sealed class BerReader(byte[] data)
    {
        int _p;public int Remaining=>data.Length-_p;
        public Node Read(){if(_p>=data.Length)throw new EndOfStreamException();var type=data[_p++];if(_p>=data.Length)throw new EndOfStreamException();var first=data[_p++];int len;if((first&0x80)==0)len=first;else{var count=first&0x7f;if(count is 0 or >4||_p+count>data.Length)throw new InvalidDataException("BER length");len=0;for(var i=0;i<count;i++)len=(len<<8)|data[_p++];}if(len<0||_p+len>data.Length)throw new InvalidDataException("BER value");var v=data.AsSpan(_p,len).ToArray();_p+=len;return new Node(type,v);}
    }
    sealed record Node(byte Type,byte[] Value);
}
