![Sonos Windows Bridge](docs/images/banner.png)

# Sonos Windows Bridge

[![Latest release](https://img.shields.io/github/v/release/dwohlgemuth-link/SonosWindowsBridge?label=release)](https://github.com/dwohlgemuth-link/SonosWindowsBridge/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/dwohlgemuth-link/SonosWindowsBridge/total?label=downloads)](https://github.com/dwohlgemuth-link/SonosWindowsBridge/releases)
![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078d4)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)
![.NET](https://img.shields.io/badge/.NET-10-512bd4)
![Local only](https://img.shields.io/badge/cloud-none-lightgrey)

**[⬇ Download the latest release](https://github.com/dwohlgemuth-link/SonosWindowsBridge/releases/latest)** (installer or portable ZIP)

Stream your Windows PC audio to Sonos speakers over your local network, as lossless WAV or AAC, with
per-app capture and full Sonos room control. No cloud, no account, no telemetry.
An optional update check reads release information from `api.github.com` (see [Updates](#updates)).

**[Deutsche Version](README.de.md)**

## Preview

Illustrations with sample data, drawn to match the app's dark theme; not screenshots. The audio and settings
tabs are shown at full height; in the app they scroll.

### Rooms and groups

![Rooms and groups: room selection, group volume with percentage, playback and grouping](docs/images/preview-rooms.png)

### Audio and sound, settings and diagnostics

| Audio and sound | Settings and diagnostics |
| :---: | :---: |
| <img src="docs/images/preview-audio.png" alt="Audio and sound: capture source, level meter, output gain, equalizer, Sonos sound switches, format and buffer"> | <img src="docs/images/preview-settings.png" alt="Settings and diagnostics: general options, updates, network and firewall, diagnostics, about and privacy"> |

### Tray flyout

<img src="docs/images/preview-tray.png" width="380" alt="Tray flyout: room selection, start and stop, group volume, source, level meter and format status">

## Features

### Audio and mastering

| Feature | Details |
| --- | --- |
| Lossless WAV | 24 bit (default) or 16 bit at 44.1 or 48 kHz; bit-perfect when no processing is active, see [Sound quality](#sound-quality) |
| AAC | AAC-LC up to 320 kbps for lower bandwidth |
| Capture: system sound | Everything the PC plays, without the app itself |
| Capture: one app | A single running program (process loopback) |
| Capture: playback device | Everything on one chosen output, including virtual devices |
| Gain presets | Separate output gain per source type: +8 dB for system sound and apps, +19 dB for a device (0 to +24 dB) |
| Limiter | Look-ahead limiter catches anything above full scale |
| Tone | 3-band equalizer, balance and preamp |
| Surround sources | 5.1/7.1 downmix to stereo with adjustable center and surround level |
| Level meter | Stereo meter with peak hold, also before streaming |
| Clean transitions | Short fades instead of clicks when a processed source pauses (noise gate at -75 dBFS) |
| Buffer and routing | Adjustable buffer with fill display; optionally mute the PC speakers while streaming |

### Sonos control

| Feature | Details |
| --- | --- |
| Discovery | Finds speakers automatically (SSDP) |
| Multiroom | Join and split groups |
| Volume | Frameless group volume with mute and percentage right on the page; each room of a group on its own |
| Home theater | Loudness, night mode and speech enhancement |
| Transport | Play, pause and stop per group |
| Start volume | Optional boost (up to +15 steps) while streaming, taken back on stop |
| Clean stop | Returns to the TV input if it was active before, otherwise clears the source; a source you picked meanwhile is left alone |
| Reconnect | Restarts the stream if the speaker drops it |
| Dropout assistant | After three disturbances of a WAV stream within five minutes, offers WAV 16-bit (when on 24-bit) or AAC 320 kbps with one click |

### Windows and setup

| Feature | Details |
| --- | --- |
| Native design | WinUI 3 with Mica |
| Tray | System tray flyout; closing the window keeps the app running; optional start with Windows |
| Languages | English and German, picked automatically, switchable in the settings |
| First start | Three-step introduction |
| Firewall | One-click setup: this program, TCP 51400, local subnet only |
| Diagnostics | One log per session (the last ten are kept), copy to clipboard |
| Installer | English/German; updates close the running app; uninstalling removes program, firewall rule and autostart and asks about your data |
| Updates | Checks GitHub for new releases (can be switched off); installed copies can update with one click |
| Privacy | Runs locally: no cloud, no account, no telemetry |

## Installation

Download from the **Releases** page of this repository.

- **Installer** (`SonosWindowsBridge-v1.0.0-Setup.exe`): can add the firewall rule, a desktop shortcut and
  autostart. Uninstalling quits the app, removes program folder, firewall rule and autostart entry, and asks
  whether to delete your settings and logs too.
- **Portable** (`SonosWindowsBridge-v1.0.0-win-x64-portable.zip`): unzip the whole folder and run
  `SonosWindowsBridge.App.exe`.

Requirements: Windows 10 version 2004 (build 19041) or newer, 64-bit, and Sonos speakers on the same
network. .NET and the Windows App SDK are included.

The binaries are not code-signed, so Windows SmartScreen may warn on first start
("More info" > "Run anyway").

**WinGet (planned):** not available yet. Once the package is listed in
[microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs), this installs it:

```powershell
winget install --id DamonCWohlgemuthLink.SonosWindowsBridge -e
```

## Updates

If the check is enabled (default, switch under *Settings and diagnostics*), the app sends only read-only
requests to `api.github.com` at start and once a day to look up the latest release. No personal data is sent.
The settings page shows both versions, for example *Installed: 1.0.0 · GitHub: 1.0.0 (up to date)*.

- **Re-published builds:** files replaced under the same version number also count as an update. Installed copies
  compare the SHA-256 of the setup they were installed from with the one GitHub reports; portable copies compare
  the commit they were built from with the commit of the release tag.
- **Show release notes** (update banner and *About & privacy*) loads the full, untruncated notes from GitHub into a
  dialog.
- **Install now** downloads the new installer from GitHub, checks its size and the SHA-256 digest GitHub reports,
  and runs it (portable copies open the release page instead).
- **Skip this update** hides exactly this version and build; a later upload is offered again. Skipping is at your
  own risk, as you may miss important fixes. *Reset skipped updates* in the settings undoes it.

Details: [PRIVACY.md](PRIVACY.md).

## Quick start

1. Start the app and follow the three-step introduction (it offers to open the firewall).
2. Pick a room or group.
3. Under *Audio and sound*, choose the source; the level meter shows whether audio arrives.
4. Press **Start streaming**. Green is live, yellow is buffering, grey is ready.

Closing the window keeps the app in the tray; quit it from the tray menu. On stop, the speaker returns to the
TV input if that was active before, otherwise its source is cleared.

## Sound quality

With **WAV**, EQ off, output gain 0 dB, preamp 0 dB and centred balance the app does not change the signal.
The status line shows *Bit-perfect WAV* only when that has been measured; *WAV without DSP* means samples are
rounded to 16/24-bit; *WAV processed* means DSP, resampling or downmix are active.

The default gains (+8 dB for system sound and apps, +19 dB for a playback device) make quiet sources louder.
Anything above full scale is caught by the limiter, which reduces dynamics. Set the gain to 0 dB for an
unaltered signal. Windows mixes all programs to the output device's sample rate before the app sees them.

Also worth knowing:

- The status only rates the path from the Windows capture onwards. For music in native 44.1 kHz, set the output
  device to 44.1 kHz in the Windows sound settings, then restart streaming.
- Keep the volume in the source app and the Windows mixer at 100 % and audio enhancements off.
- Virtual mixers (for example Elgato Wave Link) apply their faders before the app captures the device.
- In Spotify, match streaming quality and loudness normalisation to the device you compare with.
- If the clocks of PC and speaker drift apart, the server occasionally drops or adds 10 ms.

## Levels and volume

- **Output gain** is a fixed value, stored separately for system sound/apps and playback devices.
- **Volume compensation at start** (0 to +15 steps) changes only the Sonos volume, not the signal. The same value
  is subtracted on stop. If the app is force-quit or the PC is switched off, the raise remains.

## What is shown

The app and the tray flyout show the *PC name*, the selected source and the format (WAV or AAC). The Sonos app
shows two lines for AAC (*source · AAC*, then *Windows Audio · PC name*) and one line for WAV
(*source · WAV · Windows Audio · PC name*). The Sonos entry is set when
streaming starts and is not updated during playback; Sonos also gets the app icon. Song titles and cover art
are not read at all.

## Firewall

The speaker fetches the stream from the PC, so Windows has to allow incoming connections on **TCP 51400** (the
port can be changed). **Allow in firewall** under *Settings and diagnostics* creates the rule (administrator
confirmation required); the installer can do it too. The rule covers all network types, because Windows often
classifies home networks as public, but admits only devices from the local subnet. On networks you do not own,
this means the port is reachable by devices on the same network while you stream.

## Troubleshooting

| Problem | What to check |
| --- | --- |
| Speaker never fetches the stream | Firewall rule for TCP 51400 (the installer and the app allow it for all network types, local subnet only), no VPN or guest Wi-Fi between PC and speaker |
| No speakers found | Same subnet, multicast not blocked by the router |
| Silence although streaming | Selected source; level meter; per-app output device in Windows |
| Sounds compressed | Lower the output gain; check the Sonos loudness and night mode switches |
| Weak surrounds | Sonos app: surround audio, music playback set to *Full* |
| Dropouts | Increase the buffer or switch to AAC |
| Volume stays raised | If the app was force-quit while the start volume boost was active, lower the volume once |

Logs: `%AppData%\SonosWindowsBridge\logs\` (last ten sessions). *Copy diagnostics* puts the current log on
the clipboard. It contains IP addresses and room names.

## Known limits

- Latency is fine for music, not for games or lip-synced video.
- A WAV stream ends after about 3 hours (24-bit: about 2) and has to be started again.
- The surround downmix drops the LFE channel.
- Night mode and speech enhancement exist on soundbars only.
- Developed and tried with a Sonos Beam (Gen 2) setup; reports for other models are welcome.

## Build from source

Needs the .NET 10 SDK. The installer additionally needs [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```powershell
dotnet build -c Release
./build-release.ps1
```

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by
[SignPath Foundation](https://signpath.org). Signing is not active yet: v1.0.0 is unsigned.

| Role | Member |
| --- | --- |
| Authors (committers) | Damon C. Wohlgemuth-Link ([@dwohlgemuth-link](https://github.com/dwohlgemuth-link)) |
| Reviewers | Damon C. Wohlgemuth-Link ([@dwohlgemuth-link](https://github.com/dwohlgemuth-link)) |
| Approvers | Damon C. Wohlgemuth-Link ([@dwohlgemuth-link](https://github.com/dwohlgemuth-link)) |

Privacy policy: [PRIVACY.md](PRIVACY.md).

## Privacy and license

© 2026 Damon C. Wohlgemuth-Link ([@dwohlgemuth-link](https://github.com/dwohlgemuth-link))

Your data stays local; the only internet access is the update check and downloads you start, see
[PRIVACY.md](PRIVACY.md). Released under the [MIT License](LICENSE);
third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Sonos is a registered trademark of Sonos, Inc. This project is independent open-source software and is not
affiliated with, endorsed by or sponsored by Sonos, Inc.
