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
  static void Main(){
    int bad=0; void Check(string n,int got,bool some){ Console.WriteLine($"{n}: {got} dropped {( (got>0)==some?"ok":"WRONG")}"); if((got>0)!=some) bad++; }
    Check("closed shoe", Run(m=>true,true), true);
    Check("shoe open at the ankle", Run(m=>!(m.y>0.08f&&m.z<-0.02f),true), true);
    Check("open toe", Run(m=>m.z<0.11f,true), false);
    Check("peep hole", Run(m=>!(m.z>0.1f&&m.y>0.055f),true), false);
    Check("sandal sole only", Run(m=>m.y<0.03f,true), false);
    Check("no clothes", Run(m=>false,true), false);
    Check("nothing deleted", Run(m=>true,false), false);
    Environment.Exit(bad);
  }
}
