# Performance

Initial smoke-test sample on the development PC, Windows 11 x64, Release, unpackaged, framework-dependent. The app was idle for roughly 10 seconds after launch. This is a single diagnostic sample, not a benchmark.

| Metric | Observed sample | Budget / status |
|---|---:|---|
| Working set | 133.4 MB | No fixed target |
| Private bytes | 150.9 MB | Fails <100 MB target |
| CPU | 0.73 CPU-seconds during the short observation window | Insufficient to establish the five-minute idle mean |

A subsequent five-second Release startup smoke sample measured 138.5 MB working set and 151.6 MB private bytes. It confirms the memory target remains unmet; it is not a controlled benchmark.

Targets remain:

| Metric | Budget | Status |
|---|---:|---|
| Process start to visible dock, p95 | <1.0 s | Not measured |
| Idle CPU, five-minute mean | <1 % | Not measured |
| Idle private bytes after ten minutes | <100 MB | Exceeded in initial short sample; optimize |
| UI frame rate | 60 FPS at 60 Hz | Not measured |
| Continuous idle polling | None | Verify during profiling |

Record machine specifications, Windows build, app version, cold/warm status and measurement method with every result.
