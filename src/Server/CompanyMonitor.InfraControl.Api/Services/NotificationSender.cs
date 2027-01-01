using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CompanyMonitor.InfraControl.Api.Models;

namespace CompanyMonitor.InfraControl.Api.Services;

public sealed class NotificationSender(IHttpClientFactory clients,NotificationSecretProtector protector)
{
    public async Task<(bool Success,string? Error)> SendAsync(NotificationChannel channel,Guid eventId,string payloadJson,CancellationToken ct)
    {
        if(!protector.IsConfigured)return (false,"Notification master key is not configured");
        string raw;
        try{raw=protector.Unprotect(channel.SecretConfigEncrypted);}catch(Exception ex){return (false,$"Unable to decrypt channel configuration: {SafeError(ex.Message)}");}
        try
        {
            using var config=JsonDocument.Parse(raw);
            return channel.Kind switch
            {
                NotificationChannelKind.Webhook=>await SendWebhook(config.RootElement,eventId,payloadJson,ct),
                NotificationChannelKind.Telegram=>await SendTelegram(config.RootElement,payloadJson,ct),
                _=>(false,"Unsupported notification channel")
            };
        }
        catch(JsonException){return (false,"Stored channel configuration is invalid");}
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(TaskCanceledException){return (false,"Notification request timed out");}
        catch(HttpRequestException){return (false,"Notification transport failed");}
        catch(Exception ex){return (false,$"Notification delivery failed: {SafeError(ex.GetType().Name)}");}
    }

    async Task<(bool,string?)> SendWebhook(JsonElement config,Guid eventId,string payloadJson,CancellationToken ct)
    {
        var url=config.GetProperty("url").GetString();
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||!string.Equals(uri.Scheme,Uri.UriSchemeHttps,StringComparison.OrdinalIgnoreCase))
            return (false,"Stored webhook target must be an absolute HTTPS URL");
        using var request=new HttpRequestMessage(HttpMethod.Post,uri);
        request.Content=new StringContent(payloadJson,Encoding.UTF8,"application/json");
        request.Headers.TryAddWithoutValidation("X-InfraControl-Event-Id",eventId.ToString("N"));
        request.Headers.UserAgent.ParseAdd("InfraControl-Notifier/1.0");
        if(config.TryGetProperty("hmacSecret",out var hmac)&&hmac.ValueKind==JsonValueKind.String&&!string.IsNullOrEmpty(hmac.GetString()))
        {
            using var mac=new HMACSHA256(Encoding.UTF8.GetBytes(hmac.GetString()!));var signature=Convert.ToHexString(mac.ComputeHash(Encoding.UTF8.GetBytes(payloadJson))).ToLowerInvariant();request.Headers.TryAddWithoutValidation("X-InfraControl-Signature",$"sha256={signature}");
        }
        if(config.TryGetProperty("bearerToken",out var bearer)&&bearer.ValueKind==JsonValueKind.String&&!string.IsNullOrWhiteSpace(bearer.GetString()))request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",bearer.GetString());
        if(config.TryGetProperty("headers",out var headers)&&headers.ValueKind==JsonValueKind.Object)
            foreach(var h in headers.EnumerateObject())if(h.Value.ValueKind==JsonValueKind.String)request.Headers.TryAddWithoutValidation(h.Name,h.Value.GetString());
        using var response=await clients.CreateClient("notifications").SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
        if(response.IsSuccessStatusCode)return (true,null);
        return (false,$"Webhook returned HTTP {(int)response.StatusCode}");
    }

    async Task<(bool,string?)> SendTelegram(JsonElement config,string payloadJson,CancellationToken ct)
    {
        var token=config.GetProperty("botToken").GetString()!;var chatId=config.GetProperty("chatId").GetString()!;
        var disable=config.TryGetProperty("disableNotification",out var dn)&&dn.ValueKind==JsonValueKind.True;
        using var payload=JsonDocument.Parse(payloadJson);var r=payload.RootElement;
        var eventKind=r.TryGetProperty("eventKind",out var ek)?ek.GetString():"Alert";var severity=r.TryGetProperty("severity",out var sev)?sev.GetString():"Warning";var title=r.TryGetProperty("title",out var t)?t.GetString():"InfraControl alert";var description=r.TryGetProperty("description",out var d)?d.GetString():"";var at=r.TryGetProperty("eventAt",out var ea)?ea.GetString():null;
        var text=$"InfraControl — {eventKind}\n[{severity}] {title}\n{description}"+(string.IsNullOrWhiteSpace(at)?"":$"\n{at}");
        if(text.Length>3900)text=text[..3900]+"…";
        var body=JsonSerializer.Serialize(new{chat_id=chatId,text,disable_notification=disable});
        using var request=new HttpRequestMessage(HttpMethod.Post,$"https://api.telegram.org/bot{token}/sendMessage"){Content=new StringContent(body,Encoding.UTF8,"application/json")};
        using var response=await clients.CreateClient("notifications").SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
        if(response.IsSuccessStatusCode)return (true,null);
        return (false,$"Telegram API returned HTTP {(int)response.StatusCode}");
    }

    static string SafeError(string value)=>value.Length<=300?value:value[..300];
}
