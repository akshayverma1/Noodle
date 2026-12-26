using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using static System.Math;
using Noodle.Core;

namespace Noodle.Tests
{
    internal static class ElasticTests
    {
        internal static void Run()
        {
            int checks = 0;
            void Require(bool condition, string message)
            {
                if (!condition) throw new Exception("Elastic move " + message);
                checks++;
            }
            LanePose P(double x, double y = 0, double z = 0) => new LanePose(x,y,z,1,0);
            var s = new double[] {0,18,50,58,102,185,218,300};
            var original = s.Select(x=>P(x)).ToArray();
            // Elastic.json preserves reference results from the original Move prototype.
            using var data = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Elastic.json")));
            foreach (var gesture in data.RootElement.EnumerateArray())
            {
                int pivot = gesture.GetProperty("index").GetInt32(), stiff = gesture.GetProperty("stiffness").GetInt32();
                double dy = gesture.GetProperty("dy").GetDouble();
                Require(ThroughSolver.TryElastic(original,s,pivot,P(s[pivot],dy),stiff,false,null,null,null,out var parts),
                    $"prototype gesture {pivot} {dy} {stiff}");
                for(int i=0;i<s.Length;++i)
                {
                    var p = i == parts.Length ? parts[i-1].D : parts[i].A;
                    Require(Abs(p.X-s[i])+Abs(p.Y-gesture.GetProperty("expected")[i].GetDouble())<1e-8, "prototype drift");
                    if (i>0 && i<parts.Length)
                    {
                        var l = parts[i-1].At(1); var r = parts[i].At(0);
                        Require(l.DistanceTo(r)<1e-7 && l.Tx*r.Tx+l.Ty*r.Ty>.9999999, "kink");
                    }
                }
            }
            var corners = new bool[s.Length];
            corners[4]=true;
            Require(ThroughSolver.TryElastic(original,s,4,P(102,38),45,false,corners,0,0,out var corner), "corner rejected");
            var a=corner[3].At(1);var b=corner[4].At(0);
            Require(a.DistanceTo(b)<1e-7 && a.Tx*b.Tx+a.Ty*b.Ty<.99 && a.Y==38, "corner rounded or missed");
            Require(corner[0].A.Y==0 && corner[6].D.Y==0 && Abs(corner[0].At(0).Ty)<1e-7 &&
                Abs(corner[6].At(1).Ty)<1e-7, "moved roads outside the selected reach");
            Require(!ThroughSolver.TryElastic(original,s,0,P(0,15),45,false,null,0,null,out _), "moved fixed junction");
            var selected = new bool[s.Length];
            selected[1] = selected[4] = selected[5] = true;
            foreach (bool single in new[] { true, false })
            foreach (int stiffness in new[] { 0, 45, 100 })
            {
                NativeSegment[] baseline = null;
                foreach (int grip in new[] { 1, 4, 5 })
                {
                    Require(ThroughSolver.TryElastic(original, s, grip, P(s[grip]+2,6,1.5), stiffness,
                        single, null, 0, 0, out var group, selected), "multi-grip solve");
                    baseline ??= group;
                    for (int i = 0; i < s.Length; ++i)
                    {
                        var p = i == group.Length ? group[i-1].D : group[i].A;
                        var same = i == group.Length ? baseline[i-1].D : baseline[i].A;
                        Require(Abs(p.X-same.X)+Abs(p.Y-same.Y)+Abs(p.Z-same.Z)<1e-8, "grip order changed group");
                        if (selected[i]) Require(Abs(p.X-s[i]-2)+Abs(p.Y-6)+Abs(p.Z-1.5)<1e-8, "selection drift");
                        else if (single || i == 0 || i == group.Length)
                            Require(Abs(p.X-s[i])+Abs(p.Y)+Abs(p.Z)<1e-8, "moved unselected node");
                        else Require(p.Y>0 && p.Y<=6, "overlapping influences accumulated");
                    }
                }
            }
            selected[0] = true;
            Require(!ThroughSolver.TryElastic(original,s,1,P(18,5),45,false,null,0,null,out _,selected),
                "group moved fixed junction");
            Require(!ThroughSolver.TryElastic(original,s,1,P(18,5),45,false,null,0,null,out _,new bool[4]),
                "accepted stale selection");
            var graded = s.Select(x=>P(x,0,104+x*.02)).ToArray();
            Require(ThroughSolver.TryElastic(graded,s,5,P(185,48,107.7),45,false,null,null,null,out var slope), "graded move");
            foreach(var e in slope)
                Require(Abs((e.D.Z-e.A.Z)/e.End-.02)<1e-8, "changed uniform grade");
            Require(ThroughSolver.TryElastic(new[] { P(0),P(100) },new[] {0.0,100},1,P(86,24),
                45,true,null,null,null,out var end) && end[0].D.Y==24 && end[0].A.Y==0,"one edge endpoint");
            var bezier = new[] { P(0),P(1),P(6),P(100) };
            Require(Abs(ThroughSolver.MeasureRun(bezier,.5)-15.125)<1e-8 &&
                Abs(ThroughSolver.MeasureRun(bezier)-100)<1e-8,"station measured by parameter");
            Console.WriteLine($"{checks} elastic move, endpoint, corner, grade and gesture checks passed.");
        }
    }
}
