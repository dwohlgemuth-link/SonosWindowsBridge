![Sonos Windows Bridge](docs/images/banner.png)

# Sonos Windows Bridge

[![Latest release](https://img.shields.io/github/v/release/dwohlgemuth-link/SonosWindowsBridge?label=release)](https://github.com/dwohlgemuth-link/SonosWindowsBridge/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/dwohlgemuth-link/SonosWindowsBridge/total?label=downloads)](https://github.com/dwohlgemuth-link/SonosWindowsBridge/releases)
![Plattform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078d4)
[![Lizenz: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)
![.NET](https://img.shields.io/badge/.NET-10-512bd4)
![Nur lokal](https://img.shields.io/badge/cloud-none-lightgrey)

**[⬇ Neueste Version herunterladen](https://github.com/dwohlgemuth-link/SonosWindowsBridge/releases/latest)** (Installer oder portable ZIP)

Streamt den Ton eines Windows-PCs im eigenen Netz auf Sonos-Lautsprecher, verlustfrei als WAV oder als AAC, mit
Aufnahme einzelner Apps und vollständiger Sonos-Raumsteuerung. Ohne Cloud, ohne Konto, ohne Telemetrie.
Eine abschaltbare Update-Prüfung liest die Release-Angaben von `api.github.com` (siehe [Updates](#updates)).

**[English version](README.md)**

## Vorschau

Illustrationen mit Beispieldaten im dunklen Design der App (englische Oberfläche), keine Screenshots. Die Reiter
für Audio und Einstellungen sind in voller Höhe dargestellt; in der App wird dort gescrollt.

### Räume und Gruppen

![Räume und Gruppen: Raumwahl, Gruppenlautstärke mit Prozentwert, Wiedergabe und Gruppierung](docs/images/preview-rooms.png)

### Audio und Klang, Einstellungen und Diagnose

| Audio und Klang | Einstellungen und Diagnose |
| :---: | :---: |
| <img src="docs/images/preview-audio.png" alt="Audio und Klang: Quelle, Pegelmesser, Output-Gain, Equalizer, Sonos-Klangschalter, Format und Puffer"> | <img src="docs/images/preview-settings.png" alt="Einstellungen und Diagnose: Allgemeines, Updates, Netzwerk und Firewall, Diagnose, Info und Datenschutz"> |

### Tray-Flyout

<img src="docs/images/preview-tray.png" width="380" alt="Tray-Flyout: Raumwahl, Start und Stopp, Gruppenlautstärke, Quelle, Pegelmesser und Formatstatus">

## Funktionen

### Audio und Mastering

| Funktion | Beschreibung |
| --- | --- |
| Verlustfreies WAV | 24 Bit (Standard) oder 16 Bit bei 44,1 oder 48 kHz; bit-perfekt, wenn keine Bearbeitung aktiv ist, siehe [Klangqualität](#klangqualität-und-bit-perfect) |
| AAC | AAC-LC bis 320 kbps bei geringerer Bandbreite |
| Quelle: Systemsound | Alles, was der PC abspielt, ohne die App selbst |
| Quelle: einzelne App | Nur ein laufendes Programm (Process-Loopback) |
| Quelle: Wiedergabegerät | Alles auf einem gewählten Ausgang, auch virtuelle Geräte |
| Gain-Presets | Eigener Output-Gain je Quellenart: +8 dB für Systemsound und App, +19 dB für ein Gerät (0 bis +24 dB) |
| Limiter | Look-Ahead-Limiter fängt alles über Vollaussteuerung ab |
| Klang | 3-Band-Equalizer, Balance und Preamp |
| Surround-Quellen | Downmix von 5.1/7.1 auf Stereo mit einstellbarem Center- und Surround-Pegel |
| Pegelmesser | Stereo-Anzeige mit Peak-Hold, auch vor dem Start |
| Saubere Übergänge | Kurze Fades statt Knackser, wenn eine bearbeitete Quelle pausiert (Noise-Gate bei -75 dBFS) |
| Puffer und Routing | Einstellbarer Puffer mit Füllstandsanzeige; PC-Lautsprecher auf Wunsch stumm |

### Sonos-Steuerung

| Funktion | Beschreibung |
| --- | --- |
| Erkennung | Findet Lautsprecher automatisch (SSDP) |
| Multiroom | Gruppen verbinden und trennen |
| Lautstärke | Rahmenlose Gruppenlautstärke mit Stummschalter und Prozentwert direkt auf der Seite; jeder Raum einer Gruppe einzeln |
| Heimkino | Loudness, Nachtmodus und Sprachverbesserung |
| Wiedergabe | Start, Pause und Stopp je Gruppe |
| Startlautstärke | Optionale Anhebung (bis +15 Stufen) während der Übertragung, beim Stoppen zurückgenommen |
| Sauberes Beenden | Zurück zum TV-Eingang, falls er vorher aktiv war, sonst wird die Quelle geleert; eine inzwischen selbst gewählte Quelle bleibt |
| Wiederverbindung | Startet den Stream neu, wenn der Lautsprecher ihn abbricht |
| Störungs-Assistent | Bietet nach drei Störungen eines WAV-Streams innerhalb von fünf Minuten WAV 16-Bit (bei 24 Bit) oder AAC 320 kbps per Klick an |

### Windows und Einrichtung

| Funktion | Beschreibung |
| --- | --- |
| Natives Design | WinUI 3 mit Mica |
| Infobereich | Tray-Flyout; Schließen lässt die App weiterlaufen; Autostart auf Wunsch |
| Sprachen | Deutsch und Englisch, automatisch gewählt, in den Einstellungen umstellbar |
| Erststart | Einführung in drei Schritten |
| Firewall | Ein-Klick-Einrichtung: nur dieses Programm, TCP 51400, nur lokales Subnetz |
| Diagnose | Ein Protokoll je Sitzung (die letzten zehn bleiben), Kopieren in die Zwischenablage |
| Installer | Deutsch/Englisch; Updates beenden die laufende App; Deinstallation entfernt Programm, Firewall-Regel und Autostart und fragt nach deinen Daten |
| Updates | Sucht auf GitHub nach neuen Releases (abschaltbar); installierte Versionen aktualisieren sich per Klick |
| Datenschutz | Alles lokal: keine Cloud, kein Konto, keine Telemetrie |

## Installation

Download von der **Releases**-Seite dieses Repositorys.

- **Installer** (`SonosWindowsBridge-v1.0.0-Setup.exe`): kann die Firewall-Regel, eine Desktop-Verknüpfung und den
  Autostart einrichten. Die Deinstallation beendet die App, entfernt Programmordner, Firewall-Regel und
  Autostart-Eintrag und fragt, ob auch Einstellungen und Protokolle gelöscht werden sollen.
- **Portabel** (`SonosWindowsBridge-v1.0.0-win-x64-portable.zip`): den ganzen Ordner entpacken und
  `SonosWindowsBridge.App.exe` starten.

Voraussetzungen: Windows 10 ab Version 2004 (Build 19041) oder Windows 11, 64 Bit, und Sonos-Lautsprecher im
selben Netzwerk. .NET und das Windows App SDK sind enthalten.

Die Dateien sind nicht signiert; Windows SmartScreen kann beim ersten Start warnen
(„Weitere Informationen“ > „Trotzdem ausführen“).

**WinGet (geplant):** noch nicht verfügbar. Sobald das Paket in
[microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) gelistet ist, installiert es dieser Befehl:

```powershell
winget install --id DamonCWohlgemuthLink.SonosWindowsBridge -e
```

## Updates

Ist die Prüfung eingeschaltet (Standard, Schalter unter *Einstellungen und Diagnose*), stellt die App beim Start
und einmal täglich ausschließlich lesende Anfragen an `api.github.com`, um das neueste Release abzufragen.
Persönliche Daten werden nicht übermittelt. Die Einstellungsseite zeigt beide Versionen, zum Beispiel
*Installiert: 1.0.0 · GitHub: 1.0.0 (aktuell)*.

- **Neu veröffentlichte Builds:** Unter derselben Versionsnummer ersetzte Dateien gelten ebenfalls als Update.
  Installierte Versionen vergleichen die SHA-256-Prüfsumme ihres Installers mit der von GitHub gemeldeten, die
  portable Version den Commit ihres Builds mit dem Commit des Release-Tags.
- **Release-Notes anzeigen** (Update-Banner und Info-Bereich der Einstellungen) lädt die vollständigen,
  ungekürzten Notizen von GitHub in einen Dialog.
- **Jetzt installieren** lädt den neuen Installer von GitHub, prüft Größe und die von GitHub gemeldete
  SHA-256-Prüfsumme und führt ihn aus (die portable Version öffnet stattdessen die Release-Seite).
- **Dieses Update überspringen** blendet genau diese Version samt Build aus; ein späterer Upload wird wieder
  angeboten. Das Überspringen erfolgt auf eigene Gefahr, wichtige Fehlerbehebungen fehlen dadurch möglicherweise.
  *Übersprungene Updates zurücksetzen* in den Einstellungen hebt es auf.

Details: [PRIVACY.md](PRIVACY.md).

## Kurzanleitung

1. App starten und der Einführung in drei Schritten folgen (sie bietet die Firewall-Freigabe an).
2. Raum oder Gruppe wählen.
3. Unter *Audio und Klang* die Quelle wählen; die Pegelanzeige zeigt, ob Ton ankommt.
4. **Übertragung starten**. Grün bedeutet live, Gelb puffert, Grau ist bereit.

Schließen blendet die App in den Infobereich aus; beendet wird sie über das Tray-Menü.

## Klangqualität und Bit-Perfect

Mit **WAV**, ausgeschaltetem Equalizer, Output-Gain 0 dB, Pre-Amp 0 dB und mittiger Balance verändert die App
das Signal nicht. Die Statuszeile zeigt, was gerade passiert:

- **Bit-Perfect WAV**: gemessen, jeder Abtastwert passt ohne Rundung ins Ausgabeformat.
- **WAV ohne DSP**: keine Bearbeitung, aber die Werte werden auf 16/24 Bit gerundet (mit Dither). Das ist bei
  Quellen normal, die in Fließkomma dekodieren oder deren Lautstärke Windows skaliert.
- **WAV mit Bearbeitung**: DSP, Resampling oder Downmix sind aktiv.

Die Anzeige bewertet nur den Weg ab dem Windows-Mitschnitt. Davor mischt Windows alle Programme auf die Rate
des Ausgabegeräts. Für Musik in nativen 44,1 kHz muss dieses Gerät in den Windows-Soundeinstellungen auf
44,1 kHz stehen; danach die Übertragung neu starten. Außerdem:

- Lautstärke in der Quell-App und im Windows-Mixer auf 100 %, Klangverbesserungen aus.
- Virtuelle Mixer (z. B. Elgato Wave Link) wenden ihre Fader an, bevor die App das Gerät mitschneidet.
- In Spotify die Streaming-Qualität und die Lautstärke-Normalisierung wie beim Vergleichsgerät einstellen.
- Weichen die Uhren von PC und Lautsprecher ab, verwirft oder ergänzt der Server gelegentlich 10 ms.

## Pegel und Lautstärke

- **Output-Gain** ist ein fester Wert, getrennt gespeichert: Systemsound und laufende App starten mit +8 dB,
  ein Wiedergabegerät mit +19 dB. Alles, was dadurch über 0 dBFS käme, fängt der Limiter ab; laute Stellen
  werden dann gestaucht. Unverändert bleibt das Signal nur bei 0 dB.
- **Lautstärke-Ausgleich beim Start** (0 bis +15 Stufen) ändert nur die Sonos-Lautstärke, nicht das Signal.
  Beim Stoppen wird derselbe Wert wieder abgezogen. Wird die App hart beendet oder der PC ausgeschaltet, bleibt
  die Anhebung bestehen.

## Anzeige

App und Tray-Flyout zeigen den *PC-Namen*, die gewählte Quelle und das Format (WAV oder AAC). Die Sonos-App
zeigt bei AAC zwei Zeilen (*Quelle · AAC*, darunter *Windows Audio · PC-Name*) und bei WAV eine Zeile
(*Quelle · WAV · Windows Audio · PC-Name*). Die Angabe bei Sonos wird beim
Start der Übertragung gesetzt und während der Wiedergabe nicht geändert; dazu kommt das App-Symbol. Songtitel
und Cover werden überhaupt nicht ausgelesen.

## Stoppen

War vor dem Start der TV-Eingang aktiv, wird er wiederhergestellt, sonst wird die Quelle entladen. Wurde
inzwischen in der Sonos-App etwas anderes gewählt, bleibt der Lautsprecher unangetastet.

## Firewall

Der Lautsprecher holt den Stream beim PC ab. Windows muss dafür eingehende Verbindungen auf **TCP 51400**
zulassen (Port einstellbar). Unter *Einstellungen und Diagnose* legt **In Firewall freigeben** die Regel an
(Administratorbestätigung nötig); der Installer kann das ebenfalls. Die Regel gilt für alle Netzwerktypen, weil
Windows Heimnetze oft als „öffentlich“ einstuft, lässt aber nur Geräte aus dem lokalen Subnetz zu. In fremden
Netzen heißt das: Während der Übertragung ist der Port für Geräte im selben Netz erreichbar.

## Fehlerbehebung

| Problem | Prüfen |
| --- | --- |
| Lautsprecher holt den Stream nicht ab | Firewall-Regel für TCP 51400, kein VPN oder Gäste-WLAN zwischen PC und Lautsprecher |
| Keine Lautsprecher gefunden | Gleiches Subnetz, Multicast im Router nicht blockiert |
| Stille trotz Übertragung | Gewählte Quelle; Pegelanzeige; Ausgabegerät je App in Windows |
| Klingt gestaucht | Output-Gain senken; Sonos-Schalter für Loudness und Nachtmodus prüfen |
| Schwache Surround-Lautsprecher | Sonos-App: Surround-Audio, Musikwiedergabe auf *Voll* |
| Aussetzer | Puffer vergrößern oder auf AAC wechseln |
| Lautstärke bleibt angehoben | Wurde die App bei aktivem Lautstärke-Ausgleich hart beendet, die Lautstärke einmal absenken |

## Protokolle

Je Sitzung entsteht `%AppData%\SonosWindowsBridge\logs\session-JJJJ-MM-TT_HH-mm-ss.log`; die letzten zehn
bleiben erhalten. *Diagnose kopieren* legt das laufende Protokoll in die Zwischenablage. Es enthält
IP-Adressen und Raumnamen; vor dem Weitergeben prüfen.

## Bekannte Grenzen

- Die Latenz ist für Musik gedacht, nicht für Spiele oder lippensynchrones Video.
- Ein WAV-Stream endet rechnerisch nach etwa 3 Stunden (24 Bit: 2 Stunden) und muss neu aufgebaut werden.
- Beim Surround-Downmix entfällt der LFE-Kanal.
- Nachtmodus und Sprachverbesserung gibt es nur bei Soundbars.
- Entwickelt und erprobt mit einem Sonos-Beam-Setup (Gen 2); Rückmeldungen zu anderen Modellen sind willkommen.

## Selbst bauen

Benötigt das .NET-10-SDK, für den Installer zusätzlich [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```powershell
dotnet build -c Release
./build-release.ps1
```

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by
[SignPath Foundation](https://signpath.org). Die Signierung ist noch nicht aktiv: v1.0.0 ist unsigniert.

| Rolle | Mitglied |
| --- | --- |
| Authors (Committer) | Damon C. Wohlgemuth-Link ([@dwohlgemuth-link](https://github.com/dwohlgemuth-link)) |
| Reviewers | Damon C. Wohlgemuth-Link ([@dwohlgemuth-link](https://github.com/dwohlgemuth-link)) |
| Approvers | Damon C. Wohlgemuth-Link ([@dwohlgemuth-link](https://github.com/dwohlgemuth-link)) |

Datenschutzerklärung: [PRIVACY.md](PRIVACY.md).

## Datenschutz und Lizenz

© 2026 Damon C. Wohlgemuth-Link ([@dwohlgemuth-link](https://github.com/dwohlgemuth-link))

Deine Daten bleiben lokal; ins Internet gehen nur die Update-Prüfung und von dir gestartete Downloads, siehe
[PRIVACY.md](PRIVACY.md). Veröffentlicht unter der [MIT-Lizenz](LICENSE); Fremdkomponenten stehen in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Sonos ist eine eingetragene Marke der Sonos, Inc. Dieses Projekt ist eine unabhängige Open-Source-Software und
steht in keiner Verbindung zu Sonos, Inc.
