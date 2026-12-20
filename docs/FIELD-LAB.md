# Field Lab research notes

Field Lab searches for a reusable pixel program from local demonstrations.
Pick a candidate for its sky, brush a few samples, pick a different one
for its shadows, and breed a new grid. The resulting expression has no
access to the examples at render time. The easiest test of what it learned
is to open its preset on a different picture.

[Illustrated walkthrough](user-guide/field-lab.md) · [Stock formula language](CUSTOM-PIXEL-FILTER.md)

## Run from the repository root

Use the SDK in `global.json` on Windows or Linux. This experiment uses the
portable codec profile. No new dependencies, external service, model weights
or GPU are required.

```sh
dotnet run --project src/Gmpdt.Desktop -c Release -p:EnableMagickCodecs=false -p:FieldLab=true
dotnet test tests/Gmpdt.UiTests -c Release -p:EnableMagickCodecs=false -p:FieldLab=true --filter "FullyQualifiedName~FieldLab|FullyQualifiedName~CustomPixelFilterTests|FullyQualifiedName~EffectComparisonTests|FullyQualifiedName~EffectPreviewTests"
```

Choose **Effects → Custom Pixel Filter… → Field Lab…** on a filled raster
layer. A normal build omits the lab sources, tests and entry point. The
existing preset loader can read the lab's output in either build.

## Why here

The audit started at `626a252` (2.6.0). The unified editor already had
a bounded CPU language, a local data-only preset format, debounced full
previews, and checks on the target between preview and commit. Evolution
can target this interface. No additional effect registry, plugin trust
decision, project serializer, history entry type, global key binding, or
workspace change is needed. The experiment is confined to the custom
filter dialog and shared engine. The large image, target brush and archive
exist only while the child dialog is open.

## How the search works

* A genome is a real-valued expression tree and two RGB endpoints. Leaves
  read normalized coordinates, source RGB, luma, the green channel one
  pixel east or south, or bounded literals. The operations are arithmetic,
  absolute value, fractional part, minimum and maximum. Folding a color
  gradient around a position-dependent phase can create contours never
  present in the source. There is no list of named effects to chain.
* Each round samples up to 96 × 96 pixel centers from the original layer.
  Neighbors are read at their actual source offsets. The larger inspection
  grid is independent. Both keep the stock sRGB arithmetic and quantization.
  Every displayed candidate compiles in the stock parser. The final render
  always runs in the stock engine.
* The search uses 384 trials and a 3 × 3 MAP-Elites archive. After initial
  random exploration, it selects occupied cells uniformly, mutates a
  subtree or grafts a subtree from a second parent. It keeps injecting
  random trees. **Evolve** seeds the first trial with the selected genome
  and biases later parent selection toward it. The archive resets each
  round since the artist can change the target. An incumbent wins ties.
* Let `z` be the field clamped to [0,1] at the default sliders. Column
  thresholds are 48 and 86 on the alpha-weighted mean absolute difference
  between 8-bit z and source luma. Row thresholds are 8 and 24 on mean
  absolute horizontal and vertical differences in 8-bit z. Edges use the
  smaller alpha. Both descriptors measure the field **before** applying
  the two pigments. Empty cells are honest holes in the search.
* For eight equal bins of z and total visible weight W, the coverage
  heuristic is `sum(min(binWeight, W/8)) / W`. Score is
  `100 × coverage − 0.02 × cost` without examples and
  `2 × coverage − RGB mean squared error − 0.02 × cost` with them. RGB
  error uses only requested samples, weighted by source alpha. This ranks
  fits and usable tonal range. It cannot measure artistic merit.

### Fit colors while evolving structure

For each marked sample i, let s be one source byte, y its requested byte,
p = 0.84, and w its alpha fraction. Solve for the two endpoint bytes d and l
that minimize

```text
Σᵢ wᵢ [(1−p)sᵢ + p(1−zᵢ)d + p zᵢ l − yᵢ]²
  + λ [(d−d₀)² + (l−l₀)²],     λ = max(0.05, 0.002 × marked count)
```

The 2 × 2 normal matrix is shared across RGB. A positive ridge anchors a
single mark or constant field to the inherited palette. For an infeasible
unconstrained solution, compare the minima on the four box edges, then
round to bytes. Score the actual quantized output. This is a small
variable-projection problem. The evolutionary search only has to discover
a field. A single two-pigment ramp cannot reproduce every combination of
painted patches. A poor fit remains visible in the error readout.

**Suggest spot** takes the five highest-scoring occupied cells, or fewer
if necessary. Each unmarked pixel gets the alpha-weighted sum of pairwise
squared RGB distances using `n Σx² − (Σx)²` per channel. The brightest
disk under a brush-sized window is offered to the artist. Ties go to
the first center in row-major order. A mark requires a second action.
There is no calibrated probability or guarantee that the suggested region
will improve the fit.

