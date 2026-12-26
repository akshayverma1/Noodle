using System;
using Noodle.Core;
using static System.Math;

namespace Noodle.Tests
{
    internal static class BendTests
    {
        public static void Run()
        {
            int resized = 0, moved = 0, both = 0, checkedFits = 0;
            var samples = Noodle.Testing.LoopLayouts.Generate(96);
            int index = 0;
            foreach (var (a,b,half,eased,over,ratio) in samples)
            {
                ++index;
                void Check(bool valid, string what)
                {
                    if (!valid) throw new Exception($"Approach bends on layout {index} {what}");
                }
                double radius = LoopSolver.SuggestRadius(a.DistanceTo(b), half * 2);
                if (!LoopSolver.TryCrossing(a,b,radius,null,over,8.75,0,null,out var initial,eased,ratio,half)) continue;
                var centre = LoopSolver.ArcCentre(initial);
                var p = initial;
                foreach (bool first in new[] { true, false })
                {
                    var c = p.Crossing;
                    double r = c.BendRadius(first), opposite = c.BendRadius(!first);
                    if (r == 0)
                    {
                        Check(!LoopSolver.TryResizeBend(c,first,60,out _), "straight has a radius control");
                        continue;
                    }
                    Check(LoopSolver.TryBendCentre(p,first,out var origin,out var rim) &&
                        Abs(origin.DistanceTo(rim) - r) < .002, "incorrect arc centre");
                    Check(!LoopSolver.TryMoveBend(c,first,double.NaN,0,out _) &&
                        !LoopSolver.TryResizeBend(c,first,double.PositiveInfinity,out _), "invalid input");
                    void Verify(ConnectPath result)
                    {
                        var cross = result.Crossing;
                        Check(result.At(0).DistanceTo(a) < 1e-6 && result.At(result.Length).DistanceTo(b) < 1e-6 &&
                            cross.BendRadius(!first) == opposite && cross.Over == over && cross.Radius == c.Radius &&
                            cross.BendEdited(first) && centre.DistanceTo(LoopSolver.ArcCentre(result)) < .002 &&
                            Abs(Abs(cross.SecondLevel - cross.FirstLevel) - 8.75) < 1e-6,
                            "another end, circle or level moved");
                        if (NativeFit.TryFit(result,out _,3)) checkedFits++;
                    }
                    if (!LoopSolver.TryResizeBend(c,first,r + 1.375,out var larger)) continue;
                    Verify(larger);
                    Check(Abs(larger.Crossing.BendRadius(first) - r - 1.375) < 1e-8, "radius missed");
                    resized++;
                    Check(LoopSolver.TryResizeBend(larger.Crossing,first,null,out var restored) &&
                        !restored.Crossing.BendEdited(first) && Abs(restored.Crossing.BendRadius(first) - r) < 1e-6 &&
                        Abs(p.Length - restored.Length) < .0001, "automatic radius did not restore");
                    var join = first ? a : b;
                    double direction = first ? 1 : -1;
                    double x = origin.X + direction * join.Tx * 4, y = origin.Y + direction * join.Ty * 4;
                    if (!LoopSolver.TryMoveBend(c,first,x,y,out var drag)) continue;
                    Verify(drag);
                    Check(LoopSolver.TryBendCentre(drag,first,out var target,out _) &&
                        Abs(target.X - x) + Abs(target.Y - y) < .002, "drag missed the cursor");
                    Check(!LoopSolver.TryMoveBend(c,first,x,y,out _,_ => false), "ignored native validation");
                    p = drag;
                    moved++;
                    if (drag.Crossing.BendEdited(!first)) both++;
                }
            }
            if (resized < 60 || moved < 50 || both < 12 || checkedFits < 60)
                throw new Exception($"Approach coverage too low {resized}/{moved}/{both}/{checkedFits}");
            Console.WriteLine($"{resized} independent approach radii, {moved} centre drags, {both} dual edits, {checkedFits} native fits passed.");
        }
    }
}
