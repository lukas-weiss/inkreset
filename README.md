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

Windows program (C# / WinForms, .NET 10) that reads and resets the waste ink pad counters of Epson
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
  locks the EEPROM, but it does not change the EEPROM. According to epson_print_conf it only lasts until the printer is
  switched off. Successfully run on the ET-4800 (XD13Q2) on 04 Dec 2026; on that one printer it was still in effect after
  switching it off and on (seen on 12 Dec 2026). One observation, not a promise for other printers or firmware.
- **USB**: if Python 3.9 or later is installed, the printer selection offers "Printer on the USB cable". The library
  [epson-usb](https://pypi.org/project/epson-usb/) (MIT; version and SHA-256 in `usb/requirements.txt`) and `usb/host.py` are embedded
  as resources in `InkReset.exe`. InkReset starts `python -I` and loads both directly into memory via stdin: nothing is
  extracted, installed or written to disk. `host.py` only relays the commands; all safety rules stay in InkReset.
  The printer must allow USB connections ("PC Connection via USB" in its settings). The ET-4800 (XD13Q2) does not answer
  D4 through the Windows printer driver (`usbprint`), so this path does not work for it yet. Through libusb on interface 1
  it does, and its EEPROM is readable there although the firmware locks it over Wi-Fi (12 Dec 2026, Linux in WSL via
  usbipd-win). How InkReset offers that to users is still open; the read-only test is `tools/usb_wsl_read.py`, the
  procedure is in arc42 chapter 6.
- **History and backups** live in the folder `InkReset-Daten` next to `InkReset.exe` (portable). If that folder is not
  writable (or `Documents\InkReset` already exists), they go to `Documents\InkReset`. Reading and writing always use the
  same folder. It is only created on the first real reset or backup, or when the language is switched. The history is
  an SQLite database (`verlauf.db`, via Microsoft.Data.Sqlite with Windows' own `winsqlite3.dll`) with its own page "History".
- **Printer info**: everything the printer reports via SNMP and in its status block, to copy or save.
- **Help** in the app explains the procedures and why a permanent reset may be locked over Wi-Fi.
- The design follows Windows (light/dark, accent colour, high contrast) and changes along with it at runtime.

## Building

Needs the .NET SDK 10 (`global.json` pins it; see "Why .NET SDK 10?" below). Projects:

| Project | Target | What |
|---|---|---|
| `src/InkReset.Core` | `net10.0` | Core without UI: SNMP, Epson commands, USB via Python, history, backups, language, simulator |
| `src/InkReset` | `net10.0-windows` | The WinForms user interface (`InkReset.exe`) |
| `src/InkReset.Probe` | `net10.0` | Console tool, read-only (`InkResetProbe.exe`) |
| `tests/InkReset.Tests` | `net10.0` | Unit tests of the core (xUnit v3), run on Linux and Windows |
| `tests/InkReset.Gui.Tests` | `net10.0-windows` | Tests of disclaimer and help content, Windows only |

The build downloads the epson-usb wheel from PyPI once into `src/InkReset.Core/obj/` and checks its SHA-256 against
`usb/requirements.txt`; it stops if the hash does not match. So the first build needs network access, like the NuGet
restore.

Everyday commands work anywhere, including WSL: `dotnet build InkReset.slnx`, `dotnet test --project
tests/InkReset.Tests`. Coverage: add `--coverage`.

In WSL: `./build.sh` builds, runs the core tests on Linux, then runs all tests on Windows (as self-contained test
executables in the Windows temp folder) and publishes. Output in `dist/`: `InkReset.exe` (GUI) and
`InkResetProbe.exe` (console, read-only), each a single self-contained file for `win-x64` (no .NET installation needed
on the target PC), plus the icon.
`build.sh` then copies both executables to `%USERPROFILE%\InkReset\`; start the app from there. From
`\\wsl.localhost\…` Windows asks for confirmation on every start because it treats the path like a network drive.
Different target: `INKRESET_APP_DIR=<path>`; turn it off with `INKRESET_APP_DIR=-`. The `InkReset-Daten` folder there
is left untouched.
The end-to-end test for USB runs through the installed Python and the mock printer of epson-usb (it is skipped without
Python).
The tests need no printer and no network; `build.sh` aborts if one fails. On Linux two tests skip themselves with a
reason (SQLite loaded from System32, USB via a Windows Python).

Switches for tests: `--accept-risk` (skips the disclaimer on start), `InkReset.exe --autoconnect`, `--page-info`,
`--page-history` (with `--open-latest`), `--page-help`, `--theme dark|light`, `--lang de|en`.

`--fake-printer` replaces real printers with “Doppelgänger ET-4800”, a simulated ET-4800 in memory that never calls itself Epson (`src/InkReset.Core/SimulatedPrinter.cs`): pads full,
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
| Build and tests | `./build.sh` (`dotnet build`, `test`, `publish`; .NET SDK 10) | WSL; Git Bash on Windows in CI |
| Code style | enforced by the build; `tools/lint.sh` (`dotnet format`) also checks formatting | WSL, CI |
| Python tool | `python/test.sh` (pytest against the fake printer) | WSL, CI |
| Shell scripts | shellcheck | CI (locally e.g. `docker run --rm -v "$PWD:/mnt" -w /mnt koalaman/shellcheck:stable build.sh tools/*.sh python/test.sh`) |
| Architecture docs | `tools/docs.sh` (Asciidoctor + C4-PlantUML in the Docker image) | WSL with Docker, CI |
| User interface | `tools/screenshot.ps1` (app window only) | Windows, by hand or the `ulla-ux` agent |

`.github/workflows/ci.yml` runs everything except the screenshots on every push to `main` and on pull requests:

| Job | Runner | What |
|---|---|---|
| .NET (Linux) | `ubuntu-latest` | Restore locked against the lock files, build, core tests with coverage, `tools/lint.sh`, check for known vulnerabilities in all NuGet packages (including transitive ones) |
| Windows | `windows-latest` | `./build.sh` in Git Bash: all tests including the user interface content and USB end to end (with Python 3.12), the two executables as artifact |
| Python tool | `ubuntu-latest` | `python/test.sh`, installs only from the lock file with hashes |
| Shell scripts | `ubuntu-latest` | shellcheck |
| Docs | `ubuntu-latest` | `tools/docs.sh`, the HTML as artifact |

Actions are pinned to a commit (the version is in the comment next to it). `.github/dependabot.yml` proposes updates
as pull requests every week: NuGet packages with their lock files, the SDK in `global.json` (within .NET 10), epson-usb
and the Python dependencies with their hashes, and the actions. The repository is `lukas-weiss/inkreset` on GitHub
(private); the CI runs there on pull requests and pushes to `main`.

Test coverage: `dotnet test --project tests/InkReset.Tests --coverage` (Microsoft code coverage extension). The
architecture decisions behind this toolchain are ADR-009 to ADR-017 in
[chapter 9 of the architecture docs](docs/arc42/chapters/09_architecture_decisions.adoc).

## Code style, linting and formatting

Style follows Microsoft's "C# Coding Conventions" and ".NET Naming Guidelines". Deviations:
private fields without `_` (camelCase as in the existing code), `private static readonly` in PascalCase without `s_`,
and short object initializers may set several properties on one line. The rules are in `.editorconfig`.

The build enforces the rules (`EnforceCodeStyleInBuild`, warnings are errors). `tools/lint.sh` additionally checks the
formatting of the whole solution with `dotnet format`; `tools/lint.sh --fix` repairs it.

**Why .NET SDK 10?** Installation: `sudo apt install dotnet-sdk-10.0` (as of 10 Dec 2026). `global.json` accepts any
SDK 10 feature band (`rollForward: latestFeature`).

- .NET 10 is an LTS release (released November 2025, supported until November 2028).
- Ubuntu 24.04 ships it in its own archive (`noble-updates`). Security updates then arrive with the normal `apt`
  updates, without an extra Microsoft package source and without a script that has to be kept up to date by hand.
- .NET 11 (November 2026) is an STS release with shorter support; InkReset stays on the LTS line.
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
