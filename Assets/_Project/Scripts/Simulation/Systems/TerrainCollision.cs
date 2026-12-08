namespace Knockbox.Simulation
{
    /// <summary>한 틱 이동의 접촉 결과. 상태가 아니라 그 틱 안에서만 쓴다.</summary>
    public struct MoveContacts
    {
        public bool Landed;
        public int LandedBox;
        /// <summary>착지 직전의 아래 방향 속력.</summary>
        public float ImpactSpeed;
        public bool HitCeiling;
        /// <summary>천장에 닿기 직전의 위 방향 속력.</summary>
        public float CeilingImpactSpeed;
        /// <summary>이번 틱에 가로로 막힌 쪽. -1 왼쪽, 1 오른쪽, 0 없음.</summary>
        public int HitWall;
        /// <summary>벽에 닿기 직전의 가로 속력.</summary>
        public float WallImpactSpeed;
        public bool OutOfBounds;
        /// <summary>경계 튕김(CR-002): 이번 틱에 닿은 경계. -1 왼쪽·아래, 1 오른쪽·위, 0 없음.</summary>
        public int BoundaryX;
        public int BoundaryY;
        /// <summary>경계에 닿기 직전의 경계 법선 방향(바깥쪽) 속력.</summary>
        public float BoundarySpeedX;
        public float BoundarySpeedY;
        public readonly bool HitBoundary => BoundaryX != 0 || BoundaryY != 0;
    }

    /// <summary>
    /// 지형 충돌(02-movement.md 6절). X축, Y축 순서로 분리해서 처리하고, 한 하위 단계의 이동량이
    /// SubstepMaxDistance(0.2)를 넘지 않게 나눈다. 지형 최소 두께 0.5와 함께 최대 속도에서도 벽을 뚫지 않는다.
    /// 여러 상자에 동시에 걸리면 상자 순서와 무관하게 가장 가까운 면을 고른다(좌우 대칭 유지).
    /// </summary>
    public static class TerrainCollision
    {
        public const float Epsilon = 1e-4f;
        // New convex terrain only. Existing rectangle motion is unchanged.
        public const float WalkableNormalY=.7070f;
        static bool Slice(in ArenaBox b,Vec2 p,float half,bool vertical,out float low,out float high,out Vec2 lower,out Vec2 upper)
            =>b.Polygon.Slice(p,new Vec2(half,half),vertical,out low,out high,out lower,out upper);
        static void FollowSlope(ref Vec2 p,Vec2 previous,float half,ArenaDef arena,float step)
        {
            if(!arena.HasConvexTerrain||ProbeGround(previous,half,arena,.06f)<0)return;
            float best=float.NegativeInfinity;
            for(int k=0;k<arena.BoxCount;k++)
            {
                var b=arena.GetBox(k);
                if((arena.BoxAndBoundaryRules && arena.IsRemoved(k))||!b.IsPolygon||!Slice(b,p,half,true,out _,out float top,out _,out var n)||n.Y<WalkableNormalY)continue;
                if(SimMath.Abs(top-previous.Y)>SimMath.Abs(step)+.06f)continue;
                if(top>best)best=top;
            }
            if(float.IsNegativeInfinity(best))return;
            var candidate=new Vec2(p.X,best);
            if(!OverlapsSolid(candidate,half,arena))p=candidate;
        }

        public static void Move(ref Vec2 position, ref Vec2 velocity, float half, ArenaDef arena, float substepMax, ref MoveContacts contacts,
            bool includeBoundaryTouch = false)
        {
            float dx = velocity.X * SimConfig.Dt;
            float dy = velocity.Y * SimConfig.Dt;
            float largest = SimMath.Max(SimMath.Abs(dx), SimMath.Abs(dy));
            int steps = largest <= substepMax ? 1 : (int)SimMath.Ceiling(largest / substepMax);
            float sx = dx / steps;
            float sy = dy / steps;
            float fallSpeed = -velocity.Y;
            float riseSpeed = velocity.Y;
            float sideSpeed = SimMath.Abs(velocity.X);

            for (int i = 0; i < steps; i++)
            {
                if (sx != 0f)
                {
                    float fromX = position.X;
                    var previous=position;
                    position.X += sx;
                    if(sy<=0)FollowSlope(ref position,previous,half,arena,sx);
                    if (ResolveX(ref position, sx > 0f ? 1 : -1, half, arena, fromX))
                    {
                        contacts.HitWall = sx > 0f ? 1 : -1;
                        contacts.WallImpactSpeed = sideSpeed;
                        velocity.X = 0f;
                        sx = 0f;
                    }
                    if (arena.BoxAndBoundaryRules && arena.HasBoundary)
                        LimitCorner(ref position, previous, velocity, half, arena, ref contacts);
                }
                var beforeVertical = position;
                if (sy < 0f)
                {
                    position.Y += sy;
                    if (ResolveDown(ref position, half, arena, out int box))
                    {
                        var terrain=arena.GetBox(box);
                        if(terrain.IsPolygon&&Slice(terrain,position,half,true,out _,out _,out _,out var n)&&n.Y<WalkableNormalY)
                        {
                            float into=Vec2.Dot(velocity,n);if(into<0)velocity-=n*into;
                            sx=velocity.X*SimConfig.Dt/steps;sy=velocity.Y*SimConfig.Dt/steps;
                            continue;
                        }
                        contacts.Landed = true;
                        contacts.LandedBox = box;
                        contacts.ImpactSpeed = fallSpeed;
                        velocity.Y = 0f;
                        sy = 0f;
                    }
                }
                else if (sy > 0f)
                {
                    position.Y += sy;
                    if (ResolveUp(ref position, half, arena))
                    {
                        contacts.HitCeiling = true;
                        contacts.CeilingImpactSpeed = riseSpeed;
                        velocity.Y = 0f;
                        sy = 0f;
                    }
                }
                if (arena.BoxAndBoundaryRules && arena.HasBoundary)
                    LimitCorner(ref position, beforeVertical, velocity, half, arena, ref contacts);
            }

            if (arena.HasBoundary)
                LimitBoundary(ref position, velocity, half, arena, includeBoundaryTouch, ref contacts);

            // 경기장은 벽(또는 경계)으로 닫혀 있으므로 여기 걸리면 버그 신호다.
            float limitX = arena.HalfWidth - half;
            float limitY = arena.HalfHeight - half;
            if (position.X < -limitX || position.X > limitX || position.Y < -limitY || position.Y > limitY)
            {
                position.X = SimMath.Clamp(position.X, -limitX, limitX);
                position.Y = SimMath.Clamp(position.Y, -limitY, limitY);
                contacts.OutOfBounds = true;
            }
        }

        static void LimitBoundary(ref Vec2 position, Vec2 velocity, float half, ArenaDef arena, bool includeBoundaryTouch, ref MoveContacts contacts)
        {
            float bx = arena.BoundaryHalfWidth - half, by = arena.BoundaryHalfHeight - half;
            if (TouchesBoundary(position.X, velocity.X, bx, includeBoundaryTouch))
            {
                contacts.BoundaryX = position.X > 0f ? 1 : -1;
                contacts.BoundarySpeedX = SimMath.Max(0f, velocity.X * contacts.BoundaryX);
                position.X = bx * contacts.BoundaryX;
            }
            if (TouchesBoundary(position.Y, velocity.Y, by, includeBoundaryTouch))
            {
                contacts.BoundaryY = position.Y > 0f ? 1 : -1;
                contacts.BoundarySpeedY = SimMath.Max(0f, velocity.Y * contacts.BoundaryY);
                position.Y = by * contacts.BoundaryY;
            }
        }

        // A wall and the play-area edge can occupy the same substep. Keep the first legal
        // contact position so resolving the next axis cannot step up onto an unreachable roof.
        static void LimitCorner(ref Vec2 position, Vec2 before, Vec2 velocity, float half, ArenaDef arena, ref MoveContacts contacts)
        {
            if (SimMath.Abs(position.X) <= arena.BoundaryHalfWidth - half &&
                SimMath.Abs(position.Y) <= arena.BoundaryHalfHeight - half) return;
            LimitBoundary(ref position, velocity, half, arena, false, ref contacts);
            if (SimMath.Abs(before.X) <= arena.BoundaryHalfWidth - half && SimMath.Abs(before.Y) <= arena.BoundaryHalfHeight - half &&
                OverlapsSolid(position, half, arena) && !OverlapsSolid(before, half, arena))
                position = before;
        }

        // 잡은 몸이 경계에 멈추는 틱에 나란히 이동한 몸도 같은 면에 닿을 수 있다.
        // 바깥으로 움직인 경우만 면에 닿는 순간을 세며, 지형이 이동을 막으면 속도가 이미 0이다.
        static bool TouchesBoundary(float position, float velocity, float edge, bool includeTouch) =>
            position > edge || position < -edge ||
            (includeTouch && (velocity > 0f ? position >= edge - Epsilon : velocity < 0f && position <= -edge + Epsilon));

        static bool Overlaps(in Vec2 p, float half, in ArenaBox b) =>
            b.IsPolygon ? b.Polygon.OverlapsBox(p,new Vec2(half,half),Epsilon) :
            p.X + half > b.MinX + Epsilon && p.X - half < b.MaxX - Epsilon &&
            p.Y + half > b.MinY + Epsilon && p.Y - half < b.MaxY - Epsilon;

        /// <summary>
        /// fromX에서 direction 쪽으로 움직이다 막는 지형에 들어갔으면 그 면까지 되돌린다.
        /// fromX에서 이미 가로로 겹쳐 있던 상자(위아래로 파고든 상자)는 가로로 막지 않는다. 그런 상자를 가로로 밀어내면
        /// 상자 반대쪽 끝으로 순간이동한다(CP9 QA F-1: 천장 상자 폭 32 → x −16.45).
        /// </summary>
        public static bool ResolveX(ref Vec2 position, int direction, float half, ArenaDef arena, float fromX)
        {
            bool hit = false;
            float limit = 0f;
            for (int i = 0; i < arena.BoxCount; i++)
            {
                if (arena.IsRemoved(i)) continue; // 리워크 3단계: 없어진 파괴 칸은 지형이 아니다.
                ref readonly var b = ref arena.GetBox(i);
                if (!Overlaps(position, half, b))
                    continue;
                float left=b.MinX-half,right=b.MaxX+half;
                if(b.IsPolygon&&!Slice(b,position,half,false,out left,out right,out _,out _))continue;
                bool enteredSideways = b.IsPolygon ? (direction > 0 ? fromX <= left + Epsilon : fromX >= right - Epsilon)
                    : (direction > 0 ? fromX + half <= b.MinX + Epsilon : fromX - half >= b.MaxX - Epsilon);
                if (!enteredSideways)
                    continue;
                float candidate = direction > 0 ? left : right;
                if (!hit || (direction > 0 ? candidate < limit : candidate > limit))
                    limit = candidate;
                hit = true;
            }
            if (hit)
                position.X = limit;
            return hit;
        }

        /// <summary>아래로 움직이다 착지했는지.</summary>
        static bool ResolveDown(ref Vec2 position, float half, ArenaDef arena, out int landedBox)
        {
            landedBox = FighterState.NoBox;
            float top = 0f;
            for (int i = 0; i < arena.BoxCount; i++)
            {
                if (arena.IsRemoved(i)) continue; // 리워크 3단계: 없어진 파괴 칸은 지형이 아니다.
                ref readonly var b = ref arena.GetBox(i);
                if (!Overlaps(position, half, b))
                    continue;
                float surface=b.MaxY;
                if(b.IsPolygon){if(!Slice(b,position,half,true,out _,out float ceiling,out _,out _))continue;surface=ceiling-half;}
                if (landedBox == FighterState.NoBox || surface > top)
                {
                    top = surface;
                    landedBox = i;
                }
            }
            if (landedBox == FighterState.NoBox)
                return false;
            position.Y = top + half;
            return true;
        }

        /// <summary>몸 상자가 지형과 겹치는가.</summary>
        public static bool OverlapsSolid(Vec2 position, float half, ArenaDef arena) =>
            FirstSolidOverlap(position, half, arena) >= 0;

        internal static int FirstSolidOverlap(Vec2 position, float half, ArenaDef arena)
        {
            for (int i = 0; i < arena.BoxCount; i++)
            {
                if (arena.IsRemoved(i)) continue; // 리워크 3단계: 없어진 파괴 칸은 지형이 아니다.
                ref readonly var b = ref arena.GetBox(i);
                if (Overlaps(position, half, b))
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// 겹친 막는 지형 중 아랫면이 aboveY보다 위인 것(천장)이 있으면 그 아랫면 밑으로 내린다.
        /// aboveY는 옮기기 전 몸 중심 높이로, 옆벽처럼 원래 몸 높이에 걸친 상자는 보지 않기 위한 기준이다.
        /// </summary>
        public static bool ResolveCeiling(ref Vec2 position, float half, ArenaDef arena, float aboveY)
        {
            bool hit = false;
            float bottom = 0f;
            for (int i = 0; i < arena.BoxCount; i++)
            {
                if (arena.IsRemoved(i)) continue; // 리워크 3단계: 없어진 파괴 칸은 지형이 아니다.
                ref readonly var b = ref arena.GetBox(i);
                if (!Overlaps(position, half, b))continue;
                float surface=b.MinY;
                if(b.IsPolygon){if(!Slice(b,position,half,true,out float low,out _,out _,out _))continue;surface=low+half;}
                if(surface<=aboveY)continue;
                if (!hit || surface < bottom)bottom=surface;
                hit = true;
            }
            // 경계 튕김 맵에서는 위쪽 경계도 천장이다.
            if (arena.HasBoundary && position.Y + half > arena.BoundaryHalfHeight && (!hit || arena.BoundaryHalfHeight < bottom))
            {
                bottom = arena.BoundaryHalfHeight;
                hit = true;
            }
            if (hit)
                position.Y = bottom - half;
            return hit;
        }

        /// <summary>
        /// 경계 튕김 맵에서 몸을 경계 안으로 들인다(접촉으로 세지 않음). 밀어내기, 잡기·던지기 배치처럼 이동 밖에서
        /// 위치를 정하는 곳에서 쓴다. 이동(Move) 중의 경계 접촉은 Move가 기록한다.
        /// </summary>
        public static void ClampToBoundary(ref Vec2 position, float half, ArenaDef arena)
        {
            if (arena == null || !arena.HasBoundary)
                return;
            float bx = arena.BoundaryHalfWidth - half, by = arena.BoundaryHalfHeight - half;
            position.X = SimMath.Clamp(position.X, -bx, bx);
            position.Y = SimMath.Clamp(position.Y, -by, by);
        }

        static bool ResolveUp(ref Vec2 position, float half, ArenaDef arena)
        {
            bool hit = false;
            float bottom = 0f;
            for (int i = 0; i < arena.BoxCount; i++)
            {
                if (arena.IsRemoved(i)) continue; // 리워크 3단계: 없어진 파괴 칸은 지형이 아니다.
                ref readonly var b = ref arena.GetBox(i);
                if (!Overlaps(position, half, b))
                    continue;
                float surface=b.MinY;
                if(b.IsPolygon){if(!Slice(b,position,half,true,out float low,out _,out _,out _))continue;surface=low+half;}
                if (!hit || surface < bottom)bottom=surface;
                hit = true;
            }
            if (hit)
                position.Y = bottom - half;
            return hit;
        }

        /// <summary>발 바로 아래(probe 이내)의 지형 상자. 없으면 NoBox. 여럿이면 가장 높은 것.</summary>
        public static int ProbeGround(Vec2 position, float half, ArenaDef arena, float probe)
        {
            float bottom = position.Y - half;
            int found = FighterState.NoBox;
            float top = 0f;
            for (int i = 0; i < arena.BoxCount; i++)
            {
                if (arena.IsRemoved(i)) continue; // 리워크 3단계: 없어진 파괴 칸은 지형이 아니다.
                ref readonly var b = ref arena.GetBox(i);
                if (position.X + half <= b.MinX + Epsilon || position.X - half >= b.MaxX - Epsilon)
                    continue;
                float surface=b.MaxY;
                if(b.IsPolygon)
                {if(!Slice(b,position,half,true,out _,out float high,out _,out var n)||n.Y<WalkableNormalY)continue;surface=high-half;}
                float gap = bottom - surface;
                if (gap < -Epsilon || gap > probe)
                    continue;
                if (found == FighterState.NoBox || surface > top)
                {
                    top = surface;
                    found = i;
                }
            }
            return found;
        }

        /// <summary>머리 바로 위(probe 이내)에 단단한 지형의 아랫면이 있는지.</summary>
        public static bool ProbeCeiling(Vec2 position, float half, ArenaDef arena, float probe)
        {
            float top = position.Y + half;
            for (int i = 0; i < arena.BoxCount; i++)
            {
                if (arena.IsRemoved(i)) continue; // 리워크 3단계: 없어진 파괴 칸은 지형이 아니다.
                ref readonly var b = ref arena.GetBox(i);
                if (!b.IsSolidBlock)
                    continue;
                if (position.X + half <= b.MinX + Epsilon || position.X - half >= b.MaxX - Epsilon)
                    continue;
                float surface=b.MinY;
                if(b.IsPolygon){if(!Slice(b,position,half,true,out float low,out _,out var n,out _)||n.Y> -WalkableNormalY)continue;surface=low+half;}
                float gap = surface - top;
                if (gap >= -Epsilon && gap <= probe)
                    return true;
            }
            return false;
        }

        /// <summary>옆(probe 이내)에 닿은 단단한 지형 쪽. -1 왼쪽, 1 오른쪽, 양쪽이거나 없으면 0.</summary>
        public static int ProbeWall(Vec2 position, float half, ArenaDef arena, float probe)
        {
            bool left = false, right = false;
            for (int i = 0; i < arena.BoxCount; i++)
            {
                if (arena.IsRemoved(i)) continue; // 리워크 3단계: 없어진 파괴 칸은 지형이 아니다.
                ref readonly var b = ref arena.GetBox(i);
                if (!b.IsSolidBlock)
                    continue;
                if (position.Y + half <= b.MinY + Epsilon || position.Y - half >= b.MaxY - Epsilon)
                    continue;
                float leftFace=b.MinX-half,rightFace=b.MaxX+half;
                Vec2 leftNormal=new Vec2(-1,0),rightNormal=new Vec2(1,0);
                if(b.IsPolygon&&!Slice(b,position,half,false,out leftFace,out rightFace,out leftNormal,out rightNormal))continue;
                float rightGap = b.IsPolygon ? leftFace-position.X : b.MinX-(position.X+half);
                if (rightGap >= -Epsilon && rightGap <= probe && (!b.IsPolygon||SimMath.Abs(leftNormal.Y)<WalkableNormalY))
                    right = true;
                float leftGap = b.IsPolygon ? position.X-rightFace : position.X-half-b.MaxX;
                if (leftGap >= -Epsilon && leftGap <= probe && (!b.IsPolygon||SimMath.Abs(rightNormal.Y)<WalkableNormalY))
                    left = true;
            }
            return left == right ? 0 : left ? -1 : 1;
        }
    }
}
