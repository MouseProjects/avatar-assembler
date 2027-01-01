using System;
using System.Collections.Generic;
using System.IO;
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

// Which materials an outfit package is missing, and which package has them.
string G(char c) => new string(c, 32);
MaterialLinks Package(params (char guid, string path, string asset, string meta)[] assets)
{
    var tar = new MemoryStream();
    void Put(string name, string text)
    {
        var data = System.Text.Encoding.UTF8.GetBytes(text);
        var h = new byte[512];
        System.Text.Encoding.ASCII.GetBytes(name).CopyTo(h, 0);
        System.Text.Encoding.ASCII.GetBytes(Convert.ToString(data.Length, 8).PadLeft(11, '0')).CopyTo(h, 124);
        h[156] = (byte)'0';
        tar.Write(h); tar.Write(data); tar.Write(new byte[(512 - data.Length % 512) % 512]);
    }
    foreach (var a in assets)
    {
        if (a.asset != null) Put(G(a.guid) + "/asset", a.asset);
        Put(G(a.guid) + "/asset.meta", "guid: " + G(a.guid) + "\n" + a.meta);
        Put(G(a.guid) + "/pathname", a.path + "\n00");
    }
    tar.Write(new byte[1024]);
    var packed = new MemoryStream();
    using (var gz = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionLevel.Fastest, true)) gz.Write(tar.ToArray());
    packed.Position = 0;
    return MaterialLinks.Read(packed);
}
string Mat(char c) => "{fileID: 2100000, guid: " + G(c) + ", type: 2}";
string Tex(char c) => "{fileID: 2800000, guid: " + G(c) + ",\n    type: 3}";
string Set(IEnumerable<string> guids) => string.Concat(guids.Select(g => g[0]).OrderBy(c => c));

var outfit = Package(
    ('1', "Assets/O/Outfit.prefab", "%YAML 1.1\n- " + Mat('a') + "\n- " + Mat('b') + "\n script: {fileID: 11500000, guid: " + G('f') + ", type: 3}", ""),
    ('2', "Assets/O/Outfit.fbx", "Kaydara", "externalObjects:\n second: " + Mat('c')),
    ('b', "Assets/O/own.mat", "%YAML 1.1\n" + Tex('d'), ""));
var mats = Package(
    ('a', "Assets/O/a.mat", "%YAML 1.1\n shader: {fileID: 4800000, guid: " + G('e') + ", type: 3}\n" + Tex('5'), ""),
    ('c', "Assets/O/c.mat", "%YAML 1.1\n", ""),
    ('9', "Assets/O/unused.mat", "%YAML 1.1\n" + Tex('6'), ""));
var texs = Package(('5', "Assets/O/a.png", "PNG", ""), ('d', "Assets/O/d.png", "PNG", ""));
Func<string, bool> nowhere = g => false;
Check("missing materials and textures", Set(MaterialLinks.Missing(outfit, new MaterialLinks[0], nowhere)), "acd");
Check("what the project has is not missing", Set(MaterialLinks.Missing(outfit, new MaterialLinks[0], g => g == G('d'))), "ac");
Check("a found material needs its texture", Set(MaterialLinks.Missing(outfit, new[] { mats }, nowhere)), "5d");
Check("all found", Set(MaterialLinks.Missing(outfit, new[] { mats, texs }, nowhere)), "");
Check("PSD package", MaterialLinks.IsPsdOnly("Neol Bear_PSD.unitypackage"), true);
Check("materials with PSD", MaterialLinks.IsPsdOnly("Neol Bear_mat&psd.unitypackage"), false);
Check("materials package", MaterialLinks.IsPsdOnly("Neol Bear_mat&tex.unitypackage"), false);
LibraryItem Item(string path, AssetKind kind, params string[] bases) =>
    new LibraryItem { relativePath = path, fileName = Path.GetFileName(path), extension = Path.GetExtension(path), kind = kind, bases = bases.ToList() };
var aurora = Item("Outfits/Lady Aurora/1_Lady Aurora_Kaguya.unitypackage", AssetKind.Outfit, "Kaguya");
bool May(LibraryItem i, bool noPrefab = false) => MaterialLinks.MayHoldMaterials(i, aurora, "Kaguya", noPrefab);
Check("unnamed outfit-like package beside the part", May(Item("Outfits/Lady Aurora/3_Lady Aurora_Resources.unitypackage", AssetKind.Outfit)), true);
Check("unnamed outfit in another folder", May(Item("Outfits/Other/Other.unitypackage", AssetKind.Outfit)), false);
Check("same, but known to have no prefab", May(Item("Outfits/Other/Other.unitypackage", AssetKind.Outfit), true), true);
Check("beside, but for another avatar", May(Item("Outfits/Lady Aurora/2_Lady Aurora_Karin.unitypackage", AssetKind.Outfit, "Karin")), false);
Check("the part itself", May(aurora), false);
Check("texture package elsewhere", May(Item("Textures/t.unitypackage", AssetKind.Texture)), true);
Check("same folder is nearer", MaterialLinks.SharedFolders("Kaguya/Outfits/A/a.zip", "kaguya/Outfits/A/m.zip") > MaterialLinks.SharedFolders("Kaguya/Outfits/A/a.zip", "Kaguya/Outfits/B/m.zip"), true);

