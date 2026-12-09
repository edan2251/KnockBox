using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>
    /// 타격 연출(05-presentation.md 4절)의 입자들: 삼각 파편, 불꽃 줄기, 확산 고리, 클래시 별, 벽꽝 금 자국, 화면 번쩍임.
    /// 모두 미리 만든 스프라이트를 돌려 쓰므로 실행 중 할당이 없다. 시간은 연출 시간(dt)으로 진행한다.
    /// 지형 파편은 연출 물리 대신 단순 포물선 파편으로 그린다(연출 물리는 CP8의 KO 파편에서).
    /// </summary>
    public sealed class ImpactFx : MonoBehaviour
    {
        const int ShardCapacity = 96;
        const int RingCapacity = 12;
        const int GlowCapacity = 10;
        const int RayCapacity = 48;
        const int CrackCapacity = 6;
        const int PuffCapacity = 160;
        const int CrackLines = 7;
        const float ShardGravity = 22f;
        const float RingLife = 0.2f;
        const float CrackLife = 1.5f;
        const float CrackFade = 0.6f;
        const float CrackThickness = 0.05f;
        const float FlashFrame = 1f / 60f;
        const float ConnectorFlashTime = .05f;

        struct Shard
        {
            public Vector2 Position;
            public Vector2 Velocity;
            public float Angle;
            public float Spin;
            public float Age;
            public float Life;
            public float Size;
            public float Gravity;
            public Vector2 SurfaceNormal;
            public float SurfacePlane;
            public bool Streak;
            public bool FramePiece;
            public bool FrameShown;
            public Vector2 Dimensions;
            public Color Color;
        }

        struct Ring
        {
            public Vector2 Position;
            public float From;
            public float To;
            public float Age;
            public float Life;
            public Color Color;
            public float Alpha;
        }

        struct Ray
        {
            public Vector2 Position;
            public float Angle;
            public float Length;
            public float Age;
            public float Life;
        }

        struct CrackMark
        {
            public float Age;
        }

        /// <summary>채운 원 한 덩이: 지름 From → To로 커지며 Hot → Mid → Cold로 식고 Rise만큼 떠오른다(불덩이·연기·유성 불씨).</summary>
        struct PuffMark
        {
            public Vector2 Position;
            public Vector2 Velocity;
            public float From;
            public float To;
            public float Age;
            public float Life;
            public float Delay;
            public float Alpha;
            public float Rise;
            public Color Hot;
            public Color Mid;
            public Color Cold;
        }

        readonly SpriteRenderer[] shardRenderers = new SpriteRenderer[ShardCapacity];
        readonly SpriteRenderer[] streakRenderers = new SpriteRenderer[ShardCapacity];
        readonly Shard[] shards = new Shard[ShardCapacity];
        readonly SpriteRenderer[] ringRenderers = new SpriteRenderer[RingCapacity];
        readonly Ring[] rings = new Ring[RingCapacity];
        readonly SpriteRenderer[] glowRenderers = new SpriteRenderer[GlowCapacity];
        readonly Ring[] glows = new Ring[GlowCapacity];
        int nextGlow;
        readonly SpriteRenderer[] rayRenderers = new SpriteRenderer[RayCapacity];
        readonly Ray[] rays = new Ray[RayCapacity];
        readonly SpriteRenderer[] crackRenderers = new SpriteRenderer[CrackCapacity * CrackLines];
        readonly CrackMark[] cracks = new CrackMark[CrackCapacity];
        readonly SpriteRenderer[] puffRenderers = new SpriteRenderer[PuffCapacity];
        readonly PuffMark[] puffs = new PuffMark[PuffCapacity];
        int nextPuff;

        // 몸 도장(투척 점멸 연출, 2026-12-09 "게임이랑 어울리는 그래픽으로" 피드백): 돌진·대시 잔상과 같은 둥근 몸 모양·선수 색·반투명으로
        // 출발 → 도착 사이에 찍는 잔상 줄과 도착 자리로 모이는 윤곽. FighterView 잔상은 몸이 지나간 자리에만 찍히는데 점멸은 몸이 그 사이를
        // 지나지 않으므로, 같은 모양을 임의의 두 점 사이에 찍도록 여기 둔다. 잔상과 같은 층(팔다리 뒤)에 그린다.
        const int StampCapacity = 16;
        const int StampOrder = -10;
        struct StampMark
        {
            public Vector2 Position;
            public Vector2 Size;
            public float From;
            public float To;
            public float Age;
            public float Life;
            public float Delay;
            public float Alpha;
            public Color Color;
        }
        readonly SpriteRenderer[] stampRenderers = new SpriteRenderer[StampCapacity];
        readonly StampMark[] stamps = new StampMark[StampCapacity];
        int nextStamp;

        // 번쩍이는 선(투척 점멸 연출, 2026-12-09 피드백 "잔상으로 이동하는 것보다 이동한 선이 번쩍이는 게 낫다"): 출발 → 도착을 잇는 곧은 띠가
        // 처음부터 다 그어진 채 번쩍였다가 가늘어지며 사라진다. 몸을 덮지 않게 몸 뒤(잔상 층)에 그린다. 원·고리·빛살(흰색 고정, 한 점에서 뻗음)로는 두 점을 잇는 색 있는 띠를 그릴 수 없어 따로 둔다.
        const int BeamCapacity = 8;
        const int BeamOrder = -9;
        struct BeamMark
        {
            public Vector2 From;
            public Vector2 To;
            public float Width;
            public float Age;
            public float Life;
            public float Alpha;
            public Color Color;
        }
        readonly SpriteRenderer[] beamRenderers = new SpriteRenderer[BeamCapacity];
        readonly BeamMark[] beams = new BeamMark[BeamCapacity];
        int nextBeam;

        // 싹쓸이 잡기 범위(2026-12-08 사용자 요청, Rounds 스킬 참고 → 같은 날 "디테일이 너무 많다" 피드백으로 A안 →
        // 같은 날 "펼쳐지는 게 게임스럽지 않다, 팡 나타났다가 플레이어 쪽으로 사악 들어가게" 피드백으로 빨아들이기 →
        // 같은 날 "바닥에 딱 맞지 않는다·빨려 들 때 연해지는 게 어색하다" 피드백으로 윤곽 다듬기·진해지기):
        // 반투명한 평평한 원판과 매끈한 테두리 한 줄. 지형에 막히는 데까지만 그려 바닥·벽에 딱 붙는다(윤곽의 꺾임·끊김은 부르는 쪽이
        // 광선을 더 쏴서 꼭짓점을 넣는다). 시전 자리에 처음부터 다 큰 크기로 흰 테두리와 함께 팡 나타나고(아주 살짝 조여 들며 색이 돌아옴),
        // 곧바로 선수 몸(지금 그림 위치)으로 빨려 든다. 그물은 펼친 자리에 남고, 펼친 뒤 선수가 움직였으면 그쪽 점이 먼저 출발해
        // 물방울처럼 늘어나며 흡수된다(움직이지 않았으면 원형으로 준다). 원판은 커지지 않고, 좁아질수록
        // 진해지며(같은 양이 모이는 느낌) 몸 그림 안쪽에서 끝나 몸에 가려 사라진다. 범위 안에서 주운 조각·상대의 그림도 같은 박자(SweepRide)로 끌려온다.
        /// <summary>범위 윤곽의 기본 광선 수(고른 각도). 부르는 쪽이 지형 꺾임에 점을 더해 SweepFieldMaxPoints까지 넘긴다.</summary>
        public const int SweepFieldRays = 96;
        public const int SweepFieldMaxPoints = 256;
        const int SweepFieldCapacity = 2;
        // 2026-12-09 0.3.0 QA 반영: 싹쓸이 잡기 판정이 잡기 판정 구간(9틱 = 0.15초) 동안 반경이 몸 끝까지 줄어든다.
        // 연출 시간(나타남 + 멈춤 + 빨아들임)을 그 구간과 맞춘다(예전 0.05 + 0.05 + 0.2 = 0.3초).
        // 2026-12-09 "더 부드럽게 쫓아오게, 그물을 펼치고 잡아오는 느낌" 피드백으로 바꿈: 둘레 점마다 출발 시차를 두던 방식은 윤곽이
        // 들쭉날쭉 일그러졌고 0.15초에서는 끊겨 보였다. 이제 천천히 출발해 천천히 닿는 곡선으로 몸까지 오므라들고(시차는 아래 SweepDrift처럼 몸이 움직인 방향에 따라서만),
        // 잡기 판정 구간 중 어느 틱에 잡힌 것이든 잡힌 자리에서 같은 그물을 타고 끝에 함께 손에 닿는다(SweepRide).
        // 판정 반경은 0.15초(9틱) 동안 곧게 줄고, 연출은 조금 더 길게 그려 부드럽게 보이게 한다(표시 전용).
        // 같은 날 "펼치고 이동하면 따라오기 전에 뚝 끊긴다" 피드백으로 멈춤(0.02초)을 없앴다. 이어서 "범위 전체를 옮기지 말고 처음 펼친 자리에서
        // 움직이는 캐릭터 쪽으로 물방울처럼 늘어나며 빨려 들게" 피드백(그림 첨부): 그물은 펼친 자리에 남고, 둘레 점마다 몸 쪽을 향한 정도만큼
        // 먼저 출발한다(SweepDrift). 몸이 움직이지 않았으면 모든 점이 함께 출발해 원형으로 줄고, 움직였으면 몸 쪽 점이 먼저 몸에 닿아 꼬리가
        // 되고 반대쪽은 둥근 채 뒤따라와 물방울 모양으로 늘어났다가 흡수된다. 점마다 진행도가 연속이고 되돌아가지 않아 모양이 갑자기 바뀌지 않는다.
        // 나타남 0.02 + 오므라듦 0.26 = 0.28초(가장 늦은 점도 약 0.14초 동안 움직인다).
        const float SweepPop = .02f, SweepHold = 0f, SweepSuck = .26f;
        // 몸이 그물 최대 거리의 SweepDriftReach배 이상 움직였을 때 가장 먼 쪽 점이 늦게 출발하는 몫(덜 움직였으면 그만큼 줄어 원형에 가깝다).
        const float SweepDrift = .45f, SweepDriftReach = .6f;
        const float SweepPopScale = 1.05f, SweepPopFill = .3f;
        // 다 빨려 들었을 때의 원판 불투명도, 끝점의 몸 반 크기 대비 비율(몸 그림 안쪽이라 몸에 가려진다).
        const float SweepDenseFill = .45f, SweepCoreRatio = .55f;
        public const float SweepFieldLife = SweepPop + SweepHold + SweepSuck;
        const float SweepEdgeWidth = .08f, SweepFillAlpha = .16f;
        // 지형 바로 위·떨어진 조각(지형 칸 6) 아래: 선수·조각이 원판 위에 그려지고, 벽에서 잘린 원판은 지형을 덮지 않는다.
        const int SweepFieldOrder = 5;
        struct SweepFieldMark
        {
            public Vector2 Origin;
            public Vector2 Center;
            // 시전 직후 처음 받은 몸 그림 위치. 그 뒤 몸이 움직인 방향·정도(Center - Anchor)로 그물이 늘어나는 방향을 정한다.
            public Vector2 Anchor;
            public bool Anchored;
            public float Body;
            public float MaxReach;
            public float Age;
            public Color Color;
            public int Count;
        }
        readonly SweepFieldMark[] sweepFields = new SweepFieldMark[SweepFieldCapacity];
        readonly float[] sweepAngle = new float[SweepFieldCapacity * SweepFieldMaxPoints];
        readonly float[] sweepReach = new float[SweepFieldCapacity * SweepFieldMaxPoints];
        // 점마다 지금까지 몸 쪽으로 온 정도(0~1). 몸이 방향을 바꿔도 되돌아가지 않게 가장 큰 값을 남긴다.
        readonly float[] sweepProgress = new float[SweepFieldCapacity * SweepFieldMaxPoints];
        readonly Vector2[] sweepPoints = new Vector2[SweepFieldMaxPoints];
        readonly Vector2[] sweepNormals = new Vector2[SweepFieldMaxPoints];
        // 정점: 0 가운데, 1~N 원판 둘레(= 테두리 안쪽), N+1~2N 테두리 안쪽, 2N+1~3N 테두리 바깥. 점 수가 범위마다 달라 앞부분만 쓴다.
        readonly Vector3[] sweepVertices = new Vector3[1 + 3 * SweepFieldMaxPoints];
        readonly Color[] sweepColors = new Color[1 + 3 * SweepFieldMaxPoints];
        readonly int[] sweepTriangles = new int[9 * SweepFieldMaxPoints];
        readonly Mesh[] sweepMeshes = new Mesh[SweepFieldCapacity];
        readonly MeshRenderer[] sweepRenderers = new MeshRenderer[SweepFieldCapacity];
        SpriteRenderer flash;
        PaletteAsset palette;
        FxRandom random = new FxRandom(0x1A7Cu);
        int nextShard, nextRing, nextRay, nextCrack;
        float flashAge = 1f;
        bool flashInvert;
        bool flashShown;
        float flashStrength = 1f;

        public int ActiveCount { get; private set; }

        public void Setup(PaletteAsset paletteAsset, ShapeLibrary shapes)
        {
            palette = paletteAsset;
            for (int i = 0; i < ShardCapacity; i++)
            {
                shardRenderers[i] = ShapeLibrary.Create(transform, "Shard", shapes.Triangle, SortingLayers.Fx, 5, palette.flash);
                shardRenderers[i].enabled = false;
                streakRenderers[i] = ShapeLibrary.Create(transform, "Spark", shapes.Square, SortingLayers.Fx, 12, palette.energy);
                streakRenderers[i].enabled = false;
                shards[i].Age = shards[i].Life = 1f;
            }
            for (int i = 0; i < RingCapacity; i++)
            {
                ringRenderers[i] = ShapeLibrary.Create(transform, "Ring", shapes.Ring, SortingLayers.Fx, 10, palette.flash);
                ringRenderers[i].enabled = false;
                rings[i].Age = rings[i].Life = 1f;
            }
            for (int i = 0; i < GlowCapacity; i++)
            {
                glowRenderers[i] = ShapeLibrary.Create(transform, "Glow", shapes.SoftCircle, SortingLayers.Fx, 1, palette.flash);
                glowRenderers[i].enabled = false;
                glows[i].Age = glows[i].Life = 1f;
            }
            for (int i = 0; i < RayCapacity; i++)
            {
                rayRenderers[i] = ShapeLibrary.Create(transform, "Ray", shapes.Square, SortingLayers.Fx, 14, palette.flash);
                rayRenderers[i].enabled = false;
                rays[i].Age = rays[i].Life = 1f;
            }
            for (int i = 0; i < crackRenderers.Length; i++)
            {
                // 지형 몸체가 잉크색이라 금은 밝은 그림자색으로 지형 위에 그린다.
                crackRenderers[i] = ShapeLibrary.Create(transform, "Crack", shapes.Square, SortingLayers.Terrain, 20, palette.bgBase);
                crackRenderers[i].enabled = false;
            }
            for (int i = 0; i < CrackCapacity; i++)
                cracks[i].Age = CrackLife;
            for (int i = 0; i < PuffCapacity; i++)
            {
                puffRenderers[i] = ShapeLibrary.Create(transform, "Puff", shapes.Circle, SortingLayers.Fx, 3, palette.flash);
                puffRenderers[i].enabled = false;
                puffs[i].Age = puffs[i].Life = 1f;
            }
            for (int i = 0; i < StampCapacity; i++)
            {
                stampRenderers[i] = ShapeLibrary.CreateSliced(transform, "Stamp", shapes.RoundedBody, SortingLayers.LimbBack, StampOrder, palette.flash);
                stampRenderers[i].enabled = false;
                stamps[i].Age = stamps[i].Life = 1f;
            }
            for (int i = 0; i < BeamCapacity; i++)
            {
                beamRenderers[i] = ShapeLibrary.Create(transform, "Beam", shapes.Square, SortingLayers.LimbBack, BeamOrder, palette.flash);
                beamRenderers[i].enabled = false;
                beams[i].Age = beams[i].Life = 1f;
            }
            for (int k = 0; k < SweepFieldCapacity; k++)
            {
                if (sweepRenderers[k] == null)
                    CreateSweepMesh(k);
                sweepRenderers[k].enabled = false;
                sweepFields[k].Age = SweepFieldLife;
            }
            flash = ShapeLibrary.Create(transform, "ScreenFlash", shapes.Square, SortingLayers.Fx, 100, palette.flash);
            ShapeLibrary.SetSize(flash, 120f, 80f);
            flash.enabled = false;
        }

        /// <summary>남은 입자를 모두 지운다(라운드·시나리오 시작).</summary>
        public void Clear()
        {
            for (int i = 0; i < ShardCapacity; i++)
            {
                shards[i].Age = shards[i].Life;
                shardRenderers[i].enabled = false;
                streakRenderers[i].enabled = false;
            }
            for (int i = 0; i < RingCapacity; i++)
            {
                rings[i].Age = rings[i].Life;
                ringRenderers[i].enabled = false;
            }
            for (int i = 0; i < GlowCapacity; i++)
            {
                glows[i].Age = glows[i].Life;
                glowRenderers[i].enabled = false;
            }
            for (int i = 0; i < RayCapacity; i++)
            {
                rays[i].Age = rays[i].Life;
                rayRenderers[i].enabled = false;
            }
            for (int i = 0; i < CrackCapacity; i++)
                cracks[i].Age = CrackLife;
            for (int i = 0; i < crackRenderers.Length; i++)
                crackRenderers[i].enabled = false;
            for (int i = 0; i < PuffCapacity; i++)
            {
                puffs[i].Age = puffs[i].Life;
                puffRenderers[i].enabled = false;
            }
            for (int i = 0; i < StampCapacity; i++)
            {
                stamps[i].Age = stamps[i].Life;
                stampRenderers[i].enabled = false;
            }
            for (int i = 0; i < BeamCapacity; i++)
            {
                beams[i].Age = beams[i].Life;
                beamRenderers[i].enabled = false;
            }
            for (int k = 0; k < SweepFieldCapacity; k++)
            {
                sweepFields[k].Age = SweepFieldLife;
                if (sweepRenderers[k] != null)
                    sweepRenderers[k].enabled = false;
            }
            flash.enabled = false;
            ActiveCount = 0;
        }

        /// <summary>삼각 파편 count개를 direction 둘레 spreadDegrees 안으로 흩뿌린다.</summary>
        public void Shards(Vector2 position, Vector2 direction, float spreadDegrees, int count, Color color, float speed, float size,
            float life = 0.45f, Vector2 surfaceNormal = default)
        {
            float baseAngle = direction.sqrMagnitude > 1e-6f ? Mathf.Atan2(direction.y, direction.x) : Mathf.PI * 0.5f;
            for (int i = 0; i < count; i++)
            {
                float a = baseAngle + random.Range(-0.5f, 0.5f) * spreadDegrees * Mathf.Deg2Rad;
                ref var s = ref shards[nextShard];
                s.Position = position;
                s.Velocity = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * speed * random.Range(0.55f, 1.15f);
                s.Angle = random.Range(0f, 360f);
                s.Spin = random.Range(-900f, 900f);
                s.Age = 0f;
                s.Life = life * random.Range(0.75f, 1.2f);
                s.Size = size * random.Range(0.6f, 1.2f);
                s.Gravity = ShardGravity;
                s.SurfaceNormal = surfaceNormal;
                s.SurfacePlane = Vector2.Dot(position, surfaceNormal);
                s.Streak = false;
                s.FramePiece = false;
                s.Color = color;
                Activate(nextShard);
                nextShard = (nextShard + 1) % ShardCapacity;
            }
        }

        /// <summary>정면 충돌은 굵은 돌이 면 밖으로 튀고, 비껴 맞을 때는 잘게 깨진 돌이 진행하던 쪽으로 쓸린다.</summary>
        public void FragmentImpact(Vector2 point, Vector2 normal, Vector2 incoming, float amount, Color color)
        {
            var tangent = new Vector2(normal.y, -normal.x);
            float slide = Vector2.Dot(incoming, tangent);
            float direct = Mathf.Clamp01(-Vector2.Dot(incoming, normal));
            var origin = point + normal * .055f;
            var rebound = normal * (.65f + direct * .65f) + tangent * slide;
            Shards(origin, rebound, 54f, 3 + Mathf.RoundToInt(amount * 2f), color,
                6f + amount * 3.5f, .23f + amount * .15f, .48f, normal);
            var grit = Color.Lerp(color, palette.flash, .28f);
            for (int side = -1; side <= 1; side += 2)
            {
                var spray = normal * .42f + tangent * (side + 1.55f * slide);
                Shards(origin, spray, 24f, 3 + Mathf.RoundToInt(amount * 2f), grit,
                    8f + amount * 3.5f, .08f + amount * .045f, .28f, normal);
            }
        }

        /// <summary>불꽃 줄기(속도 방향으로 늘어난 가는 막대)를 사방으로.</summary>
        public void Sparks(Vector2 position, int count, float speed)
        {
            for (int i = 0; i < count; i++)
            {
                float a = (i + random.Range(0f, 0.8f)) / count * Mathf.PI * 2f;
                ref var s = ref shards[nextShard];
                s.Position = position;
                s.Velocity = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * speed * random.Range(0.6f, 1.2f);
                s.Angle = 0f;
                s.Spin = 0f;
                s.Age = 0f;
                s.Life = random.Range(0.14f, 0.24f);
                s.Size = random.Range(0.05f, 0.08f);
                s.Gravity = 6f;
                s.SurfaceNormal = Vector2.zero;
                s.Streak = true;
                s.FramePiece = false;
                s.Color = palette.energy;
                Activate(nextShard);
                nextShard = (nextShard + 1) % ShardCapacity;
            }
        }

        /// <summary>사각 테두리 자체를 8조각으로. 짧은 섬광 뒤 충격 방향으로 갈라지고 아래로 사라진다.</summary>
        public void ConnectorShatter(Vector2 center, Vector2 size, float angle, Vector2 velocity, Vector2 direction, Color color)
        {
            float radians = angle * Mathf.Deg2Rad;
            var u = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)); var v = new Vector2(-u.y, u.x);
            float thickness = Mathf.Min(.08f, Mathf.Min(size.x,size.y) * .18f);
            for (int edge=0; edge<4; edge++) for(int part=0; part<2; part++)
            {
                bool horizontal=edge<2; float sign=(edge&1)==0?-1:1;
                var local = horizontal ? new Vector2((part==0?-.25f:.25f)*size.x,sign*(size.y-thickness)*.5f)
                    : new Vector2(sign*(size.x-thickness)*.5f,(part==0?-.25f:.25f)*size.y);
                var radial = u*local.x+v*local.y;
                ref var shard=ref shards[nextShard];
                shard.Position=center+radial; shard.Velocity=Vector2.ClampMagnitude(velocity,5)*.35f+direction*random.Range(2,4)
                    +radial.normalized*random.Range(4f,6f)+Vector2.up*2f;
                shard.Angle=angle;shard.Spin=random.Range(-340,340);shard.Age=0;shard.Life=random.Range(.45f,.6f);
                shard.Size=thickness;shard.Gravity=16;shard.Streak=true;shard.FramePiece=true;shard.FrameShown=false;shard.Color=color;
                shard.SurfaceNormal = Vector2.zero;
                shard.Dimensions=horizontal?new Vector2(size.x*.5f,thickness):new Vector2(thickness,size.y*.5f);
                Activate(nextShard);nextShard=(nextShard+1)%ShardCapacity;
            }
        }

        void Activate(int index)
        {
            ref readonly var s = ref shards[index];
            bool streak = s.Streak;
            shardRenderers[index].enabled = !streak;
            streakRenderers[index].enabled = streak;
            // 이번 프레임의 Tick이 이미 지났어도 처음 그려지는 모습이 제자리·제 크기가 되게 바로 맞춘다
            // (안 그러면 한 번도 쓰지 않은 조각이 화면 가운데에 원래 크기 1로 한 프레임 보였다, 2026-11-20 결과 공간 깜빡임).
            var sr = streak ? streakRenderers[index] : shardRenderers[index];
            sr.transform.localPosition = s.Position;
            if (s.FramePiece) { sr.transform.localRotation = Quaternion.Euler(0, 0, s.Angle); ShapeLibrary.SetSize(sr, s.Dimensions.x, s.Dimensions.y); }
            else if (streak) { sr.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(s.Velocity.y, s.Velocity.x) * Mathf.Rad2Deg); ShapeLibrary.SetSize(sr, Mathf.Clamp(s.Velocity.magnitude * 0.035f, 0.08f, 0.5f), s.Size); }
            else { sr.transform.localRotation = Quaternion.Euler(0f, 0f, s.Angle); ShapeLibrary.SetSize(sr, s.Size, s.Size); }
            var color = s.FramePiece ? palette.flash : s.Color;
            color.a = 1f;
            sr.color = color;
        }

        /// <summary>확산 고리(지름 from → to).</summary>
        public void RingBurst(Vector2 position, Color color, float from, float to, float life = RingLife)
        {
            ref var r = ref rings[nextRing];
            r.Position = position;
            r.From = from;
            r.To = to;
            r.Age = 0f;
            r.Life = life;
            r.Color = color;
            ringRenderers[nextRing].enabled = true;
            nextRing = (nextRing + 1) % RingCapacity;
        }

        /// <summary>
        /// 밝은 연출 둘레의 부드러운 빛 번짐(08 5절의 블룸 대신). 지름 size의 70%에서 size로 커지며 alpha에서 사라진다.
        /// 지형은 번지지 않고 이 연출만 번진다.
        /// </summary>
        public void Glow(Vector2 position, Color color, float size, float alpha, float life)
        {
            ref var g = ref glows[nextGlow];
            g.Position = position;
            g.From = size * 0.7f;
            g.To = size;
            g.Age = 0f;
            g.Life = life;
            g.Color = color;
            g.Alpha = alpha;
            glowRenderers[nextGlow].enabled = true;
            nextGlow = (nextGlow + 1) % GlowCapacity;
        }

        /// <summary>
        /// 채운 원 한 덩이(지름 from → to, delay초 뒤 나타나 life초 동안). 색은 hot → mid → cold로 식고, rise(유닛/초²)만큼 위로 떠오른다.
        /// 유성화 폭발의 불덩이·연기와 날아가는 불씨에 쓴다(2026-12-08).
        /// </summary>
        public void Puff(Vector2 position, Vector2 velocity, float from, float to, float life, Color hot, Color mid, Color cold,
            float alpha = 1f, float rise = 0f, float delay = 0f)
        {
            ref var p = ref puffs[nextPuff];
            p.Position = position;
            p.Velocity = velocity;
            p.From = from;
            p.To = to;
            p.Age = 0f;
            p.Life = Mathf.Max(0.01f, life);
            p.Delay = delay;
            p.Alpha = alpha;
            p.Rise = rise;
            p.Hot = hot;
            p.Mid = mid;
            p.Cold = cold;
            // 지연된 덩이는 Tick에서 처음 나타날 때 켠다(그 전 프레임에 엉뚱한 크기로 보이지 않게).
            puffRenderers[nextPuff].enabled = false;
            nextPuff = (nextPuff + 1) % PuffCapacity;
        }

        /// <summary>
        /// 둥근 몸 모양 도장 하나(가운데 position, 크기 size, delay초 뒤 나타나 life초 동안). 크기는 from배에서 to배로 감속하며 바뀌고
        /// 투명도는 alpha에서 0으로(투척 점멸의 잔상 줄·도착 윤곽).
        /// </summary>
        public void Stamp(Vector2 position, Vector2 size, float life, Color color, float alpha, float from = 1f, float to = 1f, float delay = 0f)
        {
            ref var m = ref stamps[nextStamp];
            m.Position = position;
            m.Size = size;
            m.From = from;
            m.To = to;
            m.Age = 0f;
            m.Life = Mathf.Max(0.01f, life);
            m.Delay = delay;
            m.Alpha = alpha;
            m.Color = color;
            // Tick에서 처음 그릴 때 켠다(지연된 도장이 그 전 프레임에 보이지 않게).
            stampRenderers[nextStamp].enabled = false;
            nextStamp = (nextStamp + 1) % StampCapacity;
        }

        /// <summary>
        /// 번쩍이는 곧은 띠 하나(from → to, 폭 width, life초). 처음 프레임에 다 그어진 채 alpha로 나타나, 폭은 처음엔 천천히 나중엔 빠르게
        /// 0으로 가늘어지고 투명도는 0으로 줄어든다(투척 점멸 이동선).
        /// </summary>
        public void Beam(Vector2 from, Vector2 to, float width, float life, Color color, float alpha = 1f)
        {
            ref var b = ref beams[nextBeam];
            b.From = from;
            b.To = to;
            b.Width = width;
            b.Age = 0f;
            b.Life = Mathf.Max(0.01f, life);
            b.Alpha = alpha;
            b.Color = color;
            var axis = to - from;
            float length = axis.magnitude;
            var sr = beamRenderers[nextBeam];
            sr.transform.localPosition = (from + to) * .5f;
            sr.transform.localRotation = Quaternion.Euler(0f, 0f, length > 1e-5f ? Mathf.Atan2(axis.y, axis.x) * Mathf.Rad2Deg : 0f);
            ShapeLibrary.SetSize(sr, Mathf.Max(length, .01f), Mathf.Max(width, .005f));
            sr.color = PaletteAsset.WithAlpha(color, alpha);
            sr.enabled = true;
            nextBeam = (nextBeam + 1) % BeamCapacity;
        }

        /// <summary>
        /// 싹쓸이 범위를 띄운다. 윤곽 점 k는 origin에서 각도 angles[k](라디안, 한 바퀴 오름차순) 방향으로 reach[k]만큼(지형에 막히면 그 앞까지).
        /// body는 몸 반 크기, maxReach는 막힘이 없을 때의 최대 거리(빨려 드는 박자의 기준). 같은 선수의 앞 범위는 새 범위로 바뀐다.
        /// </summary>
        public void SweepField(int owner, Vector2 origin, float body, float maxReach, float[] angles, float[] reach, int count, Color color)
        {
            if (owner < 0 || owner >= SweepFieldCapacity || count < 3 || sweepMeshes[owner] == null)
                return;
            count = Mathf.Min(count, SweepFieldMaxPoints);
            ref var f = ref sweepFields[owner];
            f.Origin = f.Center = origin;
            f.Anchored = false;
            f.Body = body;
            f.MaxReach = Mathf.Max(maxReach, body);
            f.Age = 0f;
            f.Color = color;
            f.Count = count;
            int first = owner * SweepFieldMaxPoints;
            for (int k = 0; k < count; k++)
            {
                sweepAngle[first + k] = angles[k];
                sweepReach[first + k] = Mathf.Max(reach[k], body * .9f);
                sweepProgress[first + k] = 0f;
            }
            // 점 수에 맞춘 삼각형: 원판 부채꼴 + 테두리 띠.
            int n = count, next = 0;
            for (int k = 0; k < n; k++)
            {
                int k1 = (k + 1) % n;
                sweepTriangles[next++] = 0; sweepTriangles[next++] = 1 + k1; sweepTriangles[next++] = 1 + k;
                int inA = 1 + n + k, inB = 1 + n + k1, outA = 1 + 2 * n + k, outB = 1 + 2 * n + k1;
                sweepTriangles[next++] = inA; sweepTriangles[next++] = outB; sweepTriangles[next++] = outA;
                sweepTriangles[next++] = inA; sweepTriangles[next++] = inB; sweepTriangles[next++] = outB;
            }
            var mesh = sweepMeshes[owner];
            mesh.Clear();
            mesh.SetVertices(sweepVertices, 0, 1 + 3 * n);
            mesh.SetColors(sweepColors, 0, 1 + 3 * n);
            mesh.SetTriangles(sweepTriangles, 0, 9 * n, 0);
        }

        /// <summary>
        /// 싹쓸이 그물이 뜬 지 age초에 몸 쪽으로 얼마나 오므라들었는가(0 제자리 ~ 1 몸). 그물 둘레 전체가 같은 값을 쓰고(모양이 일그러지지 않음),
        /// 천천히 출발해 천천히 닿는다(smootherstep). 끌려오는 조각·상대는 SweepRide로 같은 박자를 탄다. 판정과 무관하다.
        /// </summary>
        public static float SweepNet(float age)
        {
            float t = Mathf.Clamp01((age - SweepPop - SweepHold) / SweepSuck);
            return t * t * t * (t * (6f * t - 15f) + 10f);
        }

        /// <summary>
        /// 그물이 뜬 지 caught초에 잡힌 것이 age초에 잡힌 자리에서 손까지 얼마나 왔는가(0~1). 잡힌 자리는 그대로 두고 지금 손 위치로 당긴다. 남은 그물 박자를 그대로 따라 그물이 다 오므라드는
        /// 순간 손에 닿는다(처음부터 잡힌 것은 SweepNet과 같다). 그물이 이미 다 오므라든 뒤에 잡혔으면 1.
        /// </summary>
        public static float SweepRide(float age, float caught)
        {
            float start = SweepNet(caught);
            if (start >= .999f)
                return 1f;
            return Mathf.Clamp01((SweepNet(age) - start) / (1f - start));
        }

        /// <summary>선수 owner의 싹쓸이 그물이 아직 그려지는 중인가(나타나 오므라드는 동안).</summary>
        public bool SweepFieldAlive(int owner) =>
            owner >= 0 && owner < SweepFieldCapacity && sweepFields[owner].Age < SweepFieldLife && sweepFields[owner].Count >= 3;

        /// <summary>
        /// 빨아들일 끝점을 그 선수 몸의 지금 그림 위치로 옮긴다. 그물 자체는 펼친 자리에 남고, 처음 받은 위치에서 몸이 움직인 방향·정도로
        /// 몸 쪽 점이 먼저 끌려가 물방울처럼 늘어난다(그물 전체를 옮기지 않는다).
        /// </summary>
        public void FollowSweepField(int owner, Vector2 center)
        {
            if (owner < 0 || owner >= SweepFieldCapacity || sweepFields[owner].Age >= SweepFieldLife)
                return;
            ref var f = ref sweepFields[owner];
            if (!f.Anchored)
            {
                f.Anchor = center;
                f.Anchored = true;
            }
            f.Center = center;
        }

        int TickSweepFields(float dt)
        {
            int active = 0;
            for (int owner = 0; owner < SweepFieldCapacity; owner++)
            {
                ref var f = ref sweepFields[owner];
                var renderer = sweepRenderers[owner];
                if (f.Age >= SweepFieldLife || renderer == null || f.Count < 3)
                {
                    if (renderer != null && renderer.enabled)
                        renderer.enabled = false;
                    continue;
                }
                // 팡: 처음부터 다 큰 크기, 흰 테두리·진한 원판이 아주 살짝 조여 들며 잡기 색으로 돌아온다(펼쳐지지 않는다).
                // 곧바로 빨아들이기: 그물은 펼친 자리에 남고 둘레 점마다 지금 몸 위치로 끌려간다. 몸이 움직였으면 몸 쪽 점이 먼저 출발해
                // 물방울처럼 늘어나며 흡수된다(SweepDrift). 흐려지지 않고 좁아질수록 진해진다.
                float pop = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(f.Age / SweepPop));
                float scale = Mathf.Lerp(SweepPopScale, 1f, pop);
                int n = f.Count, first = owner * SweepFieldMaxPoints;
                float u = Mathf.Clamp01((f.Age - SweepPop - SweepHold) / SweepSuck);
                // 펼친 뒤 몸이 움직인 방향과 정도(그물을 옮기지 않고 늘어나는 방향·정도로만 쓴다).
                var moved = f.Anchored ? f.Center - f.Anchor : Vector2.zero;
                float drift = SweepDrift * Mathf.Clamp01(moved.magnitude / Mathf.Max(f.MaxReach * SweepDriftReach, .01f));
                var toward = moved.sqrMagnitude > 1e-8f ? moved.normalized : Vector2.zero;
                float pulled = 0f;
                for (int k = 0; k < n; k++)
                {
                    float angle = sweepAngle[first + k];
                    var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    // 몸 쪽을 향한 점(1)은 바로, 반대쪽 점(0)은 drift만큼 늦게 출발한다. 각도에 따라 매끈하게 달라져 윤곽이 들쭉날쭉하지 않다.
                    float facing = Vector2.Dot(dir, toward) * .5f + .5f;
                    float delay = drift * (1f - facing);
                    float t = Mathf.Clamp01((u - delay) / (1f - drift));
                    float progress = Mathf.Max(sweepProgress[first + k], t * t * t * (t * (6f * t - 15f) + 10f));
                    sweepProgress[first + k] = progress;
                    var outer = f.Origin + dir * (scale * sweepReach[first + k]);
                    var inner = f.Center + dir * (f.Body * SweepCoreRatio);
                    sweepPoints[k] = Vector2.LerpUnclamped(outer, inner, progress);
                    pulled += progress;
                }
                pulled /= n;
                // 부채꼴 가운데: 처음엔 펼친 자리(윤곽이 그 자리에서 보이는 모양이라 빈틈 없음), 빨려 든 만큼 몸 쪽으로(물방울의 축 위).
                var fan = Vector2.LerpUnclamped(f.Origin, f.Center, pulled);
                var edge = Color.Lerp(palette != null ? palette.flash : f.Color, f.Color, pop);
                float fill = Mathf.Lerp(Mathf.Lerp(SweepPopFill, SweepFillAlpha, pop), SweepDenseFill, pulled);
                BuildSweepMesh(owner, n, fan, f.Color, edge, fill);
                renderer.enabled = true;
                f.Age += dt;
                active++;
            }
            return active;
        }

        /// <summary>원판(가운데에서 둘레로 부채꼴)과 안쪽으로 그은 테두리 띠의 정점을 이번 모양으로 채운다.</summary>
        void BuildSweepMesh(int owner, int n, Vector2 center, Color color, Color edgeColor, float fillAlpha)
        {
            // 꼭짓점마다 양옆 변의 바깥 법선을 더한 방향으로 테두리 폭만큼 안쪽(바닥·벽에서 꺾이는 곳은 길이를 늘려 폭을 유지, 지나치게 뾰족하면 줄임).
            for (int k = 0; k < n; k++)
            {
                var before = sweepPoints[k] - sweepPoints[(k + n - 1) % n];
                var after = sweepPoints[(k + 1) % n] - sweepPoints[k];
                var a = new Vector2(before.y, -before.x).normalized;
                var b = new Vector2(after.y, -after.x).normalized;
                var normal = (a + b).normalized;
                if (normal.sqrMagnitude < .5f)
                    normal = (sweepPoints[k] - center).normalized;
                float miter = Mathf.Max(.45f, Vector2.Dot(normal, b.sqrMagnitude > .5f ? b : a));
                sweepNormals[k] = normal * (SweepEdgeWidth / miter);
            }
            var fill = color;
            fill.a = fillAlpha;
            var edge = edgeColor;
            edge.a = 1f;
            sweepVertices[0] = center;
            sweepColors[0] = fill;
            for (int k = 0; k < n; k++)
            {
                var outer = sweepPoints[k];
                var inner = outer - sweepNormals[k];
                // 테두리가 가운데를 넘어가지 않게(몸 가까이 오므라든 끝).
                if (Vector2.Dot(inner - center, outer - center) <= 0f)
                    inner = center;
                sweepVertices[1 + k] = inner;
                sweepColors[1 + k] = fill;
                sweepVertices[1 + n + k] = inner;
                sweepColors[1 + n + k] = edge;
                sweepVertices[1 + 2 * n + k] = outer;
                sweepColors[1 + 2 * n + k] = edge;
            }
            var mesh = sweepMeshes[owner];
            mesh.SetVertices(sweepVertices, 0, 1 + 3 * n);
            mesh.SetColors(sweepColors, 0, 1 + 3 * n);
            mesh.RecalculateBounds();
        }

        void CreateSweepMesh(int owner)
        {
            var go = new GameObject($"SweepField{owner}");
            go.transform.SetParent(transform, false);
            // 정점·삼각형은 범위를 띄울 때(SweepField) 그 점 수로 채운다.
            var mesh = new Mesh { name = $"SweepField{owner}" };
            mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            // 몸 메시(SlimeBodyView)처럼 무광 재질에 흰 텍스처를 씌워 정점 색만 보이게 한다.
            var source = ShapeLibrary.ActiveMaterial;
            var material = source != null ? new Material(source) : new Material(Shader.Find("Sprites/Default"));
            material.hideFlags = HideFlags.DontSave;
            material.mainTexture = Texture2D.whiteTexture;
            renderer.sharedMaterial = material;
            renderer.sortingLayerName = SortingLayers.Terrain;
            renderer.sortingOrder = SweepFieldOrder;
            renderer.enabled = false;
            sweepMeshes[owner] = mesh;
            sweepRenderers[owner] = renderer;
        }

        /// <summary>FxRandom 범위값(표시 전용, 판정과 무관).</summary>
        public float Random(float min, float max) => random.Range(min, max);

        /// <summary>클래시의 별 모양 폭발: 접점에서 뻗는 빛살 count개.</summary>
        public void Star(Vector2 position, int count, float length)
        {
            float offset = random.Range(0f, 180f);
            for (int i = 0; i < count; i++)
            {
                ref var r = ref rays[nextRay];
                r.Position = position;
                r.Angle = offset + i * 360f / count;
                r.Length = length * (i % 2 == 0 ? 1f : 0.55f);
                r.Age = 0f;
                r.Life = 0.16f;
                rayRenderers[nextRay].enabled = true;
                nextRay = (nextRay + 1) % RayCapacity;
            }
        }

        /// <summary>벽꽝 금 자국: 접점에서 지형 안쪽으로 갈라지는 선들. 1.5초 동안 사라진다.</summary>
        public void Crack(Vector2 point, Vector2 normal)
        {
            int c = nextCrack;
            nextCrack = (nextCrack + 1) % CrackCapacity;
            cracks[c].Age = 0f;
            // 지형 안쪽(법선 반대)과 면을 따라가는 방향 사이로 퍼진다.
            float inward = Mathf.Atan2(-normal.y, -normal.x) * Mathf.Rad2Deg;
            for (int i = 0; i < CrackLines; i++)
            {
                var sr = crackRenderers[c * CrackLines + i];
                float angle = inward + Mathf.Lerp(-80f, 80f, (i + random.Range(0.1f, 0.9f)) / CrackLines);
                float length = random.Range(0.25f, 0.75f) * (i % 2 == 0 ? 1f : 0.6f);
                var dir = new Vector2(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
                sr.transform.localPosition = point + dir * (length * 0.5f);
                sr.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
                ShapeLibrary.SetSize(sr, length, CrackThickness * random.Range(0.7f, 1.3f));
                sr.enabled = true;
            }
        }

        /// <summary>화면 전체 번쩍임. invert면 먼저 잉크색으로 한 프레임 눌렀다가 흰색 한 프레임(색 반전 느낌, 패링).</summary>
        /// <summary>화면 전체 번쩍임. strength는 투명도 배율(옵션의 번쩍임 중 단계는 0.5).</summary>
        public void ScreenFlash(bool invert, float strength = 1f)
        {
            flashStrength = Mathf.Clamp01(strength);
            flashAge = 0f;
            flashInvert = invert;
            flashShown = false;
            flash.enabled = true;
        }

        public void Tick(float dt, Vector2 cameraCenter)
        {
            int active = 0;
            for (int i = 0; i < ShardCapacity; i++)
            {
                ref var s = ref shards[i];
                if (s.Age >= s.Life)
                    continue;
                // Even on a long first frame, show the impact outline once before advancing the fragments.
                bool firstFrame = s.FramePiece && !s.FrameShown;
                s.FrameShown = true;
                if (!firstFrame) s.Age += dt;
                var sr = s.Streak ? streakRenderers[i] : shardRenderers[i];
                if (s.Age >= s.Life)
                {
                    sr.enabled = false;
                    continue;
                }
                // The impact outline holds briefly; collision removal is already authoritative.
                float motionDt = s.FramePiece ? Mathf.Clamp(s.Age - ConnectorFlashTime, 0, dt) : dt;
                s.Velocity.y -= s.Gravity * motionDt;
                s.Velocity *= Mathf.Exp(-2.5f * motionDt);
                s.Position += s.Velocity * motionDt;
                if (s.SurfaceNormal != Vector2.zero)
                {
                    float gap = Vector2.Dot(s.Position, s.SurfaceNormal) - s.SurfacePlane;
                    if (gap < 0f)
                    {
                        s.Position -= s.SurfaceNormal * gap;
                        s.Velocity = Vector2.Reflect(s.Velocity, s.SurfaceNormal) * .32f;
                        s.Spin *= .5f;
                    }
                }
                s.Angle += s.Spin * motionDt;
                float t = s.Age / s.Life;
                sr.transform.localPosition = s.Position;
                if (s.FramePiece)
                {
                    sr.transform.localRotation = Quaternion.Euler(0,0,s.Angle);
                    var size = s.Dimensions * (1 - .35f*t*t);
                    ShapeLibrary.SetSize(sr,size.x,size.y);
                }
                else if (s.Streak)
                {
                    float length = Mathf.Clamp(s.Velocity.magnitude * 0.035f, 0.08f, 0.5f) * (1f - t);
                    sr.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(s.Velocity.y, s.Velocity.x) * Mathf.Rad2Deg);
                    ShapeLibrary.SetSize(sr, Mathf.Max(length, 0.01f), s.Size);
                }
                else
                {
                    sr.transform.localRotation = Quaternion.Euler(0f, 0f, s.Angle);
                    float size = s.Size * (1f - t * 0.5f);
                    ShapeLibrary.SetSize(sr, size, size);
                }
                var color = s.FramePiece && s.Age < ConnectorFlashTime ? palette.flash : s.Color;
                color.a = t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
                sr.color = color;
                active++;
            }

            for (int i = 0; i < GlowCapacity; i++)
            {
                ref var g = ref glows[i];
                if (g.Age >= g.Life)
                    continue;
                g.Age += dt;
                if (g.Age >= g.Life)
                {
                    glowRenderers[i].enabled = false;
                    continue;
                }
                float t = g.Age / g.Life;
                float size = Mathf.Lerp(g.From, g.To, 1f - (1f - t) * (1f - t));
                glowRenderers[i].transform.localPosition = g.Position;
                ShapeLibrary.SetSize(glowRenderers[i], size, size);
                glowRenderers[i].color = PaletteAsset.WithAlpha(g.Color, g.Alpha * (1f - t) * (1f - t));
                active++;
            }

            for (int i = 0; i < RingCapacity; i++)
            {
                ref var r = ref rings[i];
                if (r.Age >= r.Life)
                    continue;
                r.Age += dt;
                if (r.Age >= r.Life)
                {
                    ringRenderers[i].enabled = false;
                    continue;
                }
                float t = r.Age / r.Life;
                float eased = 1f - (1f - t) * (1f - t);
                float size = Mathf.Lerp(r.From, r.To, eased);
                ringRenderers[i].transform.localPosition = r.Position;
                ShapeLibrary.SetSize(ringRenderers[i], size, size);
                var color = r.Color;
                color.a = 1f - t;
                ringRenderers[i].color = color;
                active++;
            }

            for (int i = 0; i < RayCapacity; i++)
            {
                ref var r = ref rays[i];
                if (r.Age >= r.Life)
                    continue;
                r.Age += dt;
                if (r.Age >= r.Life)
                {
                    rayRenderers[i].enabled = false;
                    continue;
                }
                float t = r.Age / r.Life;
                float length = r.Length * (t < 0.3f ? t / 0.3f : 1f - (t - 0.3f) / 0.7f * 0.6f);
                var dir = new Vector2(Mathf.Cos(r.Angle * Mathf.Deg2Rad), Mathf.Sin(r.Angle * Mathf.Deg2Rad));
                rayRenderers[i].transform.localPosition = r.Position + dir * (length * 0.5f + 0.05f);
                rayRenderers[i].transform.localRotation = Quaternion.Euler(0f, 0f, r.Angle);
                ShapeLibrary.SetSize(rayRenderers[i], Mathf.Max(length, 0.01f), 0.09f * (1f - t * 0.5f));
                active++;
            }

            for (int c = 0; c < CrackCapacity; c++)
            {
                if (cracks[c].Age >= CrackLife)
                    continue;
                cracks[c].Age += dt;
                bool alive = cracks[c].Age < CrackLife;
                float alpha = Mathf.Clamp01((CrackLife - cracks[c].Age) / CrackFade);
                for (int i = 0; i < CrackLines; i++)
                {
                    var sr = crackRenderers[c * CrackLines + i];
                    sr.enabled = alive;
                    var color = palette.bgBase;
                    color.a = alpha;
                    sr.color = color;
                }
                if (alive)
                    active++;
            }

            for (int i = 0; i < PuffCapacity; i++)
            {
                ref var p = ref puffs[i];
                if (p.Age >= p.Life)
                    continue;
                var sr = puffRenderers[i];
                if (p.Delay > 0f)
                {
                    p.Delay -= dt;
                    active++;
                    continue;
                }
                p.Age += dt;
                if (p.Age >= p.Life)
                {
                    sr.enabled = false;
                    continue;
                }
                p.Velocity.y += p.Rise * dt;
                p.Velocity *= Mathf.Exp(-3f * dt);
                p.Position += p.Velocity * dt;
                float t = p.Age / p.Life;
                float grow = 1f - (1f - t) * (1f - t) * (1f - t);
                float size = Mathf.Lerp(p.From, p.To, grow);
                var color = t < 0.35f ? Color.Lerp(p.Hot, p.Mid, t / 0.35f) : Color.Lerp(p.Mid, p.Cold, (t - 0.35f) / 0.65f);
                color.a = p.Alpha * (t < 0.5f ? 1f : 1f - (t - 0.5f) / 0.5f);
                sr.transform.localPosition = p.Position;
                ShapeLibrary.SetSize(sr, size, size);
                sr.color = color;
                sr.enabled = true;
                active++;
            }

            for (int i = 0; i < StampCapacity; i++)
            {
                ref var m = ref stamps[i];
                if (m.Age >= m.Life)
                    continue;
                var sr = stampRenderers[i];
                if (m.Delay > 0f)
                {
                    m.Delay -= dt;
                    active++;
                    continue;
                }
                m.Age += dt;
                if (m.Age >= m.Life)
                {
                    sr.enabled = false;
                    continue;
                }
                float t = m.Age / m.Life;
                float scale = Mathf.Lerp(m.From, m.To, 1f - (1f - t) * (1f - t));
                sr.transform.localPosition = m.Position;
                ShapeLibrary.SetSize(sr, Mathf.Max(m.Size.x * scale, .01f), Mathf.Max(m.Size.y * scale, .01f));
                sr.color = PaletteAsset.WithAlpha(m.Color, m.Alpha * (1f - t));
                sr.enabled = true;
                active++;
            }

            for (int i = 0; i < BeamCapacity; i++)
            {
                ref var b = ref beams[i];
                if (b.Age >= b.Life)
                    continue;
                var sr = beamRenderers[i];
                b.Age += dt;
                if (b.Age >= b.Life)
                {
                    sr.enabled = false;
                    continue;
                }
                float t = b.Age / b.Life;
                ShapeLibrary.SetSize(sr, Mathf.Max(Vector2.Distance(b.From, b.To), .01f), Mathf.Max(b.Width * (1f - t * t), .005f));
                sr.color = PaletteAsset.WithAlpha(b.Color, b.Alpha * (1f - t));
                active++;
            }

            active += TickSweepFields(dt);

            // 시간이 흐르지 않은 프레임(일시정지, 캡처 직전)에는 번쩍임을 진행하지 않는다.
            if (flash.enabled && (dt > 0f || !flashShown))
            {
                flashShown = true;
                // 60Hz 기준 두 프레임: 색 반전 느낌이면 잉크 → 흰색, 아니면 흰색 한 프레임.
                float frames = flashInvert ? 2f : 1f;
                if (flashAge >= frames * FlashFrame - 1e-4f)
                {
                    flash.enabled = false;
                }
                else
                {
                    bool dark = flashInvert && flashAge < FlashFrame - 1e-4f;
                    var color = dark ? palette.ink : palette.flash;
                    color.a = (dark ? 0.6f : 0.55f) * flashStrength;
                    flash.color = color;
                    flash.transform.localPosition = cameraCenter;
                }
                flashAge += dt;
            }
            ActiveCount = active;
        }
    }
}
