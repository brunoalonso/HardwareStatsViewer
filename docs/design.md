# Design

Updated 2026-12-29.

    Windows -> Sampler -> Recorder -> History (memory) -> overlay
                                  \-> Log (files)

As few parts as possible: one program, plain text files, no database and no service. Each
second is read once; the overlay draws it from memory, never from the log.

| File in `windows` | What it does |
|---|---|
| `Sampler.cs` | Reads CPU, memory and processes from Windows, and the rest from `Gpu.cs` |
| `Gpu.cs`, `PdhCounter.cs` | Read the GPUs from the performance counters of Windows |
| `Recorder.cs` | Takes a reading every second, and loads old ones from the log |
| `Log.cs` | The only place that knows the log format |
| `History.cs` | The readings that the graph needs, in memory |
| `TimeAxis.cs` | Divides the time of the graph into columns |
| `TerminalView.cs`, `Theme.cs` | Draw the overlay |
| `Overlay.cs`, `Tray.cs`, `Native.cs` | The window, its menu, and Windows functions |
| `Settings.cs` | Loads and saves the settings |

## Readings

- **CPU** is processor time, which Task Manager also shows since 2025. The other option, the
  "Processor Utility" counter, also counts clock speed and can go over 100%.
- **Processes** come from one call that returns all of them, without administrator rights.
  It took about 4 ms for 284 processes. Processes with the same name count as one program.
- **Program memory** is the private working set, as in Task Manager. Shared memory would be
  counted once for every process.
- After a pause of more than 5 seconds, such as sleep, counting starts again.

## Log

One JSON line per second, one file per day, kept forever. See [Log format](log-format.md).

- Everything is recorded from the start, even what the overlay does not show, because it
  cannot be recovered later.
- Memory is stored in MB. The percentage can be calculated from it, but not the other way
  around.
- Lines are written every 10 seconds and on exit, so a crash loses 10 seconds at most.
- Only the days in the selected range are loaded, newest first, in the background. Five full
  weeks (430 MB) took about 4 seconds.

**Decided against for now:** binary files. They would be 3 to 4 times smaller and faster to
read, but text is easier for other tools, and loading is fast enough.

## Graph

- **Height is the highest second of a column, never an average.** Old usage is squashed
  sideways, but a spike keeps its height for as long as the range reaches.
- **The last minute is linear:** one second per dot, or two at the narrow width.
- **Older time** goes on at the same pace and then slows down, close to a logarithmic scale,
  so that the whole range fits.

Each column covers a block of time that is fixed on the clock: 1, 2, 4, 8, 15 or 30 seconds,
then 1, 2, 4... minutes. Once a block is complete, its value never changes; it only moves to
the left. Columns measured back from now would be simpler, but readings then hop between
neighboring columns every second and the graph wobbles.

Because the graph ends on a whole block, the range is approximate: 24 hours can be 23.5 or
25.7.

The last hour is kept in memory in seconds, and the 5 weeks before it in minutes. That is
enough, because blocks older than an hour are normally whole minutes.

## GPU usage and memory

Windows has counters for GPUs of any maker, and they need no administrator rights:

| Reading | Counter |
|---|---|
| Usage, per program and engine | `GPU Engine(*)\Utilization Percentage` |
| Memory per GPU | `GPU Adapter Memory(*)\Dedicated Usage` and `Shared Usage` |
| Memory per program | `GPU Process Memory(*)` |

Read them with PDH (`PdhAddEnglishCounter`). The older .NET counter class did not find them,
and WMI took more than 30 seconds.

**Usage:** a GPU has several engines that work at the same time, each with its own 0 to 100%.
The value to show is the **busiest engine**, as Task Manager does. A sum could go over 100% and
means nothing. A full engine does not mean a full GPU: a video export can fill the video engine
while 3D is almost free.

There is one value per program and engine, with a name such as
`pid_1234_luid_0x00000000_0x00014934_phys_0_eng_3_engtype_VideoProcessing`. Add up the programs
on each engine first, then take the highest engine. The process ID also gives the top GPU
program.

Engines of an Intel Iris Xe, with the average over 12 seconds while a browser played videos:

| Task Manager | `engtype` | Usage |
|---|---|---|
| 3D | `3D` | 9.1% |
| Copy | `Copy` | 0% |
| Video Decode, Video Decode 1 | `VideoDecode`, two engines | 5.8% and 3.0% |
| Video Processing | `VideoProcessing` | 11.4% |
| Overlay | `LegacyOverlay` | 0% |
| Engine, 1 to 6 | empty, seven engines | 0% |

- 3D alone is not enough: here the busiest engine was Video Processing.
- Tell engines apart by their number (`eng_3`), because types can repeat or be empty.
- One reading returned 416 values and took about 1 ms, so every second is fine.

