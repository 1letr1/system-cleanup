# System Cleanup

A program for Windows 10 and 11 that finds junk files on your computer and removes the ones you select.

## Download

Get `SystemCleanup.exe` from the [latest release](https://github.com/1letr1/system-cleanup/releases/latest) and run it. Nothing needs to be installed. The file is not signed, so Windows may show a warning on the first start.

## What it finds

| Category | Selected by default | Condition |
| --- | --- | --- |
| Temporary app files | yes | unchanged for 3 days |
| Cache of Chrome, Edge, Firefox, Opera, Brave and Yandex Browser | yes | the browser is closed |
| Crash reports | yes | older than 1 day |
| Recycle Bin | no | |
| Graphics cache and Steam shaders | no | |
| pip, npm and NuGet cache | no | older than 1 day |
| exe and msi installers in Downloads | no | older than 90 days, moved to the Recycle Bin |
| Temporary Windows files | no | unchanged for 3 days, needs administrator rights |
| Windows update downloads | no | older than 30 days, needs administrator rights |

Everything except installers is deleted right away and does not go to the Recycle Bin.

A ring chart for each drive shows what its junk consists of. Point at a segment or a row to see the drive and the largest files. The filter at the top narrows everything down to one drive, and the button then cleans only that drive.

## What it does not do

- Does not touch passwords, history, cookies or personal documents, and does not clean the registry
- Does not follow links to other folders
- Does not delete a temporary folder that contains a recent or open file
- Does not send anything over the internet

## Autostart

Tick "Check when the computer starts". Half a minute after you sign in, the program checks the categories that are selected by default. If more than 500 MB has piled up, it shows a notification. Otherwise it closes.

With "Clean browser cache, temporary files and reports right away" ticked, it also deletes the cache of closed browsers, old temporary files and crash reports on its own. It never cleans the Recycle Bin, Downloads or the other categories automatically.

## Languages

The interface follows the Windows language: English, Russian, Ukrainian, German, French, Spanish, Portuguese, Italian, Polish, Turkish, Chinese and Japanese. Any other language falls back to English. To choose a language yourself, start the program with `SystemCleanup.exe --lang=de`.

Translations are in `src/Languages`. Corrections are welcome.

## Building

You need the [.NET SDK 9](https://dotnet.microsoft.com/download/dotnet/9.0).

```powershell
dotnet publish src -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

The finished program is `publish\SystemCleanup.exe`. It runs without installing .NET.

Tests:

```powershell
dotnet test tests
```
