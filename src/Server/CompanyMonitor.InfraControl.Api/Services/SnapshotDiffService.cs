using System.Text;
using System.Text.Json;
using CompanyMonitor.InfraControl.Api.Data;
using CompanyMonitor.InfraControl.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CompanyMonitor.InfraControl.Api.Services;

public sealed class SnapshotDiffService(AppDbContext db)
{
    public async Task<List<InventoryChange>> CompareAndStore(Guid deviceId, JsonElement next, DateTimeOffset at, CancellationToken ct)
    {
        var previous = await db.DeviceSnapshots.AsNoTracking()
            .Where(x => x.DeviceId == deviceId)
            .OrderByDescending(x => x.CapturedAt)
            .FirstOrDefaultAsync(ct);

        var nextJson = JsonSerializer.Serialize(next);
        var hash = HashStable(next);
        if (previous?.Hash == hash) return [];

        var changes = new List<InventoryChange>();
        if (previous is not null)
        {
            using var oldDoc = JsonDocument.Parse(previous.PayloadJson);
            Diff(deviceId, oldDoc.RootElement, next, "$", at, changes, 0);
            if (changes.Count > 500) changes = changes.Take(500).ToList();
            db.InventoryChanges.AddRange(changes);
        }
        db.DeviceSnapshots.Add(new DeviceSnapshot { DeviceId = deviceId, CapturedAt = at, Hash = hash, PayloadJson = nextJson });
        await db.SaveChangesAsync(ct);
        return changes;
    }

    static string HashStable(JsonElement value)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = false })) WriteCanonical(writer, value, true);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(ms.ToArray()));
    }

    static void WriteCanonical(Utf8JsonWriter writer, JsonElement value, bool root = false)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var p in value.EnumerateObject().Where(p => !(root && p.NameEquals("collectedAt"))).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
                {
                    writer.WritePropertyName(p.Name); WriteCanonical(writer, p.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray(); foreach (var x in value.EnumerateArray()) WriteCanonical(writer, x); writer.WriteEndArray();
                break;
            case JsonValueKind.String: writer.WriteStringValue(value.GetString()); break;
            case JsonValueKind.Number: writer.WriteRawValue(value.GetRawText(), skipInputValidation: true); break;
            case JsonValueKind.True: writer.WriteBooleanValue(true); break;
            case JsonValueKind.False: writer.WriteBooleanValue(false); break;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined: writer.WriteNullValue(); break;
        }
    }

    static void Diff(Guid deviceId, JsonElement oldValue, JsonElement newValue, string path, DateTimeOffset at, List<InventoryChange> outList, int depth)
    {
        if (depth > 8 || outList.Count > 600) return;
        if (oldValue.ValueKind != newValue.ValueKind)
        {
            Add(deviceId,path,oldValue,newValue,at,outList); return;
        }
        switch (oldValue.ValueKind)
        {
            case JsonValueKind.Object:
                var oldProps = oldValue.EnumerateObject().ToDictionary(x => x.Name, x => x.Value, StringComparer.OrdinalIgnoreCase);
                var newProps = newValue.EnumerateObject().ToDictionary(x => x.Name, x => x.Value, StringComparer.OrdinalIgnoreCase);
                foreach (var key in oldProps.Keys.Union(newProps.Keys, StringComparer.OrdinalIgnoreCase))
                {
                    if (path == "$" && key.Equals("collectedAt", StringComparison.OrdinalIgnoreCase)) continue;
                    var hasOld = oldProps.TryGetValue(key,out var o); var hasNew = newProps.TryGetValue(key,out var n);
                    if (!hasOld || !hasNew) { Add(deviceId,$"{path}.{key}",hasOld?o:default,hasNew?n:default,at,outList); continue; }
                    Diff(deviceId,o,n,$"{path}.{key}",at,outList,depth+1);
                }
                break;
            case JsonValueKind.Array:
                if (oldValue.GetRawText() != newValue.GetRawText()) Add(deviceId,path,oldValue,newValue,at,outList);
                break;
            default:
                if (oldValue.GetRawText() != newValue.GetRawText()) Add(deviceId,path,oldValue,newValue,at,outList);
                break;
        }
    }

    static void Add(Guid deviceId,string path,JsonElement oldValue,JsonElement newValue,DateTimeOffset at,List<InventoryChange> list)
    {
        var category = path.Contains("software",StringComparison.OrdinalIgnoreCase) ? "Software" :
            path.Contains("defender",StringComparison.OrdinalIgnoreCase) || path.Contains("firewall",StringComparison.OrdinalIgnoreCase) ? "Security" :
            path.Contains("network",StringComparison.OrdinalIgnoreCase) ? "Network" :
            path.Contains("memory",StringComparison.OrdinalIgnoreCase) || path.Contains("disk",StringComparison.OrdinalIgnoreCase) || path.Contains("cpu",StringComparison.OrdinalIgnoreCase) || path.Contains("bios",StringComparison.OrdinalIgnoreCase) || path.Contains("baseboard",StringComparison.OrdinalIgnoreCase) ? "Hardware" : "Inventory";
        var newFalse = newValue.ValueKind == JsonValueKind.False;
        var severity = category == "Security" && newFalse ? AlertSeverity.Critical : category is "Hardware" or "Security" ? AlertSeverity.Warning : AlertSeverity.Info;
        list.Add(new InventoryChange
        {
            DeviceId=deviceId, DetectedAt=at, Category=category, Path=path, Severity=severity,
            OldValueJson=oldValue.ValueKind==JsonValueKind.Undefined?null:Trim(oldValue.GetRawText()),
            NewValueJson=newValue.ValueKind==JsonValueKind.Undefined?null:Trim(newValue.GetRawText())
        });
    }
    static string Trim(string s) => s.Length <= 4096 ? s : s[..4096] + "…";
}
