<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
# Period-scene theme preview QA

Use an isolated profile and disposable art. The installable theme is a separate
data-only package; builds lacking the requested layout feature may reject its
manifest. Do not replace a stable install or run checks on an unsaved project.
Use synthetic or redistribution-cleared artwork for captures you intend to share.

## Reproducible headless workflow

```sh
export GMPDT_PREVIEW_CAPTURE_DIR=/absolute/path/to/a/new/capture/folder
export GMPDT_PREVIEW_CAPTURE_PACKAGE=/absolute/path/to/your-theme.gmpdt-theme
export GMPDT_PREVIEW_CAPTURE_ART=/absolute/path/to/a/disposable/illustration.png
# Optional: up to six additional supported images from a disposable directory.
# export GMPDT_PREVIEW_CAPTURE_GALLERY_ART=/absolute/path/to/gallery-fixtures
export GMPDT_DISABLE_UPDATE_CHECKS=1 GMPDT_DISABLE_NOTICES=1
dotnet test tests/Gmpdt.UiTests/Gmpdt.UiTests.csproj -c Release \
  -p:EnableMagickCodecs=false \
  --filter 'FullyQualifiedName~StandalonePeriodTheme'
```

The opt-in capture uses actual application controls and verifies the opened
fixture's pixels. It captures each period-scene variant at 800 × 600, 1100 ×
780, and 1920 × 1080, plus Settings and the file gallery. It records the quick
Effects overlay, Effects Library, and Save prompt under the package's default
period variant, and the default workspace before and after the package. The
other tests cover strict schema, legacy theme behavior, theme transitions,
Escape, and document invariants. Capture uses Skia headless, not a native desktop
compositor.

## Native verification checklist

Start a preview build in an unused profile. On Linux use a disposable
`XDG_CONFIG_HOME` and an existing X11 display; set
`GMPDT_UI_RENDERER=software` only for the X11 software comparison, and record
that result separately from the default compositor/backend. On Windows, use
the preview's isolated profile launcher; run the normal renderer as well.
Disable update checks and notices for the fixture session. Do not install a
local plugin for these checks. An isolated software Xorg/Xvfb window is useful
for hit testing and captures but cannot establish hardware performance parity.

1. Open a copy of the artwork; save an export witness or record its active-layer
   pixel hash. Install the theme from Settings. Test the layout in a laptop-size
   and a maximized window. Confirm that layout, text, and ornament change, not
   the fixture artwork or editing history. Use the live tool and brush choosers,
   size/opacity controls, and Undo/Redo/Fit. Repeat with decoration disabled:
   controls stay available and decorative scenery turns off.
2. Open **Effects → Blurs** with pointer and keyboard. Confirm both choice columns
   fit an ordinary window; Tab and arrows navigate; Escape returns to the editor
   without a new history item. Open one enabled effect, observe the real preview,
   and cancel it. Open the separate Effects Library, test a search and open/cancel
   one preview there too. Repeat the Shift quick-effect shortcut on disposable
   artwork only; it should execute the real default action.
3. In CONFIG, test predicted user-visible Apply and Exit behavior with theme
   changes. Try 100% and 150% scaling, narrow and default window sizes. Reach the
   last setting by keyboard and scroll. Apply a visible variant change from the
   real controls and verify the open SETTINGS window also recolors.
4. Create an unsaved edit to the test art, then close the document. Confirm
   the Save prompt defaults to saving, separates Discard, and keeps the document
   open on Escape. Test Discard on the fixture only.
5. Open Local Artwork Gallery on a fixture folder. Check loaded preview(s),
   empty folder, cancel, and Open in each supported layout. Switch all package
   variants; no residual imagery or controls should survive switching to an
   existing skin or reverting to Default.
6. Open Brush Lab, layer properties, a menu flyout, and timeline controls.
   Check contrast and interaction, especially at 150% scaling. Export the same
   artwork again without editing and compare pixels to the witness.
7. If a native display cannot start, record the actual reason as not run. Do not
   present the headless captures as physical-GPU/monitor tests or infer native
   frame pacing from the visibility of a captured control.
