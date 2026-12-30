using System;
using System.Collections.Generic;
using System.Linq;
using Miffin.AvatarAssembler;
using UnityEngine;

var failed = 0;
void Check(string what, object got, object want)
{
    if (Equals(got, want)) return;
    failed++;
    Console.WriteLine($"FAILED {what}: got {got}, wanted {want}");
}

// ---- names
const PartSlot None = PartSlot.None, Ears = PartSlot.Ears, Tail = PartSlot.Tail, Hair = PartSlot.Hair, Horns = PartSlot.Horns, Wings = PartSlot.Wings;
foreach (var (name, want) in new (string, PartSlot)[]
{
    ("CatEars", Ears), ("Ear.L", Ears), ("LEar", Ears), ("ear_r_01", Ears), ("EARS", Ears), ("Kemomimi", Ears), ("nekomimi_v1.2", Ears),
    ("【カリン対応】もふもふけもみみ", Ears), ("猫耳", Ears), ("WolfEars_and_Tail_v2", Ears | Tail), ("ねこみみ＆しっぽセット", Ears | Tail),
    ("Tail.001", Tail), ("TailRoot", Tail), ("foxtail", Tail), ("尻尾", Tail), ("Shippo", Tail),
    ("TwinTail", Hair), ("Twin_tail_L", Hair), ("PonyTail", Hair), ("ポニーテール", Hair), ("Hair_Front", Hair), ("backhair", Hair), ("髪", Hair),
    ("DemonHorns", Horns), ("ツノ", Horns), ("AngelWings", Wings), ("翼", Wings),
    ("Earring", None), ("EarRing_L", None), ("ear_cuff", None), ("耳飾り", None), ("Headphones", None), ("Hairpin", None), ("Hair_Ribbon", None),
    ("ヘアピン", None), ("Tail_Coat", None), ("Detail_mask", None), ("Cocktail_Dress", None), ("Heart", None), ("Gear", None), ("羽織", None),
    ("Body", None), ("Bear_plush", None), ("Swing", None), ("", None), (null, None),
}) Check("name " + name, PartSlots.Match(name), want);
Check("parse", PartSlots.Parse("ears,tail"), Ears | Tail);
Check("parse nothing", PartSlots.Parse(""), None);
Check("a set is not only ears", PartSlots.Only(Ears | Tail, Ears), false);
Check("label", PartSlots.Label(Ears | Tail), "ears and tail");

// ---- pieces of a mesh: a "head" and an "ear", each a closed box with its corners split per face like an imported mesh
var verts = new List<Vector3>();
var tris = new List<int>();
int[] Box(Vector3 at, float s)
{
    var first = verts.Count;
    var c = Enumerable.Range(0, 8).Select(i => at + s * new Vector3(i & 1, (i >> 1) & 1, (i >> 2) & 1)).ToArray();
    foreach (var f in new[] { new[] { 0, 1, 3, 2 }, new[] { 4, 6, 7, 5 }, new[] { 0, 4, 5, 1 }, new[] { 2, 3, 7, 6 }, new[] { 0, 2, 6, 4 }, new[] { 1, 5, 7, 3 } })
    {
        var b = verts.Count;
        verts.AddRange(f.Select(i => c[i]));
        tris.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 });
    }
    return Enumerable.Range(first, verts.Count - first).ToArray();
}
// Every edge of what is left must still have two faces: no hole.
int OpenEdges(int[] t)
{
    var edges = new Dictionary<(Vector3, Vector3), int>();
    for (var i = 0; i < t.Length; i += 3)
        for (var k = 0; k < 3; k++)
        {
            var a = verts[t[i + k]]; var b = verts[t[i + (k + 1) % 3]];
            var back = (b, a);
            if (edges.TryGetValue(back, out var n) && n > 0) edges[back] = n - 1;
            else edges[(a, b)] = edges.GetValueOrDefault((a, b)) + 1;
        }
    return edges.Values.Sum();
}
var head = Box(Vector3.zero, 1f);
var ear = Box(new Vector3(0, 2, 0), 0.5f);
float[] W(float inEar, float inHead) => Enumerable.Range(0, verts.Count).Select(i => ear.Contains(i) ? inEar : inHead).ToArray();
PartSlot[] S() => Enumerable.Range(0, verts.Count).Select(i => ear.Contains(i) ? Ears : None).ToArray();

var sel = MeshIslands.Select(verts.ToArray(), new[] { tris.ToArray() }, W(1f, 0f), S());
var left = MeshIslands.Without(tris.ToArray(), sel.remove);
Check("ear triangles removed", sel.removedTriangles, 12);
Check("head kept whole", left.Length / 3, 12);
Check("no hole left", OpenEdges(left), 0);
Check("removed slot", sel.removedSlots, Ears);
Check("nothing joined", sel.joinedSlots, None);

// The ear's rim follows the head a little: still one piece, still goes whole.
var soft = W(1f, 0f);
foreach (var i in ear.Take(8)) soft[i] = 0.2f;
Check("soft rim", MeshIslands.Select(verts.ToArray(), new[] { tris.ToArray() }, soft, S()).removedTriangles, 12);

// Joined to the head (they share a face's triangle): must stay, and be reported.
var joinedTris = tris.Concat(new[] { head[0], head[1], ear[0] }).ToArray();
var j = MeshIslands.Select(verts.ToArray(), new[] { joinedTris }, W(1f, 0f), S());
Check("joined ear stays", j.removedTriangles, 0);
Check("joined ear reported", j.joinedSlots, Ears);

Console.WriteLine(failed == 0 ? "All part checks passed." : $"{failed} check(s) failed.");
return failed == 0 ? 0 : 1;
