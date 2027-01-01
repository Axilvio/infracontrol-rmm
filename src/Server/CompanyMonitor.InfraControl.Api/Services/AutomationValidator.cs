using System.Text.Json;
using CompanyMonitor.InfraControl.Api.Models;

namespace CompanyMonitor.InfraControl.Api.Services;

public static class AutomationValidator
{
    static readonly HashSet<string> Operators = [">", ">=", "<", "<=", "==", "!="];

    public static string? Validate(AutomationRule rule)
    {
        if (!Enum.IsDefined(rule.TriggerKind)) return "Unsupported automation trigger";
        if (string.IsNullOrWhiteSpace(rule.Name)) return "Automation name is required";
        if (rule.Name.Trim().Length > 200) return "Automation name is too long";
        if ((rule.TriggerJson?.Length ?? 0) > 65535) return "TriggerJson is too large";
        if ((rule.ActionsJson?.Length ?? 0) > 262144) return "ActionsJson is too large";

        try
        {
            using var triggerDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(rule.TriggerJson) ? "{}" : rule.TriggerJson);
            if (triggerDoc.RootElement.ValueKind != JsonValueKind.Object) return "TriggerJson must be a JSON object";
            var trigger = triggerDoc.RootElement;

            var filterError = ValidateDeviceFilter(trigger);
            if (filterError is not null) return filterError;

            switch (rule.TriggerKind)
            {
                case AutomationTriggerKind.MetricThreshold:
                    if (!trigger.TryGetProperty("metricKey", out var metricKey) || string.IsNullOrWhiteSpace(metricKey.GetString()))
                        return "MetricThreshold requires metricKey";
                    if (!trigger.TryGetProperty("threshold", out var threshold) || !threshold.TryGetDouble(out _))
                        return "MetricThreshold requires numeric threshold";
                    if (trigger.TryGetProperty("operator", out var op) && (!Operators.Contains(op.GetString() ?? "")))
                        return "MetricThreshold operator must be one of >, >=, <, <=, ==, !=";
                    break;

                case AutomationTriggerKind.Schedule:
                    if (!trigger.TryGetProperty("hour", out var hour) || !hour.TryGetInt32(out var hv) || hv is < 0 or > 23)
                        return "Schedule requires hour between 0 and 23";
                    if (!trigger.TryGetProperty("minute", out var minute) || !minute.TryGetInt32(out var mv) || mv is < 0 or > 59)
                        return "Schedule requires minute between 0 and 59";
                    if (trigger.TryGetProperty("days", out var days))
                    {
                        if (days.ValueKind != JsonValueKind.Array) return "Schedule days must be an array";
                        foreach (var day in days.EnumerateArray())
                            if (!day.TryGetInt32(out var dv) || dv is < 0 or > 6) return "Schedule days must contain integers 0..6";
                    }
                    if (trigger.TryGetProperty("timeZone", out var zone) && !string.IsNullOrWhiteSpace(zone.GetString()))
                    {
                        try { _ = TimeZoneInfo.FindSystemTimeZoneById(zone.GetString()!); }
                        catch { return $"Unknown timeZone: {zone.GetString()}"; }
                    }
                    break;

                case AutomationTriggerKind.AlertOpened:
                    if (trigger.TryGetProperty("severity", out var severity) && !Enum.TryParse<AlertSeverity>(severity.GetString(), true, out _))
                        return "Unknown alert severity";
                    if (trigger.TryGetProperty("alertRuleId", out var alertRuleId) && !Guid.TryParse(alertRuleId.GetString(), out _))
                        return "alertRuleId must be a GUID";
                    break;
            }

            using var actionsDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(rule.ActionsJson) ? "[]" : rule.ActionsJson);
            if (actionsDoc.RootElement.ValueKind != JsonValueKind.Array) return "ActionsJson must be a JSON array";
            var actions = actionsDoc.RootElement.EnumerateArray().ToList();
            if (actions.Count == 0) return "Automation must contain at least one action";
            if (actions.Count > 50) return "Automation cannot contain more than 50 actions";
            foreach (var action in actions)
            {
                if (action.ValueKind != JsonValueKind.Object) return "Each automation action must be an object";
                if (!action.TryGetProperty("type", out var typeNode) || string.IsNullOrWhiteSpace(typeNode.GetString())) return "Each automation action requires type";
                var actionType = typeNode.GetString();
                if (!CommandCatalog.TryGetTarget(actionType, out _)) return $"Unsupported automation action: {actionType}";
                JsonElement actionArgs = default;
                if (action.TryGetProperty("args", out var args))
                {
                    if (args.ValueKind != JsonValueKind.Object) return "Automation action args must be an object";
                    if (args.GetRawText().Length > 65535) return "Automation action args are too large";
                    actionArgs = args;
                }
                var commandError = CommandCatalog.ValidateArguments(actionType, actionArgs);
                if (commandError is not null) return commandError;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return "Invalid automation JSON or field type";
        }

        return null;
    }

    public static bool RequiresAdministrator(AutomationRule rule)
    {
        try
        {
            using var actionsDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(rule.ActionsJson) ? "[]" : rule.ActionsJson);
            if (actionsDoc.RootElement.ValueKind != JsonValueKind.Array) return true;
            var actions = actionsDoc.RootElement.EnumerateArray().ToArray();
            if (actions.Length == 0) return true;
            foreach (var action in actions)
            {
                if (action.ValueKind != JsonValueKind.Object || !action.TryGetProperty("type", out var type) ||
                    type.ValueKind != JsonValueKind.String || !CommandCatalog.TryGetTarget(type.GetString(), out _))
                    return true;
                if (CommandCatalog.RequiresAdministrator(type.GetString())) return true;
            }
            return false;
        }
        catch { return true; }
    }

    static string? ValidateDeviceFilter(JsonElement trigger)
    {
        if (trigger.TryGetProperty("deviceKind", out var kind) && !string.IsNullOrWhiteSpace(kind.GetString()) && !Enum.TryParse<DeviceKind>(kind.GetString(), true, out _))
            return "Unknown deviceKind";
        if (trigger.TryGetProperty("deviceId", out var id) && !string.IsNullOrWhiteSpace(id.GetString()) && !Guid.TryParse(id.GetString(), out _))
            return "deviceId must be a GUID";
        if (trigger.TryGetProperty("siteId", out var site) && !string.IsNullOrWhiteSpace(site.GetString()) && !Guid.TryParse(site.GetString(), out _))
            return "siteId must be a GUID";
        return null;
    }
}
