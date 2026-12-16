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

**Epson only.** InkReset uses Epson's own remote commands (EPSON-CTRL); printers from other makers (HP, Canon,
Brother, …) do not understand them and are not listed. Among Epson printers, only the ET-4800 has been tested; other
models get the printer info and the temporary reset, but no permanent reset.

The user interface and the in-app help are in **German and English**. The app starts in the language of Windows
(German on a German Windows, English otherwise); the button at the top right (and in the disclaimer) switches it, and
`--lang de|en` forces it. The choice is stored in `einstellungen.txt` in the data folder, never in the registry.

- **Printer selection**: picks up the Epson printers set up in Windows. "Search network" queries every address of the
  local IPv4 networks via SNMP. An IP address can also be entered by hand.
- **Dry run** is on by default: InkReset then only reads and shows what it would send. A real action needs a passed dry
  run first (ADR-020): it checks model, firmware, serial number, marker bytes and plausible counters and unlocks the
  real run for 5 minutes, once. Right before the first byte InkReset reads everything again and writes nothing if
  anything changed. With the dry run off, the reset buttons turn red and say "NOW". Only fixed counter addresses of a
  tested model are ever written (ET-4800: 48 to 55, 252, 253, 255; 28 only when restoring a backup; see ADR-022).
- **Temporary reset**: Epson's built-in command `rw` (SHA-1 of the serial number). It works even with firmware that
  locks the EEPROM, but it does not change the EEPROM. According to epson_print_conf it only lasts until the printer is
  switched off. Successfully run on the ET-4800 (XD13Q2) on 04 Dec 2026; on that one printer it was still in effect after
  switching it off and on (seen on 12 Dec 2026). One observation, not a promise for other printers or firmware.
