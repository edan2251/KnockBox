using Knockbox.EditorTools;
using Knockbox.Game.Maps;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Knockbox.Tests.EditMode
{
    public partial class MapWorkbenchSessionTests
    {
        [Test]
        public void MirrorMixedSelectionCopiesOnlyInternalAndFixedRopesAndUndoesAsOneEdit()
        {
            authoring.gridSnap = authoring.boxTopSnap = false;
            session.AddTerrain(new Vector2(-6, 5));
            var ground = session.Selected.GetComponent<MapBoxHandle>();
            session.AddPhysical(new Vector2(-5, 1), MapPhysicalBoxPreset.TallPillar);
            var pillar = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            session.AddPhysical(new Vector2(-3, 2), MapPhysicalBoxPreset.Connector);
            var node = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            session.AddPhysical(new Vector2(-8, 1), MapPhysicalBoxPreset.Box);
            var outside = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            Assert.IsTrue(session.ConnectRope(null, new Vector2(-6, 4), pillar, new Vector2(-5.3f, 1.2f)), session.Status);
            Assert.IsTrue(session.ConnectRope(pillar, new Vector2(-4.8f, 1), node, new Vector2(-3.1f, 2.15f)), session.Status);
            var link = session.Selected.GetComponent<MapRopeHandle>();
            Assert.IsTrue(session.ConnectRope(node, node.transform.position, outside, outside.transform.position), session.Status);
            session.Select(ground.transform);
            session.ToggleMirrorSelection(link.transform);
            Assert.IsTrue(session.MirrorSelection(), session.Status);
            var group = session.Selection.ToArray();
            Assert.AreEqual(5, group.Length);
            var bodies = authoring.ReadOrderedPhysicalBoxes();
            Assert.AreEqual(5, bodies.Length);
            Assert.IsTrue(bodies[3].playerPassThrough);
            Assert.IsTrue(bodies[4].connector);
            Assert.AreEqual(5, bodies[3].center.x);
            Assert.AreEqual(3, bodies[4].center.x);
            var ropes = authoring.ReadOrderedRopes();
            Assert.AreEqual(5, ropes.Length);
            Assert.AreEqual(bodies[3].id, ropes[3].boxId);
            Assert.AreEqual(new Vector2(6, 4), ropes[3].anchor);
            Assert.AreEqual(-ropes[0].localAnchor.x, ropes[3].localAnchor.x);
            Assert.AreEqual(bodies[3].id, ropes[4].sourceBoxId);
            Assert.AreEqual(bodies[4].id, ropes[4].boxId);
            Assert.AreEqual(-ropes[1].sourceLocalAnchor.x, ropes[4].sourceLocalAnchor.x);
            Assert.AreEqual(ropes[1].length, ropes[4].length);
            Assert.AreEqual(0, map.PhysicalBoxCount);
            Assert.IsTrue(session.MirrorSelection(), session.Status);
            Assert.AreEqual(5, authoring.ReadOrderedPhysicalBoxes().Length);
            session.UndoEdit();
            CollectionAssert.AreEqual(new[] { ground.transform, link.transform }, session.Selection);
            Assert.AreEqual(3, authoring.ReadOrderedRopes().Length);
            Assert.AreEqual(3, authoring.ReadOrderedPhysicalBoxes().Length);
            session.RedoEdit();
            CollectionAssert.AreEqual(group, session.Selection);
            Assert.IsTrue(session.Save(), session.Status);
            Assert.IsTrue(session.Load(map), session.Status);
            CollectionAssert.AreEqual(ropes, authoring.ReadOrderedRopes());
            CollectionAssert.AreEqual(bodies, authoring.ReadOrderedPhysicalBoxes());
        }

        [TestCase(7f)]
        [TestCase(140f)]
        [TestCase(293f)]
        public void CoincidentSpawnAndRewardFeetHaveSeparateClickableLabels(float x)
        {
            var frame = new Vector2(300, 170);
            var foot = new Vector2(x, 80);
            var labels = new Rect[3];
            for (int i = 0; i < labels.Length; i++)
            {
                labels[i] = MapWorkbenchCanvas.FreeMarkerLabel(foot, frame, labels, i);
                Assert.That(labels[i].width, Is.GreaterThan(0));
                Assert.That(new Rect(Vector2.zero, frame).Contains(labels[i].center), Is.True);
                for (int j = 0; j < i; j++) Assert.That(labels[i].Overlaps(labels[j]), Is.False);
            }
        }
        [TestCase(false)]
        [TestCase(true)]
        public void WorkbenchRopePicksConnectsAdjustsAndPersists(bool bodyToBody)
        {
            authoring.gridSnap = false;
            session.AddPhysical(new Vector2(-3, 2), MapPhysicalBoxPreset.Box);
            var first = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            session.AddPhysical(new Vector2(3, 2), MapPhysicalBoxPreset.Box);
            var second = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            var start = bodyToBody ? new Vector2(-2.5f, 2) : new Vector2(-2.5f, 4);
            var end = new Vector2(2.5f, 2);
            var source = bodyToBody ? first : null;
            Assert.That(session.ConnectRope(source, start, second, end), Is.True, session.Status);
            var rope = session.Selected.GetComponent<MapRopeHandle>();
            Assert.That(rope.Anchor, Is.EqualTo(start));
            Assert.That(rope.Connection, Is.EqualTo(end));
            Assert.That(rope.Source, Is.SameAs(source));
            Assert.That(session.Pick((start + end) * .5f, .2f), Is.SameAs(rope.transform));
            Assert.That(session.BeginRopeDrag(end, .15f), Is.True);
            session.Drag(new Vector2(3.25f, 2.25f));
            session.EndDrag();
            Assert.That(rope.LocalAnchor, Is.EqualTo(new Vector2(.25f, .25f)));
            float distance = Vector2.Distance(rope.Anchor, rope.Connection);
            Assert.That(rope.Length, Is.GreaterThanOrEqualTo(distance));
            Assert.That(session.SetLength(rope, distance + 1), Is.True);
            session.UndoEdit();
            session.UndoEdit();
            Assert.That(rope.Connection, Is.EqualTo(end));
            session.UndoEdit();
            Assert.That(authoring.ReadOrderedRopes(), Is.Empty);
            session.RedoEdit(); session.RedoEdit(); session.RedoEdit();
            Assert.That(session.Save(), Is.True, session.Status);
            Assert.That(session.Load(map), Is.True, session.Status);
            var stored = authoring.ReadOrderedRopes()[0];
            Assert.That(stored.length, Is.EqualTo(distance + 1));
            Assert.That(stored.localAnchor, Is.EqualTo(new Vector2(.25f, .25f)));
            Assert.That(string.IsNullOrEmpty(stored.sourceBoxId), Is.EqualTo(!bodyToBody));
            Assert.That(map.Validate(), Is.Empty);
            Assert.That(MapAuthoringOperations.SavedTrialGuid(authoring), Is.EqualTo(AssetDatabase.AssetPathToGUID(path)));
            var edge = map.ToMatchArena().GetGraphRope(0);
            Assert.That(edge.Body, Is.EqualTo(1));
            Assert.That(edge.Joint.OtherBody, Is.EqualTo(bodyToBody ? 0 : -1));
            Assert.That(edge.Joint.Length, Is.EqualTo(stored.length));
        }

        [Test]
        public void RopePickingPrefersExactBodiesOffersSharedEdgeAndSnapsNearThinBody()
        {
            authoring.gridSnap = authoring.boxTopSnap = false;
            session.AddPhysical(new Vector2(0, 3), MapPhysicalBoxPreset.Box);
            var first = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            session.AddPhysical(new Vector2(1.5f, 3), MapPhysicalBoxPreset.Box);
            var second = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            var hits = new List<MapPhysicalBoxHandle>();
            var joint = new Vector2(.75f, 3);
            session.RopeBodiesAt(joint, .2f, null, hits);
            CollectionAssert.AreEqual(new[] { second, first }, hits);
            session.RopeBodiesAt(joint, .2f, first, hits);
            CollectionAssert.AreEqual(new[] { second }, hits);
            session.RopeBodiesAt(joint - Vector2.right * .05f, .2f, null, hits);
            CollectionAssert.AreEqual(new[] { first }, hits);
            session.AddPhysical(new Vector2(5, 3), MapPhysicalBoxPreset.Connector);
            var connector = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            var near = new Vector2(5.39f, 3);
            session.RopeBodiesAt(near, .15f, null, hits);
            CollectionAssert.AreEqual(new[] { connector }, hits);
            Assert.That(session.RopePoint(hits[0], near).x, Is.EqualTo(5.325f).Within(.00001f));
        }

        [Test]
        public void BothHandlesOfCoincidentRopeCanMoveAndUndoIndependently()
        {
            authoring.gridSnap = authoring.boxTopSnap = false;
            session.AddPhysical(new Vector2(0, 3), MapPhysicalBoxPreset.Box);
            var first = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            session.AddPhysical(new Vector2(1.5f, 3), MapPhysicalBoxPreset.Box);
            var second = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            var joint = new Vector2(.75f, 3);
            Assert.That(session.ConnectRope(first, joint, second, joint), Is.True, session.Status);
            var rope = session.Selected.GetComponent<MapRopeHandle>();
            const float radius = .15f;
            MapWorkbenchSession.RopeHandlePositions(rope, radius, out var start, out var end);
            Assert.That(Vector2.Distance(start, end), Is.EqualTo(2 * radius).Within(.000001f));
            foreach (bool dragStart in new[] { false, true })
            {
                var handle = dragStart ? start : end;
                var delta = (dragStart ? Vector2.left : Vector2.right) * .25f;
                Assert.That(session.BeginRopeDrag(handle, radius), Is.True);
                session.Drag(handle + delta);
                session.EndDrag();
                Assert.That(rope.Anchor, Is.EqualTo(dragStart ? joint + delta : joint));
                Assert.That(rope.Connection, Is.EqualTo(dragStart ? joint : joint + delta));
                session.UndoEdit();
                Assert.That(rope.Anchor, Is.EqualTo(joint));
                Assert.That(rope.Connection, Is.EqualTo(joint));
            }
        }

        [Test]
        public void RopeToolKeepsFirstPointAfterInvalidClickThenSavesEdgeOfNearbyBody()
        {
            authoring.gridSnap = authoring.boxTopSnap = false;
            session.AddPhysical(new Vector2(4, 3), MapPhysicalBoxPreset.Connector);
            var target = session.Selected.GetComponent<MapPhysicalBoxHandle>();
            var view = new MapWorkbenchView();
            // Enter the toolbar's rope mode without touching the user's Game window.
            var tool = typeof(MapWorkbenchView).GetNestedType("Tool", BindingFlags.NonPublic);
            typeof(MapWorkbenchView).GetMethod("ChooseTool", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(view, new[] { System.Enum.Parse(tool, "Rope"), session });
            var floor = new Vector2(0, -8.5f);
            Assert.That(view.PlaceAt(session, floor, .2f), Is.True);
            Assert.That(view.PlaceAt(session, new Vector2(0, 3), .2f), Is.True);
            StringAssert.Contains("고정점", session.Status);
            Assert.That(authoring.ReadOrderedRopes(), Is.Empty);
            Assert.That(view.PlaceAt(session, new Vector2(4.38f, 3), .2f), Is.True);
            var rope = session.Selected.GetComponent<MapRopeHandle>();
            Assert.That(rope.Target, Is.SameAs(target));
            Assert.That(rope.Connection.x, Is.EqualTo(4.325f).Within(.00001f));
            Assert.That(rope.Anchor, Is.EqualTo(floor));
            Assert.That(view.PlaceAt(session, floor, .2f), Is.False, "연결을 마치면 선택 모드로 돌아갑니다.");
            Assert.That(session.Save(), Is.True, session.Status);
            Assert.That(map.ToMatchArena().GraphRopeCount, Is.EqualTo(1));
        }

        [Test]
        public void CutPreservesIdentityUndoRedoAndSavedVertices()
        {
            session.AddTerrain(new Vector2(0, 3));
            var handle = session.Selected.GetComponent<MapBoxHandle>();
            var before = handle.Read();
            var a = new Vector2(0, 3.5f);
            var b = new Vector2(1, 3);
            Assert.That(session.Cut(handle, a, a, true), Is.False);
            Assert.That(handle.Read(), Is.EqualTo(before));
            Assert.That(session.Cut(handle, a, b, true), Is.True, session.Status);
            var cut = handle.Read();
            Assert.That(cut.vertices.Length, Is.EqualTo(3));
            Assert.That(cut.id, Is.EqualTo(before.id));
            session.UndoEdit();
            Assert.That(handle.Read(), Is.EqualTo(before));
            session.RedoEdit();
            Assert.That(handle.Read(), Is.EqualTo(cut));
            Assert.That(session.Save(), Is.True, session.Status);
            Assert.That(session.Load(map), Is.True, session.Status);
            Assert.That(authoring.ReadOrderedBoxes()[1], Is.EqualTo(cut));
        }
    }
}
