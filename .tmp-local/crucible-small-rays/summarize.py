import csv
import math
import statistics
from pathlib import Path

root = Path(__file__).resolve().parent
modes = ("current", "walk", "shared")
timing = ("simulation_ms", "targeting_ms", "unit_actions_ms")
counts = ("rays", "upper_rays", "body_rays", "upper_body_rays", "queries", "cells", "gathered", "body_tests")

def read(path):
    with path.open(encoding="utf-8-sig", newline="") as file:
        lines = file.readlines()
    if not lines[-1].startswith("# final,"):
        raise ValueError(f"Incomplete run: {path}")
    rows = list(csv.DictReader(lines[:-1]))
    return rows, lines[-1].strip()

def p95(values):
    return sorted(values)[math.ceil(len(values) * .95) - 1]

reference = None
for mode in modes:
    trials = []
    profiles = sorted(root.glob(f"{mode}-[0-9]*.csv"))
    for path in [*profiles, root / f"{mode}-counts.csv"]:
        rows, final = read(path)
        parity = ([(r["tick"], r["units"], r["shots"]) for r in rows], final)
        if reference is None:
            reference = parity
        if parity != reference:
            raise ValueError(f"Gameplay parity failed in {path}")
        if path in profiles:
            trials.append(rows)
    print(f"{mode}, {len(trials)} trials x {len(trials[0])} ticks, {final}")
    for metric in timing:
        samples = [[float(row[metric]) for row in trial] for trial in trials]
        pooled = [number for trial in samples for number in trial]
        means = "/".join(f"{statistics.mean(trial):.3f}" for trial in samples)
        print(f"  {metric:18} mean {statistics.mean(pooled):7.3f}, p50 {statistics.median(pooled):7.3f}, "
              f"p95 {p95(pooled):7.3f}, trial means {means}")
    print(" ", ", ".join(f"{key} {sum(int(row[key]) for row in rows):,}" for key in counts))
    print(" ", ", ".join(f"{key} {statistics.mean(float(row[key]) for row in rows):.3f} mean"
                          for key in ("terrain_ms", "body_ms")))