- **USB**: "Printer on the USB cable" looks for an Epson interface that Windows has bound to its own WinUSB driver
  (the ET-4800 has one) and speaks D4 to it directly from C# (`UsbWinUsb.cs`, ADR-018, ADR-019): no driver change, no
  administrator rights, no other software. The printer must allow USB connections ("PC Connection via USB" in its
  settings). On the ET-4800 (XD13Q2) the EEPROM is readable this way although the firmware locks it over Wi-Fi (read on
  12 Dec 2026). Printers without such an interface work over Wi-Fi only. The D4 code is ported from
  [epson-usb](https://pypi.org/project/epson-usb/) (MIT, licence embedded in the executable). Measurements are in
  arc42 chapter 6.
- **Model list**: the model table of epson_print_conf (114 model names including aliases) is embedded as data
  (`src/InkReset.Printers/Models/`, ADR-019). These are community values that InkReset has not checked; they are never used
  for writing. Writing uses only the models in `PrinterModel.Known` that were checked on a real printer.
- **History and backups** live in the folder `InkReset-Daten` next to `InkReset.exe` (portable). If that folder is not
  writable (or `Documents\InkReset` already exists), they go to `Documents\InkReset`. Reading and writing always use the
  same folder. It is only created on the first real reset or backup, or when the language is switched. The history is
  an SQLite database (`verlauf.db`, via Microsoft.Data.Sqlite with Windows' own `winsqlite3.dll`) with its own page "History".
- **Printer info**: everything the printer reports via SNMP and in its status block, to copy or save.
- **Help** in the app explains the procedures and why a permanent reset may be locked over Wi-Fi.
- The design follows Windows (light/dark, accent colour, high contrast) and changes along with it at runtime.

## Building

Needs the .NET SDK 10 (`global.json` pins it; see "Why .NET SDK 10?" below). InkReset is a modular monolith (ADR-021 in
arc42 chapter 9): one executable built from five modules, each a project that may only use the modules listed here;
`ModularityTests` checks this. Projects:

| Project | Target | What |
|---|---|---|
| `src/InkReset.Shared` | `net10.0` | Module Shared: language (German/English), data folder. Uses no other module |
| `src/InkReset.Transport` | `net10.0` | Module Transport: SNMP, USB via WinUSB and D4. Uses Shared |
| `src/InkReset.Printers` | `net10.0` | Module Printers: models, Epson commands, status block, model list, simulator. Uses Shared, Transport |
| `src/InkReset.History` | `net10.0` | Module History: history in SQLite. Uses Shared |
| `src/InkReset.Maintenance` | `net10.0` | Module Maintenance: dry run and clearance, temporary reset, permanent reset, restore, backups. Uses Shared, Transport, Printers |
| `src/InkReset` | `net10.0-windows` | The WinForms user interface (`InkReset.exe`); connects the modules (also Maintenance with History) |
| `src/InkReset.Probe` | `net10.0` | Console tool, read-only (`InkResetProbe.exe`) |
| `tests/InkReset.Tests` | `net10.0` | Unit tests of the five modules and their boundaries (xUnit v3), run on Linux and Windows |
| `tests/InkReset.Gui.Tests` | `net10.0-windows` | Tests of disclaimer and help content, Windows only |

Everyday commands work anywhere, including WSL: `dotnet build InkReset.slnx`, `dotnet test --project
tests/InkReset.Tests`. Coverage: add `--coverage`.

In WSL: `./build.sh` builds, runs the module tests on Linux, then runs all tests on Windows (as self-contained test
executables in the Windows temp folder) and publishes. Output in `dist/`: `InkReset.exe` (GUI) and
`InkResetProbe.exe` (console, read-only), each a single self-contained file for `win-x64` (no .NET installation needed
on the target PC), plus the icon and the licence files (`LICENSE.txt`, `THIRD-PARTY-NOTICES.txt`,
`dotnet-THIRD-PARTY-NOTICES.txt`).
`build.sh` then copies both executables to `%USERPROFILE%\InkReset\`; start the app from there. From
`\\wsl.localhost\…` Windows asks for confirmation on every start because it treats the path like a network drive.
Different target: `INKRESET_APP_DIR=<path>`; turn it off with `INKRESET_APP_DIR=-`. The `InkReset-Daten` folder there
is left untouched.
The USB tests over WinUSB run the D4 handshake and EEPROM reads against a simulated D4 printer, on Linux too.
The tests need no printer and no network; `build.sh` aborts if one fails. On Linux one test skips itself with a
reason (SQLite loaded from System32).

Switches for tests: `--accept-risk` (skips the disclaimer on start), `InkReset.exe --autoconnect`, `--page-info`,
`--page-history` (with `--open-latest`), `--page-help`, `--theme dark|light`, `--lang de|en`.

`--fake-printer` replaces real printers with “Doppelgänger ET-4800”, a simulated ET-4800 in memory that never calls itself Epson (`src/InkReset.Printers/SimulatedPrinter.cs`): pads full,
counters readable, temporary and permanent reset work as on the real device, nothing goes over the network. With
`--fake-printer locked` the memory is locked as with newer firmware over Wi-Fi. History and backups then go to
`%TEMP%\InkReset-Simulator`, never to the real data folder. Only together with it, `--no-dry-run` unticks the dry run
after `--autoconnect`, for screenshots of the red buttons. Example:
`InkReset.exe --accept-risk --fake-printer --autoconnect --no-dry-run --theme dark`.
`InkResetProbe.exe <ip>|usb`, `<ip>|usb --info`, `<ip>|usb --plan` (the mandatory dry run, read-only), `--discover` and `--version`. Every call starts with a line naming the version.

Device data (serial number, MAC, IP) appears in the log, in the clipboard and in saved info files. It only leaves the
computer if you pass it on yourself.
`tools/screenshot.ps1` renders only the InkReset window (via `PrintWindow`) to a PNG file.

## Toolchain and CI

| What | Tool | Where |
|---|---|---|
| Build and tests | `./build.sh` (`dotnet build`, `test`, `publish`; .NET SDK 10) | WSL; Git Bash on Windows in CI |
| Code style | enforced by the build; `tools/lint.sh` (`dotnet format`) also checks formatting | WSL, CI |
| Shell scripts | shellcheck | CI (locally e.g. `docker run --rm -v "$PWD:/mnt" -w /mnt koalaman/shellcheck:stable build.sh tools/*.sh`) |
| SBOM | `tools/sbom.sh` (CycloneDX for .NET, local dotnet tool) | WSL, CI, release |
| Static analysis (SAST) | `tools/semgrep.sh` (Semgrep CE in a Docker image: `p/csharp`, `p/github-actions`, `p/secrets`); CodeQL (C# and workflows) | Semgrep in WSL with Docker and in CI; CodeQL in CI only |
| Architecture docs | `tools/docs.sh` (Asciidoctor + C4-PlantUML in the Docker image) | WSL with Docker, CI |
| User interface | `tools/screenshot.ps1` (app window only) | Windows, by hand or the `ulla-ux` agent |

`.github/workflows/ci.yml` runs everything except the screenshots on every push to `main` and on pull requests:

| Job | Runner | What |
|---|---|---|
| .NET (Linux) | `ubuntu-latest` | Restore locked against the lock files, build, module tests with coverage, `tools/lint.sh`, check for known vulnerabilities in all NuGet packages (including transitive ones), SBOM complete (`tools/sbom.sh`) |
| Windows | `windows-latest` | `./build.sh` in Git Bash: all tests including the user interface content, the two executables as artifact |
| Shell scripts | `ubuntu-latest` | shellcheck |
| SAST – Semgrep | `ubuntu-latest` | `tools/semgrep.sh`, fails on any finding; results also in GitHub code scanning |
| SAST – CodeQL | `ubuntu-latest` | C# (traced `dotnet build`) and the workflows, queries `security-extended` (`.github/codeql/codeql-config.yml`), fails on any finding; results also in GitHub code scanning |
| Docs | `ubuntu-latest` | `tools/docs.sh`, the HTML as artifact; on `main` also deployed to GitHub Pages |

A tag `vX.Y.Z` starts `.github/workflows/release.yml` instead (see "Releases" below).

Actions are pinned to a commit (the version is in the comment next to it). `.github/dependabot.yml` proposes updates
as pull requests every week: NuGet packages with their lock files, the SDK in `global.json` (within .NET 10), the
actions, and the Docker images of `tools/docs.sh` and `tools/semgrep.sh`. A NuGet update of a package that other
projects get through a project reference needs all lock files: redo it on an own branch with
`dotnet restore InkReset.slnx --force-evaluate` (ADR-017). The repository is `lukas-weiss/inkreset` on GitHub
(public since 13 Dec 2026); the CI runs there on pull requests and pushes to `main`. On pushes to `main` the job
"Docs" also publishes the site to GitHub Pages (ADR-024).

## Releases

A release is built only by GitHub Actions, never on a developer machine (ADR-025). To make one, the owner tags a
commit on `main` whose CI is green and pushes the tag:

```sh
git tag -a v1.0.0 -m "InkReset 1.0.0"
git push origin v1.0.0
```

`.github/workflows/release.yml` then checks the tag (`vMAJOR.MINOR.PATCH`, a suffix such as `-rc.1` makes a
pre-release), that the commit is on `main` and that its CI passed, runs `./build.sh` with the version of the tag
(`INKRESET_VERSION`) on Windows, writes the SBOM with `tools/sbom.sh`, and creates a **draft** release with
`InkReset-<version>-win-x64.zip` (both executables and the licence files), the SBOM `InkReset-<version>.cdx.json`
(CycloneDX) and `SHA256SUMS.txt`. Build provenance and SBOM of the zip and both executables are attested. Read the
generated notes and publish the draft on GitHub.

Check a download:

```sh
gh attestation verify InkReset-1.0.0-win-x64.zip --repo lukas-weiss/inkreset
gh attestation verify InkReset-1.0.0-win-x64.zip --repo lukas-weiss/inkreset --predicate-type https://cyclonedx.org/bom
sha256sum -c SHA256SUMS.txt --ignore-missing
```

On Windows without `gh`: `Get-FileHash InkReset-1.0.0-win-x64.zip` in PowerShell and compare with
`SHA256SUMS.txt`.

**SBOM.** `tools/sbom.sh [version] [file]` writes it locally too (default `build/sbom/InkReset.cdx.json`). It uses
CycloneDX for .NET as a local dotnet tool (`.config/dotnet-tools.json`, `dotnet tool restore`), adds the bundled .NET
runtime and the two embedded projects epson_print_conf and epson-usb, and fails if a package from the lock files is
missing. The CI runs it on every pull request.

**Static analysis (SAST, ADR-026).** `tools/semgrep.sh` runs Semgrep Community Edition locally with Docker exactly as in
the CI and fails on any finding (SARIF in `build/semgrep/`). Silence a false positive next to the code with
`// nosemgrep: <rule-id> - <reason>`. CodeQL runs only in the CI (C# with a traced build, and the workflows); exclude a
false positive in `.github/codeql/codeql-config.yml` with `query-filters`, the query id and a reason. Results of both
are also in the repository's Security tab. CodeQL's "default setup" on GitHub must stay off.

Test coverage: `dotnet test --project tests/InkReset.Tests --coverage` (Microsoft code coverage extension). The
architecture decisions behind this toolchain are ADR-009 to ADR-017, ADR-025 (releases, SBOM) and ADR-026 (static analysis) in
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

`tools/docs.sh` (needs Docker) builds a static site to `build/docs/`. The CI publishes it to GitHub Pages on every push
to `main` (https://lukas-weiss.github.io/inkreset/, ADR-024):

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

## Licence

InkReset is licensed under the [European Union Public Licence 1.2](LICENSE) (EUPL-1.2, SPDX `EUPL-1.2`), © 2026
Lukas Weiß. The EUPL is a copyleft licence with official texts in all EU languages; it is compatible with the GPL and
other licences listed in its appendix. Like those, it comes **without any warranty** and limits liability (articles 7
and 8), in addition to the notice at the top. Every source file carries an `SPDX-License-Identifier` header; the
reasons for the choice are in ADR-023.

Third-party parts keep their licences. [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) lists every component that
ends up in the executables, with its copyright and licence text: the model data from epson_print_conf (EUPL-1.2), the
D4 code ported from epson-usb (MIT), SharpSnmpLib, Microsoft.Data.Sqlite, System.Management (MIT), SQLitePCLRaw
(Apache-2.0) and the bundled .NET runtime (MIT). `build.sh` puts `LICENSE.txt`, `THIRD-PARTY-NOTICES.txt` and the
notices of the .NET runtime (`dotnet-THIRD-PARTY-NOTICES.txt`, taken from the runtime pack used for publishing) next to
the executables. A test fails if a package from the lock files is missing in the notices or a source file lacks its
SPDX header.