### Safety, determinism and scheduling

* Generated programs are data. There is no dynamic compilation, reflection,
  native code generation, plugin dispatch, file access or loop in the
  generated language. Trees are created internally. The lab never reads a
  genome file. Export goes through the ordinary validated version 1 preset.
  This is a restricted interpreter in the editor process, without OS
  process isolation.
* Trees have depth at most five and weighted cost at most 21. Per output,
  the emitter adds 14 weighted instructions. A neighbor costs six including
  offsets. The actual image can tighten the tree limit to
  `floor(192000000 / (3 × pixels)) − 14`. This permits cost 16 at
  1920 × 1080. The lab is disabled when even a leaf cannot fit. The
  original parser, operation, pixel and runtime work caps remain in force.
* The engine bounds requests at 2,048 trials and 128 pixels per search
  dimension. The 384-pixel inspection grid cannot be passed to a search
  if it exceeds this bound. Cancellation is checked at trial boundaries
  and while materializing survivors. Closing cancels the task and prevents
  publication. Failed searches preserve the previous usable round.
* Each search owns its scratch columns. SIMD and scalar schedules execute
  the same bounded operations in the same order. A per-search probe checks
  parity and alternates five measurements of three evaluations per schedule.
  The auto mode uses the vector path only if its median beats scalar by
  more than 5% on supported hardware. This chooses execution for the sampled
  field, not the editor's display renderer. Timing never changes the
  trial count, order, or random draws. Reductions use a fixed traversal.
* Reproduction uses xorshift32 with a deterministic seed from the round
  number. The same image, choices, sampled marks and build reproduce a
  run. The stock preset stores the final expressions and slider values.
  No cross-architecture bitwise claim has been established.
* The search computes the shared field once per trial. It shades only the
  marked pixels during scoring, then renders complete RGB for at most nine
  survivors. The active document never receives search output. **Use
  formula** rechecks the original tab, layer and history snapshot, then
  replaces the formula in the existing dialog. That dialog owns selection
  blending, alpha lock, preview invalidation, Apply, repeat and undo.

## Reproduce the measurements

Build and test as above. Set an output variable to a **new** local path
for each run. The commands below use POSIX shell syntax. In PowerShell
set, for example, `$env:GMPDT_FIELD_LAB_REPORT = 'C:\work\field-report'`
before running the same dotnet command.

```sh
GMPDT_FIELD_LAB_REPORT="$PWD/field-report" dotnet test tests/Gmpdt.UiTests -c Release --no-build -p:EnableMagickCodecs=false -p:FieldLab=true --filter FullyQualifiedName~FieldLabExperiments
GMPDT_FIELD_LAB_CAPTURE="$PWD/field-lab.png" dotnet test tests/Gmpdt.UiTests -c Release --no-build -p:EnableMagickCodecs=false -p:FieldLab=true --filter FullyQualifiedName~FieldLabInteractionTests
GMPDT_FIELD_LAB_GALLERY="$PWD/field-gallery" dotnet test tests/Gmpdt.UiTests -c Release --no-build -p:EnableMagickCodecs=false -p:FieldLab=true --filter FullyQualifiedName~FieldLabGalleryTests
```

Without those variables the same tests run smaller checks without saving
artifacts. The gallery uses first-party synthetic artwork from
`FieldLabSearchTests.Coast` under GPL-3.0-or-later. Its images are rendered
by the stock interpreter from reloaded presets. The guide screenshot is an
actual headless Avalonia capture of the same synthetic scene.

### Local CPU results

Release, .NET SDK 10.0.404, runtime 10.0.15, Debian 13 x64, Intel Xeon
Platinum 8573C, two logical CPUs available to .NET, eight float lanes.
Checkpoints `c29d906` (eager RGB) and `a91acf5` (deferred RGB) used
the same grammar, seeds and 384-trial budget. Figures are observations
on a shared computer. The test does not measure a GPU, compositor, native
tablet, or time from input to monitor presentation.

The four render paths in `results.json` are 0 stock, 1 scalar, 2 vector,
3 auto. Each renders a field with luma, green, a neighbor, and a periodic
fold. Three warm-ups per path precede 25 interleaved samples. All paths
allocate the result. The stock formula is precompiled and lab feature
columns, scratch space and the auto probe are prepared in advance. Every
output is checked pixel for pixel. These comparisons isolate repeated
sample rendering. They exclude preparation, search and the final full-image
Apply operation. The specialized evaluator supports only the lab grammar.

