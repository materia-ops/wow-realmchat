---
name: verify
description: Check a change to RealmChat by building it for net48, running the full test program against the Ollama stub, and looking at the running window in portable mode. Use before committing or shipping any change under src/ or tools/. Not for docs-only changes.
---

# Verify a wow-realmchat change

Merging a change under `src/` installs it on machines nobody is watching.
A change is verified when the test program passes on a fresh build and,
for anything visible, when you have seen the window.

This repo is public. Keep addresses, host names and site names out of
code, tests, screenshots and commit messages.

## Build

Run everything from the root of the checkout you changed. The projects
need a .NET SDK, version 8 or later. `dotnet --list-sdks` must print at
least one line: a machine can have `dotnet` with runtimes only, and then
every build fails.

```sh
dotnet build src/RealmChat -c Release -o out
dotnet build tools/Tests -c Release -o out-tests
```

With no SDK but with Docker, the SDK image builds both, since net48 comes
from a NuGet package. Where Docker lives in WSL, run this in a WSL shell
and give the checkout as `/mnt/<drive>/...`. A message that the project
file does not exist means the mount came up empty: use a checkout on
another drive.

```sh
docker run --rm -v "<checkout>:/src" -w /src mcr.microsoft.com/dotnet/sdk:8.0 \
  sh -c 'dotnet build src/RealmChat -c Release -o out && dotnet build tools/Tests -c Release -o out-tests'
```

The test project compiles the app's sources into itself. Rebuild it after
every edit under `src/`, or you test the old code.

## Test

The tests and the app run on Windows only. Compile the Ollama stub with
the compiler that ships with Windows, then run the tests. In PowerShell:

```powershell
& C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /out:out\ollama-stub.exe tools\OllamaStub\ollama-stub.cs
.\out-tests\RealmChat.Tests.exe
```

- A pass is exit 0 and a last line of `ALL TESTS PASSED (<count>)`. If
  you removed or changed tests, compare the count with the base:
  `git archive origin/main | tar -x -C <empty folder>` in Git Bash gives
  that tree without switching a checkout, and the same steps build it.
- The defaults find the stub and the fixtures when you run from the root.
  CI sets `REALMCHAT_TEST_STUB` and `REALMCHAT_TEST_FIXTURES` to the same
  paths.
- The tests use a temporary home and the stub, and touch no installed
  copy and no scheduled task. They are built not to end a real Ollama:
  clean-up ends only the stub, the one call to the app's `Stop()` runs
  only while the tests' own child is alive, and the run fails if a
  stand-in process named `ollama` is gone at the end. Where a real one is
  serving, still check first (`Get-Process ollama*`) and ask: the stand-in
  shows up there too, for up to ten minutes after an aborted run.

## By what changed

- **Near the update path** (`SelfUpdater.cs`, `ReleaseKey.cs`,
  `release-key.pub`, `release.yml`): verification stays intact, and each
  failure has a test: bad signature, tampered manifest, hash mismatch
  (which is also what a truncated download produces). Nothing tests the
  download and swap in `Run()` today, so a change there must add a test
  of the failure it could cause (`REVIEW.md`). The fixtures
  in `tools/Tests/fixtures` are signed
  with the real release key, so you cannot make new signed ones. If a
  test needs one, stop and say so.
- **A new Ollama endpoint or command**: extend
  `tools/OllamaStub/ollama-stub.cs` in the same change and rebuild it.
- **Anything visible**: look at the window, below.
- **A new test**: add it to `tools/Tests/TestProgram.cs` and call it from
  `Main`. There is no test framework to discover it.

## Look at the window

`REALMCHAT_HOME` puts the app in portable mode: it installs into that
folder and registers no scheduled task or Start Menu entry. Never start a
local build without it. Set it in the same call that starts the app,
because an agent's next shell call does not keep it. This script does
that, saves a picture of the app's window alone, stops the app and prints
its log. Save it outside the repo:

```powershell
# look.ps1 <RealmChat.exe> <empty folder outside the repo> [-Setup]
param([string]$Exe, [string]$Dir, [switch]$Setup)
$env:REALMCHAT_HOME = Join-Path $Dir 'home'
New-Item -ItemType Directory -Force $env:REALMCHAT_HOME | Out-Null
if (-not $Setup) { Set-Content (Join-Path $env:REALMCHAT_HOME 'config.json') '{"setup_done":true}' }
$p = Start-Process $Exe -PassThru; Start-Sleep 5; $p.Refresh()
Add-Type -AssemblyName System.Drawing
Add-Type -Namespace W -Name U -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
public struct RECT { public int L, T, R, B; }
'@
$r = New-Object W.U+RECT; [void][W.U]::GetWindowRect($p.MainWindowHandle, [ref]$r)
$b = New-Object Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
$g = [Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc()
[void][W.U]::PrintWindow($p.MainWindowHandle, $dc, 2); $g.ReleaseHdc($dc)
$b.Save((Join-Path $Dir 'window.png')); $p.MainWindowTitle
Stop-Process -Id $p.Id
Get-Content (Join-Path $env:REALMCHAT_HOME 'realmchat.log') -ErrorAction SilentlyContinue
```

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File <scratch>\look.ps1 <checkout>\out\RealmChat.exe <scratch>\run
```

- The subtitle reads `dev` on a local build, and self-update is off.
- `-Setup` with a new folder shows the first-run window instead. That
  window displays this machine's network, so never put a picture of it in
  a PR. The main window can too: where the app's firewall rule exists,
  its health row lists the subnets. Check every picture for one before
  it goes in a PR.
- Opening the window is not passive. If an Ollama server answers on the
  default port the app takes it over, and loads the model if it is not
  loaded. Check for one first (`Get-Process ollama*`), and ask before
  you open the window on a machine where one is serving.
- The window logs a line as soon as it opens, so text for an empty or
  passing state may never show. Say that you could not see it, and check
  the code that draws it.
- Do not press **Start chat**, **Fix problems** or **Clean up**. They act
  on this machine: the first starts a real Ollama, the second asks for
  elevation and changes machine settings.
- If a copy is already running, the new one only shows a message box with
  the same title. If you did not start that copy, ask before you close it:
  it may be in use.

## What you cannot check here

A signed release, an update on an installed client, and the chat with a
real model. The release workflow and the fielded machines are the only
places those run.

## Report

Say what you ran and what it showed: the build result, the test count,
and what you saw in the window. Say whether the change touches the update
flow, which the PR body must state, and whether it touches `src/`,
`VERSION` or `release.yml`, because merging those publishes a release. If
a check could not run, say that: a check you did not run is not a pass.
