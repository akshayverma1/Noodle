using System;
using static System.Math;

namespace Noodle.Core
{
    public static partial class LoopSolver
    {
        public static LanePose ArcCentre(ConnectPath path)
        {
            var c = path.Crossing ?? throw new ArgumentException("Expected a loop.", nameof(path));
            // The turn from the first crossing to the second is symmetric.
            // Its halfway tangent lies on the main circle, regardless of the
            // length of either approach or the orientation of the loop.
            var p = path.At((c.First + c.Second) * .5);
            double r = c.Right ? c.Radius : -c.Radius;
            return new LanePose(p.X - p.Ty * r, p.Y + p.Tx * r, p.Z, p.Tx, p.Ty);
        }

        // Resolve both arms looking from an end towards the main circle.
        // Looking back from B reverses the heading and the signed turn.
        private static (double x, double y, double bearing) Origin(Alignment saved, bool first)
        {
            var p = first ? saved.start : saved.end;
            var length = first ? saved.Shape.LeadA : saved.Shape.LeadB;
            double bearing = Atan2(p.Ty, p.Tx) + (first ? 0 : PI);
            double curvature = first ? p.Curvature : -p.Curvature;
            double x = p.X, y = p.Y;
            ConnectSolver.Integrate(bearing, curvature, 0, length, 0, 1, ref x, ref y, saved.eased, p.CurvatureRate, 0);
            bearing += ConnectSolver.TurnAt(1, curvature, 0, length, saved.eased, p.CurvatureRate, 0);
            return (x, y, bearing);
        }

        // Distance along and across an end tangent to the centre of a
        // unit circle with a spiral entry. This includes the spiral shift.
        private static (double along, double across) CentreOffset(double k, bool eased)
        {
            double x = -Sin(k / 2), y = Cos(k / 2);
            ConnectSolver.Integrate(0, 0, 1, k, 0, 1, ref x, ref y, eased);
            return (x, y);
        }

        public static bool TryBendCentre(ConnectPath path, bool first, out LanePose centre, out LanePose rim)
        {
            centre = rim = default;
            var c = path?.Crossing;
            if (c?.Alignment == null || c.BendRadius(first) <= 0) return false;
            var saved = c.Alignment;
            var layout = saved.Shape;
            double r = c.BendRadius(first);
            double angle = first ? layout.InTurn : -layout.OutTurn;
            double lead = first ? layout.LeadA : layout.LeadB;
            double run = first ? layout.ExtensionA : layout.ExtensionB;
            double k = Min(Abs(angle), layout.ApproachRatio);
            var (x, y, bearing) = Origin(saved, first);
            var (along, across) = CentreOffset(k, saved.eased);
            along = run + r * along;
            across *= Sign(angle) * r;
            double station = lead + run + r * (k + Abs(angle)) * .5;
            rim = path.At(first ? station : path.Length - station);
            centre = new LanePose(x + along * Cos(bearing) - across * Sin(bearing),
                y + along * Sin(bearing) + across * Cos(bearing), rim.Z, rim.Tx, rim.Ty);
            return true;
        }

        // At a fixed main circle, its tangent to either outside bend
        // depends only on that end. Leave the other arm untouched.
        public static bool TryResizeBend(LoopCrossing basis, bool first, double? radius, out ConnectPath path,
            Func<ConnectPath, bool> accept = null) =>
            Adjust(basis, first, null, radius, out path, accept);

        public static bool TryMoveBend(LoopCrossing basis, bool first, double x, double y, out ConnectPath path,
            Func<ConnectPath, bool> accept = null) =>
            Adjust(basis, first, (x, y), null, out path, accept);

        public static bool TryReposition(LoopCrossing basis, double x, double y, out ConnectPath path,
            Func<ConnectPath, bool> accept = null) =>
            Adjust(basis, null, (x, y), null, out path, accept);

