namespace Knockbox.Simulation
{
    public static partial class PropPhysics
    {
        readonly struct ContactShape
        {
            readonly Vec2 position, rotation, half;
            readonly ConvexPolygon polygon;
            readonly bool fixedTerrain;
            public int Count => polygon?.Count ?? 4;

            public ContactShape(in PropBody body, Vec2 halfSize, ConvexPolygon local)
            {
                position = body.Position; rotation = body.Rotation; half = halfSize;
                polygon = local; fixedTerrain = false;
            }

            public ContactShape(ConvexPolygon terrain)
            {
                position = rotation = half = default;
                polygon = terrain; fixedTerrain = true;
            }

            public Vec2 Point(int i)
            {
                if (fixedTerrain) return polygon.Point(i);
                var p = polygon != null ? polygon.Point(i) : new Vec2(i == 0 || i == 3 ? -half.X : half.X, i < 2 ? -half.Y : half.Y);
                return position + PropBody.Rotate(rotation, p);
            }

            public Vec2 Normal(int i)
            {
                if (fixedTerrain) return polygon.Normal(i);
                if (polygon != null) return PropBody.Rotate(rotation, polygon.Normal(i));
                return i == 0 ? new Vec2(rotation.Y, -rotation.X) : i == 1 ? rotation :
                    i == 2 ? new Vec2(-rotation.Y, rotation.X) : -rotation;
            }
        }

        static void CollidePolygon(int body, in PropBody b, Vec2 half, int terrain, ConvexPolygon polygon, float speculative, PropScratch scratch)
            => ConvexContacts(body, -1, new ContactShape(b, half, null), new ContactShape(polygon),
                0x1000000 + terrain * 8192, speculative, scratch);

        // The solver adds a 13-bit face/vertex feature. Dynamic pairs also need both 6-bit cell indices.
        // Terrain has one polygon per obstacle, so its 9-bit index fits in a separate range.
        static int PieceContactKey(int obstacle, int piece, int otherPiece)
        {
            if (obstacle >= BoundaryKey) return unchecked((int)0xF0000000) | ((obstacle - BoundaryKey) << 12) | (piece << 5) | otherPiece;
            if (obstacle >= PropState.Capacity) return unchecked((int)0xE0000000) | ((obstacle - PropState.Capacity) << 19) | (piece << 13);
            return int.MinValue | (obstacle << 25) | (piece << 19) | (otherPiece << 13);
        }

        static void CollidePieceBoundary(int body, in PropBody b, ArenaDef arena, float speculative, float restitution, PropScratch scratch)
        {
            var pieces = arena.GetProp(arena.DynamicProp(body)).Shape;
            for (int side = 0; side < 4; side++)
            {
                var normal = side == 0 ? new Vec2(-1, 0) : side == 1 ? new Vec2(1, 0) :
                    side == 2 ? new Vec2(0, -1) : new Vec2(0, 1);
                float edge = side < 2 ? arena.BoundaryHalfWidth : arena.BoundaryHalfHeight;
                for (int p = 0; p < pieces.Length; p++)
                    for (int k = 0; k < pieces[p].Count; k++)
                    {
                        var point = b.ToWorld(pieces[p].Point(k));
                        float distance = Vec2.Dot(point, normal) + edge;
                        if (distance < speculative)
                            Add(scratch, body, -1, PieceContactKey(BoundaryKey + side, p, k), normal, point, distance, restitution);
                    }
            }
        }

        static void PairContacts(in PropState props, ArenaDef arena, int i, int j, float speculative, PropScratch scratch)
        {
            ref readonly var a = ref PropState.At(props, i);
            ref readonly var b = ref PropState.At(props, j);
            if (a.BoxSource == 0 && b.BoxSource == 0)
            {
                Collide(i, a, scratch.Half[i], j, j, b, scratch.Half[j], speculative, -1f, scratch);
                return;
            }
            var first = a.BoxSource == 0 ? null : arena.GetProp(arena.DynamicProp(i)).Shape;
            var second = b.BoxSource == 0 ? null : arena.GetProp(arena.DynamicProp(j)).Shape;
            for (int p = 0; p < (first?.Length ?? 1); p++)
                for (int q = 0; q < (second?.Length ?? 1); q++)
                    ConvexContacts(i, j, new ContactShape(a, scratch.Half[i], first?[p]),
                        new ContactShape(b, scratch.Half[j], second?[q]), PieceContactKey(j, p, q), speculative, scratch);
        }

