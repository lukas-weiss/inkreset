# Why InkReset does not measure test coverage (yet)

Short answer: it is a **tooling incompatibility**, not a problem in the code. The coverage tools of today expect a
setup that InkReset deliberately does not have.

## How InkReset is built

[ADR-001](arc42/chapters/09_architecture_decisions.adoc) decided to build with the `csc.exe` that ships with Windows
(.NET Framework 4.x, C# 5):

- no SDK, no Visual Studio and no NuGet packages to build;
- a small executable that runs on every Windows 10/11 without installing anything;
- no project file (`.csproj`); `build.sh` calls `csc.exe` directly;
- no test framework: `tests/Tests.cs` brings its own small runner, compiled into `InkResetTests.exe`.

## Where it does not fit

Measuring coverage means watching which lines run while the tests run. A tool either rewrites the compiled code
(instrumentation) or attaches to the running process (profiler API). Both need to fit the platform and the build.

| Tool | Why it does not fit here |
|---|---|
| coverlet | Hooks into `dotnet test` and an SDK-style project. InkReset has neither. |
| dotnet-coverage (Microsoft) | Needs the .NET SDK on **Windows**. Microsoft says it also covers .NET Framework processes; not tried with InkReset. |
| .NET SDK in WSL (used for linting) | Runs on **Linux**. It can read and check the code, but it cannot run a .NET Framework program with WinForms. |
| OpenCover | Made for .NET Framework, but archived and no longer maintained. |
| AltCover | Works with .NET Framework, but is one more tool to install just for one number. |
| dotCover, Visual Studio Enterprise | Paid. |

So there are three incompatibilities:

1. **Platform:** .NET Framework and WinForms only run on Windows; the SDK we have lives in WSL (Linux).
2. **Build:** modern tools assume `dotnet build` / `dotnet test` and a project file; we use plain `csc.exe`.
3. **Test runner:** tools integrate with xUnit, NUnit or MSTest; ours is a small runner of its own.

None of this is a bug. It is the price of "nothing to install to build or run".

## Options

1. **Measure only in CI (recommended once the repository is on GitHub).** The `windows-latest` runner already has the
   .NET SDK. A step could run `dotnet-coverage collect` around `InkResetTests.exe` and upload the report. Nothing
   changes on the developer PC. To be verified when the CI runs for the first time.
2. **SDK-style project targeting `net48`.** Full modern tooling (coverlet, `dotnet test`, analyzers), but building then
   needs the .NET SDK on Windows. This contradicts ADR-001.
3. **Move to modern .NET (8/10).** Better language and tools, but users need a runtime installed, or the executable
   becomes many times larger because the runtime is bundled. Not worth it for a small tool.

## Until then

The tests target the risky paths directly instead of chasing a percentage:

- writing to memory with read-back, and stopping when the device changes;
- the temporary reset is sent exactly once, never repeated automatically;
- broken or hostile printer replies (SNMP parsing, status block, backup files);
- the history database (transactions, older schema, locked or damaged file);
- the simulated ET-4800 (`src/SimulatedPrinter.cs`) end to end, unlocked and locked;
- texts in both languages, the disclaimer and the help page.
