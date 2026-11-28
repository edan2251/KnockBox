using System;
using Knockbox.Game;
using Knockbox.Simulation;
using NUnit.Framework;

namespace Knockbox.Tests.EditMode
{
    /// <summary>CP2-1: 맵 파서와 맵 파일 검증.</summary>
    public class ArenaTests
    {
        [Test]
        public void AllMapFiles_PassValidation()
        {
            var names = ArenaFiles.ListNames();
            CollectionAssert.IsSupersetOf(names, new[] { "Brawl", "PropLab" });
            foreach (string name in names)
                Assert.DoesNotThrow(() => ArenaFiles.LoadByName(name), name);
        }

        [Test]
        public void Box_GeometryMatchesSpec()
        {
            var box = TestWorlds.Box;
            Assert.AreEqual(new Vec2(-12.5f, -8f), box.SpawnFoot0);
            Assert.AreEqual(new Vec2(12.5f, -8f), box.SpawnFoot1);

            bool pillar = false;
            for (int i = 0; i < box.BoxCount; i++)
            {
                var b = box.GetBox(i);
                pillar |= b.Kind == TerrainKind.Solid && b.MinX == -1f && b.MaxX == 1f && b.MinY == -8f && b.MaxY == -5f;
            }
            Assert.IsTrue(pillar, "가운데 기둥(-1..1, -8..-5)");
        }

        const string ValidGrid = @"
            ################################
            #..............................#
            #..............................#
            #..............................#
            #..............................#
            #..............................#
            #..............................#
            #..............................#
            #..............................#
            #..............................#
            #..............................#
            #..............................#
            #..............................#
            #..............................#
            #..............................#
            #..............................#
            #..1........................2..#
            ################################";

        [Test]
        public void ValidGrid_Parses() => Assert.DoesNotThrow(() => TestWorlds.Grid("Valid", ValidGrid));

        [TestCase("#..1....", "#..1.....", "행 길이")]
        [TestCase("#..............................#", "#.1............................#", "'1'이 둘 이상")]
        [TestCase("#..1....", "#..X....", "알 수 없는 문자")]
        [TestCase("#..1....", "#.......", "'1'과 '2'")]
        [TestCase("################################", "###############.################", "테두리")]
        public void InvalidGrid_ReportsError(string find, string replace, string fragment)
        {
            string grid = ReplaceFirst(ValidGrid, find, replace);
            var e = Assert.Throws<FormatException>(() => TestWorlds.Grid("Bad", grid));
            StringAssert.Contains(fragment, e.Message);
        }

        [Test]
        public void WrongRowCount_ReportsError()
        {
            string grid = ReplaceFirst(ValidGrid, "#..............................#", "");
            var e = Assert.Throws<FormatException>(() => TestWorlds.Grid("Bad", grid));
            StringAssert.Contains("행 수", e.Message);
        }

        static string ReplaceFirst(string text, string find, string replace)
        {
            int i = text.IndexOf(find, StringComparison.Ordinal);
            Assert.GreaterOrEqual(i, 0, find);
            return text.Substring(0, i) + replace + text.Substring(i + find.Length);
        }
    }
}
