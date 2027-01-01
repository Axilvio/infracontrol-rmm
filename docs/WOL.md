[Русская версия](WOL.ru.md)

# Wake-on-LAN

WOL is performed by the **Relay inside the relevant Layer-2 subnet**.

On each explicitly authorized PC:
1. BIOS/UEFI: enable Wake on LAN / Power On By PCI-E / PME.
2. Windows NIC: `Allow this device to wake the computer` and `Only allow a magic packet`.
3. Store the MAC and subnet broadcast in InfraControl (`192.0.2.255` or `198.51.100.255` are documentation examples, not live targets).
4. Assign the site's Relay to the device.

The central API `WakeOnLan` command is automatically supplemented with the device IP/MAC/broadcast and queued for Relay. Relay sends a local UDP magic packet.
