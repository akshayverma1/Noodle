using System;
using Noodle.Core;
using static System.Math;

namespace Noodle.Tests
{
    internal static class LoopGradeTests
    {
        internal static double Peak(ConnectPath path)
        {
            if (path == null || !NativeFit.TryFit(path, out var fit, 3) && !NativeFit.TryTightLoop(path, out fit))
                return double.PositiveInfinity;
            double peak = 0;
            foreach (var c in fit.Segments)
                peak = Max(peak, GradeExtrema.Measure(c.A, c.B, c.C, c.D).Magnitude);
            return peak;
        }

        private static void CheckBranchLandings()
        {
            // Outer lanes of two 16 m highways. With a 6 degree fork,
            // cutting the first spiral at 20 m lands inside the mainline.
            double a = PI / 10, turn = PI / 30;
            double x = 60 + 4 * Sin(a), y = 60 - 4 * Cos(a);
            var start = new LanePose(x, -y, 0, Cos(a - turn), -Sin(a - turn));
            var end = new LanePose(-y, x, 0, Sin(a - turn), -Cos(a - turn));
            double distance = start.DistanceTo(end);
            double automatic = LoopSolver.SuggestRadius(distance, 8);
            foreach (double radius in new[] { automatic, 101 })
            foreach (bool over in new[] { false, true })
            {
                const double landing = 75;
                if (!LoopSolver.TryCrossing(start, end, radius, null, over, 8.75, 0, null,
                    out var path, halfWidth: 4, flatStart: landing, flatEnd: landing, gradeLimit: 6,
                    tangentStart: landing, tangentEnd: landing) || !NativeFit.TryFit(path, out var fit, 3))
                    throw new Exception("A loop with two straight branches no longer fits");
                double first = fit.Segments[0].End, last = fit.Segments[fit.Segments.Count - 1].Start;
                if (first < landing - .001 || path.Length - last < landing - .001 ||
                    path.At(0).DistanceTo(start) > .001 || path.At(path.Length).DistanceTo(end) > .001 ||
                    Abs(path.At(first).Z) > .001 || Abs(path.At(last).Z) > .001 || Peak(path) > 6.0005)
                    throw new Exception("A loop lost its selected lane, level junction or approach length");
            }
        }

