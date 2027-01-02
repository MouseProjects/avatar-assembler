using System; using System.Collections.Generic; using System.Linq; using UnityEngine; using Miffin.AvatarAssembler;
static class T {
  // A closed ellipsoid as a (u,v) sheet with a doubled seam; keep decides per triangle centre.
  static void Ball(Vector3 c, Vector3 r, int n, List<Vector3> pts, List<int> tris) {
    int o = pts.Count;
    for (int i=0;i<=n;i++) for (int j=0;j<=n;j++) { double a=2*Math.PI*(i%n)/n, b=Math.PI*j/n;
      pts.Add(c+new Vector3((float)(r.x*Math.Cos(a)*Math.Sin(b)),(float)(r.y*Math.Cos(b)),(float)(r.z*Math.Sin(a)*Math.Sin(b)))); }
    for (int i=0;i<n;i++) for (int j=0;j<n;j++) { int q=o+i*(n+1)+j; tris.AddRange(new[]{q,q+n+1,q+1,q+1,q+n+1,q+n+2}); }
  }
  static int Run(Func<Vector3,bool> shoe, bool delete) {
    var pts=new List<Vector3>(); var tris=new List<int>();
    Ball(new Vector3(0,0.05f,0), new Vector3(0.04f,0.03f,0.12f), 60, pts, tris);   // foot, toes at +z
    Ball(new Vector3(0,1,0), new Vector3(0.3f,0.8f,0.2f), 100, pts, tris);         // the rest of the body, untouched
    Ball(new Vector3(0,0.07f,0.1f), new Vector3(0.004f,0.001f,0.005f), 6, pts, tris);  // a nail, not joined to the toe
    var foot=60*60*2; var nail=foot+100*100*2; var all=tris.ToArray(); var P=pts.ToArray();
    Vector3 Mid(int t)=>(P[all[t*3]]+P[all[t*3+1]]+P[all[t*3+2]])/3;
    var keep=Enumerable.Range(0,all.Length/3).Select(t=>t>=foot||!delete||Mid(t).z>0.105f||Mid(t).z<-0.02f).ToArray();
    var sp=new List<Vector3>(); var st=new List<int>(); Ball(new Vector3(0,0.05f,0), new Vector3(0.055f,0.045f,0.14f), 50, sp, st);
    var cloth=new List<Vector3>();
    for (int t=0;t<st.Count;t+=3){ var m=(sp[st[t]]+sp[st[t+1]]+sp[st[t+2]])/3; if (shoe(m)) for(int k=0;k<3;k++) cloth.Add(sp[st[t+k]]); }
    var w=System.Diagnostics.Stopwatch.StartNew();
    var d=CutOffPieces.Find(P, all, keep, cloth, 0.16f);
    for (int t=0;t<d.Length;t++) if (d[t] && (!keep[t]||(t<foot?Mid(t).z<0.1f:t<nail))) throw new Exception("dropped the wrong triangle");
    Console.Write($"[{keep.Take(foot).Count(k=>k)} kept, {w.ElapsedMilliseconds} ms] "); if (d.Any(x=>x) && !d.Skip(nail).All(x=>x)) throw new Exception("the nail stayed"); return d.Count(x=>x);
  }
  // An upright tube (a leg or its tights) from bottom to top; hole leaves triangles out.
  static Vector3[] Tube(float r, float bottom, float top, int n, Func<Vector3,bool> hole=null) {
    var c=new List<Vector3>(); Vector3 P(int i,int j)=>new Vector3((float)(r*Math.Cos(2*Math.PI*i/n)),bottom+(top-bottom)*j/n,(float)(r*Math.Sin(2*Math.PI*i/n)));
    for(int i=0;i<n;i++) for(int j=0;j<n;j++) foreach(var t in new[]{new[]{P(i,j),P(i+1,j),P(i,j+1)},new[]{P(i,j+1),P(i+1,j),P(i+1,j+1)}})
      if(hole==null||!hole((t[0]+t[1]+t[2])/3)) c.AddRange(t);
    return c.ToArray();
  }
  // A closed, flattened ball lying on the leg at x = +r.
  static Vector3[] Bow(float wide, float gap) { var p=new List<Vector3>(); var t=new List<int>(); Ball(new Vector3(0.08f+gap+0.004f,0.5f,0), new Vector3(0.004f,wide/2,wide/2), 24, p, t); return t.Select(i=>p[i]).ToArray(); }
  static bool At(SkinCover c, float y, float z=0) { var x=(float)Math.Sqrt(0.08*0.08-z*z); var p=new Vector3(x,y,z); return c.Hides(p,p-new Vector3(0,y,0)==Vector3.zero?Vector3.right:new Vector3(x,0,z)/0.08f); }
  static void Covers(Action<string,bool,bool> check) {
    const float reach=0.0074f;                                  // Kaguya's: 6 mm at 1.4 m
    var tights=new SkinCover(Tube(0.082f,0.2f,0.8f,90),reach);
    check("under tights",At(tights,0.5f),true);
    check("2 cm above the tights",At(tights,0.82f),false);
    check("3 mm below their top",At(tights,0.797f),false);
    check("4 cm below their top",At(tights,0.76f),true);
    check("skin 1 mm through the tights",new SkinCover(Tube(0.079f,0.2f,0.8f,90),reach).Hides(new Vector3(0.08f,0.5f,0),Vector3.right),true);
    var bow=new SkinCover(Bow(0.026f,0.002f),reach);
    foreach(var z in new[]{0f,0.006f,0.012f,0.016f}) check($"bow, {z*1000} mm off its middle",At(bow,0.5f,z),false);
    var torn=new SkinCover(Tube(0.082f,0.2f,0.8f,90,m=>m.x>0&&Math.Abs(m.z)<0.006f&&Math.Abs(m.y-0.5f)<0.01f),reach);
    check("under a gap in the cloth",At(torn,0.5f),false);
    check("beside the gap",At(torn,0.5f,0.01f),false);
    check("far from the gap",At(torn,0.6f),true);
    var w=System.Diagnostics.Stopwatch.StartNew(); var boot=new SkinCover(Tube(0.082f,0.2f,0.8f,155),reach); var ready=w.ElapsedMilliseconds;
    System.Threading.Tasks.Parallel.For(0,15000,i=>{ var a=i*0.01; var n=new Vector3((float)Math.Cos(a),0,(float)Math.Sin(a)); boot.Hides(n*0.08f+Vector3.up*(0.25f+0.5f*i/15000),n); });
    Console.WriteLine($"48,050 cloth triangles: ready in {ready} ms, 15,000 points in {w.ElapsedMilliseconds-ready} ms");
  }
  // A bow moves as one; a large piece moves point by point; a bow mostly under something else stays.
  static void Lifts(Action<string,bool,bool> check) {
    var bow=Bow(0.026f,0.002f); var leg=Tube(0.082f,0.2f,0.8f,30); var v=bow.Concat(leg).ToArray(); var tris=Enumerable.Range(0,v.Length).ToArray();
    Vector3[] Move(bool under) { var m=v.Select((p,i)=>i>=bow.Length||!under&&p.x<0.088f?new Vector3(p.x,0,p.z).normalized:Vector3.zero).ToArray(); LoosePieces.KeepSmallWhole(v,tris,m,0.17f); return m; }
    var a=Move(false); check("bow moves as one",a.Take(bow.Length).All(x=>x==a[0])&&a[0].x>0.99f,true);
    check("leg keeps its own directions",a.Skip(bow.Length).Distinct().Count()>20,true);
    check("covered bow moves",Move(true).Take(bow.Length).Any(x=>x!=Vector3.zero),false);
  }
  static void Main(){
    int bad=0; void Check(string n,int got,bool some){ Console.WriteLine($"{n}: {got} dropped {( (got>0)==some?"ok":"WRONG")}"); if((got>0)!=some) bad++; }
    Check("closed shoe", Run(m=>true,true), true);
    Check("shoe open at the ankle", Run(m=>!(m.y>0.08f&&m.z<-0.02f),true), true);
    Check("open toe", Run(m=>m.z<0.11f,true), false);
    Check("peep hole", Run(m=>!(m.z>0.1f&&m.y>0.055f),true), false);
    Check("sandal sole only", Run(m=>m.y<0.03f,true), false);
    Check("no clothes", Run(m=>false,true), false);
    Check("nothing deleted", Run(m=>true,false), false);
    Covers((n,got,want)=>{ Console.WriteLine($"{n}: {(got?"hidden":"stays")} {(got==want?"ok":"WRONG")}"); if(got!=want) bad++; });
    Lifts((n,got,want)=>{ Console.WriteLine($"{n}: {got} {(got==want?"ok":"WRONG")}"); if(got!=want) bad++; });
    Environment.Exit(bad);
  }
}
