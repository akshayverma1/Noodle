// One JSON value per line. No game, filesystem or network access is needed
// by the solver. Every curve in the result is a Noodle native fit.
using System.Text.Json;
using Noodle.Core;

var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
while (Console.ReadLine() is string line)
{
    try
    {
        var op = JsonSerializer.Deserialize<Request>(line, options)!;
        Console.WriteLine(JsonSerializer.Serialize(op.Solve(), options));
    }
    catch (Exception ex)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { error = ex.Message }, options));
    }
}

record Point(double X, double Z, double Y, double? Bearing = null, double Curvature = 0)
{
    public LanePose Pose(double bearing = 0)
    {
        var angle = (Bearing ?? bearing) * Math.PI / 180;
        return new LanePose(X, -Z, Y, Math.Sin(angle), -Math.Cos(angle), Curvature);
    }
    public NativePoint Native() => new(X, -Z, Y);
    public static object World(NativePoint p) => new { x = p.X, z = -p.Y, y = p.Z };
}

record Bound(int Span, double T, double Height, bool Above);
record Request(string Kind, Point[]? Points, Point[][]? Curves, double Width = 10,
    double Bend = 0, double Turn = 0, double Grade = 0, double? Rise = null,
    double? Entry = null, double? Exit = null, double? Ease = null, bool Straight = false,
    bool Eased = true, double? Taper = null, double Run = 0, double Offset = 0,
    double Mouth = 0, double Angle = 0, double? Radius = null, bool? Right = null,
    bool Over = true, double Clearance = 10, double Limit = 6, double[]? Stations = null,
    double[]? Heights = null, double[]? Samples = null, int[]? FixedNodes = null, Bound[]? Bounds = null)
{
    static object[] Geometry(IEnumerable<NativeSegment> spans) => spans.Select(c =>
        new[] { Point.World(c.A), Point.World(c.B), Point.World(c.C), Point.World(c.D) }).ToArray();

    static object Measure(Point[] span)
    {
        var g = GradeExtrema.Measure(span[0].Native(), span[1].Native(), span[2].Native(), span[3].Native());
        return new { grade = double.IsFinite(g.Grade) ? (double?)g.Grade : null, t = g.Parameter };
    }

    public object Solve()
    {
        if (Kind == "grades") return new { grades = Curves!.Select(Measure) };
        if (Kind == "clearance")
        {
            var curves = ClearanceFit.Fit(Curves!.Select(s => s.Select(p => p.Native()).ToArray()).ToArray(),
                Bounds!.Select(b => (b.Span,b.T,b.Height,b.Above)).ToArray(), FixedNodes!, Limit);
            var peaks = curves.Select(q => GradeExtrema.Measure(q[0],q[1],q[2],q[3]).Magnitude);
            return new { curves = curves.Select(q => q.Select(Point.World)), maxGrade = peaks.Max() };
        }
        if (Kind == "profile")
        {
            var curve = VerticalCurve.Terrain(Stations!, Heights!, false,
                Entry.HasValue, Exit.HasValue, Entry ?? 0, Exit ?? 0);
            return new { samples = Samples!.Select(s => new { y = curve.Height(s), grade = curve.Grade(s) }) };
        }
        if (Kind == "follow")
        {
            var source = Curves!.Select(c => c.Select(p => p.Pose()).ToArray()).ToArray();
            var result = ParallelFit.TryFit(source, Offset, Width / 2, out var spans);
            if (result != ParallelFit.Problem.None)
                throw new ArgumentException(result == ParallelFit.Problem.Fold ?
                    "The inside offset folds back. Reduce the gap or follow the outside." :
                    "The offset cannot follow this curve. Reduce the gap or shorten the stretch.");
            return new { solver = "ParallelFit", curves = Geometry(spans.Select(x => x.Curve)) };
        }
        var p = Points!;
        if (Kind == "ramp")
        {
            if (!ParallelFork.TryDivideArm(p[0].Pose(), Mouth, Offset, Taper ?? 100, Run,
                Grade, Rise, out var arm, Angle, false, Turn))
                throw new ArgumentException("The ramp could not fit the requested turn. Lengthen the taper.");
            return new { solver = "ParallelFork", curves = Geometry(arm.Segments) };
        }
        if (p.Length < 2) throw new ArgumentException("A route needs two different ends.");
        double bearing = Math.Atan2(p[^1].X - p[0].X, p[^1].Z - p[0].Z) * 180 / Math.PI;
        LanePose a = p[0].Pose(bearing), b = p[^1].Pose(bearing);
        ConnectPath path;
        string solver;
        if (Kind == "loop")
        {
            var span = Math.Sqrt(Math.Pow(b.X-a.X, 2) + Math.Pow(b.Y-a.Y, 2));
            if (!LoopSolver.TryCrossing(a, b, Radius ?? LoopSolver.SuggestRadius(span, Width),
                Right, Over, Clearance, Grade, Rise, out path, Eased, halfWidth: Width / 2,
                clampToMinimum: Radius == null, gradeLimit: Limit,
                contactGradeA: Entry ?? 0, contactGradeB: Exit ?? 0))
                throw new ArgumentException("The loop does not fit these approaches. Check their directions or change its radius.");
            solver = "LoopSolver";
        }
        else
        {
            if (p.Length == 2 && ConnectSolver.TrySolve(a, b, out path, Straight, Entry ?? 0, Bend, Eased))
                solver = "ConnectSolver";
            else if (Bend == 0 && ThroughSolver.TrySolve(p.Select(x => x.Pose(bearing)).ToArray(),
                out path, Eased, lockStart: p[0].Bearing.HasValue, lockEnd: p[^1].Bearing.HasValue))
                solver = "ThroughSolver";
            else throw new ArgumentException("The end directions cannot be joined with this bend. Allow more room or specify a point to pass through.");
            var target = Rise.HasValue ? a.Z + Rise.Value : Grade != 0 ? a.Z + Grade * path.Length / 100 : b.Z;
            var average = (target - a.Z) * 100 / path.Length;
            path = path.WithVertical(VerticalCurve.Between(a.Z, target, path.Length,
                Entry ?? average, Exit ?? average, Ease ?? Math.Min(40, path.Length / 5)));
        }
        double preferred=NativeFit.PreferredSpan(Width);
        if (!NativeFit.TryFitDrawing(path, out var fit, preferred) &&
            !(Kind == "loop" && NativeFit.TryTightLoop(path, out fit)))
            throw new ArgumentException("The curve needs more room to place its nodes.");
        // Compact fits may approximate a short ease across one long span.
        // Keep vertical transition cuts when that approximation alone would
        // put the native curve over the requested grade.
        static double Peak(NativeFit f) => f.Segments.Max(c => GradeExtrema.Measure(c.A,c.B,c.C,c.D).Magnitude);
        if (path.Vertical is { Knots.Count: > 2 } profile && Peak(fit)>Limit+.005)
        {
            var cuts=profile.Knots.Where(s => s>=preferred && s<=path.Length-preferred).ToArray();
            if (cuts.Length>0 && NativeFit.TryFitWithFallback(path,out var alternative,preferred,requiredNodes:cuts)
                && Peak(alternative)<Peak(fit)-.005) fit=alternative;
        }
        return new { solver, curves = Geometry(fit.Segments) };
    }
}
