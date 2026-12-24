import csv
from collections import defaultdict
from math import ceil
from pathlib import Path
from statistics import mean, median


root = Path(__file__).parent / 'out'
timings = defaultdict(list)
outcomes = {}
counts = {}
for mode in ('current', 'every-tick', 'historical'):
    paths = sorted(root.glob(f'{mode}-[0-9].csv'))
    assert len(paths) == 5, (mode, len(paths))
    for path in paths:
        with path.open(encoding='utf-8-sig', newline='') as result:
            for case, direct, propelled, _, _, _, digest, *samples in csv.reader(result):
                key = (case, mode)
                outcome = (int(direct), int(propelled), digest)
                assert outcomes.setdefault(key, outcome) == outcome, key
                assert len(samples) == 120, (key, len(samples))
                timings[key].extend(map(float, samples))
    if mode == 'historical':
        continue
    with (root / f'{mode}-counts.csv').open(encoding='utf-8-sig', newline='') as result:
        for case, direct, propelled, direct_evals, candidates, propelled_evals, digest, *_ in csv.reader(result):
            key = (case, mode)
            assert outcomes[key] == (int(direct), int(propelled), digest), key
            counts[key] = (int(direct_evals), int(candidates), int(propelled_evals))

print('case,mode,ticks,mean_ms,p50_ms,p95_ms,p99_ms,direct_shots,propelled_shots,direct_evals,direct_candidates,propelled_evals')
for key, data in timings.items():
    case, mode = key
    if case == 'open-5' and mode == 'historical':
        # The archive arms only three slots, so this row has no comparable result.
        continue
    direct, propelled, _ = outcomes[key]
    if mode == 'current':
        assert outcomes[key] == outcomes[case, 'every-tick'], case
    ordered = sorted(data)
    p95 = ordered[ceil(len(data) * .95) - 1]
    p99 = ordered[ceil(len(data) * .99) - 1]
    fields = [case, mode, len(data), f'{mean(data):.3f}', f'{median(data):.3f}', f'{p95:.3f}', f'{p99:.3f}',
              direct, propelled, *counts.get(key, ('', '', ''))]
    print(','.join(map(str, fields)))
