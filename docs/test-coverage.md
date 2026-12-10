# Building, testing and test coverage outside Windows

Status: 2026-12-10. Findings from experiments; nothing of this is wired into `build.sh` or the CI yet (see
[Next steps](#next-steps)).

## Summary

| | Windows (`csc.exe`, `build.sh`, as today) | Linux, .NET SDK 10 targeting `net48` | Linux, .NET SDK 10 targeting `net10.0` |
|---|---|---|---|
| Build `InkReset.exe` | yes | **yes, tried** | – (the app is WinForms on .NET Framework) |
| Run the unit tests | yes, 48 of 48 | no (.NET Framework only runs on Windows) | **44 of 48, tried** |
| Measure test coverage | only with an extra tool | no | possible (coverlet, dotnet-coverage), not tried yet |
| Start the user interface | yes | no | no |

The Windows build with `csc.exe` stays the reference: it is what users get, and its tests are binding.

## Why InkReset has no coverage numbers today

[ADR-001](arc42/chapters/09_architecture_decisions.adoc) builds with the `csc.exe` that ships with Windows (.NET
Framework 4.x, C# 5): no SDK, no Visual Studio and no NuGet packages to build, and a small executable that runs on every
Windows 10/11 without installing anything. The price is the tooling:

- there is no project file (`.csproj`); `build.sh` calls `csc.exe` directly;
- there is no test framework; `tests/Tests.cs` brings its own small runner (`InkResetTests.exe`);
- coverage tools either rewrite the compiled code or attach to the running process, and expect a setup we do not have.

| Tool | Why it does not fit the Windows build |
|---|---|
| coverlet | Hooks into `dotnet test` and an SDK-style project. |
| dotnet-coverage (Microsoft) | Needs the .NET SDK on Windows. Microsoft says it also covers .NET Framework processes; not tried with InkReset. |
| OpenCover | Made for .NET Framework, but archived and no longer maintained. |
| AltCover | Works with .NET Framework, but is one more tool to install just for one number. |
| dotCover, Visual Studio Enterprise | Paid. |

## Building and running are different things

**Building** only needs a *description* of .NET Framework: which classes and methods exist. The NuGet package
`Microsoft.NETFramework.ReferenceAssemblies` contains exactly that (signatures, no code). The .NET SDK reads it on any
platform, which is also how `tools/lint.sh` checks the code in WSL.

**Running** a test executes the code, so the real implementation must be there:

| What the code does | Where the real thing comes from | On Linux? |
|---|---|---|
| start a program built for `net48` | .NET Framework 4.x, part of Windows | no |
| store the history | `winsqlite3.dll` from Windows | no |
| show the disclaimer and the help page | WinForms, drawing Windows windows | no |
| find printers set up in Windows | WMI, a Windows service | no |

The .NET 10 in WSL is the *other* .NET line (the cross-platform successor). It can compile *for* .NET Framework, but it
cannot *run* .NET Framework. Mono, a re-implementation of .NET Framework for Linux, could run some of it; it is not
installed here and would be a second, incomplete runtime.

The way out for unit tests is not to run the `net48` test executable on Linux, but to **compile the same tests for
`net10.0`**. Most of them only test logic and do not care which .NET runs them.

## Experiment 1: building `InkReset.exe` on Linux

A throwaway SDK-style project in WSL (`net48`, `WinExe`, `LangVersion 5`, the reference assemblies from NuGet,
`ApplicationIcon`, `ApplicationManifest`, the epson-usb files as `EmbeddedResource` with the same logical names as in
`build.sh`) built `InkReset.exe` with 0 warnings and 0 errors. Started on Windows with
`--accept-risk --fake-printer --autoconnect`, it behaved exactly like the `csc.exe` build.

Caveats if this is adopted:

- `tools/MakeIcon.cs` draws the icon with GDI+ (Windows). A pure Linux build would need `InkReset.ico` committed.
- Two build definitions (`build.sh` and the project file) would have to be kept in step.

## Experiment 2: unit tests on Linux with .NET 10

A throwaway project targeting `net10.0` compiled `Core.cs`, `Snmp.cs`, `UsbPython.cs`, `History.cs`, `Lang.cs`,
`Messages.cs`, `SimulatedPrinter.cs` and `tests/Tests.cs` unchanged. One shim was needed: `UsbPython.cs` uses
`System.Web.Script.Serialization.JavaScriptSerializer`, which does not exist in .NET 10; a small replacement based on
`System.Text.Json` stood in for it.

Result: **44 passed, 4 failed, USB skipped.** The failures are exactly the tests that need Windows:

| Test | Why it fails on Linux |
|---|---|
| `BackupTests.TestVerlaufInSqlite`, `BackupTests.TestVerlaufErweitertAlteDatenbankUndSpeichertZustand` | `winsqlite3.dll` |
| `GuiContentTests.TestHaftungsausschlussVollstaendig`, `GuiContentTests.TestHilfeAnleitungZuerstHaftungsausschlussUnten` | load the WinForms `InkReset.exe` |
| `UsbTests.TestUsbUeberPythonLesenSchreibenTemporaererReset` (skipped) | looks for the Windows Python |

Everything else passed on Linux: SNMP encoding and parsing, status block, writing with read-back, device change
detection, temporary reset without retry, backup files, data folder, language, messages and the simulated ET-4800.

Caveat: .NET 10 is not .NET Framework. Number formats, encodings or small API differences can behave differently, so a
green Linux run is a strong signal, not a replacement for the Windows run in `build.sh`.

## Local .NET SDKs (WSL)

| Version | Installed by | Location | Used by |
|---|---|---|---|
| SDK 10.0.405 | dotnetup (via the VS Code C# extension, 2026-12-10) | `~/.local/share/dotnetup/dotnet`, hooked into `~/.bashrc` and `~/.profile`, sets `DOTNET_ROOT` | interactive terminals, VS Code |
| SDK 10.0.115 | apt (`dotnet-sdk-10.0`) | `/usr/lib/dotnet` | shells that do not read `~/.bashrc` |

`tools/lint.sh` passes with both. The CI uses `setup-dotnet` with `10.0.x`, i.e. the newest SDK 10 feature band, which is
closer to 10.0.405. Two SDKs side by side can make lint results differ when a newer analyzer adds a rule.

## Next steps

Proposed, not decided:

1. **Linux test project:** add a `net10.0` test project under `tools/` that compiles the core sources and
   `tests/Tests.cs`. Solve the JSON dependency in `UsbPython.cs` so it compiles on both targets (instead of a shim),
   and let the four Windows-only tests skip themselves with a clear message on non-Windows platforms.
2. **`tools/test-linux.sh`** runs those tests with a coverage report (coverlet or dotnet-coverage) and becomes a CI job
   on `ubuntu-latest`. Coverage then covers the core, which is where it matters most. The Windows job with
   `build.sh` stays the binding test run.
3. **Pin the SDK:** a `global.json` with SDK 10 and `rollForward: latestFeature`, so nobody picks up SDK 11 by accident.
   Optionally remove the apt SDK (`sudo apt remove dotnet-sdk-10.0`) and document dotnetup in the README instead.
4. **Optional:** a CI job that builds `InkReset.exe` on Linux as a quick compile check (needs the icon committed).
5. Update README, arc42 (chapter 8 testing, possibly an ADR) and this page once decided.
