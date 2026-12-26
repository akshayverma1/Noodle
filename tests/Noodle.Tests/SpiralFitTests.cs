using System;
using static System.Math;
using Noodle.Core;

namespace Noodle.Tests
{
    internal static class SpiralFitTests
    {
        public static void Run()
        {
            int tests = 0;
            void Check(bool yes, string what)
            {
                ++tests;
                if (!yes) throw new Exception("Smooth fit " + what);
            }
            LanePose P(double x, double y) => new LanePose(x, y, 4, 1, 0);
            LanePose[][] Survey(LanePose[] nodes, double bias)
            {
                var edges = new LanePose[nodes.Length - 1][];
                for (int i = 0; i < edges.Length; i++)
                {
                    var a = nodes[i]; var b = nodes[i + 1];
                    double delta = (i == 0 || i == edges.Length - 1) ? 0 : bias;
                    edges[i] = new[] { a, P((2*a.X+b.X)/3,(2*a.Y+b.Y)/3+delta),
                        P((a.X+2*b.X)/3,(a.Y+2*b.Y)/3+delta), b };
                }
                return edges;
            }
            ConnectPath Fit(LanePose[] nodes, double length, LanePose[][] edges, bool eased = false)
            {
                Check(ThroughSolver.TrySmooth(nodes,0,eased,false,null,null,out var result,out var design,edges,length),
                    "rejected a suitable road");
                Check(result.Length == edges.Length && design.Pieces.Count == edges.Length, "span count");
                for (int i = 0; i < result.Length; i++)
                {
                    var source = result[i].At(0);
                    var station = design.At(i == 0 ? 0 : design.EndStation(i-1));
                    Check(source.DistanceTo(station)<1e-6 && result[i].D.Z == 4, "station or height");
                    if (i > 0)
                        Check(Abs(design.Pieces[i].Start-design.Pieces[i-1].End) < 1e-8, "curvature discontinuity");
                    if (length == 0) Check(source.DistanceTo(nodes[i])<1e-6, "moved pinned node");
                }
                return design;
            }
            double Energy(ConnectPath path)
            {
                double v = 0;
                foreach (var s in path.Pieces) v += Pow(s.End-s.Start,2)/s.Length;
                return v;
            }
            // The same endpoints and bearings can enclose very different
            // routes. An endpoint-only interpolant would erase both bows.
            foreach (var side in new[] {1,-1})
            foreach (bool eased in new[] {true,false})
            {
                var nodes = new LanePose[15];
                for(int i=0;i<nodes.Length;i++)
                    nodes[i] = P(28*i,side*(44*Pow(Sin(PI*i/14),2) + (i > 0 && i < 14 ? 2.5*(i%2==0?-1:1) : 0)));
                var original = Survey(nodes,0);
                var through = Fit(nodes,0,original,eased);
                var fair = Fit(nodes,160,original,eased);
                Check(side*fair.At(fair.Length*.5).Y>39 && side*fair.At(fair.Length*.5).Y<46,"lost the large bow");
                Check(Energy(fair)<Energy(through)*.1, "high-frequency wobble remains");
                var other = Fit(nodes,160,Survey(nodes,4*side),eased);
                Check(side*(other.At(other.Length*.5).Y-fair.At(fair.Length*.5).Y)>.45,
                    "ignored the asphalt between identical nodes");
            }
            var wiggle = new double[]{0,0,6,25,16,36,29,40,40};
            var w = new LanePose[wiggle.Length];
            for(int i=0;i<w.Length;i++) w[i]=P(40*i,wiggle[i]);
            var demo = Fit(w,160,Survey(w,0));
            double previous = 0;
            for(int i=0;i<w.Length-1;i++)
            {
                var p = demo.At(demo.EndStation(i));
                Check(p.Y > previous, $"practice reverse bend {i} {previous:F2} to {p.Y:F2}");
                previous=p.Y;
            }

            // A true circular arc with very unequal node intervals should
            // incur no penalty and may face behind its starting direction.
            var arc = new LanePose[8];
            var t = new double[]{0,.21,.58,.91,1.6,2,2.45,3.9};
            for(int i=0;i<t.Length;i++) arc[i]=new LanePose(80*Sin(t[i]),80*(1-Cos(t[i])),4,Cos(t[i]),Sin(t[i]));
            Check(ThroughSolver.TrySmooth(arc,0,false,false,null,null,out var spans,out var circular), "arc over 180 degrees");
            for(int i=0;i<spans.Length;i++)
                Check(spans[i].At(0).DistanceTo(arc[i])<1e-5 && Abs(circular.Pieces[i].Start-1.0/80)<1e-8,
                    "flattened a circular arc");
            Check(!ThroughSolver.TrySmooth(w,0,false,false,null,null,out _,out _,Survey(arc,0)), "mismatched survey");
            Check(!ThroughSolver.TrySmooth(w,0,false,false,null,null,out _,out _,smoothing:-.01), "negative distance");
            Console.WriteLine($"{tests} clothoid survey, detail, arc and curvature checks passed.");
        }
    }
}
