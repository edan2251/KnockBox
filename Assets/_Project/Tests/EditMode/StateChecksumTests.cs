using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Knockbox.Simulation;
using NUnit.Framework;

namespace Knockbox.Tests.EditMode
{
    /// <summary>
    /// 체크섬이 상태의 모든 필드를 덮는지 반사로 확인한다(시뮬레이션은 반사를 쓰지 않고, 테스트만 쓴다).
    /// 상태에 필드를 추가하고 Visit에 빠뜨리면 여기서 실패한다.
    /// </summary>
    public class StateChecksumTests
    {
        static readonly BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        static bool IsLeaf(Type t) => t.IsPrimitive || t.IsEnum;

        /// <summary>박싱된 값의 말단 필드를 하나 바꾸는 함수 목록.</summary>
        static IEnumerable<(string path, Func<object, object> mutate)> Leaves(Type type, string prefix)
        {
            foreach (var field in type.GetFields(InstanceFields))
            {
                string path = prefix + field.Name;
                if (IsLeaf(field.FieldType))
                {
                    var f = field;
                    yield return (path, boxed =>
                    {
                        f.SetValue(boxed, Change(f.GetValue(boxed)));
                        return boxed;
                    });
                }
                else if (field.FieldType.IsValueType)
                {
                    var f = field;
                    foreach (var (childPath, childMutate) in Leaves(field.FieldType, path + "."))
                    {
                        yield return (childPath, boxed =>
                        {
                            object child = f.GetValue(boxed);
                            f.SetValue(boxed, childMutate(child));
                            return boxed;
                        });
                    }
                }
                else
                {
                    throw new InvalidOperationException($"{path}: 상태에 참조 형식 필드가 있음({field.FieldType.Name})");
                }
            }
        }

        static object Change(object value)
        {
            switch (value)
            {
                case float f: return f + 1.5f;
                case int i: return i + 1;
                case uint u: return u + 1u;
                case sbyte s: return (sbyte)(s == sbyte.MaxValue ? 0 : s + 1);
                case byte b: return (byte)(b + 1);
                case short s16: return (short)(s16 == short.MaxValue ? 0 : s16 + 1);
                case ushort u16: return (ushort)(u16 + 1);
                case bool flag: return !flag;
                case Enum e:
                    var underlying = Convert.ToInt64(e);
                    return Enum.ToObject(e.GetType(), underlying + 1);
                default: throw new NotSupportedException(value.GetType().Name);
            }
        }

        static bool StateLeafIsActive(string path, bool graphEnabled)
        {
            if(path.StartsWith("Props.Graph.",StringComparison.Ordinal))return graphEnabled;
            // 결과 공간의 착지 전 표시(2026-11-16)는 참일 때만 해시한다. 기준 상태는 거짓이며 참으로 바꾸면 해시가 바뀌는지는 위 검사가 본다.
            if (path == "Fighter0.Arriving" || path == "Fighter1.Arriving") return false;
            // 미룬 던지기 피해(2026-11-26)도 0이 아닐 때만 해시한다.
            if (path == "Fighter0.PendingThrowDamage" || path == "Fighter1.PendingThrowDamage") return false;
            if (path == "Fighter0.LungeStage" || path == "Fighter1.LungeStage") return false;
            // 헛잡기 후 손을 거두는 남은 틱(2026-12-06)도 0이 아닐 때만 해시한다.
            if (path == "Fighter0.GrabLockTicks" || path == "Fighter1.GrabLockTicks") return false;
            // 유성화 + 관통 투척의 뚫은 벽 수(2026-12-08)도 0이 아닐 때만 해시한다.
            if (path == "Fighter0.PierceWalls" || path == "Fighter1.PierceWalls") return false;
            // 다중 들기의 묶음 투척 표시(2026-12-08 카드 4단계)도 0이 아닐 때만 해시한다.
            if (path == "Fighter0.BundleThrown" || path == "Fighter1.BundleThrown") return false;
            // 투척 점멸의 대기 묶음·도착 행동 불가(2026-12-09 카드 5단계)도 0이 아닐 때만 해시한다.
            if (path == "Fighter0.Blink" || path == "Fighter1.Blink" || path == "Fighter0.BlinkShots" || path == "Fighter1.BlinkShots") return false;
            // 박힘 피해 방향(2026-12-03)도 0이 아닐 때만 해시한다.
            if (IsSlamDirection(path)) return false;
            // 모놀리스 개편(2026-12-05)의 다섯째 카드 칸·경기 시작 선택도 0이 아닐 때만 해시한다.
            if (IsDraftLeaf(path)) return false;
            // 리워크 3단계 지형 상태는 파괴 칸 맵에서만 해시한다. 켜진 경우는 TerrainState_EveryLeafIsHashedWhenEnabled가 본다.
            if (path.StartsWith("Terrain.", StringComparison.Ordinal)) return false;
            return true;
        }

