# Log format

One file per day, named after the local date, such as `2026-12-28.jsonl`. Each line is a JSON
object with the readings of one second:

    {"t":1798484400,"cpu":14.2,"cores":[22.1,8.4,31,12.6],"memUsed":19866,"memTotal":32460,"gpuShared":910,"topCpu":["chrome",6.3],"topMem":["chrome",3120],"gpuEngines":{"3D":9.1,"Copy":0,"Video Decode":5.8,"Video Processing":11.4},"topGpu":["opera",11.4]}

| Field | Meaning |
|---|---|
| `t` | Time in Unix seconds (UTC) |
| `cpu` | Usage of all processors together, in percent |
| `cores` | Usage of each logical processor in percent, in the order of Windows |
| `memUsed`, `memTotal` | Physical memory in use and installed, in MB (1024 × 1024 bytes) |
| `gpuShared` | The part of `memUsed` that the GPUs use, in MB. Missing in older lines, and on PCs where Windows does not report it |
| `topCpu` | The program that used the most CPU, and its share of the total CPU in percent |
| `topMem` | The program that used the most memory, and how much in MB, without shared memory |
| `gpuEngines` | Usage of each GPU engine in percent, including those at 0. The highest one is the usage of the GPU, as in Task Manager. Engines of a second GPU start with `GPU 1` |
| `topGpu` | The program that used one GPU engine the most, and how much of it in percent |

- Processes with the same name count as one program. Names have no `.exe`.
- CPU usage is processor time, as in Task Manager since 2025.
- A second without a line was not recorded: the PC was off or asleep, or the program was not
  running.
- Lines are written every 10 seconds, and when the program exits.
- A line can be cut off after a power failure. Skip lines that are not valid JSON.
- `gpuEngines` and `topGpu` are missing in older lines, and on PCs where Windows does not report
  them.
- More fields can be added later. Ignore the ones you do not know.
