using System;
using System.IO;
using System.Linq;
using Knockbox.EditorTools;
using Knockbox.Game.Maps;
using Knockbox.Game.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Knockbox.Tests.EditMode
{
    public partial class MapWorkbenchSessionTests
    {
        [TestCase(MapUsage.Match)]
        [TestCase(MapUsage.Lobby)]
        [TestCase(MapUsage.Reward)]
        [TestCase(MapUsage.Results)]
        public void NewStageIsPrivateUntilSaveAndReopensAsTheChosenPurpose(MapUsage purpose)
        {
            string title = "임시 작업실 " + Guid.NewGuid().ToString("N");
            var source = EditorJsonUtility.ToJson(map);
            string createdPath = null;
            try
            {
                Assert.IsTrue(session.CreateMap(purpose, title, 48, 28), session.Status);
                Assert.IsEmpty(AssetDatabase.GetAssetPath(authoring.definition));
                Assert.IsTrue(session.Dirty);
                Assert.IsEmpty(session.CheckPlacement());
                Assert.IsTrue(session.Save(), session.Status);
                createdPath = AssetDatabase.GetAssetPath(authoring.definition);
                Assert.IsTrue(File.Exists(createdPath));
                var saved = AssetDatabase.LoadAssetAtPath<MapDefinition>(createdPath);
                Assert.AreEqual(title, saved.DisplayName);
                Assert.AreEqual(48, saved.Columns); Assert.AreEqual(28, saved.Rows);
                Assert.AreEqual(purpose, saved.Usage);
                Assert.AreEqual(purpose == MapUsage.Reward ? 3 : 0, saved.SteleCount);
                if (purpose == MapUsage.Results) Assert.IsNotNull(saved.ResultGlyphs);
                Assert.AreEqual(source, EditorJsonUtility.ToJson(map));
                Assert.IsTrue(session.Load(saved), session.Status);
                Assert.AreEqual(AssetDatabase.AssetPathToGUID(createdPath), MapAuthoringOperations.SavedTrialGuid(authoring));
                Assert.IsFalse(session.Dirty);
            }
            finally { if (!string.IsNullOrEmpty(createdPath)) AssetDatabase.DeleteAsset(createdPath); }
        }

        [Test]
        public void DimensionsAndPurposeStayInDraftAndValidationFindsTheBodyAndFoot()
        {
            int width = map.Columns;
            session.AddPhysical(new Vector2(5, 3), MapPhysicalBoxPreset.Box);
            var body = session.Selected;
            Assert.IsTrue(session.SetMapInfo("좁은 맵", 4, 4, MapUsage.Lobby));
            Assert.AreEqual(MapUsage.Match, map.Usage); Assert.AreEqual(width, map.Columns);
            var issues = session.CheckPlacement();
            Assert.IsTrue(issues.Any(i => i.target == body));
            Assert.IsTrue(issues.Any(i => i.target == authoring.spawn0 || i.target == authoring.spawn1));
            Assert.IsFalse(session.Save());
            session.UndoEdit();
            Assert.AreEqual(MapUsage.Match, session.Usage);
            session.UndoEdit();
            Assert.IsTrue(session.SetMapInfo("내 로비", width + 4, map.Rows, MapUsage.Lobby));
            Assert.IsTrue(session.Save(), session.Status);
            Assert.AreEqual(MapUsage.Lobby, map.Usage); Assert.AreEqual("내 로비", map.DisplayName);
            session.UndoEdit();
            Assert.IsTrue(session.Dirty); Assert.IsTrue(session.Save(), session.Status);
            Assert.AreEqual(MapUsage.Match, map.Usage); Assert.AreEqual(width, map.Columns);
        }

        [Test]
        public void IncompleteSavedMonolithOpensForRepairWithoutWritingUntilSave()
        {
            var source = AssetDatabase.LoadAssetAtPath<MapDefinition>("Assets/_Project/Data/Maps/CardPick/CardPick_Stage.asset");
            var partial = UnityEngine.Object.Instantiate(source);
            partial.MakeEditableCopy("missing_stone", "비석 복구");
            partial.SaveReward(true, new[] { source.Stele(0), source.Stele(1) }, source.LoserStand);
            AssetDatabase.CreateAsset(partial, folder + "/Partial.asset");
            Assert.IsTrue(session.Load(partial), session.Status);
            Assert.IsTrue(session.Dirty); Assert.AreEqual(2, authoring.RewardHandles().Length);
            Assert.IsFalse(session.Save());
            Assert.IsTrue(session.AddStele());
            Assert.AreEqual(2, partial.SteleCount);
            Assert.IsEmpty(session.CheckPlacement());
            Assert.IsTrue(session.Save(), session.Status);
            Assert.AreEqual(3, partial.SteleCount);
            Assert.IsTrue(session.SetMapInfo("임시 경기", partial.Columns, partial.Rows, MapUsage.Match));
            Assert.IsTrue(session.Save(), session.Status);
            Assert.IsTrue(session.Load(partial), session.Status);
            Assert.IsTrue(session.SetMapInfo("비석 복원", partial.Columns, partial.Rows, MapUsage.Reward));
            Assert.AreEqual(3, authoring.RewardHandles().Length);
            Assert.IsEmpty(session.CheckPlacement());
        }

        [Test]
        public void GroupOperationsKeepIdsEndpointsAndSelectionOnUndoAndRedo()
        {
            session.SetSnapping(true, .25f, false, .4f, false, .8f);
            session.AddPhysical(new Vector2(-4, 1), MapPhysicalBoxPreset.TallPillar);
            var a = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            Assert.IsTrue(session.AutoConnect(), session.Status);
            var pin = session.Selected.GetComponent<MapRopeHandle>();
            Vector2 oldPin = pin.Anchor;
            session.AddPhysical(new Vector2(3, 2), MapPhysicalBoxPreset.Box);
            var b = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            session.ToggleMirrorSelection(a.transform);
            Assert.IsTrue(session.AutoConnect(), session.Status);
            var joint = session.Selected.GetComponent<MapRopeHandle>();
            Assert.AreSame(a, joint.Target);
            session.Select(a.transform); session.ToggleMirrorSelection(b.transform);
            session.BeginDrag(Vector2.zero); session.Drag(new Vector2(.55f, 1.01f)); session.EndDrag();
            Assert.AreEqual(oldPin + new Vector2(.5f, 1), pin.Anchor);
            Assert.AreEqual(new Vector3(3.5f, 3), b.transform.position);
            session.UndoEdit(); Assert.AreEqual(oldPin, pin.Anchor);
            Assert.IsTrue(session.SetBodyProperties(MapPhysicalBoxPreset.Connector, 7, 37.5f, .8f, null));
            Assert.AreEqual(4, a.transform.localScale.y); Assert.AreEqual(1.5f, b.transform.localScale.y);
            Assert.AreEqual(.375f, a.ConnectorSpeedLoss); Assert.IsFalse(a.PlayerPassThrough);
            session.UndoEdit();
            Assert.IsTrue(a.PlayerPassThrough); Assert.IsFalse(b.Connector);
            Assert.IsTrue(session.CopyUp(), session.Status);
            Assert.AreEqual(4, authoring.ReadOrderedRopes().Length);
            var copies = authoring.ReadOrderedPhysicalBoxes();
            Assert.AreEqual(4, copies.Length);
            Assert.AreEqual(copies[2].id, authoring.ReadOrderedRopes()[2].boxId);
            Assert.AreEqual(copies[3].id, authoring.ReadOrderedRopes()[3].sourceBoxId);
            session.UndoEdit();
            Assert.AreEqual(2, session.AttachedRopeCount);
            Assert.IsTrue(session.DeleteSelection(true));
            Assert.IsEmpty(authoring.ReadOrderedRopes()); Assert.IsEmpty(authoring.ReadOrderedPhysicalBoxes());
            session.UndoEdit();
            Assert.AreSame(a, joint.Target); Assert.AreSame(b, joint.Source);
            Assert.AreEqual(oldPin, pin.Anchor); Assert.AreEqual(2, session.Selection.Count);
            Assert.IsEmpty(authoring.ValidatePlacement());
            session.RedoEdit(); Assert.IsEmpty(authoring.ReadOrderedRopes());
        }

        [Test]
        public void RewireKeepsTheSameRopeExactLocalOffsetsAndOriginalSlack()
        {
            session.AddPhysical(new Vector2(-4, 3), MapPhysicalBoxPreset.Box);
            var a = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            session.AutoConnect();
            var r = session.Selected.GetComponent<MapRopeHandle>();
            session.AddPhysical(new Vector2(4, 3), MapPhysicalBoxPreset.TallPillar);
            var b = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            Assert.IsTrue(session.SetRopeAnchors(r, a, new Vector2(.625f, .2f), b, new Vector2(-.625f, -.2f)), session.Status);
            Assert.IsTrue(session.AlignRope(r, true), session.Status);
            Assert.AreEqual(new Vector2(.75f, 0), r.SourceLocalAnchor);
            Assert.AreEqual(new Vector2(-.75f, 0), r.LocalAnchor);
            string id = r.Id;
            Assert.IsTrue(session.AlignRope(r, false));
            Assert.AreEqual(new Vector2(0, 2), r.LocalAnchor);
            Assert.IsTrue(session.SetRopeAnchors(r, null, new Vector2(1, 5), a, Vector2.zero));
            Assert.IsNull(r.Source); Assert.AreSame(a, r.Target);
            session.UndoEdit();
            Assert.AreSame(a, r.Source); Assert.AreSame(b, r.Target);
            var valid = r.Read();
            Assert.IsFalse(session.SetRopeAnchors(r, b, Vector2.zero, b, Vector2.zero));
            Assert.IsFalse(session.SetRopeAnchors(r, a, Vector2.one * 50, b, Vector2.zero));
            Assert.AreEqual(valid, r.Read());
            Assert.IsTrue(session.Save(), session.Status);
            Assert.IsTrue(session.Load(map), session.Status);
            Assert.AreEqual(id, map.Rope(0).id); Assert.AreEqual(valid, authoring.ReadOrderedRopes()[0]);
        }

        [Test]
        public void StageTimingAndPodiumSaveWithGeometryAndUndoRetainsSteleHandles()
        {
            var source = AssetDatabase.LoadAssetAtPath<MapDefinition>("Assets/_Project/Data/Maps/CardPick/CardPick_Stage.asset");
            var reward = UnityEngine.Object.Instantiate(source);
            reward.MakeEditableCopy("private_reward", "모놀리스"); AssetDatabase.CreateAsset(reward, folder + "/Reward.asset");
            Assert.IsTrue(session.Load(reward));
            var right = authoring.RewardHandles().OrderBy(t => t.transform.position.x).Last();
            session.Select(right.transform); session.DeleteSelected();
            Assert.AreEqual(2, authoring.RewardHandles().Length);
            Assert.That(session.CheckPlacement().Any(i => i.message.Contains("비석")));
            Assert.IsTrue(session.AddStele()); Assert.IsFalse(session.AddStele());
            session.UndoEdit(); session.UndoEdit();
            Assert.AreSame(right.transform, session.Selected);
            Assert.IsTrue(session.SetRewardTiming(.2f,.6f,.3f,.5f,.75f,RewardRiseOrder.RightCenterLeft));
            Assert.AreNotEqual(.75f, reward.Reward.lightOnDelay);
            Assert.IsTrue(session.SetMapInfo("임시 경기장", 40, 22, MapUsage.Match));
            Assert.IsFalse(authoring.LoadedReward);
            session.UndoEdit();
            Assert.IsTrue(authoring.LoadedReward && right.gameObject.activeInHierarchy);
            Assert.IsTrue(session.Save(), session.Status);
            Assert.AreEqual(RewardRiseOrder.RightCenterLeft, reward.Reward.riseOrder);
            Assert.AreEqual(.75f,reward.Reward.lightOnDelay);
            Assert.IsTrue(CardPickLayout.RisesBefore(reward.Reward.riseOrder,10,20,2,20,1,1));
            Assert.AreEqual(source.Reward.breath, reward.Reward.breath);

            Assert.IsTrue(session.Load(map));
            Assert.IsTrue(session.SetMapInfo("결과", map.Columns, map.Rows, MapUsage.Results));
            var floor = authoring.terrainRoot.GetComponentInChildren<MapBoxHandle>();
            Assert.IsTrue(session.SetPodium(floor));
            Assert.IsTrue(session.SetResultsTiming(50,100,110,22,141,210));
            session.Select(authoring.spawn0);
            var b = floor.Read();
            session.SetProperties(new Vector2(b.minX + 2, b.maxY),Vector2.one,0);
            Assert.IsTrue(session.Save(),session.Status);
            Assert.AreEqual(floor.Id,map.PodiumBoxId); Assert.AreEqual(210,map.ResultsStage.unlockTick);
            Assert.AreEqual(141,map.ResultsStage.signDropTick);
            Assert.IsTrue(session.SetPodium(null)); Assert.IsTrue(session.Save(),session.Status);
            Assert.IsEmpty(map.PodiumBoxId);
        }
    }
}