// Underwear: part of the body, unless the outfit brings its own.
Check("bra", UnderwearNames.Match("Bra", false), Underwear.Top);
Check("pants beside a bra", UnderwearNames.Match("Pants", true), Underwear.Bottom);
Check("pants alone are trousers", UnderwearNames.Match("Pants", false), Underwear.None);
Check("not a bra", UnderwearNames.Match("Bracelet", false), Underwear.None);
Check("blouse is not a bra", UnderwearNames.Match("ブラウス", false), Underwear.None);
Check("beigeleopard", UnderwearNames.BroughtBy(new[] { "armcover", "bear", "boots", "bra", "cape", "garter ring", "panty", "pasties", "ribbons" }), Underwear.Both);
Check("shirt and trousers", UnderwearNames.BroughtBy(new[] { "Shirt", "Pants" }), Underwear.None);
Check("bra top and skirt", UnderwearNames.BroughtBy(new[] { "NeolBra", "Skirt" }), Underwear.Top);
Check("bikini", UnderwearNames.BroughtBy(new[] { "Bikini" }), Underwear.Both);
Check("bikini bottom", UnderwearNames.BroughtBy(new[] { "bikini_bottom" }), Underwear.Bottom);

// Which avatar a part goes on.
var kaguya = Item("Kaguya/Kaguya_v1.2.unitypackage", AssetKind.Base, "Kaguya");
var karin = Item("Karin/Karin.unitypackage", AssetKind.Base, "Karin");
var addOn = Item("Kaguya/Model/ka ru mi R18Part V1.0.unitypackage", AssetKind.Base);
var unknown = Item("New/New avatar.unitypackage", AssetKind.Base);
var usbTail = Item("Extra parts/1/USB-C tail.unitypackage", AssetKind.Accessory);
var karinEars = Item("Extra parts/1/Ears_Karin.unitypackage", AssetKind.Accessory, "Karin");
string On(LibraryItem part, bool picked, params LibraryItem[] avatars) =>
    string.Join(",", avatars.Select(PartAssignment.IdOf).Where(id => PartAssignment.GoesOn(part, id, PartAssignment.Main(avatars), picked)));
Check("picked part, one avatar and a body add-on", On(usbTail, true, kaguya, addOn), "Kaguya");
Check("part from the avatar folder, same", On(usbTail, false, kaguya, addOn), "Kaguya");
Check("order makes no difference", On(usbTail, true, addOn, kaguya), "Kaguya");
Check("only an unknown avatar", On(usbTail, false, unknown), PartAssignment.IdOf(unknown));
Check("picked part, two avatars", On(usbTail, true, kaguya, karin, addOn), "Kaguya,Karin");
Check("unpicked part, two avatars: unclear", On(usbTail, false, kaguya, karin), "");
Check("part goes on the avatar it names", On(karinEars, true, kaguya, karin), "Karin");
Check("picked part for another avatar, one avatar", On(karinEars, true, kaguya, addOn), "Kaguya");
Check("unpicked part for another avatar", On(karinEars, false, kaguya, addOn), "");

// Fitting parts made for another avatar. The sizes are those measured on Kaguya and three real parts; shapes are simplified.
const float k = 1.0096f * 1.15f / 1.4f;
var headAt = new Vector3(0, 1.0096f, 0.0107f);
var eyesAt = new Vector3(0, 1.0551f, 0.0427f);
List<Vector3> Ball(Vector3 c, Vector3 r)
{
    var l = new List<Vector3>();
    for (var a = 0; a < 180; a += 3)
        for (var b = 0; b < 360; b += 3)
            l.Add(c + new Vector3(r.x * Mathf.Sin(a * Mathf.Deg2Rad) * Mathf.Cos(b * Mathf.Deg2Rad), r.y * Mathf.Cos(a * Mathf.Deg2Rad), r.z * Mathf.Sin(a * Mathf.Deg2Rad) * Mathf.Sin(b * Mathf.Deg2Rad)));
    return l;
}
// Skin up to 1.1507 and 0.0846 forward, 0.148 wide at the eyes; hair 2 cm over it.
var skull = Ball(new Vector3(0, 1.055f, 0.0107f), new Vector3(0.074f, 0.0957f, 0.0739f));
// As on a real face: far more points low on the face than on top of the head.
for (var i = 0; i < 20000; i++) skull.Add(new Vector3(0.07f * Mathf.Sin(i * 0.37f), 1.01f + 0.06f * (i % 101) / 100f, 0.0107f + 0.07f * Mathf.Abs(Mathf.Cos(i * 0.37f))));
var withHair = skull.Concat(Ball(new Vector3(0, 1.055f, 0.0107f), new Vector3(0.094f, 0.1157f, 0.0939f))).ToList();

