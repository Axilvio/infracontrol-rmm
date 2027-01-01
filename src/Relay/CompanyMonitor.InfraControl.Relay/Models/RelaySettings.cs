namespace CompanyMonitor.InfraControl.Relay.Models;

public sealed class RelaySettings
{
    public string ServerUrl { get; set; } = "https://monitor.example.com";
    public string EnrollmentToken { get; set; } = "CHANGE-ME";
    public string SiteCode { get; set; } = "main";
    public string Name { get; set; } = Environment.MachineName;
    public List<string> Subnets { get; set; } = [];
    public string SnmpCommunity { get; set; } = "";
    public string SnmpCommunityFile { get; set; } = "relay-snmp-community.dat";
    public int DiscoveryMinutes { get; set; } = 10;
    public int MaxDiscoveryHosts { get; set; } = 4096;
    public int DiscoveryConcurrency { get; set; } = 64;
    public int SnmpPollSeconds { get; set; } = 60;
    public int PollConcurrency { get; set; } = 4;
    public int PresencePollSeconds { get; set; } = 30;
    public int PresenceConcurrency { get; set; } = 32;
    public int CommandTimeoutSeconds { get; set; } = 120;
    public bool AllowInsecureHttp { get; set; } = false;
    public string StateFile { get; set; } = "relay-state.json";
    public string BootstrapTokenFile { get; set; } = "relay-bootstrap.dat";
    public string KnownHostsFile { get; set; } = "relay-known-hosts";
    // ip -> "username|/path/to/private_key"
    public Dictionary<string, string> SshKeys { get; set; } = new();
}

public sealed record RelayState(Guid RelayId, string RelaySecret, string? Name=null, string? SiteCode=null);
