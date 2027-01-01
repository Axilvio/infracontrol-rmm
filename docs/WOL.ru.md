[English version](WOL.md)

# Wake-on-LAN

WOL выполняется **Relay внутри соответствующей L2-подсети**.

Для каждого ПК:
1. BIOS/UEFI: включить Wake on LAN / Power On By PCI-E / PME.
2. Windows NIC: `Allow this device to wake the computer` и `Only allow a magic packet`.
3. В InfraControl сохранить MAC и broadcast подсети (`192.0.2.255` или `198.51.100.255`).
4. Назначить устройству Relay той площадки.

Команда `WakeOnLan` центрального API автоматически дополняется IP/MAC/broadcast устройства и попадает в очередь Relay. Relay отправляет UDP magic packet локально.
