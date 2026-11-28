# Performance

Initial smoke-test sample on the development PC, Windows 11 x64, Release, unpackaged, framework-dependent. The app was idle for roughly 10 seconds after launch. This is a single diagnostic sample, not a benchmark.

| Metric | Observed sample | Budget / status |
|---|---:|---|
| Working set | 133.4 MB | No fixed target |
| Private bytes | 150.9 MB | Fails <100 MB target |
| CPU | 0.73 CPU-seconds during the short observation window | Insufficient to establish the five-minute idle mean |

A subsequent five-second Release startup smoke sample measured 138.5 MB working set and 151.6 MB private bytes. It confirms the memory target remains unmet; it is not a controlled benchmark.

On Windows 11 Home build 26200 with an Intel Core i5-13500, a Release x64 framework-dependent build at commit `a8b8ead` produced a 0.66-second visible-Dock observation and 145.8 MiB private bytes after approximately eight seconds. This was a warm, single short script check, not a startup percentile or ten-minute memory measurement. A separate ten-minute attempt ended during warmup; no five-minute CPU mean or ten-minute memory result is available from it.

On the same machine, an unpackaged Release x64 build at commit `ee72fa8` was measured with `scripts/measure-idle.ps1`: one warm startup took 0.68 s to a visible Dock, followed by five minutes of warmup and a 300.0-second idle sample. Mean CPU was 1.01% of one logical core (3.031 CPU-seconds); at the end, private bytes were 149.0 MiB and working set 145.6 MiB. This single run exceeds both the <1% CPU and <100 MB private-memory budgets; it is not a startup percentile or a multi-run benchmark.

After tray and hotkey integration, an unpackaged Release x64 build at commit `fb0cf07` was measured with `scripts/measure-idle.ps1`: one warm startup took 0.58 s to a visible Dock, followed by five minutes of warmup and a 300.0-second idle sample. Mean CPU was 1.10% of one logical core (3.313 CPU-seconds); at the end, private bytes were 164.2 MiB and working set 175.7 MiB. This single run exceeds both the <1% CPU and <100 MB private-memory budgets and shows a higher private/working-set result than the earlier ee72fa8 sample. It is not a startup percentile or a multi-run benchmark.

For a separate diagnostic at commit `ee72fa8`, `dotnet-gcdump` reported about 0.93 MiB of live managed objects after a forced collection at roughly 15 seconds; process private bytes were 145.0 MiB before collection and 147.1 MiB afterwards. Collection itself adds overhead. The .NET 10 tool warned that its lossy buffering can produce an incomplete dump, so this is not a complete managed/native attribution and does not establish a memory-saving opportunity. The diagnostic process exited normally and the temporary dump was deleted.

Targets remain:

| Metric | Budget | Status |
|---|---:|---|
| Process start to visible dock, p95 | <1.0 s | Not measured |
| Idle CPU, five-minute mean | <1 % | 1.10% in the latest single sample; optimize and remeasure |
| Idle private bytes after ten minutes | <100 MB | 164.2 MiB in the latest single sample; optimize |
| UI frame rate | 60 FPS at 60 Hz | Not measured |
| Continuous idle polling | None | Verify during profiling |

Record machine specifications, Windows build, app version, cold/warm status and measurement method with every result.

## Idle-path code scan

The timer and metrics paths in `DockWindow`, `IslandWindow`, `SystemMetricsService` and `CountdownTiming` were reviewed for .NET allocation patterns. Counts below cover those four files, including their cold paths:

- `IndexOf`, `Substring`, `StartsWith`/`EndsWith`, culture-changing case conversions, chained replacements, `params`, character LINQ, new lists/dictionaries and culture-specific comparers: 0 each.
- `Contains`: 4 collection/data-package checks, not string comparisons. `Select`/`Where`/`Cast`/`Take`/`Aggregate`: 1, during pinned-app removal rather than idle. `ToArray`: 1, during Shelf dragging.
- `async void`: 12 UI event handlers. Synchronous task waits, regex, JSON and HTTP client patterns: 0. Leaf classes sealed: 3 of 3; static dictionaries and frozen dictionaries: 0 each.
- No hot-path micro-optimization was justified by this scan. CPU and RAM widgets currently sample on a two-second dispatcher timer while visible; expanded Island Stats samples every second. With only the clock enabled, the Dock schedules the next minute boundary instead. The no-continuous-polling goal is not yet met for metrics.

This scan does not identify the cause of the private-memory overage. Profile and benchmark proposed changes rather than assuming small allocation changes will resolve it.

| Severity | Count | Top issue |
|---|---:|---|
| Critical | 0 | None identified in the scanned paths |
| Moderate | 0 | None identified in the scanned paths |
| Informational | 1 | Periodic UI metric sampling remains incompatible with the no-continuous-polling goal |

This AI-assisted scan is not exhaustive and may miss issues or contain false positives; verify conclusions through profiling and review.
