# blender -b --factory-startup --python mag2.py -- <picture folder>
import bpy, sys, glob, numpy as np
bad = 0; fs = sorted(glob.glob(sys.argv[-1] + "/*.png"))
for f in fs:
    i = bpy.data.images.load(f); a = np.empty(len(i.pixels), "f4"); i.pixels.foreach_get(a); a = a.reshape(-1, 4)
    n = int(((a[:, 0] > .9) & (a[:, 1] < .2) & (a[:, 2] > .9)).sum()); bad += n > 0
    if n: print("U magenta", f[-40:], n)
    bpy.data.images.remove(i)
print("U pictures", len(fs), "with magenta", bad)
