# UE Build Monitor

**English** · [Simplified Chinese](README.zh-CN.md)

A Windows tray app that automatically shows Unreal Engine build progress. Each active build gets a small card in the bottom-right corner of your screen, so you can follow the current action and estimated time remaining without switching away from your editor.

## Quick start

On 64-bit Windows 10 or 11 with .NET Framework 4.8, open PowerShell in the repository root and run

~~~powershell
.\build.ps1
.\UEBuildMonitor.exe
~~~

Once built, you only need to copy `UEBuildMonitor.exe` to another compatible PC. Double-click it once, then build as usual. No engine path or build command changes are required. Launching it again keeps the existing instance running.

## Controls

Progress cards appear without taking focus. By default, the app uses Simplified Chinese when the Windows display language is Chinese and English otherwise. Right-click the tray icon and choose **Language** to switch between **Follow system**, **English**, and **Simplified Chinese**. The change applies immediately to active cards and is saved for your Windows account.

| Action | Result |
| --- | --- |
| Click **×** | Hide that build’s card. The build continues. |
| Double-click the tray icon | Restore hidden cards. |
| Double-click a card | Open its log in Notepad, if available. |
| Right-click the tray icon | Show progress, open the latest log, toggle launch at sign-in, or quit. |

**Launch at sign-in** is off by default. It uses the current user’s Run registry key. Turn it off before moving or deleting the executable.

Cards disappear after 4 seconds on success or 12 seconds otherwise. The percentage counts completed actions. The time estimate uses average throughput, so a long link step can skew it.

## What it tracks

The monitor detects **UnrealBuildTool.exe** and **UnrealBuildTool.dll** hosted by **dotnet** in the current Windows session, including builds started by an IDE, Build.bat, UAT, or Live Coding. It skips project generation, queries, and clean operations. Standalone shader compilation, cooking, packaging progress, and processes on remote machines are outside its scope.

For BlueKing (BK) builds, the monitor matches the build to its bk-ubt-tool child process and reads the corresponding INFO log in `%USERPROFILE%\.bk_dist\logs`. **Sent** tracks dispatched actions, including those still running. **Done** and the percentage track completed actions. BK writes its log in batches, so updates can trail the console by a few seconds. UnrealBuildTool still determines the final result.

The monitor checks these log locations in order when available.

1. The path passed with `-Log`. Relative paths are resolved against `Engine\Source` when the engine root is known.
2. Source builds — `Engine\Programs\UnrealBuildTool\Log.txt`
3. Installed builds — `%LOCALAPPDATA%\UnrealBuildTool\Log.txt`

If progress is unavailable, the card shows elapsed time. When the process exits, the monitor checks the log result or exit code. Use separate logs for concurrent builds. Shared logs, restricted process access, or builds shorter than the idle polling interval (about 0.85 seconds) can lead to missed or inaccurate updates.

## Development

Quit the tray app before rebuilding with `.\build.ps1`. Run `.\test.ps1` to test log parsing and two simultaneous builds. The tests write simulated logs to a temporary directory. To replay successful builds, pass their log paths as arguments.

~~~powershell
.\test.ps1 "C:\Logs\Editor.txt" "C:\Logs\Game.txt"
~~~