        static bool IsDraftLeaf(string path) =>
            path == "Fighter0.Augments.Slot4" || path == "Fighter1.Augments.Slot4" || path == "Match.OpeningLeft" || path == "Match.OpeningNext";

        static bool IsSlamDirection(string path) =>
            path.StartsWith("Fighter0.SlamDirection.", StringComparison.Ordinal) || path.StartsWith("Fighter1.SlamDirection.", StringComparison.Ordinal);

        static SimState StateForChecksum(bool graphEnabled = false, bool forfeit = false, bool fractured = false)
        {
            var state = TestWorlds.Create().State;
            state.Props.Graph.Enabled=graphEnabled;
            // Exercise all three optional destruction fields in every fixed body slot, including the highest mask bit.
            if (fractured)
                for (int i = 0; i < PropState.Capacity; i++)
                {
                    ref var body = ref PropState.Get(ref state.Props, i);
                    body.BoxSource = (byte)(i + 1);
                    body.BoxCells = (1UL << 63) | 1;
                }
            // 항복 확장은 활성 상태에서 모든 말단 필드를 검사한다. 기본 상태·구 리플레이 해시 검사는 확장을 끈 채 유지한다.
            if (forfeit) state.Match.EndKind = MatchEndKind.SurrenderP1;
            return state;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Checksum_ChangesWhenAnyStateFieldChanges(bool graphEnabled)
        {
            var baseState = StateForChecksum(graphEnabled, forfeit: true, fractured: true);
            uint baseChecksum = baseState.ComputeChecksum();
            var missing = new StringBuilder();
            int count = 0;

            foreach (var (path, mutate) in Leaves(typeof(SimState), ""))
            {
                // 참(0 아님)일 때만 해시하는 필드도 거짓→참 변경은 해시를 바꿔야 한다.
                bool arriving = path == "Fighter0.Arriving" || path == "Fighter1.Arriving"
                    || path == "Fighter0.PendingThrowDamage" || path == "Fighter1.PendingThrowDamage"
                    || path == "Fighter0.LungeStage" || path == "Fighter1.LungeStage" || IsSlamDirection(path) || IsDraftLeaf(path)
                    || path == "Fighter0.GrabLockTicks" || path == "Fighter1.GrabLockTicks"
                    || path == "Fighter0.PierceWalls" || path == "Fighter1.PierceWalls"
                    || path == "Fighter0.BundleThrown" || path == "Fighter1.BundleThrown"
                    || path == "Fighter0.Blink" || path == "Fighter1.Blink" || path == "Fighter0.BlinkShots" || path == "Fighter1.BlinkShots";
                if (!arriving && !StateLeafIsActive(path, graphEnabled))
                    continue;
                count++;
                object boxed = baseState;
                var changed = (SimState)mutate(boxed);
                if (changed.ComputeChecksum() == baseChecksum)
                    missing.AppendLine(path);
            }

            Assert.Greater(count, 10);
            Assert.AreEqual(string.Empty, missing.ToString(), "체크섬에 빠진 필드");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Visit_ListsEveryLeafFieldOnce(bool graphEnabled)
        {
            int leafCount = 0;
            foreach (var (path, _) in Leaves(typeof(SimState), ""))
                if (StateLeafIsActive(path, graphEnabled))
                    leafCount++;
            var recorded = StateDiff.Record(StateForChecksum(graphEnabled, forfeit: true, fractured: true));
            // 필드가 없어진 폼 시대 자리도 기록 호환을 위해 고정값으로 해시에 남는다. 목록에 적은 것만 허용한다.
            foreach (string slot in LegacyHashSlots)
                CollectionAssert.Contains(recorded.Names, slot, "기록 호환용 고정값 자리가 해시에서 빠짐");
            Assert.AreEqual(leafCount + LegacyHashSlots.Length, recorded.Names.Count, string.Join(", ", recorded.Names));
            Assert.AreEqual(recorded.Names.Count, new HashSet<string>(recorded.Names).Count, "이름이 겹치는 필드가 있음");
        }

        [Test]
        public void TerrainState_EveryLeafIsHashedWhenEnabled()
        {
            var off = StateForChecksum();
            uint offChecksum = off.ComputeChecksum();
            var on = off;
            on.Terrain.Enabled = true;
            uint onChecksum = on.ComputeChecksum();
            Assert.AreNotEqual(offChecksum, onChecksum, "켜진 지형 상태는 해시에 들어간다");
            var missing = new StringBuilder();
            var leaked = new StringBuilder();
            int count = 0;
            foreach (var (path, mutate) in Leaves(typeof(SimState), ""))
            {
                if (!path.StartsWith("Terrain.", StringComparison.Ordinal) || path == "Terrain.Enabled")
                    continue;
                count++;
                if (((SimState)mutate(on)).ComputeChecksum() == onChecksum)
                    missing.AppendLine(path);
                if (((SimState)mutate(off)).ComputeChecksum() != offChecksum)
                    leaked.AppendLine(path);
            }
            Assert.Greater(count, 40);
            Assert.AreEqual(string.Empty, missing.ToString(), "켜진 지형 상태에서 체크섬에 빠진 필드");
            Assert.AreEqual(string.Empty, leaked.ToString(), "꺼진 지형 상태가 예전 체크섬을 바꿈");
            var on2 = StateDiff.Record(on);
            Assert.AreEqual(on2.Names.Count, new HashSet<string>(on2.Names).Count, "이름이 겹치는 필드가 있음");
        }

        /// <summary>2026-11-11 폼 전투 제거로 필드는 지웠지만 기존 기록의 체크섬을 지키려고 고정값을 해시에 남긴 자리(2단계에서 제거).</summary>
        static readonly string[] LegacyHashSlots =
        {
            "Fighter0.ParryTicks", "Fighter0.Form", "Fighter0.OwnedForms", "Fighter0.EnergyRegenDelay", "Fighter0.ActionPaid", "Fighter0.ShotPending", "Fighter0.ShotDirection.X", "Fighter0.ShotDirection.Y",
            "Fighter1.ParryTicks", "Fighter1.Form", "Fighter1.OwnedForms", "Fighter1.EnergyRegenDelay", "Fighter1.ActionPaid", "Fighter1.ShotPending", "Fighter1.ShotDirection.X", "Fighter1.ShotDirection.Y",
            "Match.FormChoice0", "Match.FormChoice1",
            // 2026-11-28 가시·단방향 발판·튕김판 삭제(같은 이유로 고정값만 남김).
            "Fighter0.DropThroughTicks", "Fighter0.DropThroughBox", "Fighter0.SpikeImmunityTicks",
            "Fighter1.DropThroughTicks", "Fighter1.DropThroughBox", "Fighter1.SpikeImmunityTicks",
        };

        [TestCase(false)]
        [TestCase(true)]
        public void ConfigChecksum_ChangesWhenAnyParamChanges(bool smoothBoxes)
        {
            uint baseChecksum = SimConfig.CreateDefault().ComputeChecksum();
            var missing = new StringBuilder();
            foreach (var (path, mutate) in Leaves(typeof(MovementParams), "Movement."))
            {
                var m = (MovementParams)mutate(MovementParams.Default);
                if (new SimConfig(m, MatchParams.Default).ComputeChecksum() == baseChecksum)
                    missing.AppendLine(path);
            }
            foreach (var (path, mutate) in Leaves(typeof(MatchParams), "Match."))
            {
                // 결과 공간 수치(2026-11-16)는 결과 공간을 켤 때만 해시한다. 끈 설정은 기존 해시를 유지하고, 켠 설정은 모든 수치를 담아야 한다.
                if (path.StartsWith("Match.Results", StringComparison.Ordinal) && path != "Match.ResultsSpace")
                {
                    var inactive = (MatchParams)mutate(MatchParams.Default);
                    Assert.AreEqual(baseChecksum, new SimConfig(MovementParams.Default, inactive).ComputeChecksum(),
                        "결과 공간을 끈 설정은 기존 해시를 유지해야 함: " + path);
                    var active = MatchParams.Default;
                    active.ResultsSpace = true;
                    uint activeBase = new SimConfig(MovementParams.Default, active).ComputeChecksum();
                    if (new SimConfig(MovementParams.Default, (MatchParams)mutate(active)).ComputeChecksum() == activeBase)
                        missing.AppendLine(path);
                    continue;
                }
                // 카드 뽑기 등급 가중치(2026-12-05)는 카드 뽑기를 켤 때만 해시한다. 끈 설정은 기존 해시를 유지하고, 켠 설정은 모두 담아야 한다.
                if (path == "Match.CommonWeight" || path == "Match.RareWeight" || path == "Match.LegendaryWeight")
                {
                    var inactive = (MatchParams)mutate(MatchParams.Default);
                    Assert.AreEqual(baseChecksum, new SimConfig(MovementParams.Default, inactive).ComputeChecksum(),
                        "카드 뽑기를 끈 설정은 기존 해시를 유지해야 함: " + path);
                    var active = MatchParams.Default;
                    active.DrawCards = true;
                    uint activeBase = new SimConfig(MovementParams.Default, active).ComputeChecksum();
                    if (new SimConfig(MovementParams.Default, (MatchParams)mutate(active)).ComputeChecksum() == activeBase)
                        missing.AppendLine(path);
                    continue;
                }
                var m = (MatchParams)mutate(MatchParams.Default);
                if (new SimConfig(MovementParams.Default, m).ComputeChecksum() == baseChecksum)
                    missing.AppendLine(path);
            }
            // 레거시 생성자는 일부 값(Swing.ForwardOnly)을 고정하므로 규칙 생성자로 확인한다(CP20).
            var rules = RuleSet.Brawl;
            var combat = CombatParams.Default;
            combat.Props.SmoothBoxRelease = smoothBoxes;
            combat.Props.ReleasedBoxFrictionScale = .15f;
            uint combatBase = new SimConfig(MovementParams.Default, MatchParams.Default, combat, rules).ComputeChecksum();
            foreach (var (path, mutate) in Leaves(typeof(CombatParams), "Combat."))
            {
                var c = (CombatParams)mutate(combat);
                if ((path.StartsWith("Combat.Grip.", StringComparison.Ordinal) && path != "Combat.Grip.Enabled")
                    || (path.StartsWith("Combat.Destruct.", StringComparison.Ordinal) && path != "Combat.Destruct.Enabled")
                    || (path.StartsWith("Combat.Rescue.", StringComparison.Ordinal) && path != "Combat.Rescue.Enabled"))
                {
                    // 리워크 조작·경기장 파괴(2026-11-23)가 꺼진 설정은 그 수치가 해시에 들어가지 않아 예전 설정 체크섬이 그대로다.
                    // 켜진 경우의 모든 수치는 GripParams_/DestructParams_/RescueParams_EveryLeafIsHashedWhenEnabled가 확인한다.
                    // 경계 구조 튕김(2026-11-26)도 꺼져 있으면 예전 설정 체크섬 그대로다.
                    Assert.AreEqual(combatBase, new SimConfig(MovementParams.Default, MatchParams.Default, c, rules).ComputeChecksum(),
                        "Inactive grip values must preserve the legacy config hash: " + path);
                    continue;
                }
                if (path.StartsWith("Combat.FixedDamage.", StringComparison.Ordinal))
                {
                    // 고정 피해(2026-12-03)는 박힘 규칙이 켜졌을 때만 해시한다. 켜진 경우는 FixedDamage_EveryLeafIsHashedWhenSlamRuleIsOn이 확인한다.
                    Assert.AreEqual(combatBase, new SimConfig(MovementParams.Default, MatchParams.Default, c, rules).ComputeChecksum(),
                        "박힘 규칙이 꺼진 설정은 고정 피해 수치와 상관없이 예전 체크섬 그대로여야 함: " + path);
                    continue;
                }
                if (path.StartsWith("Combat.PowerCards.", StringComparison.Ordinal))
                {
                    // 파워업 카드 수치(2026-12-08)는 파워업 카드 설정(Match.PowerCards)이 켜졌을 때만 해시한다. 켜진 경우는 PowerCards_EveryLeafIsHashedWhenEnabled가 확인한다.
                    Assert.AreEqual(combatBase, new SimConfig(MovementParams.Default, MatchParams.Default, c, rules).ComputeChecksum(),
                        "파워업 카드를 끈 설정은 카드 수치와 상관없이 예전 체크섬 그대로여야 함: " + path);
                    continue;
                }
                if(!smoothBoxes && path=="Combat.Props.ReleasedBoxFrictionScale")
                {
                    // The old replay path has no release ratio. Assert that contract;
                    // the three enabled cases above still require this field in the hash.
                    Assert.AreEqual(combatBase,new SimConfig(MovementParams.Default,MatchParams.Default,c,rules).ComputeChecksum(),
                        "Inactive release ratio must preserve the legacy config hash");
                    continue;
                }
                if (new SimConfig(MovementParams.Default, MatchParams.Default, c, rules).ComputeChecksum() == combatBase)
                    missing.AppendLine(path);
            }
            Assert.AreEqual(string.Empty, missing.ToString(), "설정 체크섬에 빠진 필드");
        }

        [Test]
        public void GripParams_EveryLeafIsHashedWhenEnabled()
        {
            var combat = CombatParams.Default;
            combat.Grip = GripParams.Default;
            var rules = RuleSet.Brawl;
            uint baseChecksum = new SimConfig(MovementParams.Default, MatchParams.Default, combat, rules).ComputeChecksum();
            var missing = new System.Text.StringBuilder();
            foreach (var (path, mutate) in Leaves(typeof(CombatParams), "Combat."))
            {
                if (!path.StartsWith("Combat.Grip.", StringComparison.Ordinal) || path == "Combat.Grip.Enabled")
                    continue;
                // 0.3.0 QA 반영(2026-12-09): 딸린 수치는 자기 스위치가 켜졌을 때만 해시한다(꺼진 설정의 예전 체크섬 보존). 스위치를 켠 기준에서 확인한다.
                var start = combat;
                if (path == "Combat.Grip.CatchFromTick") start.Grip.TimedCatch = true;
                if (path == "Combat.Grip.ThrownAirJumpKeep") start.Grip.ThrowFlightArmed = true;
                uint expected = new SimConfig(MovementParams.Default, MatchParams.Default, start, rules).ComputeChecksum();
                var c = (CombatParams)mutate(start);
                if (new SimConfig(MovementParams.Default, MatchParams.Default, c, rules).ComputeChecksum() == expected)
                    missing.AppendLine(path);
            }
            Assert.AreEqual(string.Empty, missing.ToString(), "켜진 Grip 수치가 설정 체크섬에 빠짐");
            var off = combat;
            off.Grip.Enabled = false;
            Assert.AreNotEqual(baseChecksum, new SimConfig(MovementParams.Default, MatchParams.Default, off, rules).ComputeChecksum());
        }

        [Test]
        public void DestructParams_EveryLeafIsHashedWhenEnabled()
        {
            var combat = CombatParams.Default;
            combat.Destruct = DestructParams.Default;
            var rules = RuleSet.Brawl;
            uint baseChecksum = new SimConfig(MovementParams.Default, MatchParams.Default, combat, rules).ComputeChecksum();
            var missing = new System.Text.StringBuilder();
            foreach (var (path, mutate) in Leaves(typeof(CombatParams), "Combat."))
            {
                if (!path.StartsWith("Combat.Destruct.", StringComparison.Ordinal) || path == "Combat.Destruct.Enabled")
                    continue;
                // 작은 상자 조각 수치(2026-12-09)는 SmallChunkShards가 켜졌을 때만 해시한다. 켠 기준에서 확인한다.
                var start = combat;
                if (path.StartsWith("Combat.Destruct.SmallChunkMax", StringComparison.Ordinal) || path == "Combat.Destruct.SmallChunkHullSlack")
                    start.Destruct.SmallChunkShards = true;
                uint expected = new SimConfig(MovementParams.Default, MatchParams.Default, start, rules).ComputeChecksum();
                var c = (CombatParams)mutate(start);
                if (new SimConfig(MovementParams.Default, MatchParams.Default, c, rules).ComputeChecksum() == expected)
                    missing.AppendLine(path);
            }
            Assert.AreEqual(string.Empty, missing.ToString(), "켜진 Destruct 수치가 설정 체크섬에 빠짐");
        }

        [Test]
        public void RescueParams_EveryLeafIsHashedWhenEnabled()
        {
            var combat = CombatParams.Default;
            combat.Rescue = BoundaryRescueParams.Default;
            var rules = RuleSet.Brawl;
            uint baseChecksum = new SimConfig(MovementParams.Default, MatchParams.Default, combat, rules).ComputeChecksum();
            var missing = new System.Text.StringBuilder();
            foreach (var (path, mutate) in Leaves(typeof(CombatParams), "Combat."))
            {
                if (!path.StartsWith("Combat.Rescue.", StringComparison.Ordinal) || path == "Combat.Rescue.Enabled")
                    continue;
                var c = (CombatParams)mutate(combat);
                if (new SimConfig(MovementParams.Default, MatchParams.Default, c, rules).ComputeChecksum() == baseChecksum)
                    missing.AppendLine(path);
            }
            Assert.AreEqual(string.Empty, missing.ToString(), "켜진 Rescue 수치가 설정 체크섬에 빠짐");
        }

        [Test]
        public void FixedDamage_EveryLeafIsHashedWhenSlamRuleIsOn()
        {
            var combat = CombatParams.Default;
            var rules = RuleSet.Brawl;
            rules.ThrowSlamOnly = true;
            uint baseChecksum = new SimConfig(MovementParams.Default, MatchParams.Default, combat, rules).ComputeChecksum();
            var missing = new System.Text.StringBuilder();
            int count = 0;
            foreach (var (path, mutate) in Leaves(typeof(CombatParams), "Combat."))
            {
                if (!path.StartsWith("Combat.FixedDamage.", StringComparison.Ordinal))
                    continue;
                count++;
                var c = (CombatParams)mutate(combat);
                if (new SimConfig(MovementParams.Default, MatchParams.Default, c, rules).ComputeChecksum() == baseChecksum)
                    missing.AppendLine(path);
            }
            Assert.AreEqual(5, count, "고정 피해 수치 5개(박힘·박치기 1~3단·파편)");
            Assert.AreEqual(string.Empty, missing.ToString(), "박힘 규칙 경기의 고정 피해 수치가 설정 체크섬에 빠짐");
        }

        [Test]
        public void PowerCards_EveryLeafIsHashedWhenEnabled()
        {
            var combat = CombatParams.Default;
            combat.PowerCards = PowerCardParams.Default;
            var match = MatchParams.Default;
            match.PowerCards = true;
            var rules = RuleSet.Brawl;
            uint baseChecksum = new SimConfig(MovementParams.Default, match, combat, rules).ComputeChecksum();
            var missing = new System.Text.StringBuilder();
            int count = 0;
            foreach (var (path, mutate) in Leaves(typeof(CombatParams), "Combat."))
            {
                if (!path.StartsWith("Combat.PowerCards.", StringComparison.Ordinal))
                    continue;
                count++;
                var c = (CombatParams)mutate(combat);
                if (new SimConfig(MovementParams.Default, match, c, rules).ComputeChecksum() == baseChecksum)
                    missing.AppendLine(path);
            }
            Assert.Greater(count, 0, "파워업 카드 수치");
            Assert.AreEqual(string.Empty, missing.ToString(), "파워업 카드 경기의 카드 수치가 설정 체크섬에 빠짐");
        }

        [Test]
        public void DefaultState_PreservesTheLegacyChecksumSchema()
        {
            var state = StateForChecksum();
            var h = Hasher.Create();
            // CP4까지의 순서와 값만 해시한다. 2026-12-03에 지운 무기 상태도 꺼진 경기에서는 원래 해시에 없었다.
            h.Value(nameof(SimState.Tick), state.Tick);
            h.Value(nameof(SimState.Rng), state.Rng.State);
            state.Fighter0.Visit(ref h);
            state.Fighter1.Visit(ref h);
            state.Match.Visit(ref h);
            state.Props.Visit(ref h);
            state.Projectiles.Visit(ref h);
            Assert.AreEqual(h.Hash, state.ComputeChecksum());
        }

        [TestCase("", 0x811C9DC5u)]
        [TestCase("a", 0xE40C292Cu)]
        [TestCase("foobar", 0xBF9CF968u)]
        public void Hasher_MatchesFnv1aReferenceVectors(string text, uint expected)
        {
            var h = Hasher.Create();
            foreach (byte b in Encoding.ASCII.GetBytes(text))
                h.AddByte(b);
            Assert.AreEqual(expected, h.Hash);
        }

        [Test]
        public void Hasher_UsesFloatBitPattern()
        {
            var a = Hasher.Create();
            a.AddFloat(0f);
            var b = Hasher.Create();
            b.AddFloat(-0f);
            Assert.AreNotEqual(a.Hash, b.Hash, "+0과 -0은 비트가 다르므로 체크섬도 달라야 함");
        }
    }
}
