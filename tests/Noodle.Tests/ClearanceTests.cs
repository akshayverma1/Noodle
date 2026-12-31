using System;
using System.Linq;
using Noodle.Core;
using static System.Math;

namespace Noodle.Tests
{
    internal static class ClearanceTests
    {
        public static void Run()
        {
            var spans = Enumerable.Range(0,18).Select(i => Enumerable.Range(0,4)
                .Select(k => new NativePoint(i*90+k*30,0,20)).ToArray()).ToArray();
            var targets = new[] { (4, .5, 30.25, true), (12, .5, 11.75, false), (14, .5, 13.0, false) };
            var result = ClearanceFit.Fit(spans, targets, new[] { 9 }, 6);
            double Mid(int i) => (result[i][0].Z+result[i][3].Z+3*(result[i][1].Z+result[i][2].Z))/8;
            if (Mid(4) < 30 || Mid(12) > 12 || Mid(14) > 13.25) throw new Exception("Did not fit all crossings");
            if (result[0][0].Z != 20 || result[0][1].Z != 20 || result[17][2].Z != 20 || result[17][3].Z != 20 ||
                result[8][2].Z != 20 || result[9][1].Z != 20 || result[9][0].Z != 20)
                throw new Exception("Moved a fixed approach");
            for (int i=0; i<result.Length; ++i)
            {
                var c = result[i];
                if (GradeExtrema.Measure(c[0],c[1],c[2],c[3]).Magnitude > 6.005)
                    throw new Exception("Exceeded grade target");
                for (int k=0;k<4;k++)
                    if (c[k].X != spans[i][k].X || c[k].Y != spans[i][k].Y || spans[i][k].Z != 20)
                        throw new Exception("Changed horizontal alignment or source");
                if (i == 0) continue;
                var prev = result[i-1];
                if (c[0].Z != prev[3].Z || Abs(c[1].Z - c[0].Z - prev[3].Z + prev[2].Z) > 1e-8)
                    throw new Exception("Discontinuous grade");
            }
            var level = ClearanceFit.Fit(spans, new[] { (3,.5,10d,true) }, Array.Empty<int>(), 1.5);
            if (level.SelectMany(r=>r).Any(p=>p.Z!=20)) throw new Exception("Moved a clear deck");
            var partial = ClearanceFit.Fit(spans, new[] { (1,.6,60d,true), (3,.5,10d,false) }, new[] { 7 }, 1.49);
            if (partial.Any(c=>GradeExtrema.Measure(c[0],c[1],c[2],c[3]).Magnitude>1.492) ||
                partial[1][3].Z<=20.2 || partial[0][0].Z!=20 || partial[7][0].Z!=20)
                throw new Exception("A difficult crossing lost the usable part of a rail profile");
            Console.WriteLine("Simultaneous crossings, grade continuity and fixed junctions passed.");
        }
    }
}
