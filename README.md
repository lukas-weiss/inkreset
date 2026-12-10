# InkReset

> [!WARNING]
> **Use at your own risk.** InkReset is a private, unofficial tool and is not made by Epson. A reset modifies the
> printer's memory. Things can go wrong: in the worst case the printer no longer starts or can no longer be used at
> all ("brick"). There is **no guarantee** that InkReset works or does not damage the printer; it has only been tested
> with one ET-4800 running one particular firmware. Resetting the counter without replacing the ink pads risks ink
> leaking out. Such an intervention may void the warranty or statutory guarantee from Epson or the retailer. To the
> extent permitted by law, the author accepts no liability for damage to the printer, data loss or consequential
> damage.
>
> The app shows this notice on every start and only continues once it has been confirmed.

Windows program (C# / WinForms, .NET Framework 4.x) that reads and resets the waste ink pad counters of Epson
printers over the network (SNMP) or over USB. Tested with an EcoTank ET-4800 (firmware XD13Q2).

The user interface and the in-app help are in **German and English**. The app starts in the language of Windows
(German on a German Windows, English otherwise); the button at the top right (and in the disclaimer) switches it, and
`--lang de|en` forces it. The choice is stored in `einstellungen.txt` in the data folder, never in the registry. The
Python tool `inkreset-epc` stays German.

- **Printer selection**: picks up the Epson printers set up in Windows. "Search network" queries every address of the
  local IPv4 networks via SNMP. An IP address can also be entered by hand.
- **Dry run** is on by default: InkReset then only reads and shows what it would send. With the dry run off, the reset
  buttons turn red and say "NOW".
- **Temporary reset**: Epson's built-in command `rw` (SHA-1 of the serial number). It works even with firmware that
  locks the EEPROM, but it does not change the EEPROM and only lasts until the printer is switched off. Successfully
  run on the ET-4800 (XD13Q2) on 04 Dec 2026.
- **USB**: if Python 3.9 or later is installed, the printer selection offers "Printer on the USB cable". The library
  [epson-usb](https://pypi.org/project/epson-usb/) (MIT, unmodified in `usb/epson_usb`) and `usb/host.py` are embedded
  as resources in `InkReset.exe`. InkReset starts `python -I` and loads both directly into memory via stdin: nothing is
  extracted, installed or written to disk. `host.py` only relays the commands; all safety rules stay in InkReset.
- **History and backups** live in the folder `InkReset-Daten` next to `InkReset.exe` (portable). If that folder is not
  writable (or `Documents\InkReset` already exists), they go to `Documents\InkReset`. Reading and writing always use the
  same folder. It is only created on the first real reset or backup, or when the language is switched. The history is
  an SQLite database (`verlauf.db`, using Windows' own `winsqlite3.dll` via P/Invoke) with its own page "History".
- **Printer info**: everything the printer reports via SNMP and in its status block, to copy or save.
- **Help** in the app explains the procedures and why a permanent reset may be locked over Wi-Fi.
- The design follows Windows (light/dark, accent colour, high contrast) and changes along with it at runtime.

## Building

In WSL: `./build.sh`. The script uses the `csc.exe` built into Windows; no SDK is needed.
Output in `dist/`: `InkReset.exe` (GUI), `InkResetProbe.exe` (console, read-only) and the icon.
`build.sh` then copies both executables to `%USERPROFILE%\InkReset\`; start the app from there. From
`\\wsl.localhost\…` Windows asks for confirmation on every start because it treats the path like a network drive.
Different target: `INKRESET_APP_DIR=<path>`; turn it off with `INKRESET_APP_DIR=-`. The `InkReset-Daten` folder there
is left untouched.
The end-to-end test for USB runs through the installed Python and the mock printer of epson-usb (it is skipped without
Python).
The build runs the unit tests in `tests/Tests.cs` (a small test runner of our own, no framework, no printer and no
network) and aborts if one fails.

Switches for tests: `--accept-risk` (skips the disclaimer on start), `InkReset.exe --autoconnect`, `--page-info`,
`--page-history` (with `--open-latest`), `--page-help`, `--theme dark|light`, `--lang de|en`.

`--fake-printer` replaces real printers with a simulated ET-4800 in memory (`src/SimulatedPrinter.cs`): pads full,
counters readable, temporary and permanent reset work as on the real device, nothing goes over the network. With
`--fake-printer locked` the memory is locked as with newer firmware over Wi-Fi. History and backups then go to
`%TEMP%\InkReset-Simulator`, never to the real data folder. Only together with it, `--no-dry-run` unticks the dry run
after `--autoconnect`, for screenshots of the red buttons. Example:
`InkReset.exe --accept-risk --fake-printer --autoconnect --no-dry-run --theme dark`.
`InkResetProbe.exe <ip>|usb`, `<ip>|usb --info` and `--discover`.

Device data (serial number, MAC, IP) appears in the log, in the clipboard and in saved info files. It only leaves the
computer if you pass it on yourself.
`tools/screenshot.ps1` renders only the InkReset window (via `PrintWindow`) to a PNG file.

## Toolchain and CI

| What | Tool | Where |
|---|---|---|
| Build and unit tests | `./build.sh` with the `csc.exe` built into Windows (C# 5) | WSL; Git Bash on Windows in CI |
| Code style | `tools/lint.sh` (`dotnet format`, .NET SDK 10, rules in `.editorconfig`) | WSL, CI |
| Python tool | `python/test.sh` (pytest against the fake printer) | WSL, CI |
| Shell scripts | shellcheck | CI (locally e.g. `docker run --rm -v "$PWD:/mnt" -w /mnt koalaman/shellcheck:stable build.sh tools/*.sh python/test.sh`) |
| Architecture docs | `tools/docs.sh` (Asciidoctor + C4-PlantUML in the Docker image) | WSL with Docker, CI |
| User interface | `tools/screenshot.ps1` (app window only) | Windows, by hand or the `ulla-ux` agent |

`.github/workflows/ci.yml` runs everything except the screenshots on every push to `main` and on pull requests. The CI
runs once a GitHub repository exists; until then it is only prepared.

Test coverage is not measured yet: the common coverage tools do not fit a plain `csc.exe` build on .NET Framework.
Experiments show that the app also builds on Linux and that 44 of 48 unit tests run there when compiled for .NET 10;
findings, local SDK setup and next steps are in [docs/test-coverage.md](docs/test-coverage.md).

## Code style, linting and formatting

Style follows Microsoft's "C# Coding Conventions" and ".NET Naming Guidelines" as far as C# 5 allows. Deviations:
private fields without `_` (camelCase as in the existing code), `private static readonly` in PascalCase without `s_`,
and short object initializers may set several properties on one line. The rules are in `.editorconfig`.

Check: `tools/lint.sh`, fix: `tools/lint.sh --fix`. The script runs `dotnet format` on
`tools/lint/InkReset.Lint.csproj`. That project is only used for checking; the build still uses `csc.exe`.

**Why the .NET SDK when `csc.exe` is enough?** The built-in compiler can build C# 5, but it can neither format code nor
check style rules. `dotnet format` and the Roslyn analyzers only come with the .NET SDK. The SDK is only used for
checking; it does not build the executable and does not end up in it. Users never need it.

**Why in WSL and not on Windows?** `build.sh` and all tools run in WSL anyway, and Windows stays unchanged. The helper
project targets `net48` and gets the .NET Framework 4.8 reference assemblies (including WinForms) from the NuGet
package `Microsoft.NETFramework.ReferenceAssemblies`. This lets the SDK analyse the code fully on Linux without running
it. With `LangVersion 5` the compiler also reports any syntax that `csc.exe` does not understand.

**Why .NET SDK 10?** Installation: `sudo apt install dotnet-sdk-10.0` (as of 10 Dec 2026).

- .NET 10 is an LTS release (released November 2025, supported until November 2028).
- Ubuntu 24.04 ships it in its own archive (`noble-updates`). Security updates then arrive with the normal `apt`
  updates, without an extra Microsoft package source and without a script that has to be kept up to date by hand.
- .NET 11 (November 2026) is an STS release and not yet in the Ubuntu 24.04 archive. It brings nothing for
  `dotnet format` here: we check C# 5 against .NET Framework 4.8 and use no new language or runtime features.
- Move to the next LTS (.NET 12, expected November 2027) before support ends in 2028 at the latest.

## Documentation site

`tools/docs.sh` (needs Docker) builds a static site to `build/docs/`, ready for GitHub Pages later:

| Page | Source | Output |
|---|---|---|
| Start page | `docs/index.adoc` | `index.html` |
| User guide, German | `docs/guide/de/index.adoc` | `guide/de/` |
| User guide, English | `docs/guide/en/index.adoc` | `guide/en/` |
| Architecture ([arc42](https://arc42.org), [C4](https://c4model.com) diagrams with C4-PlantUML) | `docs/arc42/` | `architecture/` |

The look follows the app (Segoe UI, accent blue, yellow warnings, light/dark from the system) via
`docs/theme/docinfo.html`. The script uses the official image `asciidoctor/docker-asciidoctor`; there are no web fonts
or icon fonts from a CDN and diagrams are rendered locally, so the pages load nothing from third-party servers.

The user guide exists in German (the language of the app) and English; keep both in step.

## Origin of the data

Protocol, keys and EEPROM addresses come from [epson_print_conf](https://github.com/Ircama/epson_print_conf)
(EUPL-1.2).