        public static void Run(bool sweep = false, int cases = 640)
        {
            CheckBranchLandings();
            var a = new LanePose(355,-245,460,1,0);
            int checkedFits = 0;
            foreach (bool over in new[] { true, false })
            foreach (bool eased in new[] { true, false })
            foreach (double cap in new[] { 6, 4.5, 1.5 })
            foreach (double flat in new[] { 0, 29.0 })
            {
                var b = new LanePose(355,-91,460,-1,0);
                double r = LoopSolver.SuggestRadius(a.DistanceTo(b),8);
                if (!LoopSolver.TryCrossing(a,b,r,null,over,8.75,0,null,out var p,eased,.39,4,
                    flatStart:flat,flatEnd:flat,gradeLimit:cap) || Peak(p)>cap+.0005)
                    throw new Exception($"Default loop grade {Peak(p)} > {cap} over={over} eased={eased} landing={flat}");
                if (p.Crossing.Repositioned || p.At(0).DistanceTo(a) > 1e-6 || p.At(p.Length).DistanceTo(b) > 1e-6 ||
                    Abs(Abs(p.Crossing.SecondLevel-p.Crossing.FirstLevel)-8.75)>1e-6 ||
                    Abs(p.Crossing.First-(p.Length-p.Crossing.Second)) > .01)
                    throw new Exception("The default loop changed the ends, clearance or symmetry");
                if (!LoopSolver.TryCrossing(a,b,r,null,over,8.75,0,null,out var q,eased,.39,4,
                    previous:p.Crossing,flatStart:flat,flatEnd:flat,gradeLimit:cap) ||
                    Abs(q.Length-p.Length)>1e-6 || LoopSolver.ArcCentre(q).DistanceTo(LoopSolver.ArcCentre(p))>1e-6)
                    throw new Exception("Rechecking a fitted grade changed the alignment");
                ++checkedFits;
            }
            var one = new LanePose(0,0,0,1,0);
            var same = new LanePose(260,0,0,1,0);
            if (!LoopSolver.TryCrossing(one,same,82,false,false,8.75,0,null,out var pair,halfWidth:4,gradeLimit:6) ||
                Abs(LoopSolver.ArcCentre(pair).X-130)>.01 || Peak(pair)>6.0005)
                throw new Exception("Symmetric exits should keep the crossing centred under a grade limit");
            var start = new LanePose(0,0,0,0,1);
            var end = new LanePose(220,96,0,1,0);
            if (!LoopSolver.TryCrossing(start,end,77,null,true,8.75,0,null,out var direct,halfWidth:4,gradeLimit:6) ||
                direct.Pieces.Count!=5 || Peak(direct)>6.0005)
                throw new Exception("A straight approach with enough room should not acquire an extra bend");
            if (!sweep)
            {
                // Very close, oblique ends and nearly parallel, offset ends.
                // Several of these previously met the reference slope but
                // overshot after conversion to the game's cubic sections.
                int[] regressions = { 275,860,1555,1766,1814,1972,2010,2162,2996,3283,5583,6766,6869,7741,8264 };
                var layouts = Noodle.Testing.LoopLayouts.Generate(8265);
                foreach (var i in regressions)
                {
                    var (p,q,h,bloss,upper,blend) = layouts[i];
                    bool Fit(ConnectPath s) => NativeFit.TryFit(s, out _, 3) || NativeFit.TryTightLoop(s, out _);
                    if (!LoopSolver.TryCrossing(p,q,LoopSolver.SuggestRadius(p.DistanceTo(q),2*h),null,upper,
                        8.75,0,null,out var path,bloss,blend,h,Fit,clampToMinimum:true,gradeLimit:6) ||
                        Peak(path) > 6.0005 || path.At(0).DistanceTo(p) > .0001 || path.At(path.Length).DistanceTo(q) > .0001)
                        throw new Exception($"Grade fit lost a pick or exceeded 6% on layout {i+1}");
                }
                Console.WriteLine($"PASS {regressions.Length} skew and short approaches with a 6% limit.");
                Console.WriteLine($"Auto loop grades: {checkedFits} fixed, balanced approaches at 6%, 4.5% and 1.5%");
                return;
            }
            int total = 0, before = 0, after = 0, lost = 0, overCap = 0;
            foreach (var (x,y,half,eased,over,ratio) in Noodle.Testing.LoopLayouts.Generate(cases))
            {
                double r = LoopSolver.SuggestRadius(x.DistanceTo(y), half * 2);
                bool Accept(ConnectPath candidate) => NativeFit.TryFit(candidate,out _,3) || NativeFit.TryTightLoop(candidate,out _);
                LoopSolver.TryCrossing(x,y,r,null,over,8.75,0,null,out var p,eased,ratio,half,Accept,clampToMinimum:true);
                LoopSolver.TryCrossing(x,y,r,null,over,8.75,0,null,out var q,eased,ratio,half,Accept,clampToMinimum:true,gradeLimit:6);
                bool original = Peak(p) <= 6.0005;
                double final = Peak(q);
                bool ok = final <= 6.0005;
                if (original) ++before;
                if (ok) ++after;
                if (original && !ok) ++lost;
                if (!ok && (total - after < 6))
                    Console.WriteLine($"Layout {total+1} b({y.X:F2}, {y.Y:F2}, {y.Z:F2}), {Atan2(x.Ty,x.Tx):F2}, {Atan2(y.Ty,y.Tx):F2}, width {2*half}, ratio {ratio}, {over}, radius {r:F1}, used {q?.Crossing.Radius:F1}, length {q?.Length:F1}, grade {final:F2}, A {q?.Crossing.First:F1}, B {q?.Length-q?.Crossing.Second:F1}");
                if (q != null && !ok)
                {
                    double high = 0;
                    for (double at=0;at<q.Length;at+=.5) high=Max(high,Abs(q.GradeAt(at)));
                    if (high<=6) ++overCap;
                }
                ++total;
            }
            if (lost > 0 || overCap > 0 || after < total * .99)
                throw new Exception($"Loop placement regression, lost {lost}, overshoot {overCap}, ready {after} of {total}");
            Console.WriteLine($"6% with native curves: {before} -> {after}/{total}, newly blocked {lost}, cubic overshoots {overCap}.");
        }
    }
}
