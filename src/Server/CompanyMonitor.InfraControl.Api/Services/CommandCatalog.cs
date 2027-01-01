using System.Text.Json;
using CompanyMonitor.InfraControl.Api.Models;

namespace CompanyMonitor.InfraControl.Api.Services;

public static class CommandCatalog
{
    static readonly HashSet<string> AgentCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "PowerShell", "Cmd", "Restart", "Shutdown", "Lock", "GpUpdate", "FlushDns",
        "DefenderScan", "WindowsUpdateScan", "ServiceList", "ServiceStart", "ServiceStop", "ProcessList", "ProcessKill",
        "ForceInventory", "ConfigureWakeOnLan", "InstallPackage", "UpdateAgent"
    };

    static readonly HashSet<string> RelayCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "WakeOnLan", "Ping", "SnmpRefresh", "NetworkDiscover", "SshCommand", "UpdateRelay"
    };

    public static bool TryGetTarget(string? type, out CommandTarget target)
    {
        target = CommandTarget.Agent;
        if (string.IsNullOrWhiteSpace(type)) return false;
        if (AgentCommands.Contains(type)) return true;
        if (RelayCommands.Contains(type)) { target = CommandTarget.Relay; return true; }
        return false;
    }

    public static bool IsAgentCommand(string? type) => !string.IsNullOrWhiteSpace(type) && AgentCommands.Contains(type);
    public static bool IsRelayCommand(string? type) => !string.IsNullOrWhiteSpace(type) && RelayCommands.Contains(type);

    // Package deployment has additional integrity checks and command/package binding.
    // It must only be created by /api/software/deploy, never by generic command or automation APIs.
    public static bool CanQueueDirectly(string? type) => type?.ToLowerInvariant() is not ("installpackage" or "updateagent" or "updaterelay");

    public static string? ValidateArguments(string? type, JsonElement arguments)
    {
        if (string.IsNullOrWhiteSpace(type)) return "Command type is required";
        if (!CanQueueDirectly(type)) return "Package/update commands must be created through their dedicated deployment API";
        if (arguments.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined or JsonValueKind.Null)) return "Command arguments must be a JSON object";

        string? Text(string key)
        {
            if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String) return null;
            return value.GetString()?.Trim();
        }

        return type.ToLowerInvariant() switch
        {
            "powershell" when string.IsNullOrWhiteSpace(Text("script")) => "PowerShell requires script",
            "powershell" when Text("script")!.Length > 60000 => "PowerShell script is too large",
            "cmd" when string.IsNullOrWhiteSpace(Text("command")) => "Cmd requires command",
            "cmd" when Text("command")!.Length > 60000 => "Cmd command is too large",
            "sshcommand" when string.IsNullOrWhiteSpace(Text("command")) => "SshCommand requires command",
            "sshcommand" when Text("command")!.Length > 60000 => "SSH command is too large",
            "servicestart" or "servicestop" when string.IsNullOrWhiteSpace(Text("name")) => "Service command requires name",
            "servicestart" or "servicestop" when Text("name")!.Length > 256 => "Service name is too long",
            "processkill" when !TryPositivePid(arguments) => "ProcessKill requires a positive pid",
            _ => null
        };
    }

    static bool TryPositivePid(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty("pid", out var value)) return false;
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt32(out var numberPid) && numberPid > 0,
            JsonValueKind.String => int.TryParse(value.GetString(), out var textPid) && textPid > 0,
            _ => false
        };
    }

    // Arbitrary code execution and package deployment are administrator-only.
    // IT Engineer keeps operational RMM actions (restart, services, WOL, scans, etc.)
    // without implicitly receiving an unrestricted SYSTEM/root shell.
    public static bool RequiresAdministrator(string? type) => type?.ToLowerInvariant() switch
    {
        "powershell" or "cmd" or "sshcommand" or "installpackage" or "updateagent" or "updaterelay" => true,
        _ => false
    };

    // Only commands whose effects are safe to repeat may be automatically requeued after a lost result.
    public static bool IsRetrySafe(string? type) => type?.ToLowerInvariant() switch
    {
        "lock" or "gpupdate" or "flushdns" or "defenderscan" or "windowsupdatescan" or
        "servicelist" or "servicestart" or "servicestop" or "processlist" or "forceinventory" or "configurewakeonlan" or
        "wakeonlan" or "ping" or "snmprefresh" or "networkdiscover" => true,
        _ => false
    };

    public static TimeSpan RecoveryTimeout(string? type) => type?.ToLowerInvariant() switch
    {
        // InstallPackage may legitimately run for up to two hours while its lease heartbeat is healthy.
        // Managed self-update becomes temporarily heartbeat-less while the service is being replaced,
        // so recovery must outlive the two-hour local apply-status window plus reconnection margin.
        "installpackage" => TimeSpan.FromMinutes(135),
        "updateagent" or "updaterelay" => TimeSpan.FromHours(3),
        "powershell" or "cmd" => TimeSpan.FromMinutes(7),
        "sshcommand" => TimeSpan.FromMinutes(5),
        "processkill" => TimeSpan.FromMinutes(5),
        _ => TimeSpan.FromMinutes(3)
    };

    public static Dictionary<string, object?> ParseArguments(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object) return new();
        return JsonSerializer.Deserialize<Dictionary<string, object?>>(arguments.GetRawText()) ?? new();
    }

    public static void EnrichRelayArguments(Device device, IDictionary<string, object?> args)
    {
        args["ip"] = device.IpAddress;
        args["mac"] = device.MacAddress;
        args["broadcast"] = device.BroadcastAddress;
        args["kind"] = device.Kind.ToString();
    }
}
