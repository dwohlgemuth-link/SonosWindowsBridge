# Security Policy

## Supported versions

Fixes are provided for the latest release only.

## Report a vulnerability

Please do not publish details in an issue or discussion. Use **Report a vulnerability** on the repository's
[Security tab](https://github.com/dwohlgemuth-link/SonosWindowsBridge/security) (GitHub private vulnerability
reporting). If that button is not shown, open an issue that only asks for a private contact, without any details.

In the private report, include the app version, the steps to reproduce and the impact you see. Remove IP addresses
and room names you do not want to share from logs.

This is a spare-time project, so there is no guaranteed response time.

## Network architecture

The app works on the local network and has no cloud service.

| Connection | Direction | Purpose |
| --- | --- | --- |
| TCP 51400 (configurable) | speaker and local devices to PC | HTTP server for the audio stream and the app icon, open while streaming |
| TCP, port assigned by Windows | speaker to PC | Sonos event notifications (GENA) |
| TCP 1400 | PC to speaker | Sonos control (UPnP/SOAP) |
| SSDP (UDP multicast) | PC to local network | Speaker discovery |
| HTTPS | PC to GitHub | Update check (can be switched off) and downloads you start |

- The audio stream is served only to the speakers taking part in the session. The app icon is also served to
  other devices in private address ranges.
- The firewall rule created by the app or installer admits the local subnet only.
- Event notifications are accepted only from the subscribed speaker.
- Local traffic is plain HTTP, **without encryption or authentication**. Anyone able to read or manipulate your
  network traffic can listen to or interfere with the stream. Use the app on networks you trust.

Data handling is described in [PRIVACY.md](PRIVACY.md).
