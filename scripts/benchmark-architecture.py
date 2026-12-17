#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Run reproducible GMPDT Release CPU workloads and retain raw observations."""
import argparse
import json
import os
import platform
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / "tests/Gmpdt.UiTests/Gmpdt.UiTests.csproj"
ASSEMBLY = PROJECT.parent / "bin/Release/net10.0/Gmpdt.UiTests.dll"


def cpu_model():
    if platform.system() == "Linux":
        try:
            for line in Path("/proc/cpuinfo").read_text().splitlines():
                if line.startswith("model name"):
                    return line.partition(":")[2].strip()
        except OSError:
            pass
    return platform.processor() or "not provided by OS"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", required=True, type=Path, help="New results directory")
    parser.add_argument("--edges", nargs="+", type=int, default=[2048, 4096])
    parser.add_argument("--samples", type=int, default=25)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--skip-build", action="store_true",
                        help="Use a previously built portable Release test assembly")
    parser.add_argument("--assembly", type=Path, help="Override assembly path with --skip-build")
    args = parser.parse_args()
    if args.assembly and not args.skip_build:
        parser.error("--assembly requires --skip-build")
    assembly = args.assembly.resolve() if args.assembly else ASSEMBLY
    if not (5 <= args.samples <= 1000) or any(not 128 <= n <= 16000 for n in args.edges):
        parser.error("samples must be 5–1000 and canvas edges 128–16000")
    if len(set(args.edges)) != len(args.edges):
        parser.error("duplicate canvas edge")

    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=False)

    def capture(command):
        return subprocess.check_output(command, cwd=ROOT, text=True).strip()

    config = ["-c", "Release", "-p:EnableMagickCodecs=false",
              "-p:NuGetLockFilePath=packages.candidate.lock.json"]
    state = capture(["git", "status", "--porcelain", "--untracked-files=no"])
    source = capture(["git", "rev-parse", "HEAD"])
    tracked_diff = subprocess.check_output(["git", "diff", "--binary", "HEAD", "--"], cwd=ROOT)
    (output / "source-diff.patch").write_bytes(tracked_diff)
    (output / "environment.json").write_text(json.dumps({
        "commit": source,
        "trackedChanges": state.splitlines(),
        "platform": platform.platform(),
        "cpu": cpu_model(),
        "logicalCpus": os.cpu_count(),
        "dotnet": capture([args.dotnet, "--version"]),
        "configuration": config,
        "reusedBuild": args.skip_build,
        "sampleCount": args.samples,
        "edges": args.edges,
    }, indent=2) + "\n", encoding="utf-8")

    if not args.skip_build:
        with (output / "build.log").open("w", encoding="utf-8") as log:
            subprocess.run([args.dotnet, "build", str(PROJECT), *config, "-m:1", "-nr:false",
                            "-p:UseSharedCompilation=false"], cwd=ROOT, stdout=log,
                           stderr=subprocess.STDOUT, check=True)
    for edge in args.edges:
        data = output / f"canvas-{edge}.json"
        view_data = output / f"viewport-{edge}.json"
        env = os.environ | {
            "GMPDT_BENCH_EDGE": str(edge),
            "GMPDT_BENCH_SAMPLES": str(args.samples),
            "GMPDT_BENCH_TREE": source + ("+tracked-edits" if state else ""),
            "GMPDT_BENCH_OUTPUT": str(data),
            "GMPDT_BENCH_VIEWPORT_OUTPUT": str(view_data),
        }
        with (output / f"canvas-{edge}.log").open("w", encoding="utf-8") as log:
            subprocess.run([args.dotnet, str(assembly), "-class",
                            "Gmpdt.UiTests.ArchitectureBenchmarks", "-class",
                            "Gmpdt.UiTests.ArchitectureViewportBenchmarks", "-noLogo"],
                           cwd=ROOT, env=env, stdout=log, stderr=subprocess.STDOUT, check=True)
        summary = json.loads(data.read_text(encoding="utf-8"))
        view = json.loads(view_data.read_text(encoding="utf-8"))
        for row in summary["rows"] + view["rows"]:
            print(f"{edge:5d} {row['operation']:26s} {row['medianMs']:9.3f} ms median "
                  f"{row['p95Ms']:9.3f} p95 {row['p99Ms']:9.3f} p99")
    print(f"Results: {output}")


if __name__ == "__main__":
    main()