        private static bool Adjust(LoopCrossing basis, bool? bend, (double x, double y)? target, double? requested,
            out ConnectPath path, Func<ConnectPath, bool> accept)
        {
            path = null;
            var saved = basis?.Alignment;
            if (saved == null || !LanePose.Finite(requested ?? 0) ||
                !LanePose.Finite(target?.x ?? 0) || !LanePose.Finite(target?.y ?? 0) ||
                bend.HasValue && basis.BendRadius(bend.Value) <= 0) return false;
            var a = saved.start;
            var b = saved.end;
            bool eased = saved.eased;
            var layout = saved.Shape;
            int sign = basis.Right ? 1 : -1;
            double radius = basis.Radius, k = layout.Ratio;
            var (ax, ay, u0) = Origin(saved, true);
            var (bx, by, reverse) = Origin(saved, false);
            double v0 = reverse - PI;
            if (!(layout.ApproachRatio > 0)) layout.ApproachRatio = .55;
            double blend = layout.ApproachRatio;
            var (tx, ty) = CentreOffset(k, eased);
            tx *= radius;
            ty *= radius;
            double x = target?.x ?? 0, y = target?.y ?? 0;
            if (bend.HasValue)
            {
                // Reconstruct the main centre from the analytic tangents.
                // Iterating on sampled midpoints would drift on every edit.
                double z = layout.InTurn, u = u0 + z;
                double chord = layout.InRadius * Span(z, blend, eased);
                double run = layout.RunA + radius * layout.Factor + tx;
                x = ax + layout.ExtensionA * Cos(u0) + chord * Cos(u0 + z / 2) + run * Cos(u) - sign * ty * Sin(u);
                y = ay + layout.ExtensionA * Sin(u0) + chord * Sin(u0 + z / 2) + run * Sin(u) + sign * ty * Cos(u);
            }

            bool Arm(bool first, double px, double py, double bearing, int side, double original, double r,
                double available, ref double extension, ref (double radius, double extension)? automatic,
                out double angle, out double tangent, out double approachRadius)
            {
                approachRadius = r;
                angle = original;
                tangent = available + radius * layout.Factor;
                if (bend.HasValue && bend != first) return true;
                double dx = (x - px) * Cos(bearing) + (y - py) * Sin(bearing);
                double dy = (y - py) * Cos(bearing) - (x - px) * Sin(bearing);
                double length = extension;
                bool placing = bend.HasValue && target.HasValue;
                if (bend.HasValue)
                {
                    if (requested.HasValue || placing)
                    {
                        automatic ??= (r, length);
                        if (requested.HasValue) r = Max(basis.BendMinimum, requested.Value);
                    }
                    else
                    {
                        if (!automatic.HasValue) return false;
                        (r, length) = automatic.Value;
                        automatic = null;
                    }
                }
                // A small movement of a previously straight approach should
                // be spread over its length. A manually chosen radius stays
                // fixed when the large circle moves.
                double Length(double z) => Abs(z) + Min(Abs(z), blend);
                double arc = r * Length(original);
                if (arc < 1e-5) arc = Min(.65 * available, Max(80, radius));
                bool fixedRadius = automatic.HasValue || bend.HasValue;
                double along = ((target?.x ?? 0) - px) * Cos(bearing) + ((target?.y ?? 0) - py) * Sin(bearing);
                double across = ((target?.y ?? 0) - py) * Cos(bearing) - ((target?.x ?? 0) - px) * Sin(bearing);
                (double radius, double extra) Dimensions(double z)
                {
                    if (placing)
                    {
                        var shift = CentreOffset(Min(Abs(z), blend), eased);
                        double value = Max(basis.BendMinimum, Sign(original) * across / shift.across);
                        // A bend can slide forward along the tangent but
                        // can never start behind its own junction.
                        return (value, Max(0, along - shift.along * value));
                    }
                    if (fixedRadius) return (r, length);
                    return (Abs(z) < 1e-10 ? 0 : Max(saved.width + .01, arc / Length(z)), length);
                }
                // The distance normal to the straight between the two
                // spirals must equal the offset of the main circle.
                double Residual(double z)
                {
                    var dims = Dimensions(z);
                    return dy * Cos(z) - (dx - dims.extra) * Sin(z) +
                        dims.radius * Span(z, blend, eased) * Sin(z * .5) - side * ty;
                }
                for (int i = 0; i <= 12; ++i)
                {
                    double miss = Residual(angle);
                    if (Abs(miss) < 1e-8)
                    {
                        (approachRadius, extension) = Dimensions(angle);
                        tangent = (dx - extension) * Cos(angle) + dy * Sin(angle) -
                            approachRadius * Span(angle, blend, eased) * Cos(angle * .5) - tx;
                        return tangent > 0 && Abs(angle) < PI &&
                            (!bend.HasValue || angle * original > 0 && Abs(angle) >= 1e-10);
                    }
                    double derivative = (Residual(angle + 1e-5) - Residual(angle - 1e-5)) / 2e-5;
                    if (!LanePose.Finite(miss + derivative) || Abs(derivative) < 1e-8) break;
                    angle -= Max(-.5, Min(.5, miss / derivative));
                }
                return false;
            }

            if (!Arm(true, ax, ay, u0, sign, layout.InTurn, layout.InRadius, layout.RunA,
                    ref layout.ExtensionA, ref layout.AutoA, out double alpha, out double runA, out double ra) ||
                !Arm(false, bx, by, reverse, -sign, -layout.OutTurn, layout.OutRadius, layout.RunB,
                    ref layout.ExtensionB, ref layout.AutoB, out double beta, out double runB, out double rb))
                return false;
            double angle = sign * Wrap(u0 + alpha - v0 - beta);
            if (!(angle > 1e-5 && angle < PI - 1e-5)) return false;
            double sweep = 2 * PI - angle;
            double factor = Span(sweep, k, eased) / (2 * Cos(angle / 2));
            double footprint = Footprint(saved.width, angle);
            if (!(factor * radius >= footprint) || radius < RadiusFloor(saved.width, angle, saved.ratio, eased)) return false;
            layout.RunA = runA - radius * factor;
            layout.RunB = runB - radius * factor;
            double shortest = Min(layout.RunA, layout.RunB);
            if (shortest <= footprint) return false;
            layout.Sweep = sign * sweep;
            layout.Factor = factor;
            layout.InTurn = alpha;
            layout.OutTurn = -beta;
            layout.InRadius = ra;
            layout.OutRadius = rb;
            layout.Moved = true;
            layout.CrossingAngle = angle;
            layout.DeckLimit = Deck(footprint, footprint + 8 + 2 / Sin(angle), shortest, shortest);
            layout.Over = basis.Over;
            layout.Clearance = basis.Clearance;
            var moved = new Alignment(a, b, saved.width, eased, saved.ratio, layout);
            if (!Build(a, b, radius, basis.LowerGrade, layout, eased, out var result, moved) ||
                accept != null && !accept(result)) return false;
            path = result;
            return true;
        }
    }
}
