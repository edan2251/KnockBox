using System.Collections.Generic;

namespace Knockbox.Simulation
{
    // A box has one source rectangle, so each local Voronoi cell is one convex polygon.
    internal sealed class BoxFractureLayout
    {
        public readonly ArenaDef Cells;
        public readonly ulong Full;
        public readonly float[] Area;
        readonly Vec2[] centers;
        readonly ulong[] neighbors;

        public BoxFractureLayout(ArenaDef cells)
        {
            Cells = cells;
            int count = cells.CellCount;
            Full = count == 64 ? ulong.MaxValue : (1UL << count) - 1;
            Area = new float[count];
            centers = new Vec2[count];
            neighbors = new ulong[count];
            for (int i = 0; i < count; i++)
            {
                var polygon = Polygon(i);
                float twiceArea = 0f;
                Vec2 moment = default;
                for (int k = 0; k < polygon.Count; k++)
                {
                    var a = polygon.Point(k);
                    var b = polygon.Point((k + 1) % polygon.Count);
                    float cross = ConvexPolygon.Cross(a, b);
                    twiceArea += cross;
                    moment += (a + b) * cross;
                }
                Area[i] = twiceArea * .5f;
                centers[i] = moment * (1f / (3f * twiceArea));
                for (int j = 0; j < i; j++)
                {
                    if (!ShareEdge(polygon, Polygon(j))) continue;
                    neighbors[i] |= 1UL << j;
                    neighbors[j] |= 1UL << i;
                }
            }
        }

        public ConvexPolygon Polygon(int cell) => Cells.GetBox(Cells.PartBox(Cells.CellPartFirst(cell))).Polygon;

        static bool ShareEdge(ConvexPolygon a, ConvexPolygon b)
        {
            // Vertices already use the same fixed-point grid as terrain. One shared corner is not a joint.
            for (int i = 0; i < a.Count; i++)
                for (int j = 0; j < b.Count; j++)
                    if ((a.Point(i) - b.Point((j + 1) % b.Count)).LengthSquared < 1e-8f &&
                        (a.Point((i + 1) % a.Count) - b.Point(j)).LengthSquared < 1e-8f)
                        return true;
            return false;
        }

        public int AnchorCell(Vec2 anchor)
        {
            float nearest = float.MaxValue;
            int cell = 0;
            for (int i = 0; i < Cells.CellCount; i++)
            {
                var polygon = Polygon(i);
                if (polygon.Contains(anchor, .0001f)) return i;
                float distance = (polygon.ClosestBoundary(anchor) - anchor).LengthSquared;
                if (distance < nearest) { nearest = distance; cell = i; }
            }
            return cell;
        }

        public ulong Component(ulong remaining)
        {
            ulong connected = remaining & (~remaining + 1UL);
            ulong frontier = connected;
            while (frontier != 0)
            {
                ulong next = 0;
                for (int i = 0; i < neighbors.Length; i++)
                    if ((frontier & (1UL << i)) != 0) next |= neighbors[i];
                frontier = next & remaining & ~connected;
                connected |= frontier;
            }
            return connected;
        }

        public Vec2 Center(ulong mask, out float area)
        {
            Vec2 moment = default;
            area = 0f;
            for (int i = 0; i < Area.Length; i++)
            {
                if ((mask & (1UL << i)) == 0) continue;
                area += Area[i];
                moment += centers[i] * Area[i];
            }
            return area > 0f ? moment * (1f / area) : Vec2.Zero;
        }

        public ConvexPolygon[] Shape(ulong mask, Vec2 center, out Vec2 half)
        {
            var pieces = new List<ConvexPolygon>();
            half = Vec2.Zero;
            for (int i = 0; i < Area.Length; i++)
            {
                if ((mask & (1UL << i)) == 0) continue;
                var points = Polygon(i).CopyPoints();
                for (int k = 0; k < points.Length; k++)
                {
                    points[k] -= center;
                    half.X = SimMath.Max(half.X, SimMath.Abs(points[k].X));
                    half.Y = SimMath.Max(half.Y, SimMath.Abs(points[k].Y));
                }
                pieces.Add(new ConvexPolygon(points));
            }
            return pieces.ToArray();
        }
    }
}
