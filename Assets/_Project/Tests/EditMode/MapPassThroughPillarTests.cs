using System;
using System.Linq;
using Knockbox.Game;
using Knockbox.Game.Maps;
using Knockbox.Game.Online;
using Knockbox.Presentation;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Knockbox.Tests.EditMode
{
    public class MapPassThroughPillarTests
    {
        static SimConfig Config()=>MapPhysicalBoxReactionTests.CurrentConfig();
        static ArenaDef Single(bool pass)=>MapPhysicalBoxAuthoringTests.Floor().WithProps(new[]{
            new PropDef{Id="pass_pillar",Kind=PropKind.LooseBox,Center=new Vec2(0,-6),HalfSize=new Vec2(.75f,2),
                Mass=4,StartAwake=true,AnchorProp=-1,PlayerPassThrough=pass}});
        static SimWorld World(ArenaDef arena)
        {var c=Config();return new SimWorld(c,arena,SimState.CreateRound(c,arena,77,arena.SpawnFoot0,arena.SpawnFoot1,MatchPhase.Fighting));}
        static InputRecording Record(SimWorld w)=>InputRecording.Begin(w.Config,new[]{w.Arena},w.State.Match.Rotation,77,
            w.State.Fighter0.Position,w.State.Fighter1.Position,w.State.Match.Phase,w.Config.Rules.Format());

        [Test]
        public void CP5_PillarFaceCoversOverlappingShadowsWithoutClippingTheirExteriors()
        {
            // The stable fixture has the same light, stacked boxes and 1.5 x 4 pillar as the edited CP5 copy.
            var map = AssetDatabase.LoadAssetAtPath<MapDefinition>("Assets/_Project/Data/Maps/Validation/CP5_Integrated_Trial.asset");
            var arena = map.ToArena();
            var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            var palette = AssetDatabase.LoadAssetAtPath<PaletteAsset>("Assets/_Project/Art/Palette.asset");
            var owner = new GameObject("Pillar_Shadow_Test");
            try
            {
                var view = owner.AddComponent<PropView>();
                view.Build(arena, map.Metadata().ResolveTheme(palette), shapes);
                var shadows = owner.AddComponent<PropShadowView>();
                shadows.Setup(palette, shapes.unlitMaterial);
                shadows.SetMaterials(shapes.unlitMaterial, shapes.unlitMaterial);
                shadows.SetArena(arena, map.Metadata().Light);
                shadows.Render(view, new PropState { Count = arena.DynamicPropCount });
                var vertices = owner.GetComponent<MeshFilter>().sharedMesh.vertices;
                var face = owner.transform.Find("Pillar_Background").GetComponent<MeshFilter>().sharedMesh.vertices;
                Assert.IsFalse(InShadow(vertices, shadows.VisibleQuads, new Vector2(6.65f, -4.38f)),
                    "The translucent upper right of the pillar is clear of all other boxes.");
                Assert.IsTrue(InShadow(vertices, shadows.VisibleQuads, new Vector2(7f, -4.5f)),
                    "The pillar still casts past its right edge.");
                var overlap = new Vector2(5.55f, -4.62f);
                Assert.IsTrue(InShadow(vertices, shadows.VisibleQuads, overlap), "이웃 상자의 투영 범위");
                Assert.IsTrue(InShadow(face, 1, overlap), "겹치는 투영은 기둥 안에서 가려집니다.");
                Assert.IsFalse(InShadow(face, 1, new Vector2(7f, -4.5f)), "기둥 밖의 그림자는 보입니다.");
            }
            finally { UnityEngine.Object.DestroyImmediate(owner); }
        }

        [TestCase(0, 0, 8)]
        [TestCase(31, -5, 7)]
        [TestCase(-64, 8, 0)]
        [TestCase(20, 0, 0)]
        public void ExteriorBoxProjectionFollowsTheRotatedRectangle(int degrees, int lx, int ly)
        {
            var owner = new GameObject("Rotated_Pillar_Shadow_Test");
            var projection = new ProjectedShadowMesh(owner, ProjectedShadowMesh.MaxExteriorBoxQuads, null, 1);
            try
            {
                var half = new Vector2(.75f, 2f);
                var center = new Vector2(6, -6);
                var turn = Quaternion.Euler(0, 0, degrees);
                var localLight = new Vector2(lx, ly);
                Vector2 WorldPoint(Vector2 local) => center + (Vector2)(turn * local);
                projection.Box(center, half, degrees * Mathf.Deg2Rad, WorldPoint(localLight), 100, excludeInterior: true);
                projection.Commit();
                var vertices = owner.GetComponent<MeshFilter>().sharedMesh.vertices;
                int shadowCount = projection.Count;
                projection.Begin();
                projection.BoxFace(center, half, degrees * Mathf.Deg2Rad);
                projection.Commit();
                var face = owner.GetComponent<MeshFilter>().sharedMesh.vertices;
                var body = new Bounds(Vector3.zero, new Vector3(2 * half.x, 2 * half.y, 1));
                for (int x = -7; x <= 7; x++)
                for (int y = -9; y <= 9; y++)
                {
                    var p = new Vector2(x * .57f + .03f, y * .51f + .07f);
                    var ray = new Ray(localLight, (p - localLight).normalized);
                    bool expected = !body.Contains(localLight) && !body.Contains(p)
                        && body.IntersectRay(ray, out float distance) && distance < Vector2.Distance(p, localLight);
                    Assert.AreEqual(expected, InShadow(vertices, shadowCount, WorldPoint(p)), "Local point " + p);
                    Assert.AreEqual(body.Contains(p), InShadow(face, 1, WorldPoint(p)), "Rotated pillar face " + p);
                }
            }
            finally { projection.Dispose(); UnityEngine.Object.DestroyImmediate(owner); }
        }

        static bool InShadow(Vector3[] vertices, int quads, Vector2 point)
        {
            static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
            static bool Triangle(Vector2 a, Vector2 b, Vector2 c, Vector2 p)
            {
                float ab = Cross(b - a, p - a), bc = Cross(c - b, p - b), ca = Cross(a - c, p - c);
                return (ab >= 0 && bc >= 0 && ca >= 0) || (ab <= 0 && bc <= 0 && ca <= 0);
            }
            for (int i = 0; i < quads * 4; i += 4)
                if (Triangle(vertices[i], vertices[i + 1], vertices[i + 2], point)
                    || Triangle(vertices[i], vertices[i + 2], vertices[i + 3], point)) return true;
            return false;
        }

        [TestCase(0,false)] [TestCase(1,false)] [TestCase(0,true)] [TestCase(1,true)]
        public void PlayersWalkAndFallThroughPillarExactlyAsEmptySpace(int slot,bool falling)
        {
            var w=World(Single(true));var empty=World(MapPhysicalBoxAuthoringTests.Floor());
            ref var f=ref (slot==0?ref w.State.Fighter0:ref w.State.Fighter1);
            f.Position=falling?new Vec2(0,-2):new Vec2(-3,-8+w.Config.HalfBody);
            f.Grounded=!falling;
            if(slot==0)empty.State.Fighter0=f;else empty.State.Fighter1=f;
            for(int t=0;t<100;t++)
            {
                var input=new InputFrame(falling?0:1,0,InputButtons.None,1);
                w.Step(slot==0?input:default,slot==1?input:default);
                empty.Step(slot==0?input:default,slot==1?input:default);
                Assert.AreEqual(slot==0?empty.State.Fighter0:empty.State.Fighter1,slot==0?w.State.Fighter0:w.State.Fighter1,"tick "+t);
            }
            var end=slot==0?w.State.Fighter0:w.State.Fighter1;
            if(falling)Assert.Less(end.Position.Y,-7);else Assert.Greater(end.Position.X,1);
            Assert.Zero(end.OnProp);
        }

        [TestCase(0,false)] [TestCase(1,false)] [TestCase(0,true)] [TestCase(1,true)]
        public void LungeOrFallingPillarCannotPushDamageOrCarryPlayer(int slot,bool movingPillar)
        {
            var w=World(Single(true));ref var f=ref (slot==0?ref w.State.Fighter0:ref w.State.Fighter1);
            f.Position=new Vec2(-.8f,-5.5f);f.Velocity=new Vec2(movingPillar?0:38,0);
            f.SetAction(movingPillar?ActionState.Idle:ActionState.Lunge);
            f.OnProp=1; // A stale support must be cleared before carry/probe.
            var expected=f;expected.OnProp=0;
            ref var b=ref PropState.Get(ref w.State.Props,0);b.Velocity=new Vec2(movingPillar?-30:0,0);b.AngularVelocity=2;
            var before=w.State.Props;var p0=w.State.Fighter0;var p1=w.State.Fighter1;
            PropInteraction.Resolve(ref w.State,w.Arena,w.Config,p0,p1,false,false,w.Events,w.PropScratch);
            Assert.AreEqual(expected,slot==0?w.State.Fighter0:w.State.Fighter1);
            Assert.AreEqual(before,w.State.Props);Assert.Zero(w.Events.Count);
        }

        [Test]
        public void OrdinaryBoxStillCollidesWithPlayer()
        {
            var w=World(Single(false));w.State.Fighter0.Position=new Vec2(-.8f,-5.5f);w.State.Fighter0.Velocity=new Vec2(18,0);
            w.State.Fighter0.SetAction(ActionState.Lunge);var before=w.State.Fighter0;var p1=w.State.Fighter1;
            PropInteraction.Resolve(ref w.State,w.Arena,w.Config,before,p1,false,false,w.Events,w.PropScratch);
            Assert.AreNotEqual(before,w.State.Fighter0);Assert.Greater(w.Events.Count,0);
            Assert.Greater(PropState.At(w.State.Props,0).Velocity.X,0);
        }

        [TestCase(0f)] [TestCase(18f)] [TestCase(38f)]
        public void WidePassThroughStack_RestWeakStrongAndActualNeighborContact(float speed)
        {
            var result=MapTallPillarTests.Observe(true,speed,-2.25f,true);
            TestContext.WriteLine("pass-through speed="+speed+"; "+result.Description);
            Assert.Less(result.settleDrift,.002f);Assert.Less(result.settleTilt,.002f);Assert.Less(result.settleSag,.06f);
            Assert.Less(result.maxPenetration,.06f);Assert.Less(result.neighborMotionBeforeContact,.002f);
            if(speed==0){Assert.Less(result.dx.Max(),.002f);Assert.Less(result.tilt.Max(),.002f);}
            if(speed==18){Assert.Greater(result.early[0],.02f);Assert.Greater(result.early[1],.01f);Assert.Zero(result.loose);}
            if(speed==38)
            {
                Assert.Greater(result.topDrop,4);Assert.Greater(result.tilt[3],.9f);
                Assert.GreaterOrEqual(result.firstLongNeighborTick,0);Assert.Greater(result.maxLongNeighborImpulse,.1f);
                Assert.Greater(result.tilt[4],.9f);
            }
        }

        [Test]
        public void PassThroughFlagDoesNotChangeBoxToBoxOrTerrainPhysics()
        {
            var left=Single(true).GetProp(0);left.Center.X=-3;left.Id="left";
            var right=Single(true).GetProp(0);right.Id="right";
            var pass=MapPhysicalBoxAuthoringTests.Floor().WithProps(new[]{left,right});
            var solids=Enumerable.Range(0,pass.PropCount).Select(i=>{var p=pass.GetProp(i);p.PlayerPassThrough=false;return p;}).ToArray();
            var a=World(pass);var b=World(pass.WithProps(solids));
            bool neighborContact=false;float maxNeighborMotion=0;
            for(int t=0;t<420;t++)
            {
                if(t==120)
                {
                    PropState.Get(ref a.State.Props,0).Velocity=new Vec2(12,0);
                    PropState.Get(ref a.State.Props,0).SleepTicks=0;
                    b.State.Props=a.State.Props;
                }
                a.Step(default,default);b.Step(default,default);
                Assert.AreEqual(a.State.Props,b.State.Props,"body physics tick "+t);
                for(int i=0;i<a.PropScratch.ContactCount;i++)
                {
                    var c=a.PropScratch.Contacts[i];
                    if((c.Body==1&&c.Other==0||c.Body==0&&c.Other==1)&&c.NormalImpulse>1e-5f)neighborContact=true;
                }
                maxNeighborMotion=Math.Max(maxNeighborMotion,Math.Abs(PropState.At(a.State.Props,1).Position.X));
                for(int i=0;i<a.State.Props.Count;i++)Assert.Greater(PropState.At(a.State.Props,i).Position.Y,-8.1f,"floor must support bodies");
            }
            Assert.IsTrue(neighborContact);Assert.Greater(maxNeighborMotion,.1f);
        }

        [TestCase(false)] [TestCase(true)]
        public void NewPillarMap_RealInputReplayAndRollbackMatchEveryTick(bool adjacent)
            =>TestContext.WriteLine(MapTallPillarTests.InputTrial(adjacent,true,true,-2.25f));

        [Test]
        public void NewFlagChangesOnlyExtendedMapHash_RejectsWrongReplayAndOnlineMap()
        {
            var pass=Single(true);var solid=Single(false);var rec=Record(World(pass));
            Assert.AreEqual(pass.ComputeChecksum(),solid.ComputeChecksum(),"Historical schema 1 is unchanged");
            Assert.AreNotEqual(pass.ComputeGeometryChecksum(),solid.ComputeGeometryChecksum());
            Assert.AreEqual(9,rec.WrittenVersion);var loaded=InputRecording.FromBytes(rec.ToBytes());
            Assert.DoesNotThrow(()=>loaded.CreateInitialState(Config(),pass));
            Assert.Throws<InvalidOperationException>(()=>loaded.CreateInitialState(Config(),solid));
            MemoryTransport.Pair(out var ma,out var mb);
            try
            {
                var host=new LockstepSession(ma,true,Config().ComputeChecksum(),OnlineMapManifest.Compute(new[]{pass}),77,3);
                var guest=new LockstepSession(mb,false,Config().ComputeChecksum(),OnlineMapManifest.Compute(new[]{solid}),0,0);
                for(int i=0;i<120;i++){host.Poll(i/60d);guest.Poll(i/60d);}
                Assert.AreNotEqual(Knockbox.Game.Online.SessionState.Running,guest.State);
            }finally{ma.Dispose();mb.Dispose();}
            var flagOnly=new PropDef{Kind=PropKind.LooseBox,HalfSize=new Vec2(.75f,2),PlayerPassThrough=true};
            Assert.IsTrue(flagOnly.HasAuthoringData,"Even without authored IDs the flag must select version 9");
            var legacy=solid.GetProp(0);legacy.Id=null;legacy.Mass=0;legacy.StartAwake=false;
            var oldMap=solid.WithProps(new[]{legacy});var oldRec=Record(World(oldMap));Assert.AreEqual(8,oldRec.WrittenVersion);
            legacy.PlayerPassThrough=true;var changedOldMap=oldMap.WithProps(new[]{legacy});
            Assert.AreEqual(oldMap.ComputeChecksum(),changedOldMap.ComputeChecksum());
            Assert.IsFalse(oldRec.CanVerifyPlayerCollision(new[]{changedOldMap}));
            Assert.Throws<InvalidOperationException>(()=>oldRec.CreateInitialState(Config(),changedOldMap));
            Assert.DoesNotThrow(()=>oldRec.CreateInitialState(Config(),oldMap));
        }

        [TestCase("CP2_1_Single_Stack","9A173423")] [TestCase("CP2_1_Adjacent_Stack","4616BEA6")]
        public void PreviouslySavedSolidPillarsRetainTheirExactGeometryHash(string name,string checksum)
        {
            var d=AssetDatabase.LoadAssetAtPath<MapDefinition>("Assets/_Project/Data/Maps/Validation/"+name+".asset");
            Assert.NotNull(d);Assert.AreEqual(checksum,d.ToArena().ComputeGeometryChecksum().ToString("X8"));
            for(int i=0;i<d.PhysicalBoxCount;i++)Assert.IsFalse(d.PhysicalBox(i).playerPassThrough);
        }
    }
}
