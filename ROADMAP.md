[Русская версия](ROADMAP.ru.md)

# Roadmap

The roadmap reflects proposed engineering work, not completed functionality or a promised delivery date.

## Release gate (0.6.0)
- [x] Compile API, Agent and Relay on patched SDK; build Web with pinned dependencies.
- [x] Add real unit tests, safe synthetic API integration and improved first-run UI.
- [x] Remove deployment-specific examples; require explicit relay discovery configuration.
- [x] Author confirmed rights and selected Apache-2.0.
- [ ] Run proposed GitHub CI after authorized publication.
- [ ] Real Windows agent/relay installation, upgrade and rollback on isolated VMs.
- [ ] Production-like TLS/reverse proxy and backup/restore test; operator/security review.
- [ ] Real authorized lab equipment SNMP, LLDP, WOL and metrics acceptance.

## Next planned improvements
- Continued localization coverage and quality, keyboard/mobile accessibility, richer onboarding and diagnostic pages.
- Scoped role permissions and optional MFA/SSO, stronger session handling, publisher-signed packages.
- Better API schema/docs and compatibility matrix across OS/browser versions.
- SNMPv3 and explicit least-privilege relay modes; improved metrics collection and export.
- More end-to-end testing and documented backup/restore/import upgrades.
- Build a public contribution community around real, reproducible use cases rather than inflated usage numbers.
