<!-- SPDX-License-Identifier: GPL-3.0-or-later -->

# Standalone theme validation

Use a clean build and a disposable profile. Keep the engine changes, package
revision and screenshots together in the QA record. Don't install a candidate
over a personal profile or use licensed reference screenshots as bundled art.

## Automated gates

1. Run the development tests on Windows and Linux using the pinned SDK and lock
   file. The development CI shards discover tests automatically; the portable
   candidate workflow selects a subset explicitly. Run the following focused
   filter in both configurations when changing the theme runtime:

   ```sh
   dotnet test tests/Gmpdt.UiTests/Gmpdt.UiTests.csproj -c Release \
     -p:NuGetLockFilePath=packages.candidate.lock.json \
     --filter 'FullyQualifiedName~StandaloneTheme|FullyQualifiedName~AdvancedTheme|FullyQualifiedName~SkinReset|FullyQualifiedName~SkinIconContrast|FullyQualifiedName~SkinnedDialogAndPopup|FullyQualifiedName~SkinnedMenuAndSettings'
   ```

   For the portable configuration add `-p:EnableMagickCodecs=false`. Save TRX
   evidence and report which tests and runtime actually ran. Headless Skia tests
   verify control behavior and pixel invariants, not native presentation or audio.

2. Test package intake with in-memory or disposable-root fixtures. Check legacy
   bare palette and skin compatibility, strict schema, format and decoded
   resource ceilings, package-local references, and failures that leave the
   last-known-good theme/preferences intact. Installation must not invoke a
   package-provided program, remote fetch, or user-nominated audio process.
3. Test from Default through every variant, into a different theme, and back to
   Default. Confirm settings are per theme ID and survive restart; an unavailable
   or invalid installed package should fall back without damaging another theme.
   Repeat with an existing modeless window and a popup open. Assert no retained
   style classes, visual or sound settings, or stale theme assets on reset.
4. Test a fake audio backend and clock: global mute wins; an otherwise unmapped
   event falls back to the original click behavior; event cooldown and overlap
   are bounded; switching a theme or muting invalidates queued-old playback.
   Verify the fallback using existing application clips. Theme audio, when
   supplied, may contain at most five unique clips shared across all variants.

## Desktop matrix and screenshots

For a reproducible headless preview of the actual editor UI, run the opt-in
capture test with a built package and a fresh output folder. This saves workspace,
settings and layer properties for every variant, plus Brush Lab for the default
variant and the restored workspace. It is useful for reviewing the real control
styles, but not a native Windows/Linux desktop run:

```sh
GMPDT_STANDALONE_THEME_CAPTURE_PACKAGE=/absolute/path/to/theme.gmpdt-theme \
GMPDT_STANDALONE_THEME_CAPTURE_DIR=/absolute/path/to/new-captures \
dotnet test tests/Gmpdt.UiTests/Gmpdt.UiTests.csproj -c Release \
  -p:NuGetLockFilePath=packages.candidate.lock.json \
  --filter 'FullyQualifiedName~StandaloneThemeCaptureTests'
```

Use actual Windows and Linux application windows. Record OS, renderer, scale,
window dimensions and theme variant in the result. Exercise compact and standard
interface density at 100% and high DPI (150% or 200%), plus an ordinary laptop
window. Test native focus/keyboard traversal, no keyboard trap or inaccessible
state, and see that high-contrast/reduced-motion preferences are honored where
supported. Compare selected, unselected, hovered, pressed, focused, disabled
and error states in situ. Check normal body text reaches 4.5:1 against its actual
surface, including the lightest/darkest texture regions relevant to readability;
large text and essential control boundaries should reach 3:1.

For every package variant, capture the workspace with identical artwork and
equivalent focus, plus settings and the variant picker. Across the
matrix, also inspect and capture actual layers/blend popup, context menu,
effects parameters, Brush Lab, project browser and timeline. Compare structure,
material, ornament and typography for recognizable variant identity rather than
a mere palette change. Existing tool silhouettes, color swatches, brush preview
and document artwork must remain legible and unaltered. Decorative assets must
not appear in exported pixels. If a real platform/window or state wasn't tested,
mark that cell **not run**, rather than claiming visual parity from headless CI.

## Editing performance and cleanup

- Compare Default and each installed variant with the same Release binary,
  12,000 × 12,000 layered fixture, viewport, renderer, zoom points, display
  scale, monitor, refresh, and recording settings. First exercise 2K, then
  12K if there is adequate free memory. Use paired runs with alternating order.
- Warm each case three times. Record at least 25 samples and multiple pairs for
  a screening comparison, or 100 or more per case when interpreting p99. Cover
  idle, brush movement/release, zoom/pan, layer scroll and switching themes
  while the document is open. Record median, p95/p99, frame interval, allocations,
  CPU/GPU and working set where natively observable. Add a normal-sized canvas
  as a control. A speedup in a CPU kernel is not input-to-screen validation.
- `scripts/benchmark-architecture.py` provides raster/headless baseline data.
  Its existing viewport benchmark opens a bare document window, so this alone
  does not measure a themed workspace: run a themed/full-window comparison
  separately. Record output pixel/hash witnesses and confirm theme switching
  doesn't change source pixels, edit history or unnecessarily invalidate the
  document composite.
- Sample stabilized working set before and after repeatedly cycling all variants,
  opening and closing secondary windows, and returning to Default. Inspect
  active theme bitmap/audio ownership as well; a process working set need not
  return immediately to its original size. Verify no sustained idle rendering
  tick on the editing workspace, no orphaned audio activity, and no sound during
  brush strokes, scroll, or continuous slider drag.
- Report measured results and detected regressions. If physical timing cannot
  be measured, record the hardware coverage gap explicitly. Do not infer
  latency parity from main-window screenshots or green headless tests.

For the period layout, test the real Effects menu on a known image: enter its
filter list, change category, open a parameter dialog and cancel, then use the
separate Effects Library. Escape must go back without applying an effect. Verify
the settings overview and detail pages, theme APPLY vs EXIT, zero decoration,
and switching back to Default. Exercise actual Save/Discard/Cancel with an
unsaved document, the real artwork browser on a temporary folder, and a
selection/brush/undo pass so the control rearrangement does not affect editing.
