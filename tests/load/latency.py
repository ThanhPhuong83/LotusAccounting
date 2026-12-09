"""Tổng hợp out/latency.csv (gen_load.py ghi): thời gian lưu chứng từ theo tháng × loại (trung bình / p95, ms)."""
import collections, csv, os, sys

sys.stdout.reconfigure(encoding="utf-8")
p = os.path.join(os.path.dirname(os.path.abspath(__file__)), "out", "latency.csv")
agg = collections.defaultdict(list)
for r in csv.DictReader(open(p, encoding="utf-8")):
    agg[(r["date"][:7], r["type"])].append(float(r["ms"]))
types = sorted({t for _, t in agg})
print("| Tháng | " + " | ".join(f"{t} tb / p95" for t in types) + " |")
print("|---" * (len(types) + 1) + "|")
for m in sorted({m for m, _ in agg}):
    cells = []
    for t in types:
        v = sorted(agg.get((m, t), []))
        cells.append(f"{sum(v) / len(v):.0f} / {v[int(len(v) * 0.95)]:.0f}" if v else "")
    print(f"| {m} | " + " | ".join(cells) + " |")
