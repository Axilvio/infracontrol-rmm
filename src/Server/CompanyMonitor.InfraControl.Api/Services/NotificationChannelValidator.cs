using System.Net;
using System.Text.Json;
using CompanyMonitor.InfraControl.Api.Models;

namespace CompanyMonitor.InfraControl.Api.Services;

public static class NotificationChannelValidator
{
    public static (string? Error,string? NormalizedJson,string? TargetHint) Validate(NotificationChannelKind kind,JsonElement config)
    {
        if(config.ValueKind!=JsonValueKind.Object)return ("config must be a JSON object",null,null);
        return kind switch
        {
            NotificationChannelKind.Webhook=>ValidateWebhook(config),
            NotificationChannelKind.Telegram=>ValidateTelegram(config),
            _=>("unsupported notification channel kind",null,null)
        };
    }


    static readonly HashSet<string> ManagedWebhookHeaders=new(StringComparer.OrdinalIgnoreCase)
    {
        "Host","Content-Length","Content-Type","Authorization","Proxy-Authorization","Connection","Keep-Alive","Transfer-Encoding","TE","Trailer","Upgrade","Expect","Cookie","Set-Cookie","X-InfraControl-Event-Id","X-InfraControl-Signature"
    };

    static (string?,string?,string?) ValidateWebhook(JsonElement config)
    {
        var url=GetString(config,"url")?.Trim();
        if(string.IsNullOrWhiteSpace(url)||url.Length>2048||!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme!=Uri.UriSchemeHttps||string.IsNullOrWhiteSpace(uri.Host)||!string.IsNullOrEmpty(uri.UserInfo))return ("Webhook url must be an absolute HTTPS URL <= 2048 characters without embedded user credentials",null,null);
        if(IsObviousLocalTarget(uri.Host))return ("Webhook target must not be localhost, loopback, unspecified or link-local",null,null);
        var bearer=GetString(config,"bearerToken");if((bearer?.Length??0)>4096||bearer?.Contains('\r')==true||bearer?.Contains('\n')==true)return ("bearerToken must be <= 4096 characters and must not contain line breaks",null,null);
        var hmacSecret=GetString(config,"hmacSecret");if(!string.IsNullOrEmpty(hmacSecret)&&hmacSecret.Length<16)return ("hmacSecret must be at least 16 characters when configured",null,null);if((hmacSecret?.Length??0)>4096||hmacSecret?.Contains('\r')==true||hmacSecret?.Contains('\n')==true)return ("hmacSecret must be <= 4096 characters and must not contain line breaks",null,null);
        var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        if(config.TryGetProperty("headers",out var h))
        {
            if(h.ValueKind!=JsonValueKind.Object)return ("headers must be an object",null,null);
            foreach(var prop in h.EnumerateObject())
            {
                if(headers.Count>=20)return ("at most 20 custom webhook headers are allowed",null,null);
                var name=prop.Name.Trim();var value=prop.Value.ValueKind==JsonValueKind.String?prop.Value.GetString():null;
                if(string.IsNullOrWhiteSpace(name)||name.Length>128||value is null||value.Length>4096||value.Contains('\r')||value.Contains('\n'))return ("invalid custom webhook header",null,null);
                if(ManagedWebhookHeaders.Contains(name))return ($"header {name} is managed or forbidden by InfraControl",null,null);
                if(name.Any(ch=>ch<=32||ch>=127||ch==':'))return ("invalid webhook header name",null,null);
                headers[name]=value;
            }
        }
        var normalized=JsonSerializer.Serialize(new{url=uri.ToString(),bearerToken=bearer,hmacSecret,headers});
        return (null,normalized,uri.Host);
    }

    static (string?,string?,string?) ValidateTelegram(JsonElement config)
    {
        var token=GetString(config,"botToken")?.Trim();var chatId=GetString(config,"chatId")?.Trim();
        if(string.IsNullOrWhiteSpace(token)||token.Length is <20 or >256)return ("Telegram botToken must be 20-256 characters",null,null);
        if(string.IsNullOrWhiteSpace(chatId)||chatId.Length>128)return ("Telegram chatId is required and must be <= 128 characters",null,null);
        if(token.Any(char.IsWhiteSpace)||chatId.Any(char.IsWhiteSpace))return ("Telegram botToken/chatId must not contain whitespace",null,null);
        var disable=config.TryGetProperty("disableNotification",out var d)&&d.ValueKind==JsonValueKind.True;
        var normalized=JsonSerializer.Serialize(new{botToken=token,chatId,disableNotification=disable});
        var hint=chatId.Length<=8?chatId:$"…{chatId[^6..]}";
        return (null,normalized,hint);
    }

    static string? GetString(JsonElement e,string name)=>e.TryGetProperty(name,out var p)&&p.ValueKind==JsonValueKind.String?p.GetString():null;

    static bool IsObviousLocalTarget(string host)
    {
        if(host.Equals("localhost",StringComparison.OrdinalIgnoreCase)||host.EndsWith(".localhost",StringComparison.OrdinalIgnoreCase))return true;
        if(!IPAddress.TryParse(host,out var ip))return false;
        if(IPAddress.IsLoopback(ip)||ip.Equals(IPAddress.Any)||ip.Equals(IPAddress.IPv6Any)||ip.Equals(IPAddress.IPv6None))return true;
        var bytes=ip.GetAddressBytes();
        if(ip.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork&&bytes[0]==169&&bytes[1]==254)return true;
        if(ip.AddressFamily==System.Net.Sockets.AddressFamily.InterNetworkV6&&ip.IsIPv6LinkLocal)return true;
        return false;
    }
}