| Grid | Stock median µs | Scalar median µs | Vector median µs | Auto median µs | Auto p95 µs |
|---|---:|---:|---:|---:|---:|
| 13 × 9 | 299.5 | 23.8 | 14.7 | 14.3 | 37.9 |
| 48 × 36 | 3,878.0 | 237.7 | 151.4 | 159.8 | 843.1 |
| 96 × 72 | 4,512.5 | 347.4 | 261.5 | 214.1 | 1,631.3 |
| 128 × 96 | 7,692.1 | 511.8 | 354.4 | 334.8 | 1,391.6 |

Auto chose vector at all four sizes. The two paths then execute the same
kernel, so differences between their timings indicate measurement noise.
The data support specialization and sharing the field across RGB. They do
not establish that tuning beats a fixed SIMD policy. Probe overhead can
dominate a single evaluation. Keep it out of one-off final renders.

### Search quality and failure cases

For each target on a 48 × 36 synthetic coast, two horizontal strokes supply
216 of 1,728 samples. For seeds 1 through 12 the experiment compares
evolution, independent random trees with the same endpoint fit, and
evolution without fitting. The winner is chosen by training score alone.
Lower root mean square error is better, in 8-bit RGB levels. Each entry is
the median over seeds, shown as marked / withheld. These are spatially
held-out samples from one scene, not independent photographs.

| Target | Evolution | Random | No fit | Evolution wins vs random on withheld pixels |
|---|---:|---:|---:|---:|
| Periodic fold of x and luma | 35.99 / 36.48 | 36.13 / 34.62 | 37.95 / 35.10 | 3/12 |
| Absolute distance between green and y | 6.81 / 40.24 | 7.83 / 41.33 | 19.62 / 43.35 | 8/12 |
| Upper fold and lower distance spliced together | 25.46 / 36.27 | 25.72 / 44.24 | 32.28 / 52.10 | 9/12 |

* Evolution won 28/36 pairs on the training strokes and 20/36 elsewhere.
  The distance rule was recovered exactly for one seed. Several visually
  different expressions matched the two narrow strokes while making poor
  predictions elsewhere. Periodic folds were especially vulnerable to
  missing the right frequency. Evolution is not a reliable inverse solver.
* Initially the archive binned RGB change and edge strength **after**
  endpoint fitting. On a hard periodic target, the fit contracted two
  pigments toward one color. In an exploratory six-seed gradient run this
  left just one or two cells occupied. Measuring field behavior before
  fitting kept six to eight cells in the revised pilot. The generator also
  changed draw order during prototyping. The flat-target regression
  separately checks for archive collapse. Distinct fields can still have
  similar final colors.
* Deferring RGB reduced the median across 108 search calls from 37.45 to
  25.31 ms. All recorded winning expressions, errors, archive counts and
  crossover counts matched. This is a between-run measurement. The second
  harness also ran the query experiment between some calls, so treat the
  timing difference as preliminary.
* One extra brush disk at the highest disagreement was compared with a
  random unmarked center offering the same number of new examples. Both
  runs received the true target pixels and the same parent and seed.
  Evaluation excluded both disks. In 36 pairs the suggested spot won 18,
  tied 3, and lost 15. Median withheld error was 35.51 versus 35.77. It
  won 9/12 for the splice but only 3/12 for distance. This is a way to
  expose ambiguity. A human artist may prefer different marks.
* Before considering integration, test different layer types and aspect
  ratios, include natural images under suitable licenses, compare with
  simpler regression baselines, and measure artist effort and preference.
  Keep the direct formula editor available even if the lab is enabled.

## Sources that informed the experiment

* [Karl Sims, Artificial Evolution for Computer Graphics, SIGGRAPH 1991](https://www.karlsims.com/papers/SimsSiggraph91.pdf)
  describes mutation and mating of symbolic expressions. His
  [Genetic Images installation, 1993](https://www.karlsims.com/genetic-images.html)
  let visitors select whole images. Here the artist can also choose parts
  of competing images and convert them into fitting constraints.
* [Mouret and Clune, Illuminating search spaces by mapping elites, 2015](https://arxiv.org/abs/1504.04909)
  motivates sampling occupied cells and retaining local winners. The
  [pyribs GridArchive implementation](https://docs.pyribs.org/en/stable/_modules/ribs/archives/_grid_archive.html)
  informed the archive comparison. Small integer bins avoid boundary
  tolerances and keep the panel directly navigable.
* [Ragan-Kelley et al., Decoupling Algorithms from Schedules, 2012](https://people.csail.mit.edu/jrk/halide12/halide12.pdf)
  motivates separating the field from its execution schedule, particularly
  vectorization and recomputation versus storage.
* [Settles, Active Learning Literature Survey, §3.2](https://burrsettles.com/pub/settles.activelearning.pdf)
  presents query by committee. Here the committee consists of competing
  elite programs and disagreement is a spatial RGB statistic.

All implementation code is first-party. The references supply concepts,
with no copied implementation, training corpus, or bundled third-party art.
