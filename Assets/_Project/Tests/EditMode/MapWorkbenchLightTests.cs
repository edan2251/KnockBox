using System.IO;
using System.Linq;
using Knockbox.EditorTools;
using Knockbox.Game.Maps;
using Knockbox.Game.UI;
using Knockbox.Presentation;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Knockbox.Tests.EditMode
{
    public partial class MapWorkbenchSessionTests
    {
        [Test]
        public void PlacementShadowsMatchGameDuringDragUndoAndLightCancel()
        {
            authoring.gridSnap = false;
            session.AddPhysical(new Vector2(-5, 0), MapPhysicalBoxPreset.Box);
            session.AddPhysical(Vector2.zero, MapPhysicalBoxPreset.TallPillar);
            var pillar = session.Selected;
            session.AddPhysical(new Vector2(5, 0), MapPhysicalBoxPreset.Connector);
            session.PlaceLight(new Vector2(2, 6));
            var preview = Child("Prop_Shadow_Preview").gameObject.AddComponent<PropShadowView>();
            var game = Child("Prop_Shadow_Reference").gameObject.AddComponent<PropShadowView>();
            var props = game.gameObject.AddComponent<PropView>();
            var material = authoring.shapes.unlitMaterial;
            game.Setup(authoring.palette, material);
            game.SetMaterials(material, material);
            var floor = MapPhysicalBoxAuthoringTests.Floor();
            props.Build(floor.WithProps(authoring.ReadOrderedPhysicalBoxes().Select((box, i) => box.ToProp(i)).ToArray()),
                session.PreviewPalette, authoring.shapes);
            Vector3[] CheckPlacement()
            {
                var bodies = authoring.ReadOrderedPhysicalBoxes().Select((box, i) => box.ToProp(i)).ToArray();
                var arena = floor.WithProps(bodies);
                for (int i = 0; i < bodies.Length; i++) props.BodyTransform(i).localPosition = new Vector2(bodies[i].Center.X, bodies[i].Center.Y);
                game.SetArena(arena, session.LightPosition);
                game.Render(props, new PropState { Count = arena.DynamicPropCount });
                session.RefreshPlacementShadows(preview, material, material);
                Assert.AreEqual(game.VisibleQuads, preview.VisibleQuads);
                Assert.Greater(preview.VisibleQuads, 3);
                var vertices = preview.GetComponent<MeshFilter>().sharedMesh.vertices.Take(preview.VisibleQuads * 4).ToArray();
                CollectionAssert.AreEqual(game.GetComponent<MeshFilter>().sharedMesh.vertices.Take(game.VisibleQuads * 4), vertices);
                var mask = preview.transform.Find("Pillar_Background").GetComponent<MeshFilter>().sharedMesh.vertices;
                CollectionAssert.AreEqual(game.transform.Find("Pillar_Background").GetComponent<MeshFilter>().sharedMesh.vertices, mask);
                Vector2 lowerLeft = (Vector2)pillar.position - (Vector2)pillar.localScale * .5f;
                Assert.That((Vector2)mask[0], Is.EqualTo(lowerLeft));
                return vertices;
            }
            var first = CheckPlacement();
            session.Select(pillar);
            session.BeginDrag(pillar.position);
            session.Drag(new Vector2(1, 1));
            CollectionAssert.AreNotEqual(first, CheckPlacement());
            session.EndDrag();
            session.UndoEdit();
            CollectionAssert.AreEqual(first, CheckPlacement());
            session.SetProperties(pillar.position, new Vector2(2.5f, 5), pillar.GetComponent<MapPhysicalBoxHandle>().Mass);
            CollectionAssert.AreNotEqual(first, CheckPlacement());
            session.UndoEdit();
            CollectionAssert.AreEqual(first, CheckPlacement());
            session.Select(session.LightHandle);
            session.BeginDrag(session.LightPosition);
            session.Drag(new Vector2(-2, 8));
            CollectionAssert.AreNotEqual(first, CheckPlacement());
            Assert.IsTrue(session.CancelLightDrag());
            CollectionAssert.AreEqual(first, CheckPlacement());
            Assert.AreEqual(0, map.PhysicalBoxCount);
            var mesh = preview.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(preview.gameObject);
            Assert.IsTrue(mesh == null);
        }

        MapDefinition OpenLightFixture(string relativePath)
        {
            var source = AssetDatabase.LoadAssetAtPath<MapDefinition>(MapAuthoringOperations.Folder + "/" + relativePath);
            Assert.IsNotNull(source);
            var copy = Object.Instantiate(source);
            copy.MakeEditableCopy("test-light", "Light_Fixture");
            AssetDatabase.CreateAsset(copy, folder + "/Light_Fixture.asset");
            AssetDatabase.SaveAssetIfDirty(copy);
            Assert.IsTrue(session.Load(copy), session.Status);
            authoring.gridSnap = false;
            return copy;
        }

        [TestCase(MapUsage.Match, "BrawlOriginal.asset")]
        [TestCase(MapUsage.Lobby, "Lobby/Lobby_Stage.asset")]
        [TestCase(MapUsage.Results, "Results/Results_Stage.asset")]
        [TestCase(MapUsage.Reward, "CardPick/CardPick_Stage.asset")]
        public void SceneLightDefaultReadsShippedMapAndSavesOnlyTheDraft(MapUsage preset, string referencePath)
        {
            var fixture = OpenLightFixture("BrawlOriginal.asset");
            var source = AssetDatabase.LoadAssetAtPath<MapDefinition>(MapAuthoringOperations.Folder + "/" + referencePath);
            var sourceFile = AssetDatabase.GetAssetPath(source);
            var before = File.ReadAllBytes(sourceFile);
            var edited = new Vector2(2.125f, 9.625f);
            session.PlaceLight(edited);
            authoring.gridSnap = true;
            authoring.gridStep = 7;
            var expected = preset == MapUsage.Reward
                ? CardPickLayout.FixedLight(source.LoserStand, 0, source.Reward.lightHeight, source.Reward.lightOffsetX)
                : source.Metadata().Light;
            int sceneCount = UnityEditor.SceneManagement.EditorSceneManager.previewSceneCount;
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            Assert.IsTrue(session.ApplyDefaultLight(preset), session.Status);
            Assert.AreEqual(sceneCount, UnityEditor.SceneManagement.EditorSceneManager.previewSceneCount);
            Assert.AreEqual(active, UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            Assert.IsTrue(session.LightSelected);
            Assert.AreEqual(expected, session.LightPosition);
            Assert.IsTrue(session.ApplyDefaultLight(preset), session.Status);
            session.UndoEdit();
            Assert.AreEqual(edited, session.LightPosition, "같은 위치로 두 번 되돌려도 취소는 한 번입니다.");
            session.RedoEdit();
            Assert.AreEqual(expected, session.LightPosition);
            Assert.IsTrue(session.Save(), session.Status);
            AssetDatabase.ImportAsset(AssetDatabase.GetAssetPath(fixture), ImportAssetOptions.ForceUpdate);
            Assert.IsTrue(session.Load(fixture), session.Status);
            Assert.AreEqual(expected, session.LightPosition);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(sourceFile));
        }

        [Test]
        public void RegisteredArenaDefaultUsesThatArenasSavedLight()
        {
            string file = MapAuthoringOperations.Folder + "/BrawlTrial.asset";
            var arena = AssetDatabase.LoadAssetAtPath<MapDefinition>(file);
            var before = File.ReadAllBytes(file);
            Assert.IsTrue(session.Load(arena), session.Status);
            var saved = arena.Metadata().Light;
            session.PlaceLight(saved + new Vector2(3, -2));
            Assert.AreNotEqual(saved, session.LightPosition);
            Assert.IsTrue(session.ApplyDefaultLight(MapUsage.Match), session.Status);
            Assert.AreEqual(saved, session.LightPosition);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(file));
        }

        [Test]
        public void MonolithDefaultUsesEditedFootAndWorldPresetsSaveRelativeToThatFoot()
        {
            var fixture = OpenLightFixture("CardPick/CardPick_Stage.asset");
            var source = AssetDatabase.LoadAssetAtPath<MapDefinition>(MapAuthoringOperations.Folder + "/CardPick/CardPick_Stage.asset");
            var lobby = AssetDatabase.LoadAssetAtPath<MapDefinition>(MapAuthoringOperations.Folder + "/Lobby/Lobby_Stage.asset");
            var foot = fixture.LoserStand + Vector2.right;
            session.Select(authoring.rewardStand);
            session.SetProperties(foot, Vector2.one, 0);
            var edited = foot + new Vector2(1, 16);
            session.PlaceLight(edited);
            Assert.IsTrue(session.ApplyDefaultLight(fixture.Usage), session.Status);
            var expected = CardPickLayout.FixedLight(foot, 0, source.Reward.lightHeight, source.Reward.lightOffsetX);
            Assert.AreEqual(expected, session.LightPosition);
            session.UndoEdit();
            Assert.AreEqual(edited, session.LightPosition);
            session.RedoEdit();
            Assert.AreEqual(expected, session.LightPosition);
            Assert.IsTrue(session.ApplyDefaultLight(MapUsage.Lobby), session.Status);
            Assert.AreEqual(lobby.Metadata().Light, session.LightPosition);
            Assert.IsTrue(session.Save(), session.Status);
            Assert.IsTrue(session.Load(fixture), session.Status);
            var offset = fixture.ReadAuthoredLight();
            Assert.AreEqual(lobby.Metadata().Light - foot, offset);
            var p2Foot = (Vector2)CardPickLayout.Place(foot, 1);
            Assert.AreEqual(new Vector2(-session.LightPosition.x, session.LightPosition.y),
                CardPickLayout.FixedLight(p2Foot, 1, offset.y, offset.x));
        }

        [TestCase(MapUsage.Match, "BrawlOriginal.asset")]
        [TestCase(MapUsage.Lobby, "Lobby/Lobby_Stage.asset")]
        [TestCase(MapUsage.Results, "Results/Results_Stage.asset")]
        public void LightDragCancelUndoSaveAndReopenUseMapCoordinates(MapUsage usage, string relativePath)
        {
            var fixture = OpenLightFixture(relativePath);
            Assert.AreEqual(usage, fixture.Usage);
            string file = AssetDatabase.GetAssetPath(fixture);
            var before = File.ReadAllBytes(file);
            var original = fixture.Metadata().Light;
            var destination = new Vector2(3.25f, 19);
            var geometry = fixture.ToArena().ComputeGeometryChecksum();
            session.Select(session.LightHandle);
            Assert.IsTrue(session.LightSelected);
            session.BeginDrag(original);
            session.Drag(destination);
            Assert.AreEqual(destination, session.LightPosition);
            Assert.IsTrue(session.CancelLightDrag());
            Assert.AreEqual(original, session.LightPosition);
            Assert.IsFalse(session.Dirty);
            session.PlaceLight(destination);
            Assert.IsTrue(session.Dirty);
            session.UndoEdit();
            Assert.AreEqual(original, session.LightPosition);
            session.RedoEdit();
            Assert.AreEqual(destination, session.LightPosition);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(file));
            Assert.AreEqual(original, fixture.Metadata().Light);
            Assert.IsTrue(session.Save(), session.Status);
            AssetDatabase.ImportAsset(file, ImportAssetOptions.ForceUpdate);
            var reopened = AssetDatabase.LoadAssetAtPath<MapDefinition>(file);
            Assert.IsTrue(session.Load(reopened), session.Status);
            Assert.AreEqual(destination, session.LightPosition);
            Assert.AreEqual(destination, reopened.Metadata().Light);
            Assert.AreEqual(geometry, reopened.ToArena().ComputeGeometryChecksum());
            Assert.AreEqual(AssetDatabase.AssetPathToGUID(file), MapAuthoringOperations.SavedTrialGuid(authoring));
        }

        [Test]
        public void RewardLightFollowsStandAndSavesPickerOffsetsOnlyToCopy()
        {
            string copyFile = folder + "/Light_Copy.asset";
            session = new MapWorkbenchSession(authoring, () => true, () => copyFile);
            var fixture = OpenLightFixture("CardPick/CardPick_Stage.asset");
            string originalFile = AssetDatabase.GetAssetPath(fixture);
            var originalBytes = File.ReadAllBytes(originalFile);
            var foot = (Vector2)authoring.rewardStand.position;
            var offset = new Vector2(3.5f, 15);
            Assert.AreEqual(CardPickLayout.FixedLight(foot, 0, fixture.Reward.lightHeight, fixture.Reward.lightOffsetX), session.LightPosition);
            session.Select(session.LightHandle);
            session.SetProperties(foot + offset, Vector2.one, 0);
            session.Select(authoring.rewardStand);
            session.SetProperties(foot + Vector2.right, Vector2.one, 0);
            Assert.AreEqual(foot + Vector2.right + offset, session.LightPosition);
            Assert.IsTrue(session.SaveAs(), session.Status);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(originalFile));
            AssetDatabase.ImportAsset(copyFile, ImportAssetOptions.ForceUpdate);
            var copy = AssetDatabase.LoadAssetAtPath<MapDefinition>(copyFile);
            Assert.AreEqual(fixture.Metadata().Light, copy.Metadata().Light);
            Assert.AreEqual(offset.x, copy.Reward.lightOffsetX);
            Assert.AreEqual(offset.y, copy.Reward.lightHeight);
            Assert.AreEqual(fixture.Reward.lightOnDelay, copy.Reward.lightOnDelay);
            Assert.IsTrue(session.Load(copy), session.Status);
            var p1 = session.LightPosition;
            Assert.AreEqual(foot + Vector2.right + offset, p1);
            var p2Foot = (Vector2)CardPickLayout.Place(copy.LoserStand, 1);
            Assert.AreEqual(new Vector2(-p1.x, p1.y), CardPickLayout.FixedLight(p2Foot, 1, copy.Reward.lightHeight, copy.Reward.lightOffsetX));
        }
    }
}
