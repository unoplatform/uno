"""Alternating A/B runner for Temp_Perf.cs. Every sample is a fresh app process; the order flips on every pair and
pair 0 only warms up. usage: python3 ab.py <master app folder> <PR app folder> <output folder> <pairs> [scenario filter]"""
import base64, collections, json, math, os, statistics, subprocess, sys, time

A, B, OUT, PAIRS = sys.argv[1], sys.argv[2], os.path.abspath(sys.argv[3]), int(sys.argv[4])
ONLY = sys.argv[5] if len(sys.argv) > 5 else ""
DOTNET = os.environ.get("PERF_DOTNET", "dotnet")
FILTER = base64.b64encode(b"Uno.UI.RuntimeTests.TempProbe.Temp_Perf.").decode()
os.makedirs(OUT, exist_ok=True)

for arm, folder, expected in (("master", A, False), ("PR", B, True)):
    has = b"SharedParentAssociations" in open(os.path.join(folder, "Uno.UI.dll"), "rb").read()
    if has != expected: sys.exit(f"{arm}: {folder} is the wrong build")

def run(arm, folder, pair):
    out = os.path.join(OUT, f"{pair:02}-{arm}.tsv")
    env = dict(os.environ, PERF_OUT=out, PERF_SEED=str(pair + 1), PERF_ONLY=ONLY, UITEST_RUNTIME_TESTS_FILTER=FILTER, UITEST_RUNTIME_TESTS_ATTEMPTS="1")
    log = open(os.path.join(OUT, f"{pair:02}-{arm}.log"), "w")
    code = subprocess.run([DOTNET, "SamplesApp.dll", "--runtime-tests=" + out + ".xml"], cwd=folder, env=env, stdout=log, stderr=subprocess.STDOUT, timeout=1500).returncode
    rows = [l.rstrip("\n").split("\t") for l in open(out, encoding="utf-8")]
    if not any(r[0] == "Whole run" for r in rows): print(f"  {arm} pair {pair}: INCOMPLETE, exit {code}, {len(rows)} rows")
    for r in rows:
        if any(w in r[1] for w in ("FAILED", "NOT COMPLETED", "LEFT RUNNING")): print("  ", arm, r)
    return {(r[0], r[1]): float(r[2]) for r in rows if "FAILED" not in r[1]}

def p_value(a, b):
    """Two-sided Mann-Whitney U with tie correction, normal approximation."""
    n1, n2 = len(a), len(b)
    if n1 < 4 or n2 < 4: return float("nan")
    every = sorted([(v, 0) for v in a] + [(v, 1) for v in b]); ranks = [0] * len(every); i = ties = 0
    while i < len(every):
        j = i
        while j + 1 < len(every) and every[j + 1][0] == every[i][0]: j += 1
        for k in range(i, j + 1): ranks[k] = (i + j) / 2 + 1
        ties += (j - i + 1) ** 3 - (j - i + 1); i = j + 1
    u = sum(r for r, e in zip(ranks, every) if e[1] == 0) - n1 * (n1 + 1) / 2; n = n1 + n2
    s = math.sqrt(n1 * n2 / 12 * ((n + 1) - ties / (n * (n - 1))))
    return 1.0 if s == 0 else min(1.0, math.erfc(max((abs(u - n1 * n2 / 2) - 0.5) / s, 0) / math.sqrt(2)))

samples = collections.defaultdict(lambda: {"master": [], "PR": []}); started = time.time()
for pair in range(PAIRS + 1):
    order = [("master", A), ("PR", B)]
    for arm, folder in (order if pair % 2 == 0 else order[::-1]):
        values = run(arm, folder, pair)
        if pair:
            for key, value in values.items(): samples[key][arm].append(value)
    print(f"pair {pair}/{PAIRS} done after {time.time() - started:.0f} s", flush=True)

rows = []
for (name, metric), s in samples.items():
    if not s["master"] or not s["PR"]: print("only on one side:", name, metric); continue
    a, b = statistics.median(s["master"]), statistics.median(s["PR"])
    rows.append(dict(name=name, metric=metric, master=a, pr=b, change=(b - a) / a * 100 if a else None, p=p_value(s["master"], s["PR"]), master_range=[min(s["master"]), max(s["master"])], pr_range=[min(s["PR"]), max(s["PR"])], n=[len(s["master"]), len(s["PR"])]))
rows.sort(key=lambda r: (r["name"], r["metric"]))
json.dump(rows, open(os.path.join(OUT, "summary.json"), "w"), indent=1)
json.dump({f"{k[0]}|{k[1]}": v for k, v in samples.items()}, open(os.path.join(OUT, "samples.json"), "w"))
f = lambda v: f"{v:,.3f}" if abs(v) < 100 else f"{v:,.0f}"
with open(os.path.join(OUT, "summary.txt"), "w", encoding="utf-8") as o:
    for r in rows:
        line = f"{r['name']:40} {r['metric']:24} {f(r['master']):>12} {f(r['pr']):>12} {'' if r['change'] is None else format(r['change'], '+.1f') + '%':>9}  p={r['p']:.3f}  [{f(r['master_range'][0])} .. {f(r['master_range'][1])}] [{f(r['pr_range'][0])} .. {f(r['pr_range'][1])}]"
        print(line); o.write(line + "\n")
