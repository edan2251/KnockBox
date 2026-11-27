using System.IO;
using Knockbox.EditorTools;
using Knockbox.Game.Maps;
using Knockbox.Presentation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Knockbox.Tests.EditMode
{
    public partial class MapWorkbenchSessionTests
    {
        [Test]
        public void FiveWholeMapPalettesKeepTheirSeedAndSeparateAllSixRoles()
        {
            foreach (var seed in new[] { Color.black, Color.gray, Color.white, Color.red, Color.blue, Color.yellow, Color.cyan })
            {
                var distinct = new System.Collections.Generic.HashSet<string>();
                for (int i = 0; i < 5; i++)
                {
                    var settings = MapWorkbenchView.SuggestPalette(seed, i);
                    Assert.That(settings.Validate(), Is.Empty);
                    Assert.IsTrue(settings.SameSettings(MapWorkbenchView.SuggestPalette(seed, i)));
                    var theme = settings.Resolve(authoring.palette, 0);
                    var roles = new[] { theme.gradientTop, theme.gradientBottom, theme.terrain, theme.prop,
                        theme.Highlight(authoring.palette), theme.Mote(authoring.palette) };
                    CollectionAssert.Contains(roles, seed);
                    Assert.That(new System.Collections.Generic.HashSet<Color32>(System.Array.ConvertAll(roles, c => (Color32)c)).Count, Is.EqualTo(6));
                    Assert.That(theme.terrain.grayscale, Is.GreaterThan(theme.prop.grayscale + .08f));
                    Assert.That(theme.prop.grayscale, Is.GreaterThan(theme.gradientTop.grayscale + .055f));
                    Assert.That(theme.gradientTop.grayscale, Is.GreaterThan(theme.gradientBottom.grayscale));
                    distinct.Add(theme.name);
                }
                Assert.That(distinct.Count, Is.EqualTo(5), "기준색 " + seed);
            }
        }

        [Test]
        public void ExistingCustomThemeUsesHighlightForMotesUntilASeparateColorIsSet()
        {
            var settings = new MapThemeSettings { mode = MapThemeMode.Custom, highlight = Color.green };
            var old = settings.Resolve(authoring.palette, 0);
            Assert.AreEqual(Color.green, old.Mote(authoring.palette));
            settings.separateMote = true;
            settings.mote = Color.red;
            var changed = settings.Resolve(authoring.palette, 0);
            Assert.AreNotEqual(old.name, changed.name);
            Assert.AreEqual(Color.green, changed.Highlight(authoring.palette));
            Assert.AreEqual(Color.red, changed.Mote(authoring.palette));
            settings.mote = Color.magenta;
            Assert.AreNotEqual(changed.name, settings.Resolve(authoring.palette, 0).name);
        }

        [Test]
        public void ThemePreviewUndoAndSaveOnlyWriteWhenRequested()
        {
            var before = File.ReadAllBytes(path);
            var oldSettings = session.CopyTheme();
            var ground = authoring.terrainRoot.GetComponentInChildren<SpriteRenderer>();
            var oldColor = ground.color;
            var revision = map.Revision;
            var geometry = map.ToArena().ComputeGeometryChecksum();
            var changed = new MapThemeSettings
            {
                mode = MapThemeMode.Custom, gradientTop = Color.cyan, gradientBottom = Color.black,
                terrain = Color.magenta, prop = Color.red, highlight = Color.green, gradientCurve = 1.7f
            };
            Assert.IsTrue(session.SetTheme(changed), session.Status);
            changed.terrain = Color.blue;
            Assert.AreEqual(Color.magenta, ground.color);
            Assert.IsTrue(oldSettings.SameSettings(map.Metadata().MapTheme));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
            Assert.AreEqual(revision, map.Revision);
            session.UndoEdit();
            Assert.IsFalse(session.Dirty);
            Assert.AreEqual(oldColor, ground.color);
            session.RedoEdit();
            Assert.AreEqual(Color.magenta, ground.color);
            Assert.IsTrue(session.Save(), session.Status);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var reopened = AssetDatabase.LoadAssetAtPath<MapDefinition>(path);
            var persisted = reopened.Metadata().ResolveTheme(authoring.palette);
            Assert.AreEqual(Color.magenta, persisted.terrain);
            Assert.AreEqual(Color.cyan, persisted.BackgroundAt(1));
            Assert.AreEqual(Color.black, persisted.BackgroundAt(0));
            Assert.AreEqual(Color.green, persisted.Highlight(authoring.palette));
            Assert.AreEqual(1.7f, persisted.gradientCurve);
            Assert.AreEqual(geometry, reopened.ToArena().ComputeGeometryChecksum());
            Assert.AreEqual(revision + 1, reopened.Revision);
            Assert.IsFalse(session.Dirty);
            session.UndoEdit();
            Assert.IsTrue(session.Dirty);
            Assert.AreEqual(oldColor, ground.color);
            Assert.AreEqual(Color.magenta, reopened.Metadata().ResolveTheme(authoring.palette).terrain);
            Assert.IsTrue(session.Save(), session.Status);
            Assert.IsTrue(oldSettings.SameSettings(map.Metadata().MapTheme));
            Assert.AreEqual(revision + 2, map.Revision);
        }

        [Test]
        public void ThemeOnProtectedMapSavesOnlyToChosenCopy()
        {
            string sourcePath = MapAuthoringOperations.ReferenceFolder + "CP5_Integrated_Trial.asset";
            var reference = AssetDatabase.LoadAssetAtPath<MapDefinition>(sourcePath);
            byte[] original = File.ReadAllBytes(sourcePath);
            string copyPath = folder + "/Theme_Copy.asset";
            session = new MapWorkbenchSession(authoring, () => true, () => copyPath);
            Assert.IsTrue(session.Load(reference), session.Status);
            string originalSettings = EditorJsonUtility.ToJson(reference);
            var changed = new MapThemeSettings { mode = MapThemeMode.Preset, preset = MapThemePreset.Sunset };
            Assert.IsTrue(session.SetTheme(changed), session.Status);
            Assert.IsFalse(session.Save());
            Assert.IsTrue(session.Dirty);
            Assert.IsTrue(session.SaveAs(), session.Status);
            Assert.IsFalse(session.Dirty);
            Assert.IsFalse(session.CanUndo);
            Assert.AreNotEqual(reference.Id, authoring.definition.Id);
            AssetDatabase.ImportAsset(copyPath, ImportAssetOptions.ForceUpdate);
            var copy = AssetDatabase.LoadAssetAtPath<MapDefinition>(copyPath);
            Assert.IsTrue(changed.SameSettings(copy.Metadata().MapTheme));
            Assert.AreEqual(originalSettings, EditorJsonUtility.ToJson(reference));
            CollectionAssert.AreEqual(original, File.ReadAllBytes(sourcePath));
        }

        [Test]
        public void ThemeConflictKeepsExternalFileAndLocalPalette()
        {
            var mine = new MapThemeSettings { mode = MapThemeMode.Preset, preset = MapThemePreset.Forest };
            var theirs = new MapThemeSettings { mode = MapThemeMode.Preset, preset = MapThemePreset.Violet };
            Assert.IsTrue(session.SetTheme(mine), session.Status);
            map.SetMapTheme(theirs);
            EditorUtility.SetDirty(map);
            AssetDatabase.SaveAssetIfDirty(map);
            var externalFile = File.ReadAllBytes(path);
            Assert.IsFalse(session.Save());
            Assert.IsTrue(session.Dirty);
            Assert.IsTrue(mine.SameSettings(session.CopyTheme()));
            CollectionAssert.AreEqual(externalFile, File.ReadAllBytes(path));
            Assert.IsTrue(theirs.SameSettings(map.Metadata().MapTheme));
        }
    }
}