**Shared memory is system RAM**, so it is already in the memory graph. Tested on a laptop with
Intel Iris Xe, by taking and freeing known amounts:

| Taken | Shared usage rose by | System RAM rose by |
|---|---|---|
| 512 MB | 500 and 518 MB | 545 and 399 MB |
| 1024 MB | 1010 and 1044 MB | 947 and 973 MB |
| 2048 MB | 2052 MB | 2011 MB |

Other programs explain most of the difference in RAM. Most of the GPU memory also counted
toward the private memory of the program that took it, so `topMem` includes it. The limit for
shared memory is about half of the RAM; it is not reserved.

The overlay can paint this part of the memory yellow, and the log has it as `gpuShared`.

**Dedicated memory is not in the memory graph.** It is on the graphics card, or in RAM that is
set aside for the GPU at startup and that Windows does not count as usable.

**Which GPU is which:** the counters contain an ID (`luid`) for each GPU. DXGI lists the same
IDs, and says which one is only software; that one is left out. More than one real GPU is
handled, but not tested yet.

**In the log,** every engine is saved every second, also at 0%, so that any engine can be shown
later with its past. The usage of the GPU itself is not saved, because it is just the highest
engine. This doubled the log, to about 34 MB a day.

**In the overlay,** the user chooses four engines, drawn as two mirrored pairs. A line at 0% is
gray, so that idle looks different from a low value.

**Not done yet:** dedicated memory. Show it only with about 1 GB or more; otherwise it repeats a
part of the memory bar. DXCore can tell if a GPU is integrated (`IsIntegrated`), but the size is
enough for this. Some integrated GPUs have a few GB set aside.

## Ideas for later

Disk, processes, power, temperatures and fan speed. Also show the top GPU program, which is
already in the log.

### Power

Windows has a counter for the power of the processor chip, `\Energy Meter(*)\Power`, in
milliwatts. It needs no administrator rights and can be read with `PdhCounter`. Tested on a
laptop with an Intel i5-1345U, in watts:

| Part | Instance | Normal use | All processors busy | Video in a browser |
|---|---|---|---|---|
| Whole chip | `RAPL_Package0_PKG` | 5.4 to 5.9 | 28.9 | 11.7 |
| All CPU cores together | `RAPL_Package0_PP0` | 2.4 to 2.5 | 25.6 | 7.2 |
| Integrated GPU | `RAPL_Package0_PP1` | 0.03 | 0.03 | 0.21 |
| RAM | `RAPL_Package0_DRAM` | 0 | 0 | not checked |

- Not every PC has this counter, and the parts can differ. Leave out what is missing.
- RAM showed 0 here, so it is not measured.
- The GPU value may not include all of the video work: the rest of the chip also used about 1 W
  more during the video. Do not show it as the cost of the GPU.
- There is no value per core. Dividing the total by usage would be wrong, because fast and
  efficient cores use different power, and clock speed matters too.
- It is not the whole PC: screen, SSD and Wi-Fi are not included. On battery,
  `CallNtPowerInformation` should give the total; it was 0 while plugged in.
- `\Power Meter(*)\Power` exists too, and gave the same values here.

**Plan**

- Log three values in watts: `powerChip`, `powerCpu` and `powerGpu`. That is about 4 MB a day.
- Show the watts of the whole chip at the end of the C line, where the M line has its GB.

### Temperature and fan speed

Not tested yet; check each point before building on it. Windows has no standard way to read
either of them, and what works depends on the hardware:

| Source | What it gives | What it needs |
|---|---|---|
| Windows | A "thermal zone" temperature, sometimes SSD temperature, and GPU temperature and fan speed on some graphics cards | No driver, usually no administrator rights |
| The PC maker (Dell, HP, Lenovo...) | On some models, fan speed and temperatures through the maker's own WMI interface | Varies by model; may need administrator rights or the maker's software |
| A hardware driver | CPU temperature per core, and fan speed on many desktops | A driver and administrator rights |

- The real CPU sensors are inside the processor, and only a driver can read them.
- The thermal zone barely changes on many PCs, or measures another spot. Compare it with CPU
  load to see if it is useful.
- In laptops, a small chip that every maker programs differently controls the fan. Even a
  driver often cannot read it, so the maker's interface is the best chance.
- For the driver, use
  [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) instead
  of our own code. Check which driver it uses first: antivirus programs flag the older one,
  WinRing0. Newer versions should use PawnIO.

**Plan:** use what Windows offers by default, so that the overlay needs no administrator
rights. The driver can be an optional extra. Sensors that are not available are not shown.

Task Manager shows no temperature for the Intel Iris Xe, so Windows does not have one for every
GPU.

**Next step:** check, without installing anything, what a real PC offers through Windows and
its maker.
