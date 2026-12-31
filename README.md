# HardwareStatsViewer

A Windows overlay that shows CPU, memory and GPU usage, now and over the last hours, days or
weeks. It takes a reading every second and keeps all of them in log files. Disk and
temperatures are planned.

<img src="docs/overlay.png" width="558" alt="The overlay: meters for CPU, memory and GPU, and their history">

- **C** is CPU, **M** is memory and **G** is the GPU: its busiest engine, as in Task Manager.
- **GPU engines** are parts of the GPU that work at the same time, such as 3D (`3D`), copy (`CP`),
  video decode (`VD`) and video processing (`VP`). A gray line means idle.
- **White mark on a meter:** the average of the last hour.
- **Top right corner:** the program that used the most CPU over the last 5 seconds.
- **History:** the last minute is drawn evenly. Before that, time gets squashed the older it
  is. Each column shows its highest second, so a short spike stays visible for weeks.
- **Gaps:** the PC or the overlay was not running.

## Install

Needs 64-bit Windows; tested on Windows 11. Run this in PowerShell:

    irm https://raw.githubusercontent.com/brunoalonso/HardwareStatsViewer/main/install.ps1 | iex

It installs the latest release in `%LOCALAPPDATA%\HardwareStatsViewer` and starts the overlay. It
does not need administrator rights.

**Update:** run the same command again. The log and settings stay.

**Another folder:** download `HardwareStatsViewer.zip` from
[Releases](https://github.com/brunoalonso/HardwareStatsViewer/releases), unpack it where it will
stay, and start `HardwareStatsViewer.exe`. Windows may warn that the file is not signed.

**Remove:** run this in PowerShell. It asks before deleting your log and settings.

    irm https://raw.githubusercontent.com/brunoalonso/HardwareStatsViewer/main/uninstall.ps1 | iex

## Using the overlay

Clicks pass through it, so everything is controlled from its tray icon:

- **Bars and graphs:** any mix of CPU, memory and GPU
- **GPU engines:** which engines the four lines of the GPU graph show
- **Show GPU shared memory:** paints the part of the memory that the GPU uses in yellow. The
  total stays the same. It is always at least one dot, so a small part looks larger than it is
- **Graph range:** 1 hour to 5 weeks
- **Width:** narrow to extra wide
- **Move:** drag the overlay once, and it locks in place again
- **Snap to edges:** line up with the screen edges and the taskbar while dragging
- **No transparency:** solid black background, which overrides the two settings below
- **Opacity** and **Background:** how much of the desktop shows through
- **Hide during full-screen apps**
- **Start with Windows**
- **Open log folder:** also shows how much space the log takes

`Ctrl+Alt+T` shows or hides the overlay. Readings are also recorded while it is hidden.

## Log and settings

Everything is in `%USERPROFILE%\.hardware-stats-viewer`, and nothing leaves your PC.

- **`log`** has one file per day, with a line of JSON for every second: total CPU, each
  logical processor, memory, each GPU engine, and the programs that used the most of each. Other tools
  can read it; see [Log format](docs/log-format.md). Files are never deleted, and a full day
  takes about 34 MB on a PC with 12 logical processors and 13 GPU engines.
- **`settings.json`** has the settings from the menu, and a few that can only be changed
  there: `Font`, `FontSize`, and `GraphColumns` for any width from 30 to 200 characters. Exit
  the overlay before you edit it.

## Development

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). To build and run:

    dotnet build windows -c Release
    windows\bin\Release\net10.0-windows\HardwareStatsViewer.exe

Give it another folder to keep test data apart from your own log and settings. It can run
next to the normal one:

    windows\bin\Release\net10.0-windows\HardwareStatsViewer.exe C:\some\folder

To build the single file that a release contains, into `Runtime`, which Git ignores:

    powershell -ExecutionPolicy Bypass -File windows\publish.ps1

Pushing a tag such as `v1.0` builds and publishes a release. How the program works, and why,
is in [Design](docs/design.md).

## Disclaimer

This is a personal project. It is not affiliated with or endorsed by Microsoft or any other
company. All names belong to their owners.

## License

Released under the [MIT License](LICENSE). Copyright © 2026
[Bruno Alonso](https://brunoalonso.com).
