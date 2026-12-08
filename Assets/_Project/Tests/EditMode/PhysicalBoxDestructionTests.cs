using Knockbox.Game.Online;
using Knockbox.Presentation;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace Knockbox.Tests.EditMode
{
    public class PhysicalBoxDestructionTests
    {
        static SimConfig Rules()
        {
            var combat = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true, slime: true, grabRevision: true);
            combat.Destruct = DestructParams.Default;
            combat.Destruct.Cells = combat.Destruct.CursorCarry = combat.Destruct.BreakableBoxes = true;
            combat.Rescue = BoundaryRescueParams.Default;
            return CardCollectionRules.Apply(new SimConfig(MovementParams.Default, MatchParams.Default, combat, RuleSet.Brawl), cardDraft: true, powerCards: true);
        }

        static PropDef Box(int index, Vec2 center, Vec2 half) => new PropDef
        {
            Id = "box" + index, Kind = PropKind.LooseBox, Group = index, Center = center, HalfSize = half,
            Mass = half.X * half.Y * 4f, StartAwake = true, AnchorProp = -1,
        };

        [Test]
        public void CatalogUsesBoxDestructionForLooseAndRopedBoxes()
        {
            var maps = UnityEditor.AssetDatabase.LoadAssetAtPath<Knockbox.Game.Maps.MapCatalog>("Assets/_Project/Data/Maps/GameMaps.asset");
            var config = Rules();
            foreach (var map in maps.Maps)
            {
                var arena = TerrainDestruction.PrepareArena(map.ToMatchArena(), config);
                for (int b = 0; b < map.PhysicalBoxCount; b++)
                {
                    var box = map.PhysicalBox(b);
                    bool ordinary = !box.connector && !box.HasGlyph && box.scoreSlot == 0;
                    Assert.AreEqual(ordinary, arena.IsBoxBody(b), map.name + "/" + box.id);
                }
            }
        }

        static GraphRope Rope(float x) => new GraphRope
        {
            Id = "rope" + x, Body = 0,
            Joint = new PropJoint { Kind = PropJointKind.Rope, OtherBody = -1, LocalAnchor = new Vec2(x, .5f),
                WorldAnchor = new Vec2(x, 2.5f), Length = 2f },
        };

        static ArenaDef Beam(SimConfig config, bool ropes)
        {
            var arena = new ArenaDef("custom", System.Array.Empty<ArenaBox>(), default, default)
                .WithProps(new[] { Box(0, default, new Vec2(4f, .5f)) });
            if (ropes) arena = arena.WithGraphRopes(new[] { Rope(-3.5f), Rope(3.5f) });
            return TerrainDestruction.PrepareArena(arena, config);
        }

        static SimState Attack(SimConfig config, ArenaDef arena, Vec2 rotation, ActionState action, int stage, int mining)
        {
            var s = SimState.CreateRound(config, arena, 17, new Vec2(0, 1.1f), new Vec2(8, 2), MatchPhase.Fighting);
            ref var body = ref PropState.Get(ref s.Props, 0);
            body.Rotation = rotation;
            s.Fighter0.Position = body.ToWorld(new Vec2(0, 1.1f));
            s.Fighter0.RestartAction(action);
            s.Fighter0.Velocity = PropBody.Rotate(rotation, new Vec2(0, -40));
            s.Fighter0.LungeStage = (byte)stage;
            for (int i = 0; i < mining; i++) s.Fighter0.Augments.Add(CardCollectionRules.ShardMining);
            return s;
        }

        static int Shards(in SimState state)
        {
            int n = 0;
            for (int i = 0; i < TerrainState.FragmentCapacity; i++)
                if (state.Terrain.GetFragment(i).Mode != FragmentMode.None)
                {
                    Assert.AreEqual(TerrainFragment.BoxTint, state.Terrain.GetFragment(i).Tint);
                    n++;
                }
            return n;
        }

        [Test]
        public void ALooseCrateDropsAShardThatCanBePickedUpAndThrown()
        {
            var config = Rules();
            var floor = new ArenaBox(TerrainKind.Solid, -25f, -3f, 25f, -2f);
            var arena = TerrainDestruction.PrepareArena(new ArenaDef("crate", new[] { floor }, default, default)
                .WithProps(new[] { Box(0, default, new Vec2(.55f, .55f)) }), config);
            var state = Attack(config, arena, new Vec2(1, 0), ActionState.Thrown, 0, 0);
            TerrainDestruction.BeforeFighters(ref state, config, arena, new SimEventBuffer());
            Assert.Greater(Shards(state), 0);
            state.Fighter0.Position = new Vec2(-16, 1);
            state.Fighter0.Velocity = Vec2.Zero;
            var world = new SimWorld(config, arena, state);
            for (int tick = 0; tick < 90; tick++) world.Step(default, default);

            state = world.State;
            int slot = 0;
            while (slot < arena.FragmentBodyCount && state.Terrain.GetFragment(slot).Mode != FragmentMode.Loose) slot++;
            Assert.Less(slot, arena.FragmentBodyCount);
            var target = PropState.At(state.Props, arena.FragmentBody(slot)).Position;
            state.Fighter1.Position = new Vec2(target.X - .9f, -2f + config.HalfBody);
            state.Fighter1.Velocity = Vec2.Zero;
            state.Fighter1.Facing = 1;
            world.State = state;
            var click = new InputFrame(0, 0, InputButtons.Grab, AimDirections.Encode(0));
            var aim = new InputFrame(0, 0, InputButtons.None, AimDirections.Encode(0));
            world.Step(default, click);
            for (int tick = 0; tick < config.Combat.Grab.StartupTicks + config.Combat.Grab.ActiveTicks + 2; tick++)
                world.Step(default, aim);
            slot = 0;
            while (slot < arena.FragmentBodyCount && world.State.Terrain.GetFragment(slot).Mode != FragmentMode.Held) slot++;
            Assert.Less(slot, arena.FragmentBodyCount, "the second fighter can grab a shard created by the crate");
            Assert.AreEqual(1, world.State.Terrain.GetFragment(slot).Holder);
            world.Step(default, click);
            for (int tick = 0; tick <= config.Combat.Destruct.ShotWindupTicks; tick++)
            {
                world.Step(default, aim);
                if (world.State.Terrain.GetFragment(slot).Mode == FragmentMode.Shot) break;
            }
            Assert.AreEqual(FragmentMode.Shot, world.State.Terrain.GetFragment(slot).Mode);
            Assert.AreEqual(TerrainFragment.BoxTint, world.State.Terrain.GetFragment(slot).Tint);
        }

        [TestCase(1f, 0f)]
        [TestCase(.8f, .6f)]
        public void CutFollowsRotatedBoxAndEachRopeRestoresWithItsOwnHalf(float x, float y)
        {
            var config = Rules();
            var arena = Beam(config, true);
            var s = Attack(config, arena, new Vec2(x, y), ActionState.Thrown, 0, 0);
            var prior = s;
            var original = PropState.At(s.Props, 0);
            TerrainDestruction.BeforeFighters(ref s, config, arena, new SimEventBuffer());
            Assert.Greater(Shards(s), 0);
            Assert.AreNotEqual(arena.GetGraphRope(0).Body, arena.GetGraphRope(1).Body);
            for (int r = 0; r < 2; r++)
            {
                var edge = arena.GetGraphRope(r);
                Assert.IsTrue(edge.Active(s.Props));
                var b = PropState.At(s.Props, edge.Body);
                var expected = original.ToWorld(new Vec2(r == 0 ? -3.5f : 3.5f, .5f));
                Assert.Less((b.ToWorld(edge.Joint.LocalAnchor) - expected).LengthSquared, .00001f);
                foreach (var piece in arena.GetProp(arena.DynamicProp(edge.Body)).Shape)
                    Assert.IsFalse(piece.OverlapsBox(b.ToLocal(original.Position), new Vec2(.1f, .1f)));
            }
            // Two worlds may project different ticks into the very same ArenaDef.
            var snapshot = FusionWorldSnapshot.Capture(s);
            var restored = snapshot.Restore();
            TerrainDestruction.Sync(prior, arena);
            Assert.IsFalse(arena.GetProp(0).HasShape);
            Assert.AreEqual(0, arena.GetGraphRope(0).Body);
            TerrainDestruction.BeforeFighters(ref prior, config, arena, new SimEventBuffer());
            Assert.AreEqual(restored.ComputeChecksum(), prior.ComputeChecksum());
            var a = new SimWorld(config, arena, restored);
            var bWorld = new SimWorld(config, arena, prior);
            for (int i = 0; i < 60; i++) { a.Step(default, default); bWorld.Step(default, default); }
            Assert.AreEqual(a.ComputeChecksum(), bWorld.ComputeChecksum());
        }

        [TestCase(1, 0, false, false)]
        [TestCase(2, 0, false, false)]
        [TestCase(3, 0, true, false)]
        [TestCase(3, 1, true, true)]
        public void LungeUsesWallStageAndMiningRules(int stage, int mining, bool cut, bool drops)
        {
            var config = Rules();
            var arena = Beam(config, false);
            var s = Attack(config, arena, new Vec2(1, 0), ActionState.Lunge, stage, mining);
            TerrainDestruction.BeforeFighters(ref s, config, arena, new SimEventBuffer());
            Assert.AreEqual(cut, PropState.At(s.Props, 0).BoxSource != 0);
            Assert.AreEqual(drops, Shards(s) > 0);
        }

        [Test]
        public void BlastRemovesOnlyTheAnchorItReaches()
        {
            var config = Rules();
            var arena = Beam(config, true);
            var s = Attack(config, arena, new Vec2(1, 0), ActionState.Airborne, 0, 0);
            var events = new SimEventBuffer();
            events.AddRule(new SimEvent(s.Tick, SimEventType.MeteorBlast, 1, new Vec2(-3.5f, 0), new Vec2(0, 1), 1.2f));
            TerrainDestruction.ResolveBlasts(ref s, config, arena, events);
            Assert.IsFalse(arena.GetGraphRope(0).Active(s.Props));
            Assert.IsTrue(arena.GetGraphRope(1).Active(s.Props));
            Assert.IsFalse(s.Props.IsDestroyed(0));
            Assert.AreEqual(0, Shards(s));
        }

        [Test]
        public void FallingBoxKnocksOverThreeBoxesWithoutBreakingThem()
        {
            var config = Rules();
            var half = new Vec2(.5f, .5f);
            var boxes = new[] { Box(0, new Vec2(-2.1f, 3.8f), half), Box(1, new Vec2(0, .5f), half),
                Box(2, new Vec2(0, 1.5f), half), Box(3, new Vec2(0, 2.5f), half) };
            var floor = new ArenaBox(TerrainKind.Solid, -12, -1, 12, 0);
            var arena = TerrainDestruction.PrepareArena(new ArenaDef("stack", new[] { floor }, default, default).WithProps(boxes), config);
            var s = SimState.CreateRound(config, arena, 17, new Vec2(-8, 1), new Vec2(8, 1), MatchPhase.Fighting);
            PropState.Get(ref s.Props, 0).Velocity = new Vec2(20, -14);
            var world = new SimWorld(config, arena, s);
            float displacement = 0;
            for (int t = 0; t < 90; t++)
            {
                world.Step(default, default);
                displacement = SimMath.Max(displacement, (PropState.At(world.State.Props, 3).Position - boxes[3].Center).LengthSquared);
                Assert.AreEqual(0, Shards(world.State));
            }
            Assert.Greater(displacement, .02f);
            for (int i = 0; i < boxes.Length; i++)
            {
                Assert.IsFalse(world.State.Props.IsDestroyed(i));
                Assert.AreEqual(0, PropState.At(world.State.Props, i).BoxSource);
            }
        }

        [Test]
        public void APhysicalBoxFallsIntoANotchWhileANeighborRestsOnSolidMaterial()
        {
            var config = Rules();
            var slab = Box(0, default, new Vec2(4, 2));
            slab.Mass = 80;
            var probe = new Vec2(.2f, .2f);
            var floor = new ArenaBox(TerrainKind.Solid, -8, -3, 8, -2);
            var arena = TerrainDestruction.PrepareArena(new ArenaDef("notch", new[] { floor }, default, default)
                .WithProps(new[] { slab, Box(1, new Vec2(0, 4), probe), Box(2, new Vec2(-3, 4), probe) }), config);
            var s = SimState.CreateRound(config, arena, 33, new Vec2(-8, 4), new Vec2(8, 4), MatchPhase.Fighting);
            var events = new SimEventBuffer();
            events.AddRule(new SimEvent(s.Tick, SimEventType.MeteorBlast, 0, new Vec2(0, 2), new Vec2(0, 1), 1.6f));
            TerrainDestruction.ResolveBlasts(ref s, config, arena, events);
            Assert.AreNotEqual(0, PropState.At(s.Props, 0).BoxSource);
            var scratch = new PropScratch();
            for (int i = 0; i < 90; i++) { events.Clear(); PropPhysics.Step(ref s.Props, arena, config, scratch, i, events); }
            var center = PropState.At(s.Props, 1).Position;
            var side = PropState.At(s.Props, 2).Position;
            Assert.Greater(side.Y, 1.8f);
            Assert.Less(center.Y, side.Y - .6f);
        }

        [TestCase(-1, true)]
        [TestCase(1, true)]
        [TestCase(1, false)]
        public void MantleNeedsRoomForTheWholeBody(int side, bool boundary)
        {
            var config = Rules();
            float edge = boundary ? 8.5f : 5.5f;
            float top = boundary ? 4.85f : 3f;
            var wall = new ArenaBox(TerrainKind.Solid, side > 0 ? edge : -edge - 1.5f, 0, side > 0 ? edge + 1.5f : -edge, top);
            var arena = TerrainDestruction.PrepareArena(new ArenaDef("corner", 20, 12, true, new[] { wall }, default, default), config);
            float half = config.HalfBody;
            var f = new FighterState { Position = new Vec2(side * (edge - half), top - .41f), Facing = (sbyte)side };
            f.RestartAction(ActionState.Airborne);
            FighterMovement.IntegrateCore(ref f, new InputFrame(side, 1, 0), 0, config, arena, 0, 1, new SimEventBuffer(), out _);
            Assert.AreEqual(!boundary, f.Action == ActionState.Mantle);
            if (boundary) Assert.LessOrEqual(SimMath.Abs(f.Position.Y) + half, arena.BoundaryHalfHeight);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ShardOnlyDrillsThePhysicalBoxWithPiercingThrow(bool piercing)
        {
            var config = Rules();
            var arena = TerrainDestruction.PrepareArena(new ArenaDef("target", System.Array.Empty<ArenaBox>(), default, default)
                .WithProps(new[] { Box(0, default, new Vec2(.45f, 3)) }), config);
            var s = SimState.CreateRound(config, arena, 13, new Vec2(-8, 3), new Vec2(8, 3), MatchPhase.Fighting);
            if (piercing) s.Fighter0.Augments.Add(CardCollectionRules.PierceThrow);
            var f = new TerrainFragment { Mode = FragmentMode.Shot, Holder = 0, VertexCount = 4 };
            f.SetVertex(0, new Vec2(-.3f, -.3f)); f.SetVertex(1, new Vec2(.3f, -.3f));
            f.SetVertex(2, new Vec2(.3f, .3f)); f.SetVertex(3, new Vec2(-.3f, .3f));
            s.Terrain.SetFragment(0, f);
            int shot = arena.FragmentBody(0);
            PropState.Get(ref s.Props, shot) = new PropBody { Position = new Vec2(-2, 0), Rotation = new Vec2(1, 0),
                Velocity = new Vec2(config.Combat.Grab.ThrowSpeed, 0), SleepTicks = config.Combat.Props.SleepTicks, HitCooldown0 = 2, HitCooldown1 = 2 };
            var world = new SimWorld(config, arena, s);
            float farthest = -2;
            for (int i = 0; i < 12; i++)
            {
                world.Step(default, default);
                if (world.State.Terrain.GetFragment(0).Mode == FragmentMode.Shot)
                    farthest = SimMath.Max(farthest, PropState.At(world.State.Props, shot).Position.X);
            }
            Assert.AreEqual(piercing, PropState.At(world.State.Props, 0).BoxSource != 0);
            Assert.AreEqual(piercing, farthest > 1f);
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void GrazingThrowAndRecoveryStayWithinBothEdges(int side)
        {
            var config = Rules();
            var wall = new ArenaBox(TerrainKind.Solid, side > 0 ? 8.5f : -10f, -1, side > 0 ? 10f : -8.5f, 4.65f);
            var arena = TerrainDestruction.PrepareArena(new ArenaDef("side seam", 20, 12, true, new[] { wall }, default, default), config);
            var s = SimState.CreateRound(config, arena, 31, new Vec2(side * 7.9f, 4.24f), new Vec2(0, -1), MatchPhase.Fighting);
            s.Fighter0.RestartAction(ActionState.Thrown);
            s.Fighter0.Velocity = new Vec2(side * 32f, 18f);
            var world = new SimWorld(config, arena, s);
            for (int t = 0; t < 50; t++)
            {
                world.Step(new InputFrame(side, 1, 0), default);
                var p = world.State.Fighter0.Position;
                Assert.LessOrEqual(SimMath.Abs(p.X) + config.HalfBody, arena.BoundaryHalfWidth + .0002f);
                Assert.LessOrEqual(SimMath.Abs(p.Y) + config.HalfBody, arena.BoundaryHalfHeight + .0002f);
                Assert.IsFalse(TerrainCollision.OverlapsSolid(p, config.HalfBody - .005f, arena));
            }
        }

        [Test]
        public void RemainingBoxSpritesUseTheSurvivingPolygonsAndResetOnRewind()
        {
            var config = Rules();
            var arena = Beam(config, true);
            var s = Attack(config, arena, new Vec2(1, 0), ActionState.Thrown, 0, 0);
            var start = s;
            var owner = new GameObject("Fracture view");
            var shapes = ScriptableObject.CreateInstance<ShapeLibrary>();
            try
            {
                var view = owner.AddComponent<PropView>();
                view.Build(arena, new ArenaTheme { name = "test", prop = PaletteAsset.Neutral }, shapes);
                view.Render(start.Props, start.Props, 1f);
                var intact = view.BodyTransform(0).GetComponent<SpriteRenderer>().sprite;
                TerrainDestruction.BeforeFighters(ref s, config, arena, new SimEventBuffer());
                view.Render(start.Props, s.Props, .5f);
                for (int r = 0; r < 2; r++)
                {
                    int body = arena.GetGraphRope(r).Body;
                    int vertices = 0;
                    foreach (var piece in arena.GetProp(arena.DynamicProp(body)).Shape) vertices += piece.Count;
                    var sr = view.BodyTransform(body).GetComponent<SpriteRenderer>();
                    Assert.AreNotSame(intact, sr.sprite);
                    Assert.AreEqual(vertices, sr.sprite.vertices.Length);
                    Assert.Less((view.BodyPosition(body) - new Vector2(PropState.At(s.Props, body).Position.X,
                        PropState.At(s.Props, body).Position.Y)).sqrMagnitude, 1e-6f);
                }
                TerrainDestruction.Sync(start, arena);
                view.Render(s.Props, start.Props, 1f);
                Assert.AreSame(intact, view.BodyTransform(0).GetComponent<SpriteRenderer>().sprite);
            }
            finally { Object.DestroyImmediate(owner); Object.DestroyImmediate(shapes); }
        }

        [Test]
        public void GrabPulseAndPickupShadesKeepTheirColor()
        {
            Assert.AreEqual(1f, FighterView.GripReadyBrightness(0), .0001f);
            Assert.AreEqual(.70f, FighterView.GripReadyBrightness(.35f), .0001f);
            Assert.AreEqual(1f, FighterView.GripReadyBrightness(.7f), .0001f);
            var dark = new Color(.15f, .18f, .24f, .8f);
            var light = new Color(.85f, .72f, .6f, .8f);
            Assert.Greater(TerrainBreakView.FragmentMaterialColor(dark).b, dark.b);
            Assert.Less(TerrainBreakView.FragmentMaterialColor(light).r, light.r);
            Assert.AreEqual(dark.a, TerrainBreakView.FragmentMaterialColor(dark).a);
        }
    }
}
