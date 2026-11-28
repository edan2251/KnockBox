using System;
using Knockbox.EditorTools;
using Knockbox.Game.Maps;
using Knockbox.Presentation;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Knockbox.Tests.EditMode
{
    public partial class MapWorkbenchSessionTests
    {
        Scene scene;
        MapAuthoring authoring;
        MapDefinition map;
        MapWorkbenchSession session;
        string folder, path;
        Object[] selection;

        Transform Child(string name)
        {
            var child = new GameObject(name);
            SceneManager.MoveGameObjectToScene(child, scene);
            child.transform.SetParent(authoring.transform, false);
            return child.transform;
        }

        [SetUp]
        public void SetUp()
        {
            selection = Selection.objects;
            scene = EditorSceneManager.NewPreviewScene();
            var root = new GameObject("Workbench_Test");
            SceneManager.MoveGameObjectToScene(root, scene);
            authoring = root.AddComponent<MapAuthoring>();
            authoring.terrainRoot = Child("Terrain");
            authoring.spawn0 = Child("P1"); authoring.spawn1 = Child("P2");
            authoring.shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            authoring.palette = AssetDatabase.LoadAssetAtPath<PaletteAsset>("Assets/_Project/Art/Palette.asset");
            folder = "Assets/_Project/LocalOnly/Workbench_Test_" + Guid.NewGuid().ToString("N");
            TestAssetFolders.EnsureFolder(folder);
            path = folder + "/Map.asset";
            map = MapPhysicalBoxAuthoringTests.Definition(Array.Empty<MapPhysicalBox>());
            AssetDatabase.CreateAsset(map, path);
            AssetDatabase.SaveAssetIfDirty(map);
            authoring.definition = map;
            MapAuthoringOperations.Open(authoring);
            session = new MapWorkbenchSession(authoring, () => false);
        }

        [TearDown]
        public void TearDown()
        {
            Selection.objects = selection;
            EditorSceneManager.ClosePreviewScene(scene);
            if (!string.IsNullOrEmpty(folder)) AssetDatabase.DeleteAsset(folder);
        }

        [Test]
        public void AddDragSelectPropertiesAndUndoRedoUseTheSameObjects()
        {
            Assert.That(session.Dirty, Is.False);
            session.AddTerrain(new Vector2(3, 3));
            var terrain = session.Selected;
            Assert.That(terrain, Is.Not.Null, session.Status);
            Assert.That(authoring.ReadOrderedBoxes().Length, Is.EqualTo(2));
            session.AddPhysical(new Vector2(-5, 2), MapPhysicalBoxPreset.Box);
            var box = session.Selected;
            Assert.That(session.Pick(new Vector2(-5, 2), .25f), Is.SameAs(box));
            session.BeginDrag(new Vector2(-5, 2));
            session.Drag(new Vector2(-3.9f, 2.6f));
            session.EndDrag();
            Assert.That(box.position, Is.EqualTo(new Vector3(-4, 2.5f, 0)));
            session.SetProperties(new Vector2(-3, 4), new Vector2(3, 2), 7);
            session.Select(terrain);
            session.UndoEdit();
            Assert.That(session.Selected, Is.SameAs(box));
            Assert.That(box.GetComponent<MapPhysicalBoxHandle>().Mass, Is.EqualTo(2.25f));
            session.UndoEdit();
            Assert.That(box.position, Is.EqualTo(new Vector3(-5, 2, 0)));
            session.UndoEdit();
            Assert.That(authoring.ReadOrderedPhysicalBoxes(), Is.Empty);
            session.UndoEdit();
            Assert.That(authoring.ReadOrderedBoxes().Length, Is.EqualTo(1));
            Assert.That(session.Dirty, Is.False);
            for (int i = 0; i < 4; i++) session.RedoEdit();
            Assert.That(session.Selected, Is.SameAs(box));
            Assert.That(box.GetComponent<MapPhysicalBoxHandle>().Mass, Is.EqualTo(7));
            Assert.That(box.localScale, Is.EqualTo(new Vector3(3, 2, 1)));
            Assert.That(map.PhysicalBoxCount, Is.Zero, "asset changes only on explicit save");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CornerResizeSnapsClampsAndUndoesTheWholeGesture(bool polygon)
        {
            if (polygon)
            {
                session.AddTerrain(Vector2.zero);
                var terrain = session.Selected.GetComponent<MapBoxHandle>();
                var data = terrain.Read();
                data.vertices = new[] { new Vector2(-1, -.5f), new Vector2(1, -.5f), new Vector2(-1, .5f) };
                terrain.Initialize(data, terrain.Order);
            }
            else session.AddPhysical(Vector2.zero, MapPhysicalBoxPreset.Box);
            var item = session.Selected;
            var originalSize = item.localScale;
            float direction = polygon ? -1 : 1;
            Vector2 fixedCorner = (Vector2)item.position - direction * .5f * (Vector2)item.localScale;
            session.BeginResize(fixedCorner);
            session.Resize(fixedCorner - direction * Vector2.one * 5);
            Assert.That(item.localScale, Is.EqualTo(new Vector3(.1f, .1f, 1)));
            session.Resize(fixedCorner + direction * new Vector2(3.09f, 2.36f));
            session.EndDrag();
            Assert.That(item.localScale, Is.EqualTo(new Vector3(3, 2.25f, 1)));
            Assert.That((Vector2)item.position - direction * .5f * (Vector2)item.localScale, Is.EqualTo(fixedCorner));
            if (polygon) Assert.That(item.GetComponent<MapBoxHandle>().Read().vertices.Length, Is.EqualTo(3));
            else Assert.That(item.GetComponent<MapPhysicalBoxHandle>().Mass, Is.EqualTo(2.25f));
            session.UndoEdit();
            Assert.That(item.localScale, Is.EqualTo(originalSize));
            Assert.That(item.position, Is.EqualTo(Vector3.zero));
            session.RedoEdit();
            Assert.That(item.localScale, Is.EqualTo(new Vector3(3, 2.25f, 1)));
        }

        [Test]
        public void SaveReloadAndUndoAcrossSaveKeepCorrectBaseline()
        {
            string clean = MapWorkbenchSession.CleanReturnPath(authoring);
            Assert.That(clean, Is.EqualTo(path));
            session.AddPhysical(new Vector2(0, 3), MapPhysicalBoxPreset.TallPillar);
            Assert.That(session.Save(), Is.True, session.Status);
            string savedId = map.PhysicalBox(0).id;
            Assert.That(session.Dirty, Is.False);
            session.UndoEdit();
            Assert.That(session.Dirty, Is.True);
            Assert.That(map.PhysicalBoxCount, Is.EqualTo(1));
            session.RedoEdit();
            Assert.That(session.Dirty, Is.False);
            Assert.That(session.Load(map), Is.True, session.Status);
            Assert.That(session.CanUndo || session.CanRedo, Is.False);
            Assert.That(authoring.ReadOrderedPhysicalBoxes()[0].id, Is.EqualTo(savedId));
            Assert.That(MapWorkbenchSession.RefreshSavedPlacement(authoring, clean), Is.True);
            Assert.That(authoring.physicsRoot.GetComponentInChildren<MapPhysicalBoxHandle>().Id, Is.EqualTo(savedId));
            Assert.That(authoring.LoadedGeometry, Is.EqualTo(map.ToArena().ComputeGeometryChecksum()));
        }

        [Test]
        public void ExistingDirtyPlacementCancelAndReturnPreserveTheDraft()
        {
            authoring.spawn0.position += Vector3.right;
            var original = authoring.spawn0.position;
            string clean = MapWorkbenchSession.CleanReturnPath(authoring);
            Assert.That(clean, Is.Empty);
            session = new MapWorkbenchSession(authoring, () => false);
            Assert.That(session.Dirty, Is.True);
            Assert.That(session.Load(map), Is.False);
            Assert.That(MapWorkbenchSession.RefreshSavedPlacement(authoring, clean), Is.False);
            Assert.That(authoring.spawn0.position, Is.EqualTo(original));
            Assert.That(map.Spawn(0), Is.Not.EqualTo((Vector2)original));
        }

        [Test]
        public void DeleteMaintainsStableIdsOrderAndConnectionsAcrossUndoAndBranch()
        {
            session.AddPhysical(new Vector2(-3, 3), MapPhysicalBoxPreset.Box);
            var first = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            session.AddPhysical(new Vector2(3, 3), MapPhysicalBoxPreset.Box);
            var second = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            string secondId = second.Id;
            var rope = MapRopeTools.AddTo(authoring, first);
            session.Select(first.transform);
            session.DeleteSelected();
            StringAssert.Contains("연결된 로프", session.Status);
            Assert.That(first.gameObject.activeInHierarchy, Is.True);
            session.Select(rope.transform);
            session.DeleteSelected();
            Assert.That(authoring.ReadOrderedRopes(), Is.Empty);
            session.Select(first.transform);
            session.DeleteSelected();
            Assert.That(second.Order, Is.Zero);
            Assert.That(authoring.ReadOrderedPhysicalBoxes()[0].id, Is.EqualTo(secondId));
            session.UndoEdit();
            Assert.That(first.Order, Is.Zero);
            Assert.That(second.Order, Is.EqualTo(1));
            session.UndoEdit();
            Assert.That(rope.Target, Is.SameAs(first));
            Assert.That(authoring.ReadOrderedRopes().Length, Is.EqualTo(1));
            session.RedoEdit();
            session.RedoEdit();
            session.UndoEdit();
            session.DeleteSelected(); // A new deletion after Undo discards the old redo branch.
            Assert.That(session.CanRedo, Is.False);
            session.UndoEdit();
            Assert.That(first.gameObject.activeInHierarchy, Is.True);
            Assert.That(second.Order, Is.EqualTo(1));
            Assert.That(authoring.ValidatePlacement(), Is.Empty);
        }

        [Test]
        public void ProtectedAndExternallyChangedAssetsRejectOverwrites()
        {
            session.AddPhysical(new Vector2(0, 3), MapPhysicalBoxPreset.Box);
            map.MakeEditableCopy(map.Id, "Concurrent change");
            Assert.That(session.Save(), Is.False);
            StringAssert.Contains("원본 맵", session.Status);
            Assert.That(map.PhysicalBoxCount, Is.Zero);

            var baseline = AssetDatabase.LoadAssetAtPath<MapDefinition>(MapAuthoringOperations.Folder + "/BrawlOriginal.asset");
            authoring.definition = baseline;
            MapAuthoringOperations.Open(authoring);
            session = new MapWorkbenchSession(authoring, () => false);
            uint checksum = baseline.ToArena().ComputeGeometryChecksum();
            session.AddTerrain(new Vector2(0, 4));
            Assert.That(session.Save(), Is.False);
            StringAssert.Contains("보호", session.Status);
            Assert.That(baseline.ToArena().ComputeGeometryChecksum(), Is.EqualTo(checksum));
        }

        [Test]
        public void RegistrationPersistsOnlyTheCatalogAndKeepsAnUnrelatedDraft()
        {
            var original = AssetDatabase.LoadAssetAtPath<MapDefinition>(MapAuthoringOperations.Folder + "/BrawlOriginal.asset");
            var glyphs = AssetDatabase.LoadAssetAtPath<MapDefinition>(MapAuthoringOperations.Folder + "/Results/Results_Glyphs.asset");
            var catalog = ScriptableObject.CreateInstance<MapCatalog>();
            catalog.Register(original);
            string catalogPath = folder + "/Catalog.asset";
            AssetDatabase.CreateAsset(catalog, catalogPath);
            authoring.catalog = catalog;
            var candidate = Object.Instantiate(map);
            candidate.MakeEditableCopy("candidate", "후보 경기장");
            string candidatePath = folder + "/Candidate.asset";
            AssetDatabase.CreateAsset(candidate, candidatePath);
            string guid = AssetDatabase.AssetPathToGUID(candidatePath);
            string savedMap = System.IO.File.ReadAllText(candidatePath);
            session.AddTerrain(new Vector2(3, 2));
            var selectionBefore = session.Selected;
            Assert.IsTrue(session.SetRegistration(candidate, true), session.Status);
            Assert.IsTrue(session.SetRegistration(candidate, true), session.Status);
            Assert.AreEqual(2, catalog.Maps.Count);
            StringAssert.Contains(guid, System.IO.File.ReadAllText(catalogPath));
            Assert.IsNotEmpty(session.MapDeletionBlockReason(candidate));
            Assert.IsTrue(session.SetRegistration(original, false), session.Status);
            Assert.IsFalse(session.SetRegistration(candidate, false));
            StringAssert.Contains("마지막 경기 맵", session.Status);
            Assert.IsFalse(session.SetRegistration(glyphs, true));
            StringAssert.Contains("점수 글자 틀", session.Status);
            Assert.IsTrue(session.SetRegistration(original, true), session.Status);
            Assert.IsTrue(session.SetRegistration(candidate, false), session.Status);
            Assert.IsFalse(session.IsRegistered(candidate));
            StringAssert.DoesNotContain(guid, System.IO.File.ReadAllText(catalogPath));
            Assert.IsNull(session.MapDeletionBlockReason(candidate));
            Assert.AreEqual(savedMap, System.IO.File.ReadAllText(candidatePath));
            Assert.AreSame(map, authoring.definition);
            Assert.AreSame(selectionBefore, session.Selected);
            Assert.IsTrue(session.Dirty && session.CanUndo);
        }

        [Test]
        public void TrashRequiresTheConfirmedFileEvenAfterRenameOrReplacement()
        {
            string other = folder + "/Other.asset";
            string moved = folder + "/Moved.asset";
            Assert.IsTrue(AssetDatabase.CopyAsset(path, other));
            string guid = AssetDatabase.AssetPathToGUID(other);
            Assert.IsEmpty(AssetDatabase.MoveAsset(other, moved));
            Assert.IsTrue(AssetDatabase.CopyAsset(path, other));
            session.AddTerrain(new Vector2(3, 2));
            var selected = session.Selected;
            Assert.IsFalse(session.TrashMap(guid, other));
            Assert.NotNull(AssetDatabase.LoadAssetAtPath<MapDefinition>(other));
            Assert.NotNull(AssetDatabase.LoadAssetAtPath<MapDefinition>(moved));
            Assert.IsTrue(session.TrashMap(guid, moved), session.Status);
            Assert.IsFalse(System.IO.File.Exists(moved));
            Assert.IsFalse(System.IO.File.Exists(moved + ".meta"));
            Assert.NotNull(AssetDatabase.LoadAssetAtPath<MapDefinition>(other));
            Assert.AreSame(map, authoring.definition);
            Assert.AreSame(selected, session.Selected);
            Assert.IsTrue(session.Dirty && session.CanUndo);
            Assert.IsFalse(session.TrashMap(guid, moved));
        }

        [TestCase("BrawlOriginal.asset")]
        [TestCase("Validation/CP5_Integrated_Trial.asset")]
        [TestCase("BrawlTrial.asset")]
        [TestCase("Lobby/Lobby_Stage.asset")]
        [TestCase("CardPick/CardPick_Stage.asset")]
        [TestCase("Results/Results_Stage.asset")]
        [TestCase("Results/Results_Glyphs.asset")]
        public void ProductionAndReferenceMapsExplainWhyTheyAreInUse(string relativePath)
        {
            var asset = AssetDatabase.LoadAssetAtPath<MapDefinition>(MapAuthoringOperations.Folder + "/" + relativePath);
            Assert.IsNotNull(asset);
            Assert.IsNotEmpty(session.MapDeletionBlockReason(asset));
        }

        [Test]
        public void TrashRechecksNewReferencesAndOnlyClearsAnOpenMapAfterSuccess()
        {
            string guid = AssetDatabase.AssetPathToGUID(path);
            Assert.IsNull(session.MapDeletionBlockReason(map));
            var catalog = ScriptableObject.CreateInstance<MapCatalog>();
            AssetDatabase.CreateAsset(catalog, folder + "/Catalog.asset");
            catalog.Register(map);
            session.AddTerrain(new Vector2(3, 2));
            Assert.IsFalse(session.TrashMap(guid, path));
            Assert.AreSame(map, authoring.definition);
            Assert.IsTrue(session.Dirty && session.CanUndo);
            AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(catalog));

            string next = folder + "/Next.asset";
            Assert.IsTrue(AssetDatabase.CopyAsset(path, next));
            var replacement = AssetDatabase.LoadAssetAtPath<MapDefinition>(next);
            using (var owner = new SerializedObject(replacement))
            {
                var glyphs = owner.FindProperty("resultGlyphs");
                glyphs.objectReferenceValue = map;
                owner.ApplyModifiedPropertiesWithoutUndo();
                Assert.IsFalse(session.TrashMap(guid, path));
                StringAssert.Contains("점수 글자 틀", session.Status);
                glyphs.objectReferenceValue = null;
                owner.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(replacement);
            }
            Assert.IsTrue(session.TrashMap(guid, path), session.Status);
            Assert.IsNull(authoring.definition);
            Assert.IsEmpty(authoring.LoadedId);
            Assert.IsEmpty(authoring.terrainRoot.GetComponentsInChildren<MapBoxHandle>(true));
            Assert.IsFalse(session.Dirty || session.CanUndo || session.CanRedo);
            Assert.IsTrue(session.Load(replacement), session.Status);
            Assert.AreEqual(replacement.BoxCount, authoring.ReadOrderedBoxes().Length);
        }
    }
}
