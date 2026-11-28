using System.Collections.Generic;
using System.IO;
using Knockbox.Game;
using Knockbox.Simulation;
using NUnit.Framework;

namespace Knockbox.Tests.EditMode
{
    /// <summary>
    /// 맵 v2(04-arena.md 6절). CP13(CR-002): Rounds 측정값 기준의 새 맵 6개, 구조물 선언, 경계 튕김.
    /// CP12에서 이어지는 것: 짝 파일, 라운드마다 맵 교체, 순환 경기 기록.
    /// </summary>
    public class MapV2Tests
    {
        /// <summary>구조물(짝 파일 props)이 있는 맵. 2026-11-28 맵 v2 여섯 개(단방향 발판 포함)를 지우고 PropLab만 남았다.</summary>
        public static readonly string[] NewMaps = { "PropLab" };
        const int MatchTicks = 7200;
        /// <summary>1단계 구조물이 흔들린다고 보는 최대 각도(원칙 9의 설계 검사, S-117). CP14에서 실제 진폭으로 다시 확인.</summary>
        const float SwingDegrees = 30f;

        static SimConfig Config() =>
            new SimConfig(MovementParams.Default, MatchParams.Default);

        static bool Near(float a, float b) => System.Math.Abs(a - b) < 1e-4f;

        // CP13-1 ------------------------------------------------------------------

        struct Cluster
        {
            public float MinX, MinY, MaxX, MaxY, Area;
            public bool HasProp;
            public float CenterX => (MinX + MaxX) * 0.5f;
            public float CenterY => (MinY + MaxY) * 0.5f;
        }

        /// <summary>물체 하나: 고정 지형 상자(묶음 -1) 또는 구조물(처음 놓인 모양, 묶음 번호). CP14부터 일부 구조물은 상자가 아니라 강체다.</summary>
        struct Item
        {
            public float MinX, MinY, MaxX, MaxY;
            public int Group;
            public bool Prop;
        }

        static List<Item> Items(ArenaDef arena)
        {
            var items = new List<Item>();
            for (int i = 0; i < arena.PropBoxStart; i++)
            {
                var b = arena.GetBox(i);
                items.Add(new Item { MinX = b.MinX, MinY = b.MinY, MaxX = b.MaxX, MaxY = b.MaxY, Group = -1 });
            }
            for (int i = 0; i < arena.PropCount; i++)
            {
                var p = arena.GetProp(i);
                items.Add(new Item { MinX = p.MinX, MinY = p.MinY, MaxX = p.MaxX, MaxY = p.MaxY, Group = p.Group, Prop = true });
            }
            return items;
        }

        /// <summary>
        /// 묶음: 닿거나 겹친 물체(고정 지형 상자, 구조물)와 같은 묶음 번호의 구조물(기둥, 연결 구조)을 하나로 센다. 줄은 잇지 않는다.
        /// </summary>
        static List<Cluster> Clusters(ArenaDef arena)
        {
            var items = Items(arena);
            int n = items.Count;
            var parent = new int[n];
            for (int i = 0; i < n; i++)
                parent[i] = i;
            int Find(int i)
            {
                while (parent[i] != i)
                    i = parent[i] = parent[parent[i]];
                return i;
            }
            for (int i = 0; i < n; i++)
            {
                var a = items[i];
                for (int j = i + 1; j < n; j++)
                {
                    var b = items[j];
                    bool sameGroup = a.Prop && b.Prop && a.Group == b.Group;
                    bool touch = a.MinX <= b.MaxX + 1e-3f && b.MinX <= a.MaxX + 1e-3f && a.MinY <= b.MaxY + 1e-3f && b.MinY <= a.MaxY + 1e-3f;
                    if (sameGroup || touch)
                        parent[Find(i)] = Find(j);
                }
            }
            var map = new Dictionary<int, Cluster>();
            for (int i = 0; i < n; i++)
            {
                var b = items[i];
                int root = Find(i);
                float area = (b.MaxX - b.MinX) * (b.MaxY - b.MinY);
                if (map.TryGetValue(root, out var c))
                {
                    c.MinX = System.Math.Min(c.MinX, b.MinX);
                    c.MinY = System.Math.Min(c.MinY, b.MinY);
                    c.MaxX = System.Math.Max(c.MaxX, b.MaxX);
                    c.MaxY = System.Math.Max(c.MaxY, b.MaxY);
                    c.Area += area;
                    c.HasProp |= b.Prop;
                }
                else
                {
                    c = new Cluster { MinX = b.MinX, MinY = b.MinY, MaxX = b.MaxX, MaxY = b.MaxY, Area = area, HasProp = b.Prop };
                }
                map[root] = c;
            }
            return new List<Cluster>(map.Values);
        }