        static float Separation(in ContactShape reference, in ContactShape incident, float speculative, out int bestFace)
        {
            bestFace = 0;
            float best = float.NegativeInfinity;
            for (int face = 0; face < reference.Count; face++)
            {
                var n = reference.Normal(face);
                var origin = reference.Point(face);
                float nearest = float.MaxValue;
                for (int v = 0; v < incident.Count; v++)
                    nearest = SimMath.Min(nearest, Vec2.Dot(n, incident.Point(v) - origin));
                if (nearest > speculative) return nearest;
                if (nearest > best + 1e-6f) { best = nearest; bestFace = face; }
            }
            return best;
        }

        static void ConvexContacts(int body, int other, in ContactShape a, in ContactShape b, int key,
            float speculative, PropScratch scratch)
        {
            float sepB = Separation(b, a, speculative, out int faceB);
            if (sepB > speculative) return;
            float sepA = Separation(a, b, speculative, out int faceA);
            if (sepA > speculative) return;
            bool bodyReference = sepA > sepB + ReferenceTolerance;
            var reference = bodyReference ? a : b;
            var incident = bodyReference ? b : a;
            int face = bodyReference ? faceA : faceB;
            var normal = reference.Normal(face);
            var start = reference.Point(face);
            var edge = reference.Point((face + 1) % reference.Count) - start;
            float length = SimMath.Sqrt(edge.LengthSquared);
            var tangent = edge / length;
            int incidentFace = 0;
            float dot = float.MaxValue;
            for (int f = 0; f < incident.Count; f++)
            {
                float facing = Vec2.Dot(normal, incident.Normal(f));
                if (facing < dot - 1e-6f) { dot = facing; incidentFace = f; }
            }
            var p = incident.Point(incidentFace);
            var z = incident.Point((incidentFace + 1) % incident.Count);
            float s0 = Vec2.Dot(p - start, tangent), s1 = Vec2.Dot(z - start, tangent);
            int e0 = 0, e1 = 1;
            if (s0 > s1) { (p, z) = (z, p); (s0, s1) = (s1, s0); e0 = 1; e1 = 0; }
            var outNormal = bodyReference ? -normal : normal;
            int feature = key + (bodyReference ? 4096 : 0) + face * 128 + incidentFace * 2;
            if (s1 < 0 || s0 > length)
            {
                AddPolygonPoint(scratch, body, other, feature + (s1 < 0 ? e1 : e0), normal, outNormal, start, s1 < 0 ? z : p, speculative);
                return;
            }
            var p0 = s0 < 0 ? p + (z - p) * (-s0 / (s1 - s0)) : p;
            var p1 = s1 > length ? z + (p - z) * ((s1 - length) / (s1 - s0)) : z;
            int before = scratch.ContactCount;
            AddPolygonPoint(scratch, body, other, feature + e0, normal, outNormal, start, p0, speculative);
            if ((p1 - p0).LengthSquared > 1e-10f)
                AddPolygonPoint(scratch, body, other, feature + e1, normal, outNormal, start, p1, speculative);
            if (scratch.ContactCount == before + 2) scratch.Contacts[before].Twin = true;
        }

        static void AddPolygonPoint(PropScratch scratch, int body, int other, int id, Vec2 n, Vec2 outNormal, Vec2 origin, Vec2 point, float speculative)
        {
            float separation = Vec2.Dot(point - origin, n);
            if (separation <= speculative)
                Add(scratch, body, other, id, outNormal, point - n * (.5f * separation), separation, -1);
        }
    }
}
