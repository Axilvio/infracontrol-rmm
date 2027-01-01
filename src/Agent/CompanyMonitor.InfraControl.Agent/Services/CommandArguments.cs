using System.Text.Json;
namespace CompanyMonitor.InfraControl.Agent.Services;
internal static class CommandArguments
{
    internal static bool TryReadPositivePid(JsonElement arguments,out int pid)
    {
        pid=0;
        if(arguments.ValueKind!=JsonValueKind.Object||!arguments.TryGetProperty("pid",out var value))return false;
        return (value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt32(out pid),
            JsonValueKind.String => int.TryParse(value.GetString(),out pid),
            _ => false
        }) && pid>0;
    }

}
