Privacy / Datenschutz - Sonos Windows Bridge
© 2026 Damon C. Wohlgemuth-Link - https://github.com/dwohlgemuth-link

ENGLISH

The app runs on your PC and your local network. It has no cloud service, no account, no telemetry and no
advertising. The only internet access is the update check described below.

Update check (on by default, can be switched off under "Settings and diagnostics"): at start and once a day, the
app sends read-only requests to api.github.com to look up the latest version number, release notes, download links,
file checksums and, where needed, the commit of the release tag. No personal data, settings or identifiers are sent.
As with any web request, GitHub sees your IP address, and the request names the app and its version (User-Agent).
Only if you choose "Install now" does the app download the installer from github.com (GitHub's download servers).
GitHub's privacy statement applies to these requests. With the switch off, the app contacts GitHub only when you
press "Check for updates now" or "Show release notes"; the latter reads only the release information.

Stored on your PC only, under %AppData%\SonosWindowsBridge\:
- settings.json: your settings (selected room, source device and app, sound settings, a skipped update)
- logs\: the last ten session logs. They contain IP addresses, room names, control commands and errors.
  Track titles are not logged. Review a log before you share it.
Under %LocalAppData%\SonosWindowsBridge\ a small file exists while the PC speakers are muted, to restore them.
A downloaded update installer is kept under %TEMP%\SonosWindowsBridge-Update\ until the next update download.
The installer also saves its own checksum in the program folder (setup.sha256) so the app can recognise a
re-published build.
Optionally: a "Run" entry in the registry for starting with Windows, and a Windows Firewall rule.

What goes over your local network while you stream:
- the audio, to the speakers of the selected room
- a fixed display text (your PC name, the selected source such as an app or device name, the format) and the app
  icon, to the speakers and Sonos controller apps. The icon is reachable over HTTP by devices in your home network.
Song titles, artists and cover art are not read.
How Sonos devices and apps process this data is governed by Sonos' own privacy policy.

Uninstalling with the installer's uninstaller removes the program, its firewall rule and the autostart entry. If
saved data exists, it asks whether to also delete your settings and log files (%AppData%\SonosWindowsBridge\ and
%LocalAppData%\SonosWindowsBridge\). The default is "No", which keeps them; a silent uninstall never deletes them.
The portable version has no uninstaller; delete those two folders yourself to remove all data.


DEUTSCH

Die App läuft auf deinem PC und in deinem lokalen Netz. Es gibt keinen Cloud-Dienst, kein Konto, keine
Telemetrie und keine Werbung. Der einzige Internetzugriff ist die unten beschriebene Update-Prüfung.

Update-Prüfung (standardmäßig an, unter „Einstellungen und Diagnose“ abschaltbar): beim Start und einmal täglich
stellt die App rein lesende Anfragen an api.github.com, um die neueste Versionsnummer, die Release-Notes, die
Download-Adressen, die Datei-Prüfsummen und bei Bedarf den Commit des Release-Tags abzufragen. Persönliche Daten,
Einstellungen oder Kennungen werden nicht übermittelt. Wie bei jeder Web-Anfrage sieht GitHub deine IP-Adresse, und
die Anfrage nennt App und Version (User-Agent). Nur wenn du „Jetzt installieren“ wählst, lädt die App den Installer
von github.com (Download-Server von GitHub). Für diese Anfragen gilt die Datenschutzerklärung von GitHub. Bei
ausgeschaltetem Schalter kontaktiert die App GitHub nur, wenn du „Jetzt nach Updates suchen“ oder „Release-Notes
anzeigen“ drückst; Letzteres liest nur die Angaben zum Release.

Ausschließlich auf deinem PC, unter %AppData%\SonosWindowsBridge\:
- settings.json: deine Einstellungen (gewählter Raum, Quellgerät und -App, Klangeinstellungen, ein übersprungenes Update)
- logs\: die letzten zehn Sitzungsprotokolle. Sie enthalten IP-Adressen, Raumnamen, Steuerbefehle und Fehler.
  Titel werden nicht protokolliert. Vor dem Weitergeben prüfen.
Unter %LocalAppData%\SonosWindowsBridge\ liegt, solange der PC stummgeschaltet ist, eine kleine Datei zum Wiederherstellen.
Ein heruntergeladener Update-Installer bleibt bis zum nächsten Update-Download unter %TEMP%\SonosWindowsBridge-Update\.
Der Installer speichert außerdem seine eigene Prüfsumme im Programmordner (setup.sha256), damit die App einen neu
veröffentlichten Build erkennt.
Optional: ein "Run"-Eintrag in der Registry für den Autostart und eine Regel in der Windows-Firewall.

Was während der Übertragung durch dein lokales Netz geht:
- der Ton, an die Lautsprecher des gewählten Raums
- ein fester Anzeigetext (PC-Name, gewählte Quelle wie App- oder Gerätename, Format) und das App-Symbol,
  an Lautsprecher und Sonos-Controller. Das Symbol ist per HTTP für Geräte im Heimnetz abrufbar.
Songtitel, Künstler und Cover werden nicht ausgelesen.
Wie Sonos-Geräte und -Apps diese Daten verarbeiten, regelt die Datenschutzerklärung von Sonos.

Die Deinstallation über den Installer entfernt Programm, Firewall-Regel und Autostart-Eintrag. Sind gespeicherte
Daten vorhanden, fragt sie, ob auch Einstellungen und Protokolle gelöscht werden sollen (%AppData%\SonosWindowsBridge\
und %LocalAppData%\SonosWindowsBridge\). Vorgabe ist „Nein“, dann bleiben sie erhalten; eine stille Deinstallation
löscht sie nie. Die portable Version hat keinen Uninstaller; zum vollständigen Entfernen beide Ordner selbst löschen.
