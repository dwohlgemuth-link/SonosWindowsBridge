# Contributing

Thanks for your interest in Sonos Windows Bridge. Bug reports, ideas and pull requests are welcome, in English or
German.

## Report a bug

Open an [issue](https://github.com/dwohlgemuth-link/SonosWindowsBridge/issues/new/choose) with the bug report
template. App version, Windows version, Sonos models, source and format help a lot. Logs from
*Settings and diagnostics > Copy diagnostics* contain IP addresses and room names, so review them before posting.

Reports for Sonos models other than the Beam (Gen 2) are especially useful, also when everything works.

Security problems do not belong in public issues; see [SECURITY.md](SECURITY.md).

## Share an idea or ask a question

Use [GitHub Discussions](https://github.com/dwohlgemuth-link/SonosWindowsBridge/discussions).

## Send a pull request

1. For larger changes, start a discussion or issue first.
2. Fork the repository and create a branch from `master`.
3. Keep the pull request focused on one topic.
4. Run `dotnet build -c Release` (.NET 10 SDK). Warnings are errors in this configuration.
5. `SonosWindowsBridge.Core` stays free of Windows APIs.
6. Add new UI texts to both `Strings/en-US` and `Strings/de-DE`.
7. Say what you tested, and on which speakers.

Contributions are released under the [MIT License](LICENSE).
