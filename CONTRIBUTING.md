# Contributing to NetUse

Thanks for helping. Bug reports, ideas and pull requests are all welcome.

## Reporting bugs and ideas

- **Bugs and feature requests:** open an [issue](https://github.com/ChaniduRathnayake/NetUse/issues/new/choose) using one of the templates.
- **Security problems:** please don't open a public issue. Follow [SECURITY.md](SECURITY.md) instead.

## Building

You need Windows 10 or 11 (64-bit) and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bat
dotnet build
```

For a full release build (self-contained exe, portable zip, installer and SHA256SUMS), run `build.bat`. The installer step also needs [Inno Setup](https://jrsoftware.org/isinfo.php) 6.1 or later. See [Build from source](README.md#build-from-source) for details.

NetUse needs administrator rights to run, because kernel network tracing and Windows Firewall rules require them. Run it from an elevated terminal or IDE.

## Pull requests

1. Fork the repo and create a branch from `main`.
2. Keep each pull request to one change, and explain what it does and why.
3. Test it on Windows 10 or 11. Say in the pull request what you tested.
4. Check that `dotnet build -c Release` passes with no new warnings.

The [Project layout](README.md#project-layout) table in the README shows where each feature lives.

## Rules for the code

NetUse runs elevated, so a few rules are not optional:

- **Start system tools by full path from System32** (`netsh`, `schtasks`, `powershell`, ...), never by name alone.
- **Never load DLLs from the current folder, `PATH` or `%TEMP%`.**
- **Treat anything from the network or other programs as untrusted:** host names, Wi-Fi names, app names, device names and file paths. Validate it, and HTML-encode it in reports.
- **Never touch network or UNC paths** read from data.
- **No new network calls** without listing them in the README's Security section. NetUse doesn't send telemetry.
- **No kernel drivers and no plugins** that would run with administrator rights.
- **New NuGet packages need a good reason.** Builds fail on packages with known vulnerabilities, and packages come only from nuget.org.
- **Colours are theme tokens.** Use the named tokens in `Themes/*.xaml`, not hard-coded colours, so Light, Dark and Dark Blue all keep working.

## Commit messages

Use short, conventional prefixes, as in the existing history: `feat:`, `fix:`, `perf:`, `refactor:`, `docs:`.

## License

By contributing, you agree that your contributions are licensed under the [MIT License](LICENSE).
