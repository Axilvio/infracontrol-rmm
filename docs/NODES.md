[Русская версия](NODES.ru.md)

# Install agents and relays

These programs are designed for explicitly authorized devices and networks. Installer/admin commands below belong in an isolated lab first. Neither real service installation nor remote commands have been exercised in this cloud test.

## Windows Agent
Prerequisites: Windows x64, supported Windows OS, administrative installation rights, trusted TLS certificate, accessible InfraControl HTTPS URL and a valid site code. The built-in service can execute powerful device operations; do not install on a third-party system or give management API access to untrusted users.

In PowerShell from the checkout:
```powershell
.\scripts\build-windows.ps1
# Obtain the actual key from your protected local vault; do not paste it in chat/logs.
.\scripts\install-agent.ps1 -ServerUrl "https://monitor.example.org" -EnrollmentToken $agentToken -SiteCode "main"
Get-Service CompanyMonitorInfraAgent
```
Replace the example URL, and set `$agentToken` securely in the local shell. Verify service status, one enrolled device, last-seen and inventory in the dashboard. Enrollment creates a unique per-device credential. Windows identity/bootstrap files are DPAPI protected; never copy them to another machine. Credential rotation and re-enrollment require the previous identity proof when an existing managed node matches.

## Office Relay
Use a system physically/logically located on the authorized site. No default discovery scope is shipped. Select exact IPv4 /16–/30 CIDRs (prefer narrower ranges), and bound host count/concurrency. A read-only SNMP v2c community is required by the current relay implementation; it is cleartext at protocol level. Segment the network, restrict SNMP on managed equipment and plan SNMPv3 support. The relay uses configured SSH keys for Linux monitoring; use dedicated least-privilege accounts and verify key/host identity. The Windows/Linux installer protects local bootstrap and SNMP credential storage.

Windows, after building with the previous script:
```powershell
.\scripts\install-relay-windows.ps1 -ServerUrl "https://monitor.example.org" -EnrollmentToken $relayToken -SnmpCommunity $community -SiteCode "main" -Subnets @("192.0.2.0/28")
Get-Service CompanyMonitorInfraRelay
```
`192.0.2.0/28` is a documentation-only network, not a discovery target. Replace with your explicitly authorized laboratory subnet. Windows PowerShell variables contain real local vault values, not committed examples.

Linux x64:
```bash
bash scripts/build-relay-linux.sh
# Set SERVER_URL, SITE_CODE, ENROLLMENT_TOKEN, SNMP_COMMUNITY and SUBNETS via your protected local environment.
# SUBNETS uses comma-separated authorized IPv4 CIDRs.
sudo --preserve-env=SERVER_URL,SITE_CODE,ENROLLMENT_TOKEN,SNMP_COMMUNITY,SUBNETS bash scripts/install-relay-linux.sh
systemctl status company-monitor-relay
```
Secret environment access may be restricted by your host policy; do not relax sudo protections merely for this installer. Existing deployment config is preserved on upgrade unless deliberately overridden. Review the systemd unit and choose a tightly controlled dedicated host. Current installer uses root for service operations; this is a known trust boundary. Avoid placing private keys in the repository.

## Verification and maintenance
Check the node's site, name, platform and last contact. Start with inventory and metric visibility only, then authorize specific actions. Enable WOL only with the correct MAC and network broadcast. Check package hashes before upload and verify actual node version after an update. Avoid enabling automation rules until their target/filter/actions have been reviewed. See [operations](OPERATIONS.md) and [security](../SECURITY.md).
