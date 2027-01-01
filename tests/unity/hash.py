# Fingerprint: hash.py <output file> <folder> [more folders]
import sys, os, hashlib, concurrent.futures as c
out, roots = sys.argv[1], sys.argv[2:]
f = sorted(os.path.join(a, x) for r in roots for a, _, n in os.walk(r) for x in n)
def h(p):
    with open(p, "rb") as g:
        return hashlib.file_digest(g, "sha256").hexdigest()
with c.ThreadPoolExecutor(6) as e:
    r = list(e.map(h, f))
open(out, "w", encoding="utf-8").write("\n".join(a + "  " + b for a, b in zip(r, f)))
print(len(f), "files", sum(os.path.getsize(x) for x in f) // 2**20, "MB in", len(roots), "folders")
