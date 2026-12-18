# SPDX-License-Identifier: GPL-3.0-or-later
"""Instrument a disposable source copy only, never the shipping build."""
from pathlib import Path
import shutil
import sys

root = Path(sys.argv[1])
assert not (root / '.git').exists()
desktop = root / 'src/Gmpdt.Desktop'
here = Path(__file__).parent
shutil.copy(here / 'WindowsTrace.cs', desktop)
shutil.copy(here / 'TraceClock.cs', root / 'src/Gmpdt.Core')
app = desktop / 'App.axaml.cs'
app.write_text(app.read_text().replace('desktop.MainWindow = window;',
    'desktop.MainWindow = window; window.Opened += (_, _) => window.RunTrace();'))

def instrument(file, methods):
    code = file.read_text()
    for signature, label in methods.items():
        assert code.count(signature) == 1, signature
        pos = code.index('{', code.index(signature)) + 1
        code = code[:pos] + f'\n            using var traceTimer = TraceClock.Start("{label}");' + code[pos:]
    if file.name == 'Core.cs':
        code = code.replace('transfer.Apply();\n                snapshot.Ls',
            'using (TraceClock.Start("recycle")) transfer.Apply();\n                snapshot.Ls')
    if file.name == 'DocumentView.cs':
        pos = code.index('        }\n\n        private Point ToScreen')
        code = code[:pos] + '            if (MainWindow.Renderer == null) context.Custom(new UiRendererDiagnostics.RendererProbe.ProbeFrame(new Rect(0, 0, 1, 1), new UiRendererDiagnostics.RendererProbe(v => MainWindow.Renderer = v))); MainWindow.NoteFrame();\n' + code[pos:]
    file.write_text(code)

instrument(root / 'Core.cs', {'Snapshot Take(': 'history', 'public Bitmap Composite(': 'composite',
    'void RebuildComposite(': 'rebuild', 'void Restore(int index)': 'restore', 'void InvalidateComposite()': 'fullInvalidation'})
instrument(root / 'EditTimelapseCore.cs', {'void Capture(Document doc)': 'timelapse'})
instrument(desktop / 'DocumentView.cs', {'override void Render(': 'render', 'void FilterOverview(': 'filter',
    'void CopyToSurfaceWindow(': 'copy', 'void EnsureSurface(': 'surface'})
instrument(desktop / 'MainWindow.axaml.cs', {'void OnDocumentChanged(': 'changed', 'void FinishStroke(': 'finish',
    'void OnViewPointerMoved(': 'move'})

probe = desktop / 'UiRendererDiagnostics.cs'
probe.write_text(probe.read_text().replace('private sealed class RendererProbe', 'internal sealed class RendererProbe')
    .replace('private sealed class ProbeFrame', 'internal sealed class ProbeFrame'))