// Mouse ears: made for a head bone at 1.2136, |x| 0.038 to 0.155, y 1.2526 to 1.3774.
var mouse = new List<Vector3>();
foreach (var side in new[] { -1f, 1f }) mouse.AddRange(Ball(new Vector3(side * 0.0965f, 1.315f, -0.0277f), new Vector3(0.0585f, 0.0624f, 0.01f)));
foreach (var ownRoot in new Vector3?[] { new Vector3(-0.0387f, 1.1143f, 0.0361f), null })
{
    var e = PartFit.OnHead(mouse, 1.0096f / 1.2136f, new Vector3(0, 1.2136f, 0), ownRoot, withHair, headAt, k).Value;
    var on = mouse.Select(e.Apply).ToList();
    var foot = on.OrderBy(p => p.y).First();
    bool InHair(Vector3 p) => Mathf.Pow(p.x / 0.094f, 2) + Mathf.Pow((p.y - 1.055f) / 0.1157f, 2) + Mathf.Pow((p.z - 0.0107f) / 0.0939f, 2) < 1f;
    Check("the foot of the ears is in the hair", InHair(foot) || on.Where(p => p.y < foot.y + 0.02f).Any(InHair), true);
    Check("most of the ears shows", on.Count(p => !InHair(p)) > 0.6f * on.Count, true);
    Check("standing ears are on top, also when her own hang", foot.y > 1.09f && on.Max(p => p.y) > 1.2f, true);
    Check("ears in the middle", Mathf.Abs(on.Min(p => p.x) + on.Max(p => p.x)) < 0.002f, true);
}

// Hanging ears: inner ends up, outer ends down. They go where her own hanging ears are fixed.
var lop = new List<Vector3>();
for (var i = 0; i <= 50; i++) foreach (var side in new[] { -1f, 1f }) for (var w = -2; w <= 2; w++) lop.Add(new Vector3(side * (0.04f + 0.0022f * i), 1.40f - 0.003f * i, 0.005f * w));
var hung = PartFit.OnHead(lop, 1f, null, new Vector3(-0.0387f, 1.1143f, 0.0361f), withHair, headAt, k).Value;
var hungAt = lop.Select(hung.Apply).ToList();
Check("hanging ears start where her own do", Mathf.Abs(hungAt.Max(p => p.y) - 1.1143f) < 0.02f && Mathf.Abs(hungAt.Average(p => p.z) - 0.0361f) < 0.002f, true);
Check("hanging ears without own ones start on the head", PartFit.OnHead(lop, 1f, null, null, withHair, headAt, k).Value.to.y > 1.11f, true);

// A closed box counts as solid, a tube (a skirt) doesn't.
var box = new[] { new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, 1, -1), new Vector3(-1, 1, -1), new Vector3(-1, -1, 1), new Vector3(1, -1, 1), new Vector3(1, 1, 1), new Vector3(-1, 1, 1) };
var sidesOnly = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7, 0, 3, 7, 0, 7, 4, 1, 2, 6, 1, 6, 5 };
var closed = sidesOnly.Concat(new[] { 0, 1, 5, 0, 5, 4, 3, 2, 6, 3, 6, 7 }).ToArray();
var probe = new[] { new Vector3(0.1f, 0.2f, 0.3f), new Vector3(0.1f, 0.2f, 1.3f) };
Check("inside a box", string.Join(",", PartFit.Inside(probe, box, closed)), "True,False");
// A fine ball with a tail through it, as large as a real outfit mesh.
var ballPoints = new List<Vector3>();
var ballTriangles = new List<int>();
const int rings = 300, around = 300;
for (var r = 0; r <= rings; r++)
    for (var q = 0; q < around; q++)
        ballPoints.Add(0.1f * new Vector3(Mathf.Sin(Mathf.PI * r / rings) * Mathf.Cos(2 * Mathf.PI * q / around), Mathf.Cos(Mathf.PI * r / rings), Mathf.Sin(Mathf.PI * r / rings) * Mathf.Sin(2 * Mathf.PI * q / around)));
for (var r = 0; r < rings; r++)
    for (var q = 0; q < around; q++)
    {
        int a = r * around + q, b = r * around + (q + 1) % around;
        ballTriangles.AddRange(new[] { a, b, a + around, b, b + around, a + around });
    }
