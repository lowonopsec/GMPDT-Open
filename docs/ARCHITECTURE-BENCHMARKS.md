# GMPDT architecture benchmarks

From a clean repository checkout, with the pinned .NET SDK and Python 3.9+:

```sh
python scripts/benchmark-architecture.py --output /tmp/gmpdt-base --edges 2048 4096 --samples 25
```

Use a new output directory for each run. Windows users can use an ordinary local
path for `--output`. Run the same command and fixture settings in an isolated
candidate checkout. Avoid running measurements while CI builds or other
benchmarks are saturating the machine. Warm up three times per operation, repeat
each run, and inspect the raw samples before calling small changes real.
Increase to 100 or more samples for credible p99 comparisons.

The runner builds the portable Release profile, records the source commit,
tracked diff, OS, CPU and SDK, and emits JSON with operation definitions,
median/p95/p99, individual samples, managed allocations, GC pause sums and
process memory. The witness hash catches some output changes but does not
replace exact raster regression tests. Peak working set is process-wide;
resident bytes after each case are snapshots, not isolated native/GPU usage.
Use a clean checkout to ensure added source files are included in the recorded
revision. With `--skip-build`, you are responsible for the build provenance.

The default workload covers a 64-event brush stroke at two diameters, regional
and full layer compositing, metadata undo/redo across 24 layers, native project
save/load, a CPU box blur, and APNG import/export. The report lists each
workload's actual canvas size; the history, IO, blur and export fixtures are
bounded independently. Inputs are seeded or deterministic. For careful
stress testing, pass `--edges 4096 8192 12000` only on a machine that can spare
several GiB. Run one high-memory benchmark at a time.

A separate headless Skia capture records zoom, pan and edit-to-frame intervals
with two layers and a fixed 960×640 window. This includes dispatcher and
frame-capture overhead, not actual monitor presentation.

These are CPU/core and headless timing, not measurements of application startup,
physical input-to-display latency, GPU saturation or idle power. For display
benchmarks, log driver, renderer, OS, compositor, DPI, refresh rate and monitor
layout. Measure presentation timestamps separately from input callbacks and
CPU rendering. For cold startup, document what was actually cold (app process,
filesystem cache, or machine) and the first usable-window criterion. Do not
compare timings from different hardware or backend configurations.

## Architectural references

- [Krita Instant Preview](https://docs.krita.org/en/reference_manual/instant_preview.html)
  draws immediate feedback at lower resolution while the final full-resolution
  stroke is calculated. For GMPDT, first measure whether exact dirty-region
  rendering removes enough work; introduce an approximate preview only as a
  separate, explicitly measured experiment.
- [GEGL features](https://www.gegl.org/features.html) and [cache controls](https://www.gegl.org/environment.html)
  describe tiled storage and mipmap previews. A comparable GMPDT design would
  need incremental invalidation, a memory budget, and explicit handling of
  effects that sample beyond a tile. Benchmark the crossing and cold-cache
  cases before moving document storage to tiles.
- [Krita performance settings](https://docs.krita.org/en/reference_manual/preferences/performance_settings.html)
  surface the RAM tradeoffs in animation caches. The GMPDT measurements distinguish
  resident and managed memory; neither can estimate GPU-managed texture usage.
