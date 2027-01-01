[Русская версия](CONTRIBUTING.ru.md)

# Contributing to InfraControl

Thank you for helping improve a self-hosted infrastructure management tool. Contributions should solve clear, reproducible problems without adding unnecessary operational complexity. The project is licensed under Apache-2.0; contributions must be compatible with that license.

1. Review the issue/roadmap and discuss large architectural or security changes before starting.
2. Use a clean checkout and disposable development database. Never test against unauthorized hosts/networks. Do not execute real remote actions in automated tests.
3. Keep changes scoped, document the intended behavior, add regression tests, preserve migrations and backwards compatibility where practical.
4. Run `bash scripts/verify-release.sh`; include actual output and note skipped checks. For API behavior run the synthetic smoke. For UI include a screenshot or real reproducible workflow, with no confidential data.
5. Never include API keys, passwords, private IP allocations, production database exports, vendor binaries or account information in Git or issue attachments.
6. Describe risk, test coverage and any migration/rollback. Security reports should follow [SECURITY.md](SECURITY.md), not public bug issues.

## Good first contributions
Documentation proofreading and translation; UI accessibility and keyboard navigation; expanded validation tests; authorized-lab smoke test automation; package-lock/dependency maintenance; improve error states and diagnostics. Keep non-verified features clearly marked rather than promoting them as done.

Preserve copyright and third-party notices. Submit only material you are entitled to license under Apache-2.0.
