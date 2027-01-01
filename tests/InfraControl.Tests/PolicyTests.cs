using System.Net;
using System.Text.Json;
using CompanyMonitor.InfraControl.Agent.Services;
using CompanyMonitor.InfraControl.Api.Models;
using CompanyMonitor.InfraControl.Api.Services;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace InfraControl.Tests;
public class PolicyTests
{
    static JsonElement Json(string value) => JsonSerializer.Deserialize<JsonElement>(value);

    [Theory]
    [InlineData("{\"pid\":42}", true)]
    [InlineData("{\"pid\":\"42\"}", true)]
    [InlineData("{\"pid\":0}", false)]
    [InlineData("{\"pid\":-42}", false)]
    [InlineData("{\"pid\":2.5}", false)]
    [InlineData("{\"pid\":true}", false)]
    [InlineData("{\"pid\":2147483648}", false)]
    [InlineData("{}", false)]
    public void AgentAndServerAgreeOnPidContract(string payload,bool valid)
    {
        var arguments=Json(payload);
        Assert.Equal(valid, CommandArguments.TryReadPositivePid(arguments,out _));
        Assert.Equal(valid, CommandCatalog.ValidateArguments("ProcessKill",arguments) is null);
    }

    [Theory]
    [InlineData("[{\"type\":\"PowerShell\",\"args\":{\"script\":\"test-only\"}}]",true)]
    [InlineData("[{\"type\":\"Cmd\",\"args\":{\"command\":\"test-only\"}}]",true)]
    [InlineData("[{\"type\":\"SshCommand\"}]",true)]
    [InlineData("[{\"type\":\"InstallPackage\"}]",true)]
    [InlineData("[{\"type\":\"Ping\"}]",false)]
    [InlineData("[{\"type\":\"unrecognized\"}]",true)]
    [InlineData("[{\"type\":5}]",true)]
    [InlineData("{}",true)]
    [InlineData("[]",true)]
    [InlineData("broken",true)]
    public void AuthorizationFailsClosed(string actions,bool privileged)
        => Assert.Equal(privileged, AutomationValidator.RequiresAdministrator(new AutomationRule{ActionsJson=actions}));

    [Fact]
    public void RelayTargetAlwaysMatchesSelectedRegistryDevice()
    {
        var device=new Device {IpAddress="192.0.2.10",MacAddress="02:00:00:00:00:01",BroadcastAddress="192.0.2.255",Kind=DeviceKind.Printer};
        var args=new Dictionary<string,object?>{{"ip","198.51.100.40"},{"mac","spoof"},{"broadcast","198.51.100.255"},{"kind","spoof"}};
        CommandCatalog.EnrichRelayArguments(device,args);
        Assert.Equal(device.IpAddress,args["ip"]); Assert.Equal(device.MacAddress,args["mac"]);
        Assert.Equal(device.BroadcastAddress,args["broadcast"]); Assert.Equal("Printer",args["kind"]);
    }

    [Fact]
    public void MalformedAutomationFieldReturnsValidationMessageNotException()
    {
        var rule=new AutomationRule{Name="x",TriggerKind=AutomationTriggerKind.MetricThreshold,TriggerJson="{\"metricKey\":123,\"threshold\":1}",ActionsJson="[{\"type\":\"Ping\"}]"};
        Assert.NotNull(AutomationValidator.Validate(rule));
    }

    [Fact]
    public void UntrustedPeerCannotSpoofAddress()
    {
        var ctx=new DefaultHttpContext();ctx.Connection.RemoteIpAddress=IPAddress.Parse("192.0.2.2");ctx.Request.Headers["X-Real-IP"]="198.51.100.5";
        Assert.Equal("192.0.2.2",ClientAddressResolver.Resolve(ctx,true,new[]{"192.0.2.1/32"}));
    }

    [Fact]
    public void TrustedProxyMayReportClientAddress()
    {
        var ctx=new DefaultHttpContext();ctx.Connection.RemoteIpAddress=IPAddress.Parse("192.0.2.1");ctx.Request.Headers["X-Real-IP"]="198.51.100.5";
        Assert.Equal("198.51.100.5",ClientAddressResolver.Resolve(ctx,true,new[]{"192.0.2.1/32"}));
    }

    [Fact]
    public void PasswordHashUsesRandomSaltAndVerifies()
    {
        var password="synthetic test passphrase";var first=PasswordHasher.Hash(password);var second=PasswordHasher.Hash(password);
        Assert.NotEqual(first,second);Assert.True(PasswordHasher.Verify(password,first));Assert.False(PasswordHasher.Verify("not it",first));
    }

    [Theory]
    [InlineData("InstallPackage")]
    [InlineData("UpdateAgent")]
    [InlineData("UpdateRelay")]
    public void GenericCommandsCannotQueuePackages(string action)
        => Assert.NotNull(CommandCatalog.ValidateArguments(action,Json("{}")));
}