        [Test]
        public void PairFile_RejectsBadValues()
        {
            Assert.Throws<System.FormatException>(() => ArenaMeta.Parse("{\"theme\": \"Z\"}", "bad"));
            Assert.Throws<System.FormatException>(() => ArenaMeta.Parse("{\"light\": [1]}", "bad"));
            Assert.Throws<System.FormatException>(() => ArenaMeta.Parse("{\"rotation\": 1}", "bad"));
            Assert.Throws<System.FormatException>(() => ArenaMeta.Parse("[]", "bad"));
            Assert.Throws<System.FormatException>(() => ArenaMeta.Parse("{\"props\": [{\"kind\": \"rock\", \"pos\": [0, 0], \"size\": [1, 1]}]}", "bad"));
            Assert.Throws<System.FormatException>(() => ArenaMeta.Parse("{\"props\": [{\"kind\": \"hanging\", \"pos\": [0, 0], \"size\": [1, 1]}]}", "bad"));
            Assert.Throws<System.FormatException>(() => ArenaMeta.Parse("{\"props\": [{\"kind\": \"pillar\", \"base\": [0, 0], \"boxes\": [[1, 1]]}]}", "bad"));
        }

        /// <summary>짝 파일: 거울 짝, 기둥은 아래에서 위로 쌓임, 연결 구조는 한 묶음이고 앞 부품에 이어짐.</summary>
        [Test]
        public void PairFile_ExpandsMirrorPillarAndLinks()
        {
            var meta = ArenaMeta.Parse("{\"props\": ["
                                       + "{\"kind\": \"pillar\", \"base\": [-5, -2], \"boxes\": [[2, 1], [1, 2]], \"mirror\": true},"
                                       + "{\"kind\": \"linked\", \"parts\": [{\"pos\": [0, 6], \"size\": [2, 1], \"anchor\": [0, 10]}, {\"pos\": [0, 3], \"size\": [1, 1], \"anchorPart\": 0}]}"
                                       + "]}", "ok");
            Assert.AreEqual(6, meta.Props.Length);
            Assert.AreEqual(PropKind.BoxPillar, meta.Props[0].Kind);
            Assert.AreEqual(-1.5f, meta.Props[0].Center.Y, 1e-5f);
            Assert.AreEqual(0f, meta.Props[1].Center.Y, 1e-5f);
            Assert.AreEqual(5f, meta.Props[2].Center.X, 1e-5f, "거울 짝");
            Assert.AreNotEqual(meta.Props[0].Group, meta.Props[2].Group);
            Assert.AreEqual(meta.Props[4].Group, meta.Props[5].Group, "연결 구조는 한 묶음");
            Assert.AreEqual(4, meta.Props[5].AnchorProp);
            Assert.AreEqual(5.5f, meta.Props[5].Anchor.Y, 1e-5f, "앞 부품 아래 가운데에 이어짐");
        }

        // CP12-2 (맵 교체, CP13에서 그대로 유지) ------------------------------------------

        static int[] Sequence(uint seed, int count, int rounds)
        {
            var r = ArenaRotation.Create(seed, count);
            var list = new int[rounds];
            for (int i = 0; i < rounds; i++)
            {
                list[i] = r.Current;
                r.Advance();
            }
            return list;
        }

        /// <summary>같은 시드면 같은 순서, 한 바퀴(6라운드) 안에 중복 없음, 바퀴가 바뀔 때도 같은 맵이 이어지지 않음.</summary>
        [Test]
        public void Rotation_SameSeedSameOrder_NoRepeatWithinSix()
        {
            var firsts = new HashSet<string>();
            for (uint seed = 0; seed < 300; seed++)
            {
                int[] a = Sequence(seed, 6, 36), b = Sequence(seed, 6, 36);
                CollectionAssert.AreEqual(a, b, $"시드 {seed}");
                for (int cycle = 0; cycle < 6; cycle++)
                {
                    var seen = new HashSet<int>();
                    for (int k = 0; k < 6; k++)
                        Assert.IsTrue(seen.Add(a[cycle * 6 + k]), $"시드 {seed} {cycle}바퀴 중복");
                }
                for (int i = 1; i < a.Length; i++)
                    Assert.AreNotEqual(a[i - 1], a[i], $"시드 {seed} {i}라운드 같은 맵 연속");
                firsts.Add($"{a[0]}{a[1]}{a[2]}{a[3]}{a[4]}{a[5]}");
            }
            Assert.Greater(firsts.Count, 100, "시드마다 순서가 달라야 함");
            CollectionAssert.AreEqual(new[] { 0, 0, 0 }, Sequence(5, 1, 3), "맵 하나면 고정");
        }

        // CP13-3 ------------------------------------------------------------------

    }
}