var line = Enumerable.Range(0, 400).Select(i => new Vector3(0.0123f, 0.0077f, -0.4f + 0.002f * i + 0.0001f)).ToList();
var clock = System.Diagnostics.Stopwatch.StartNew();
var insideBall = PartFit.Inside(line, ballPoints.ToArray(), ballTriangles);
Console.WriteLine($"{ballTriangles.Count / 3:N0} triangles, 400 points: {clock.ElapsedMilliseconds} ms");
Check("only the points in the ball are inside", line.Where((p, i) => insideBall[i] != p.magnitude < 0.0999f).Count(p => Mathf.Abs(p.magnitude - 0.1f) > 0.001f), 0);
Check("inside a tube", string.Join(",", PartFit.Inside(probe, box, sidesOnly)), "False,False");

// Rimless glasses: 0.1418 wide, y 1.5885 to 1.6205, lenses at z 0.078 to 0.0868, arms back to -0.0397.
var glasses = new List<Vector3>();
for (var x = -70; x <= 70; x += 2)
    for (var y = 0; y <= 32; y += 2) glasses.Add(new Vector3(x / 1000f, 1.5885f + y / 1000f, 0.0868f - 0.000001f * x * x));
for (var z = -39; z <= 80; z += 4) foreach (var side in new[] { -1, 1 }) glasses.Add(new Vector3(side * 0.0709f, 1.609f, z / 1000f));
var g = PartFit.Glasses(glasses, skull, eyesAt, headAt, k).Value;
var worn = glasses.Select(g.Apply).ToList();
Check("glasses at eye height", Mathf.Abs((worn.Min(p => p.y) + worn.Max(p => p.y)) / 2f - eyesAt.y) < 0.003f, true);
Check("glasses just in front of the face", worn.Max(p => p.z) > 0.0846f && worn.Max(p => p.z) < 0.105f, true);
Check("glasses as wide as the face", Mathf.Abs(worn.Max(p => p.x) - worn.Min(p => p.x) - 0.148f) < 0.006f, true);

// USB-C tail: 0.9 long, first bone at its front end, and a plug that hangs down there. Back skin at -0.0218.
var usb = new List<Vector3>();
for (var z = 0; z <= 899; z += 3) for (var a = 0; a < 360; a += 30) usb.Add(new Vector3(0.01f * Mathf.Cos(a * Mathf.Deg2Rad), 0.01f * Mathf.Sin(a * Mathf.Deg2Rad), 0.0218f - z / 1000f));
for (var y = 0; y <= 45; y += 3) usb.Add(new Vector3(0, -y / 1000f, 0.01f));
var back = Ball(new Vector3(0, 0.73f, 0.0382f), new Vector3(0.1f, 0.15f, 0.06f));
var tailFit = PartFit.OnBack(usb, new Vector3(0, 0, 0.0218f), new Vector3(0, 0.7301f, -0.012f), back, k).Value;
var tailAt = tailFit.Apply(new Vector3(0, 0, 0.0218f));
Check("tail at the height of her own", Mathf.Abs(tailAt.y - 0.7301f) < 0.001f, true);
Check("tail starts just inside the back", tailAt.z > -0.0218f && tailAt.z < -0.005f, true);

// "mouse set": ears and a tail in one mesh, both made for a head bone at 1.3 m.
var setVerts = new List<Vector3>(); var setTris = new List<int>();
void Piece(float y, int n) { for (var i = 0; i < n; i++) { var at = setVerts.Count; setVerts.Add(new Vector3(0, y, 0)); setVerts.Add(new Vector3(0.01f, y + 0.05f, 0)); setVerts.Add(new Vector3(0, y + 0.05f, 0.01f)); setTris.AddRange(new[] { at, at + 1, at + 2 }); } }
Piece(1.45f, 1); Piece(0.8f, 1);
string Gone(PartSlot wanted, out bool both) => string.Concat(PartFit.OtherEnd(setVerts.ToArray(), new[] { setTris.ToArray() }, wanted, 1.3f, out both).Select(r => r ? "x" : "-"));
Check("only the ears of a set", Gone(PartSlot.Ears, out var both1) + both1, "---xxxFalse");
Check("only the tail of a set", Gone(PartSlot.Tail, out _), "xxx---");
Check("ears and tail of a set", Gone(PartSlot.Ears | PartSlot.Tail, out _), "------");
setTris.AddRange(new[] { 0, 3, 4 });
Check("a set in one piece stays and is reported", Gone(PartSlot.Ears, out var both2) + both2, "------True");

Console.WriteLine(failed == 0 ? "All part checks passed." : $"{failed} check(s) failed.");
return failed == 0 ? 0 : 1;
