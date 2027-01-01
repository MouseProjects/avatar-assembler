import sys, collections
r = lambda f: {l[66:]: l[:64] for l in open(f, encoding="utf-8").read().splitlines()}
a, b = map(r, sys.argv[1:3])
ch = [p for p in a if p in b and a[p] != b[p]]; go = [p for p in a if p not in b]; new = [p for p in b if p not in a]
print("ASSETS before", len(a), "after", len(b), "| changed", len(ch), "| gone", len(go), "| added", len(new))
for p in ch[:40]: print("  CHANGED", p)
for p in go[:40]: print("  GONE", p)
