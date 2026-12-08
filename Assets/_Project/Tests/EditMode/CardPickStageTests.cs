using System.Collections.Generic;
using System.Linq;
using Knockbox.EditorTools;
using Knockbox.Game.Cards;
using Knockbox.Game.Maps;
using Knockbox.Game.UI;
using Knockbox.Presentation;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Knockbox.Tests.EditMode
{
    /// <summary>모놀리스 카드 선택 1단계: 카드 표시 목록 규칙, 미등록 선택 맵, 좌우 배치, 표면 템플릿.</summary>
    public class CardPickStageTests
    {
        const string CatalogPath = "Assets/_Project/Data/Cards/CardFaceCatalog.asset";
        const string StagePath = "Assets/_Project/Data/Maps/CardPick/CardPick_Stage.asset";
        const string GameMapsPath = "Assets/_Project/Data/Maps/GameMaps.asset";

        static SimConfig CardConfig()
        {
            var original = new SimConfig(BrawlParams.Movement(MovementParams.Default), BrawlParams.Match(MatchParams.Default),
                BrawlParams.Combat(CombatParams.Default, combinedAttackInput: true, revisedBalance: true), RuleSet.Brawl);
            return CardCollectionRules.Apply(original);
        }

        static CardFaceCatalog Catalog => AssetDatabase.LoadAssetAtPath<CardFaceCatalog>(CatalogPath);

        [Test]
        public void CardFaces_CoverEveryCurrentCard_WithinLineRules_AndMarkPlaceholderText()
        {
            var catalog = Catalog;
            Assert.NotNull(catalog);
            Assert.That(catalog.Validate(), Is.Empty);
            var config = CardConfig();
            Assert.AreEqual(CardCollectionRules.CardCount, config.Augments.Length);
            foreach (var card in config.Augments)
            {
                Assert.IsTrue(catalog.TryGet(card.Id, out var face), "표시 목록에 없는 카드: " + card.Id);
                Assert.AreEqual(card.Name, face.title, "모놀리스 이름은 기존 카드 이름과 같아야 함");
                Assert.IsTrue(face.placeholder, "효과가 없는 동안은 시험용 문구");
                StringAssert.Contains(CardFaceCatalog.PlaceholderMark, face.description);
                Assert.IsNull(face.iconSprite, "아이콘 아트 칸은 비워 둔다(도형 조합 사용)");
                Assert.LessOrEqual(face.DescriptionLines().Length, CardFaceCatalog.DescriptionMaxLines);
                Assert.That(face.DescriptionLines().Max(l => l.Length), Is.LessThanOrEqualTo(CardFaceCatalog.LineMaxChars));
            }
            var polarities = catalog.Faces.SelectMany(f => f.effects).Select(e => e.polarity).Distinct().ToArray();
            CollectionAssert.IsSubsetOf(new[] { CardLinePolarity.Positive, CardLinePolarity.Negative, CardLinePolarity.Neutral }, polarities,
                "레이아웃 시험 문구는 세 가지 색을 모두 보여 준다");
        }

        [Test]
        public void PowerCardFaces_CoverEveryPowerCard_WithUpgradeLinesExceptUnique()
        {
            var catalog = Catalog;
            var combat = BrawlParams.Combat(CombatParams.Default, combinedAttackInput: true, revisedBalance: true);
            var power = CardCollectionRules.Apply(new SimConfig(BrawlParams.Movement(MovementParams.Default), BrawlParams.Match(MatchParams.Default), combat, RuleSet.Brawl),
                cardDraft: true, powerCards: true);
            Assert.AreEqual(8, power.Augments.Length);
            foreach (var card in power.Augments)
            {
                Assert.IsTrue(catalog.TryGet(card.Id, out var face), "표시 목록에 없는 파워업 카드: " + card.Id);
                Assert.AreEqual(card.Name, face.title, "모놀리스 이름은 카드 이름과 같아야 함");
                Assert.That(CardFaceCatalog.Validate(face), Is.Empty);
                Assert.Greater(face.effects.Length, 0, card.Name + " 효과 줄");
                // 중복 불가 카드(투척 점멸)는 다시 나오지 않으므로 강화 줄이 없다.
                Assert.AreEqual(!card.Unique, (face.upgradeEffects?.Length ?? 0) > 0, card.Name + " 강화 줄");
                Assert.IsTrue(Localization.Has(card.Name), card.Name + " 번역");
            }
            var bad = new CardFace { cardId = 1, title = "이름", description = "설명",
                effects = new[] { new CardEffectLine { text = "효과" } },
                upgradeEffects = new[] { new CardEffectLine { text = new string('가', CardFaceCatalog.LineMaxChars + 1) } } };
            Assert.That(CardFaceCatalog.Validate(bad), Is.Not.Empty, "강화 줄도 줄당 글자 수 규칙");
            Assert.AreSame(bad.effects, CardFaceCatalog.ShownEffects(bad, false));
            Assert.AreSame(bad.upgradeEffects, CardFaceCatalog.ShownEffects(bad, true));
            bad.upgradeEffects = null;
            Assert.AreSame(bad.effects, CardFaceCatalog.ShownEffects(bad, true), "강화 줄이 없으면 효과 줄");
        }

        [Test]
        public void CardFaceRules_RejectLongLines_TooManyLines_AndUnmarkedPlaceholder()
        {
            var ok = new CardFace { cardId = 1, title = "이름", description = "임시 설명", placeholder = true,
                effects = new[] { new CardEffectLine { text = "줄", polarity = CardLinePolarity.Positive } } };
            Assert.That(CardFaceCatalog.Validate(ok), Is.Empty);
            var longLine = ok; longLine.description = "임시 " + new string('가', CardFaceCatalog.LineMaxChars);
            Assert.That(CardFaceCatalog.Validate(longLine), Is.Not.Empty);
            var manyLines = ok; manyLines.description = "임시\n둘\n셋\n넷";
            Assert.That(CardFaceCatalog.Validate(manyLines), Is.Not.Empty);
            var manyEffects = ok; manyEffects.effects = Enumerable.Repeat(new CardEffectLine { text = "줄" }, CardFaceCatalog.EffectMaxLines + 1).ToArray();
            Assert.That(CardFaceCatalog.Validate(manyEffects), Is.Not.Empty);
            var longTitle = ok; longTitle.title = new string('가', CardFaceCatalog.TitleMaxChars + 1);
            Assert.That(CardFaceCatalog.Validate(longTitle), Is.Not.Empty);
            var unmarked = ok; unmarked.description = "설명";
            Assert.That(CardFaceCatalog.Validate(unmarked), Is.Not.Empty);
            var seen = new System.Collections.Generic.HashSet<int>();
            Assert.That(CardFaceCatalog.Validate(ok, seen), Is.Empty);
            Assert.That(CardFaceCatalog.Validate(ok, seen), Is.Not.Empty, "카드 Id 중복");
        }

        [Test]
        public void StageMap_IsUnregisteredRewardMap_FloorOnlyTerrain_ThreeSteles_AndLoserStand()
        {
            var stage = AssetDatabase.LoadAssetAtPath<MapDefinition>(StagePath);
            Assert.NotNull(stage);
            Assert.IsTrue(stage.IsRewardMap);
            Assert.That(stage.Validate(), Is.Empty);
            var arena = stage.ToArena();
            Assert.AreEqual(0, arena.PropCount);
            var maps = AssetDatabase.LoadAssetAtPath<MapCatalog>(GameMapsPath);
            Assert.IsNull(maps.Find(stage.MatchName), "선택 맵은 GameMaps에 등록하지 않는다");
            Assert.IsFalse(maps.Maps.Contains(stage));
            Assert.IsFalse(maps.CreateRotation().Any(a => a.Name == stage.MatchName), "맵 순환·온라인 목록에 들어가지 않는다");
            // 지형은 바닥 하나뿐이고, 비석은 별도 목록(맵 편집기 상자를 크기 조절·두점자르기한 볼록 다각형)이다.
            Assert.AreEqual(1, arena.BoxCount, "비석은 지형(ToArena)에 들어가지 않는다");
            Assert.AreEqual(MapDefinition.RewardSteleCount, stage.SteleCount);
            var steles = Enumerable.Range(0, stage.SteleCount).Select(stage.Stele).ToArray();
            var heights = new List<float>();
            for (int i = 0; i < steles.Length; i++)
            {
                var outline = steles[i].vertices; var b = steles[i].Bounds;
                if (i > 0) Assert.Less(steles[i - 1].Bounds.center.x, b.center.x, "왼쪽부터 선택지 순서로 저장");
                Assert.DoesNotThrow(() => new ConvexPolygon(outline.Select(p => new Vec2(p.x, p.y)).ToArray()));
                float bottomWidth = HalfSpan(outline, b.yMin + .01f), topWidth = HalfSpan(outline, b.yMax - 1.5f);
                Assert.Less(topWidth, bottomWidth - .2f, "옆변이 위로 갈수록 안쪽으로 기우는 사다리꼴");
                Assert.AreEqual(2, outline.Count(p => Mathf.Abs(p.y - b.yMin) < 1e-4f), "바닥에 평평하게 선다");
                Assert.AreEqual(-9f, b.yMin, 1e-4f, "바닥 위에 선다");
                heights.Add(b.height);
            }
            Assert.That(heights[1], Is.GreaterThan(heights[0]).And.GreaterThan(heights[2]), "가운데가 가장 높다");
            Assert.That(heights.Min() / 19.4f, Is.GreaterThan(.74f)); Assert.That(heights.Max() / 19.4f, Is.LessThan(.86f));
            Assert.AreNotEqual(steles[1].Bounds.xMin - steles[0].Bounds.xMax, steles[2].Bounds.xMin - steles[1].Bounds.xMax, "간격에 작은 차이");
            // 패자 자리(P1 배치)는 비석 반대편. P2가 고르면 좌우를 뒤집는다.
            Assert.IsTrue(steles.All(st => st.Bounds.xMin > stage.LoserStand.x + 8), "비석은 패자의 반대편");
            Assert.AreEqual(1, CardPickLayout.FacingToward(stage.LoserStand.x, steles[1].Bounds.center.x, 0), "P1은 오른쪽 비석을 본다");
            Assert.AreEqual(-1, CardPickLayout.FacingToward(stage.LoserStand.x, steles[1].Bounds.center.x, 1));
            Assert.NotNull(stage.Reward);
            Assert.AreEqual(.3f, stage.Reward.depthDarken, 1e-5f);
        }

        [Test]
        public void RewardData_StaysOutOfGeometryChecksum_AndValidationRejectsBadSteles()
        {
            var stage = Object.Instantiate(AssetDatabase.LoadAssetAtPath<MapDefinition>(StagePath));
            try
            {
                uint before = stage.ToArena().ComputeChecksum();
                var steles = Enumerable.Range(0, stage.SteleCount).Select(stage.Stele).ToArray();
                var moved = steles.Select(st => st.Copy()).ToArray();
                for (int k = 0; k < moved[2].vertices.Length; k++) moved[2].vertices[k].y = moved[2].vertices[k].y > -8 ? moved[2].vertices[k].y + 1 : moved[2].vertices[k].y;
                stage.SaveReward(true, moved, stage.LoserStand);
                stage.Reward.depthDarken = .5f;
                Assert.That(stage.Validate(), Is.Empty);
                Assert.AreEqual(before, stage.ToArena().ComputeChecksum(), "비석·장면 값은 지형 체크섬에 들어가지 않는다");
                stage.SaveReward(true, steles.Take(2).ToArray(), stage.LoserStand);
                Assert.That(stage.Validate(), Has.Some.Contains("3개"));
                var floating = steles.Select(st => st.Copy()).ToArray();
                for (int k = 0; k < floating[1].vertices.Length; k++) floating[1].vertices[k].y += .5f;
                stage.SaveReward(true, floating, stage.LoserStand);
                Assert.That(stage.Validate(), Has.Some.Contains("바닥"));
                var overlap = steles.Select(st => st.Copy()).ToArray();
                for (int k = 0; k < overlap[1].vertices.Length; k++) overlap[1].vertices[k].x -= 4;
                stage.SaveReward(true, overlap, stage.LoserStand);
                Assert.That(stage.Validate(), Has.Some.Contains("다른 비석"));
                stage.SaveReward(true, steles, new Vector2(steles[0].Bounds.center.x, -9));
                Assert.That(stage.Validate(), Has.Some.Contains("패자 자리"));
                stage.SaveReward(false, steles, stage.LoserStand);
                Assert.That(stage.Validate(), Is.Empty, "보상 맵이 아니면 비석 규칙을 보지 않는다");
            }
            finally { Object.DestroyImmediate(stage); }
        }

        [Test]
        public void MapAuthoring_LoadsStelesAsBoxHandles_DraftsRewardEdits_AndPreviewsMonoliths()
        {
            // 맵 편집 동작은 Undo 기록을 남기므로, 열린 씬이 아니라 버리는 새 씬에서 검사한다(검사 실행기가 끝나면 원래 씬을 되돌린다).
            // 맵 편집 동작은 Undo 기록을 남긴다. 씬을 바꾸지 않고 만든 뒤, 끝에 그 오브젝트들의 Undo 기록을 지우고 직접 지운다
            // (Undo 기록이 남으면 검사 실행기가 끝에 Undo를 되돌릴 때 열린 씬에 되살아난다).
            var definition = Object.Instantiate(AssetDatabase.LoadAssetAtPath<MapDefinition>(StagePath));
            MapAuthoring a = null;
            var palette = ScriptableObject.CreateInstance<PaletteAsset>();
            try
            {
                a = new GameObject("Reward_Authoring_Probe").AddComponent<MapAuthoring>();
                a.definition = definition; a.palette = palette;
                a.shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
                a.terrainRoot = new GameObject("Terrain").transform; a.terrainRoot.SetParent(a.transform, false);
                a.spawn0 = new GameObject("P1").transform; a.spawn0.SetParent(a.transform, false);
                a.spawn1 = new GameObject("P2").transform; a.spawn1.SetParent(a.transform, false);
                MapAuthoringOperations.Open(a);
                Assert.IsTrue(a.LoadedReward);
                Assert.AreEqual(1, a.terrainRoot.GetComponentsInChildren<MapBoxHandle>().Length, "지형은 바닥만");
                var handles = a.RewardHandles();
                Assert.AreEqual(3, handles.Length);
                Assert.IsTrue(handles.All(h => h.IsRewardStele && h.name.StartsWith("Reward_Stele_")));
                Assert.AreEqual(definition.LoserStand, (Vector2)a.rewardStand.position);
                Assert.That(a.ValidatePlacement(), Is.Empty);
                var draft = MapAuthoringOperations.Draft(a);
                try { Assert.IsTrue(draft.SameReward(definition), "그대로 저장하면 비석 값이 정확히 같다"); }
                finally { Object.DestroyImmediate(draft); }
                // 비석을 옮기면 맵 저장 대상이 되지만 지형 체크섬은 그대로다.
                handles.First(h => h.Order == 1).transform.localPosition += new Vector3(.25f, 0, 0);
                draft = MapAuthoringOperations.Draft(a);
                try
                {
                    Assert.IsFalse(draft.SameReward(definition));
                    Assert.That(draft.Validate(), Is.Empty);
                    Assert.AreEqual(definition.ToArena().ComputeChecksum(), draft.ToArena().ComputeChecksum());
                }
                finally { Object.DestroyImmediate(draft); }
                MapRewardPreview.Refresh(a, true);
                Assert.AreEqual(3, MapRewardPreview.Count(a));
                for (int i = 0; i < 3; i++)
                {
                    var view = MapRewardPreview.View(a, i);
                    Assert.AreEqual(HideFlags.HideAndDontSave, view.gameObject.hideFlags, "미리보기는 저장하지 않는다");
                    Assert.IsTrue(view.UsesAuthoredOutline);
                    Assert.IsNotEmpty(view.Title.text, "샘플 카드");
                    Assert.Greater(view.transform.position.x, definition.LoserStand.x + 8, "P1 배치: 비석은 패자 오른쪽");
                }
                a.rewardPreviewMirror = true; a.rewardPreviewHover = 1;
                MapRewardPreview.Refresh(a, false);
                Assert.IsTrue(Enumerable.Range(0, 3).All(i => MapRewardPreview.View(a, i).transform.position.x < -definition.LoserStand.x - 8), "P2 반전 미리보기");
                MapRewardPreview.ClearAll();
                Assert.AreEqual(0, MapRewardPreview.Count(a));
            }
            finally
            {
                MapRewardPreview.ClearAll();
                if (a != null)
                {
                    foreach (var t in a.GetComponentsInChildren<Transform>(true))
                    {
                        foreach (var c in t.GetComponents<Component>()) if (c != null) Undo.ClearUndo(c);
                        Undo.ClearUndo(t.gameObject);
                    }
                    Object.DestroyImmediate(a.gameObject);
                }
                Object.DestroyImmediate(definition); Object.DestroyImmediate(palette);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RoundBrightness_RestoresBodyAndGlowAtFullLightOrStageRebuild(bool rebuildDuringFade)
        {
            var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            var bodyMaterial = new Material(shapes.unlitMaterial);
            var body = new GameObject("Brightness_Fighter").AddComponent<MeshRenderer>();
            var glow = new GameObject("Glow").AddComponent<SpriteRenderer>();
            glow.transform.SetParent(body.transform, false);
            body.sharedMaterial = bodyMaterial;
            glow.sharedMaterial = shapes.unlitMaterial;
            var brightness = new WorldRendererBrightness();
            try
            {
                brightness.Rebuild(body.transform);
                brightness.SetBrightness(.65f);
                const float almostFull = .9999995f;
                brightness.SetBrightness(almostFull);
                Assert.AreNotSame(bodyMaterial, body.sharedMaterial);
                Assert.AreNotSame(shapes.unlitMaterial, glow.sharedMaterial);

                if (rebuildDuringFade) brightness.Rebuild(body.transform);
                else brightness.SetBrightness(1f);
                Assert.AreEqual(1f, brightness.Brightness);
                Assert.AreSame(bodyMaterial, body.sharedMaterial);
                Assert.AreSame(shapes.unlitMaterial, glow.sharedMaterial);

                brightness.SetBrightness(almostFull);
                Assert.AreEqual(almostFull, brightness.Brightness);
                Assert.AreNotSame(bodyMaterial, body.sharedMaterial);
                brightness.Rebuild(body.transform);
                Assert.AreSame(bodyMaterial, body.sharedMaterial);
                Assert.AreSame(shapes.unlitMaterial, glow.sharedMaterial);
            }
            finally
            {
                brightness.Dispose();
                Object.DestroyImmediate(body.gameObject);
                Object.DestroyImmediate(bodyMaterial);
            }
        }

        [Test]
        public void RoundBrightness_DisposeRestoresOnlySlotsStillUsingTemporaryMaterials()
        {
            var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            var original = shapes.unlitMaterial;
            var replacement = new Material(original);
            var renderer = new GameObject("Brightness_Slots").AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] { original, replacement };
            var brightness = new WorldRendererBrightness();
            try
            {
                brightness.Rebuild(renderer.transform);
                brightness.SetBrightness(.65f);
                var temporary = renderer.sharedMaterial;
                brightness.SetBrightness(1f);
                // 무대가 새로 지정한 재질과 이전 임시 재질이 같은 렌더러에 남은 경우.
                renderer.sharedMaterials = new[] { replacement, temporary };
                brightness.Dispose();
                CollectionAssert.AreEqual(new[] { replacement, original }, renderer.sharedMaterials);
                Assert.IsTrue(temporary == null);
            }
            finally
            {
                brightness.Dispose();
                Object.DestroyImmediate(renderer.gameObject);
                Object.DestroyImmediate(replacement);
            }
        }

        [Test]
        public void Entrance_TallestFirst_CoveredInPlayerColor_LightFadesThenSnapsOn_AndSettlesBeforeAutoPick()
        {
            var settings = new RewardStageSettings();
            var e = new CardPickEntrance(settings);
            const float height = 15f;
            // 솟는 순서: 큰(높은) 비석이 먼저, 높이가 같으면 패자에게 가까운 것.
            Assert.IsTrue(CardPickLayout.RisesBefore(16, 20, 1, 15, 5, 0), "높은 비석이 먼저");
            Assert.IsTrue(CardPickLayout.RisesBefore(15, 5, 2, 15, 20, 0), "높이가 같으면 가까운 것");
            Assert.IsFalse(CardPickLayout.RisesBefore(15, 5, 0, 15.5f, 30, 1));
            // 시간표: 패자 착지 → 비석 차례(0이 먼저) → 쾅 → 각자 바로 색이 걷힘. 마지막 비석이 선 뒤 조명·선택 중 표시·조작 가능.
            Assert.Less(e.LoserLandAt, e.RumbleAt(0));
            for (int k = 0; k < 3; k++)
            {
                Assert.Less(e.RumbleAt(k), e.EmergeAt(k)); Assert.Less(e.EmergeAt(k), e.LandAt(k)); Assert.Less(e.LandAt(k), e.RevealedAt(k));
                if (k > 0) Assert.Less(e.LandAt(k - 1), e.LandAt(k), "차례로 조금씩 어긋나게");
            }
            Assert.Greater(e.LightAt(3), e.LandAt(2), "조명은 비석이 다 선 뒤에 켜진다");
            Assert.AreEqual(e.LightAt(3), e.SettledAt(3)); Assert.AreEqual(e.LightAt(3), e.BannerAt(3));
            Assert.Less(e.SettledAt(3), 120f / SimConfig.TickRate, "연습 상대 자동 선택(120틱)보다 먼저 조작 가능");
            // 조작이 열리는 순간 마지막 비석의 색은 아직 걷히는 중이다. 연습 치트 0번(선택 시간 멈춤)은 FinishedAt 뒤에만 붙잡는다
            // (2026-12-06: 조작이 열리자마자 붙잡아 비석이 반쯤 차오른 채 굳었다, DebugHotkeys.PickTimerHoldReady).
            Assert.Less(e.SettledAt(3), e.RevealedAt(2), "조작이 열려도 마지막 비석은 아직 색이 걷히는 중");
            Assert.GreaterOrEqual(e.FinishedAt(3), e.RevealedAt(2), "진입 끝은 마지막 비석이 다 드러난 뒤");
            Assert.AreEqual(0, e.Monolith(e.FinishedAt(3), 2, height).energy, "진입이 끝나면 플레이어 색이 남지 않는다");
            Assert.GreaterOrEqual(e.FinishedAt(3), e.LightAt(3) + BackgroundView.RoundLightPulseSeconds, "조명 펄스도 끝난 뒤");
            Assert.Greater(e.GrindBeats, 3, "솟는 동안 여러 번 갈린다");
            // 조명: 직전 KO 퇴장에서 이미 꺼졌으므로 처음부터 어둡고(켜졌다 꺼지는 깜빡임 없음), 비석이 다 선 뒤 한 번에 켜진다.
            Assert.AreEqual(0, e.Light(0, 3, out float noPulse), 1e-4f, "선택 맵은 어두운 채 나타난다"); Assert.Less(noPulse, 0);
            // 퇴장: 배경이 보일 때 조명이 먼저 서서히 꺼진다(이징, 중간 값이 있다).
            Assert.AreEqual(1, CardPickEntrance.ExitLight(0), 1e-4f);
            Assert.That(CardPickEntrance.ExitLight(.27f), Is.GreaterThan(.1f).And.LessThan(.9f));
            Assert.AreEqual(0, CardPickEntrance.ExitLight(.6f), 1e-4f);
            // 일반 라운드: KO 퇴장 중 서서히 꺼지고, 라운드 사이·재구성 동안 꺼져 있다가 GO에서 켜진다.
            Assert.AreEqual(1, FrontendView.RoundLight(MatchPhase.KO, true, 1f, 0), 1e-4f);
            Assert.That(FrontendView.RoundLight(MatchPhase.KO, true, 1f, .27f), Is.GreaterThan(.1f).And.LessThan(.9f));
            Assert.AreEqual(0, FrontendView.RoundLight(MatchPhase.KO, true, 1f, .6f), 1e-4f, "옛 배경이 다 꺼지기 전에 조명이 먼저 꺼진다");
            Assert.AreEqual(0, FrontendView.RoundLight(MatchPhase.RoundTransition, true, 1f, 1));
            Assert.AreEqual(0, FrontendView.RoundLight(MatchPhase.Countdown, true, 0f, 0), "맵이 들어오기 전에는 조명이 꺼져 있다");
            Assert.That(FrontendView.RoundLight(MatchPhase.Countdown, true, .45f, 0), Is.InRange(.49f, .51f));
            Assert.AreEqual(1, FrontendView.RoundLight(MatchPhase.Countdown, true, .94f, 0), "벽이 자리 잡을 때 조명이 안정된다");
            Assert.AreEqual(0, e.Light(e.LightAt(3) - .01f, 3, out _), 1e-4f, "비석이 다 설 때까지 어둡다");
            Assert.AreEqual(1, e.Light(e.LightAt(3), 3, out float pulse), 1e-4f, "팍 켜진다"); Assert.AreEqual(0, pulse, 1e-4f);
            // 등장부터 플레이어 색으로 다 덮여 있고 내용은 비어 있다.
            for (float t = e.RumbleAt(0); t < e.LandAt(0); t += .01f)
            {
                var pose = e.Monolith(t, 0, height);
                Assert.AreEqual(1, pose.energy, "솟는 동안 플레이어 색으로 다 덮여 있다");
                Assert.IsTrue(float.IsPositiveInfinity(pose.contentFront));
            }
            Assert.Less(e.Monolith(0, 0, height).offsetY + height, 0, "시작 전에는 땅속");
            Assert.Less(e.Monolith(e.RumbleAt(2) - .01f, 2, height).offsetY + height, 0, "차례가 오기 전에는 숨김");
            // 솟음: 처음에 세게(감속 이징), 떨림, 바닥 위로 튀지 않음.
            float start = e.Monolith(e.EmergeAt(0) + .001f, 0, height).offsetY;
            float third = e.Monolith(Mathf.Lerp(e.EmergeAt(0), e.LandAt(0), .33f), 0, height).offsetY;
            Assert.Greater((third - start) / -start, .5f);
            float maxJitter = 0, maxOffset = float.MinValue;
            for (float t = e.EmergeAt(0); t < e.LandAt(0); t += .004f)
            {
                var pose = e.Monolith(t, 0, height);
                maxJitter = Mathf.Max(maxJitter, Mathf.Abs(pose.jitterX)); maxOffset = Mathf.Max(maxOffset, pose.offsetY);
            }
            Assert.Greater(maxJitter, .02f, "갈리며 떨린다");
            Assert.LessOrEqual(maxOffset, .001f, "무거운 돌: 바닥 위로 튀어 오르지 않는다");
            float sink = 0;
            for (float t = e.LandAt(0); t < e.LandAt(0) + .2f; t += .004f) { var pose = e.Monolith(t, 0, height); sink = Mathf.Min(sink, pose.offsetY); Assert.LessOrEqual(pose.offsetY, 1e-4f); }
            Assert.Less(sink, -.03f, "쾅: 살짝 주저앉는다");
            // 멈추자마자 위에서 아래로 걷히며 걷힌 자리부터 내용이 보인다.
            var receding = e.Monolith(Mathf.Lerp(e.LandAt(0), e.RevealedAt(0), .5f), 0, height);
            Assert.That(receding.energy, Is.GreaterThan(0).And.LessThan(1));
            Assert.AreEqual(receding.energy * height, receding.contentFront, 1e-3f);
            var rest = e.Monolith(e.FinishedAt(3), 0, height);
            Assert.AreEqual(0, rest.offsetY, 1e-4f); Assert.AreEqual(0, rest.jitterX, 1e-4f); Assert.AreEqual(0, rest.energy);
            Assert.IsTrue(float.IsNegativeInfinity(rest.contentFront));
            // 패자는 떨어지기 전 숨김, 떨어질수록 빨라진다(가속 이징), 착지 뒤 바닥.
            Assert.IsFalse(e.Loser(settings.loserDropAt - .01f, out _, out _));
            e.Loser(Mathf.Lerp(settings.loserDropAt, e.LoserLandAt, .3f), out float h1, out float v1);
            e.Loser(Mathf.Lerp(settings.loserDropAt, e.LoserLandAt, .8f), out float h2, out float v2);
            Assert.Greater(h1, h2); Assert.Less(v2, v1);
            Assert.IsTrue(e.Loser(e.LoserLandAt, out float h3, out _)); Assert.AreEqual(0, h3, 1e-4f);
            // 선택 중 표시는 조명과 함께 오버슈트하며 튀어나온다.
            Assert.AreEqual(Vector2.zero, e.Banner(e.BannerAt(3) - .01f, 3));
            float biggest = 0;
            for (float t = e.BannerAt(3); t < e.BannerAt(3) + .5f; t += .005f) biggest = Mathf.Max(biggest, e.Banner(t, 3).x);
            Assert.Greater(biggest, 1.05f);
            Assert.AreEqual(1, e.Banner(e.BannerAt(3) + 1, 3).y, 1e-4f);
            Assert.AreEqual(1, FrontendMotion.OutBack(1), 1e-5f); Assert.Greater(FrontendMotion.OutBack(.8f), 1);
        }

        [Test]
        public void Confirm_ClickSurgeFill_SlingshotOntoTop_ReboundJump_PerSteleTiming_SinkAndLand()
        {
            Assert.AreEqual(144, CardPickStageTestsHold());
            float available = CardCollectionRules.LongPickHoldTicks / (float)SimConfig.TickRate - CardPickStage.ExitSeconds;
            var stage = AssetDatabase.LoadAssetAtPath<MapDefinition>(StagePath);
            var stand = stage.LoserStand; const float floor = -9;
            float previousFlight = 0;
            // 보상 맵의 비석 셋(가까운 것부터) 모두: 퇴장 전에 끝나고, 멀수록 오래 날며, 재도약 꼭대기는 화면 안이다.
            for (int i = 0; i < stage.SteleCount; i++)
            {
                var bounds = stage.Stele(i).Bounds;
                var top = new Vector2(bounds.center.x, bounds.yMax);
                var c = new CardPickConfirm(available, stand, top, floor, bounds.height);
                string who = "비석 " + (i + 1);
                Assert.Greater(c.Scale, .95f, who + ": 서두르지 않도록 거의 줄이지 않는다");
                Assert.LessOrEqual(c.AbsorbedTime, available + 1e-3f, who + ": 흡수까지 퇴장 전에 끝난다");
                float flight = c.TopLandTime - c.LaunchTime;
                Assert.GreaterOrEqual(flight, .5f * c.Scale - 1e-4f); Assert.Greater(flight, previousFlight, who + ": 멀수록 오래 난다");
                previousFlight = flight;
                Assert.LessOrEqual(c.HopTime - c.TopLandTime, .06f, who + ": 꼭대기에 닿자마자 반동으로 다시 뛴다");
                Assert.LessOrEqual(c.HopApex, CardPickConfirm.HopLimit + 1e-4f, who + ": 재도약 꼭대기는 화면 안");
                Assert.GreaterOrEqual(c.HopApex - top.y, CardPickConfirm.HopMinHeight - 1e-4f, who + ": 재도약이 보일 만큼은 오른다");
                // 클릭 반응: 호버 빛이 빠지고, 첫 박동으로 절반 넘게 → 살짝 걸려 내려앉음 → 두 번째 박동으로 0.3초 안에 꽉 참 → 번쩍.
                Assert.AreEqual(1, c.ChosenLit(0), 1e-4f); Assert.AreEqual(0, c.ChosenLit(CardPickConfirm.LitFadeSeconds * c.Scale), 1e-4f, who + ": 클릭 직후 호버 빛이 빠진다");
                Assert.AreEqual(0, c.Cover(0), 1e-4f);
                float surge = c.Cover(CardPickConfirm.SurgeEnd * c.Scale), caught = c.Cover(CardPickConfirm.CatchEnd * c.Scale);
                Assert.Greater(surge, .5f, who + ": 첫 박동으로 빠르게 절반 넘게");
                Assert.Less(caught, surge, who + ": 살짝 걸려 내려앉는다(쫀득)");
                Assert.AreEqual(1, c.Cover(c.FilledTime), 1e-4f, who + ": 0.3초 안에 꽉 찬다");
                Assert.LessOrEqual(c.FilledTime, .31f); Assert.Less(c.FilledTime, c.LaunchTime, who + ": 발사 전에 이미 꽉 찬다");
                Assert.AreEqual(0, c.FillFlash(c.FilledTime - .01f)); Assert.Greater(c.FillFlash(c.FilledTime + .05f), .5f, who + ": 꽉 찬 순간 번쩍");
                Assert.AreEqual(0, c.FillFlash(c.FilledTime + .3f));
                float tremble = 0; for (float t = 0; t < c.FilledTime; t += .004f) tremble = Mathf.Max(tremble, Mathf.Abs(c.Tremble(t)));
                Assert.Greater(tremble, .03f, who + ": 클릭 반응으로 비석이 떤다"); Assert.AreEqual(0, c.Tremble(c.FilledTime + .1f), who + ": 꽉 차면 떨림이 멎는다");
                // 비행: 실제 포물선(위로 솟는 속도가 줄어듦, 옆으로 일정), 처음만 돌진 잔상.
                float[] vy = new float[4]; float[] xs = new float[4]; bool[] lunges = new bool[4];
                for (int k = 0; k < 4; k++)
                {
                    c.Fighter(Mathf.Lerp(c.LaunchTime, c.TopLandTime, (k + .5f) / 4), out var f, out var v, out float ch, out bool air, out bool lu);
                    Assert.IsTrue(air); Assert.Less(ch, 0); vy[k] = v.y; xs[k] = f.x; lunges[k] = lu;
                }
                for (int k = 1; k < 4; k++) Assert.Less(vy[k], vy[k - 1], who + ": 중력");
                Assert.AreEqual(xs[1] - xs[0], xs[3] - xs[2], .02f, who + ": 옆으로 일정한 속도");
                Assert.IsTrue(lunges[0]); Assert.IsFalse(lunges[3], who + ": 잔상은 끝까지 남지 않는다");
                // 닿음 → 반동 재도약(충전 없음) → 내리찍기 → 쾅 → 슉 → 바닥 착지.
                c.Fighter(Mathf.Lerp(c.TopLandTime, c.HopTime, .5f), out var foot, out _, out float charge, out bool airborne, out _);
                Assert.AreEqual(top, foot); Assert.Less(charge, 0, who + ": 꼭대기에서는 충전하지 않는다");
                c.Fighter(c.HopTime + .03f, out foot, out var hop, out charge, out airborne, out bool lunge);
                Assert.IsTrue(airborne); Assert.IsFalse(lunge); Assert.Greater(hop.y, 5); Assert.AreEqual(top.x, foot.x, 1e-4f);
                c.Fighter(c.ImpactTime, out foot, out _, out _, out airborne, out _);
                Assert.IsFalse(airborne); Assert.AreEqual(top, foot, who + ": 쾅");
                Assert.AreEqual(c.Base(c.ImpactTime), c.Base(c.ImpactTime + c.HitstopSeconds * .9f), 1e-5f);
                Assert.LessOrEqual(c.Sink(c.FloorTime), -bounds.height - 1, who + ": 바닥 끝까지 박힌다");
                c.Fighter(c.FloorTime + .05f, out foot, out _, out _, out airborne, out _);
                Assert.AreEqual(floor, foot.y, 1e-4f, who + ": 바닥 착지");
                var hole = new Vector2(top.x, floor + .15f); var body = new Vector2(top.x, floor + .36f);
                Assert.IsFalse(c.Dot(0, c.FloorTime - .01f, hole, body, out _, out _));
                Assert.IsTrue(c.Dot(0, c.FloorTime + .05f, hole, body, out var burst, out _)); Assert.Greater(burst.y, hole.y + .3f);
                Assert.IsFalse(c.Dot(CardPickConfirm.DotCount - 1, c.AbsorbedTime + .01f, hole, body, out _, out _));
            }
            // 확정 대기가 짧은 모드(42틱)는 전체를 줄여 퇴장 전에 끝낸다.
            float shortHold = 42f / SimConfig.TickRate, shortExit = Mathf.Min(CardPickStage.ExitSeconds, shortHold * .5f);
            var quick = new CardPickConfirm(shortHold - shortExit, stand, new Vector2(13.5f, 6.5f), floor, 15.5f);
            Assert.Less(quick.Scale, 1);
            Assert.LessOrEqual(quick.AbsorbedTime, shortHold - shortExit + 1e-3f);
        }

        static int CardPickStageTestsHold() => CardConfig().Match.PickHoldTicks;

        [Test]
        public void FighterActionPose_MakesStatesTheGameDrawsAsLeftClickChargeAndLunge()
        {
            var config = CardConfig();
            var stand = new FighterState { Position = new Vec2(-13, -8.64f), Facing = 1, Grounded = true };
            // 충전: 경기 규칙상 돌진 가능한 충전이며, 진행도에 따라 충전 단계(외곽선 색·떨림)가 오른다.
            var start = FighterActionPose.Charge(stand, 0, config);
            var full = FighterActionPose.Charge(stand, 1, config);
            Assert.AreEqual(ActionState.Charge, start.Action);
            Assert.IsTrue(FighterCombat.IsLungeReady(start, config), "처음부터 충전 연출이 보이는 상태");
            Assert.AreEqual(3, FighterView.ChargeStage(full, config), "끝에서 최대 충전(깜박임)");
            Assert.Less(FighterView.ChargeStage(start, config), 3);
            Assert.AreEqual(stand.Position, full.Position); Assert.AreEqual(0, full.Velocity.X);
            // 돌진: 속도 방향을 보고, 돌진 공격성(잔상·위험색 계산)이 있다.
            var lunge = FighterActionPose.Lunge(stand, new Vector2(-30, 20));
            Assert.AreEqual(ActionState.Lunge, lunge.Action); Assert.AreEqual(-1, lunge.Facing); Assert.IsFalse(lunge.Grounded);
            Assert.Greater(FighterCombat.Aggression(lunge, config), 0);
            var e = FighterActionPose.LungeStart(0, lunge, Vector2.left, 30);
            Assert.AreEqual(SimEventType.LungeStart, e.Type); Assert.AreEqual(lunge.Position, e.Position);
        }

        [Test]
        public void Banner_TimerAlwaysVisible_PopsEachSecond_AndTurnsRedAndShakesWhenUrgent()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/CardPick/Pick_Banner.prefab");
            var banner = Object.Instantiate(prefab).GetComponent<CardPickBanner>();
            try
            {
                var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
                shapes.Activate();
                banner.Build(shapes, FrontendTheme.Load());
                var yellow = new Color(1, .83f, .4f);
                // 초가 막 바뀐 순간은 크게, 조금 뒤에는 원래 크기로(감속 이징).
                banner.Show(0, Vector2.zero, yellow, "P1 선택 중", 12, 11.99f, 0);
                Assert.IsTrue(banner.TimerVisible); Assert.AreEqual("12", banner.Timer.text);
                Assert.Greater(banner.TimerScale.x, 1.2f);
                Assert.AreEqual(yellow, banner.TimerColor, "여유 있을 때는 플레이어 색");
                banner.Show(0, Vector2.zero, yellow, "P1 선택 중", 12, 11.5f, .3f);
                Assert.AreEqual(1, banner.TimerScale.x, .02f);
                Assert.AreEqual(0, banner.Urgency(12));
                // 급할 때(5초 이하): 빨강, 흔들림, 더 크게 튄다. 1초에 가까울수록 급하다.
                Assert.Greater(banner.Urgency(1), banner.Urgency(5)); Assert.Greater(banner.Urgency(5), 0);
                banner.Show(0, Vector2.zero, yellow, "P1 선택 중", 3, 2.6f, .4f);
                var red = banner.TimerColor;
                Assert.Greater(red.r, red.g + .3f, "급하면 빨강");
                var a = banner.Timer.rectTransform.anchoredPosition;
                banner.Show(0, Vector2.zero, yellow, "P1 선택 중", 3, 2.6f, .43f);
                Assert.AreEqual(a, banner.Timer.rectTransform.anchoredPosition, "급해도 숫자 자리는 흔들리지 않는다");
                Assert.AreEqual(banner.Label.font, banner.Timer.font, "남은 초는 라벨과 같은 글꼴");
                // 급할 때는 심장 박동처럼 초가 바뀐 뒤 0.2초쯤 한 번 더 뛴다(여유 있을 때는 없음).
                banner.Show(0, Vector2.zero, yellow, "P1 선택 중", 3, 3 - .27f, 0);
                float urgentBeat = banner.TimerScale.x;
                banner.Show(0, Vector2.zero, yellow, "P1 선택 중", 12, 12 - .27f, 0);
                float calmBeat = banner.TimerScale.x;
                Assert.Greater(urgentBeat, calmBeat + .05f, "급할 때만 두 번째 박동");
                // 표시 전체가 떠다닌다(정지해 있지 않음).
                banner.Show(0, Vector2.zero, yellow, "P1 선택 중", 12, 11.5f, 0);
                float y0 = banner.transform.localPosition.y;
                banner.Show(0, Vector2.zero, yellow, "P1 선택 중", 12, 11.5f, .37f);
                Assert.Greater(Mathf.Abs(banner.transform.localPosition.y - y0), .05f, "위아래로 떠다닌다");
                banner.Show(0, Vector2.zero, yellow, "한 방 획득", -1);
                Assert.IsFalse(banner.TimerVisible);
            }
            finally { Object.DestroyImmediate(banner.gameObject); }
        }

        [Test]
        public void MonolithView_EntranceEnergyUsesPlayerColor_AndHidesContentUntilRevealed()
        {
            var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            shapes.Activate();
            var go = new GameObject("Monolith_entrance_test");
            try
            {
                var view = go.AddComponent<MonolithView>();
                view.Build(shapes, FrontendTheme.Load());
                Assert.IsTrue(Catalog.TryGet(CardCollectionRules.FirstCardId, out var face));
                view.Bind(face, shapes);
                var purple = new Color(.8f, .3f, 1f);
                // 빈 비석: 내용(이름·아이콘)이 보이지 않는다.
                view.SetEntrance(0, purple, float.PositiveInfinity);
                view.Present(0, 0, false);
                Assert.AreEqual(0, view.TitleColor.a, 1e-4f); Assert.AreEqual(0, view.ContentVisible(view.IconContentY));
                // 기운이 차면 발광이 플레이어 색이고, 아직 내용은 비어 있다.
                view.SetEntrance(1, purple, float.PositiveInfinity);
                view.Present(0, 0, false);
                Assert.That(view.GlowHeight, Is.GreaterThan(view.Height * .95f));
                Assert.AreEqual(purple.r, view.BodyGlowColor.r, 1e-3f); Assert.AreEqual(purple.b, view.BodyGlowColor.b, 1e-3f);
                Assert.AreEqual(0, view.TitleColor.a, 1e-4f);
                // 2026-12-06 사용자 요청: 기운이 찬 동안(등장·선택)에는 그림 영역(바탕·그늘·무늬)을 그리지 않는다.
                AssertIconBackgroundHidden(go, view, true);
                view.SetEntrance(0, purple, float.NegativeInfinity);
                view.Present(1, 0, false);
                AssertIconBackgroundHidden(go, view, false);
                view.SetEntrance(1, purple, float.PositiveInfinity);
                // 걷히는 중: 경계 위(아이콘)는 보이고 아래(패널)는 아직 안 보인다.
                float front = (view.PanelTop + view.IconContentY) * .5f;
                view.SetEntrance(front / view.Height, purple, front);
                view.Present(0, 1, false);
                Assert.Greater(view.ContentVisible(view.IconContentY), .9f); Assert.Less(view.ContentVisible(view.FaceBottom), .1f);
                // 다 드러나면 어두운(실루엣) 상태로 보인다.
                view.SetEntrance(0, purple, float.NegativeInfinity);
                view.Present(0, 1, false);
                Assert.AreEqual(1, view.TitleColor.a, 1e-4f);
                Assert.Less(view.TitleColor.r + view.TitleColor.g + view.TitleColor.b, 1.5f, "처음부터 어두운 카드 내용");
            }
            finally { Object.DestroyImmediate(go); }
        }

        static void AssertIconBackgroundHidden(GameObject go, MonolithView view, bool hidden)
        {
            foreach (var r in go.GetComponentsInChildren<SpriteRenderer>(true))
                if (r.name == "Icon_fill" || r.name == "Icon_shade")
                    Assert.AreEqual(!hidden, r.enabled, r.name + (hidden ? ": 기운이 찬 동안 그리지 않는다" : ": 켜진 비석은 그린다"));
            if (hidden) Assert.AreEqual(0, view.PatternCount, "기운이 찬 동안 무늬도 그리지 않는다");
            else Assert.Greater(view.PatternCount, 0);
        }

        static float HalfSpan(Vector2[] poly, float y)
        {
            float min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i < poly.Length; i++)
            {
                var p = poly[i]; var q = poly[(i + 1) % poly.Length];
                if ((p.y - y) * (q.y - y) > 0 || Mathf.Abs(q.y - p.y) < 1e-6f) continue;
                float x = p.x + (q.x - p.x) * ((y - p.y) / (q.y - p.y));
                min = Mathf.Min(min, x); max = Mathf.Max(max, x);
            }
            return max - min;
        }

        [Test]
        public void MonolithView_UsesEditorOutline_ForBodyFaceHitAndShadow()
        {
            var stage = AssetDatabase.LoadAssetAtPath<MapDefinition>(StagePath);
            var stele = stage.Stele(0);
            var local = CardPickLayout.LocalOutline(stele, out var origin);
            var bounds = stele.Bounds;
            Assert.AreEqual(bounds.yMin, origin.y, 1e-5f, "자리는 아랫변 가운데");
            var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            shapes.Activate();
            var go = new GameObject("Monolith_outline_test");
            try
            {
                var view = go.AddComponent<MonolithView>();
                view.Build(shapes, FrontendTheme.Load());
                view.SetOutline(local);
                Assert.IsTrue(view.UsesAuthoredOutline);
                Assert.AreEqual(bounds.width, view.Width, 1e-3f);
                Assert.AreEqual(bounds.height, view.Height, 1e-3f);
                CollectionAssert.AreEqual(local, view.Outline, "그림자 투영도 편집기 윤곽을 쓴다");
                Assert.That(view.HitArea.rect.height / MonolithView.CanvasUnitsPerWorld, Is.GreaterThanOrEqualTo(view.Height));
                Assert.That(view.PanelSlack, Is.GreaterThan(.2f));
                // 카드 면은 윤곽을 안쪽으로 줄인 모양이라 몸체 안에 있다.
                var body = new ConvexPolygon(view.Outline.Select(p => new Vec2(p.x, p.y)).ToArray());
                var face = MonolithView.ClipY(MonolithView.Offset(view.Outline, -.38f), view.FaceBottom, view.FaceTop);
                foreach (var p in face) Assert.IsTrue(body.Contains(new Vec2(p.x, p.y)));
                var mirrored = CardPickLayout.Mirror(local);
                Assert.DoesNotThrow(() => new ConvexPolygon(mirrored.Select(p => new Vec2(p.x, p.y)).ToArray()), "P2용 좌우 반전도 반시계 볼록 다각형");
                view.SetOutline(null);
                Assert.IsFalse(view.UsesAuthoredOutline, "윤곽을 비우면 기본 비석으로 돌아간다");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [TestCase(0)] [TestCase(1)]
        public void Layout_PutsMonolithsOppositePicker_AndKeepsLeftToRightOptionOrder(int picker)
        {
            var authored = new[] { new Vector3(2.6f, -9, 0), new Vector3(8.4f, -9, 0), new Vector3(14.2f, -9, 0) };
            var placed = authored.Select(p => CardPickLayout.Place(p, picker).x).ToArray();
            Assert.IsTrue(placed.All(x => picker == 0 ? x > 0 : x < 0), "모놀리스는 패자의 반대편");
            var options = new int[3];
            CardPickLayout.AssignOptions(placed, 3, options);
            CollectionAssert.AreEqual(picker == 0 ? new[] { 0, 1, 2 } : new[] { 2, 1, 0 }, options);
            CardPickLayout.AssignOptions(placed, 2, options);
            Assert.AreEqual(-1, options[2], "선택지보다 많은 모놀리스는 쓰지 않는다");
        }

        [Test]
        public void MonolithView_FillsTemplateFromCardData_AndColorsLinesByPolarity()
        {
            var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            shapes.Activate();
            var go = new GameObject("Monolith_test");
            try
            {
                var view = go.AddComponent<MonolithView>();
                view.Build(shapes, FrontendTheme.Load());
                Assert.IsTrue(view.Built);
                Catalog.TryGet(CardCollectionRules.FirstCardId, out var face);
                view.Bind(face, shapes);
                Assert.AreEqual(face.title, view.Title.text);
                Assert.AreEqual(face.description, view.Description.text);
                for (int i = 0; i < CardFaceCatalog.EffectMaxLines; i++)
                {
                    bool used = i < face.effects.Length;
                    Assert.AreEqual(used, view.Effect(i).gameObject.activeSelf);
                    if (used) Assert.AreEqual(MonolithView.LineColor(face.effects[i].polarity), view.Effect(i).color);
                }
                Assert.AreNotEqual(MonolithView.LineColor(CardLinePolarity.Positive), MonolithView.LineColor(CardLinePolarity.Negative));
                Assert.IsTrue(view.IconPartVisible(0)); Assert.IsFalse(view.IconSpriteVisible);
                face.iconSprite = shapes.Circle;
                view.Bind(face, shapes);
                Assert.IsTrue(view.IconSpriteVisible); Assert.IsFalse(view.IconPartVisible(0), "아트가 있으면 도형 아이콘 대신 아트를 쓴다");
                Assert.AreEqual(RenderMode.WorldSpace, view.Canvas.renderMode);
                // 글자는 표면 틀 안에 있다(이름 띠 안의 이름, 패널 안의 설명).
                var name = view.Title.rectTransform;
                Assert.That(name.anchoredPosition.y / MonolithView.CanvasUnitsPerWorld, Is.InRange(view.BandBottom, view.BandTop));
                Assert.That(view.Description.rectTransform.anchoredPosition.y / MonolithView.CanvasUnitsPerWorld, Is.InRange(view.FaceBottom, view.PanelTop));
            }
            finally { Object.DestroyImmediate(go); }
        }

        [TestCase(0f, 0f)] [TestCase(.035f, .95f)] [TestCase(.2f, 2f)] [TestCase(.1f, .3f)]
        public void Outline_IsFlatBottomChamferedTopConvex_AndFaceSharesBodyEdgeSlope(float taper, float chamfer)
        {
            const float width = 6.2f, height = 15.4f;
            var body = MonolithView.Band(width, height, taper, 0, 0, height, 0, chamfer);
            Assert.DoesNotThrow(() => new ConvexPolygon(body.Select(p => new Vec2(p.x, p.y)).ToArray()), "그림자 투영용 볼록 다각형");
            var bodyPolygon = new ConvexPolygon(body.Select(p => new Vec2(p.x, p.y)).ToArray());
            // 비석: 바닥에 평평하게 서고(아래 모서리 그대로) 위 두 모서리만 깎는다.
            Assert.AreEqual(2, body.Count(p => Mathf.Abs(p.y) < 1e-4f), "아랫변은 꼭짓점 둘(깎지 않음)");
            Assert.That(body.Where(p => Mathf.Abs(p.y) < 1e-4f).Select(p => Mathf.Abs(p.x)), Is.All.EqualTo(width * .5f).Within(1e-4f));
            Assert.AreEqual(chamfer > 0 ? 6 : 4, body.Length, "위 두 모서리를 깎으면 꼭짓점 여섯");
            var face = MonolithView.Band(width, height, taper, .38f, .7f, height - 1.35f, .5f, .5f);
            Assert.DoesNotThrow(() => new ConvexPolygon(face.Select(p => new Vec2(p.x, p.y)).ToArray()));
            foreach (var p in face) Assert.IsTrue(bodyPolygon.Contains(new Vec2(p.x, p.y)), "카드 면은 몸체 안에 새겨져 있다");
            // 카드 면의 옆변과 몸체의 옆변은 평행하다(한 덩어리로 좁아진다).
            var bodyEdge = new Vector2(-taper * width, height);
            var faceEdge = face[3] - face[2];
            Assert.That(Mathf.Abs(faceEdge.x * bodyEdge.y - faceEdge.y * bodyEdge.x) / (faceEdge.magnitude * bodyEdge.magnitude), Is.LessThan(1e-4f));
        }

        [Test]
        public void MonolithPrefab_PanelHoldsMaxLinesWithPadding_AndCatalogLinesFitWidth()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/CardPick/Monolith.prefab");
            Assert.NotNull(prefab);
            var view = Object.Instantiate(prefab).GetComponent<MonolithView>();
            try
            {
                Assert.IsTrue(view.Built, "프리팹에 부품이 저장되어 있다");
                Assert.That(view.PanelSlack, Is.GreaterThan(.2f), "설명 3줄·효과 3줄과 위아래 여백이 패널 안에 들어간다");
                Assert.That((view.FaceTop - view.FaceBottom) / view.Height, Is.GreaterThan(.8f), "카드 면이 비석 몸체의 대부분을 차지한다");
                Assert.That(view.Height - view.FaceTop, Is.LessThan(1.6f), "면 위로 남는 빈 몸체는 작다");
                var hitRect = view.HitArea;
                Assert.That(hitRect.rect.height / MonolithView.CanvasUnitsPerWorld, Is.GreaterThanOrEqualTo(view.Height), "호버·클릭 영역은 윗부분 포함 비석 전체");
                // 9 글자 크기 이상: 1080p에서 화면 세로 약 19.4유닛 → 1유닛 ≈ 55px. 설명·효과 글자 0.40유닛 ≈ 22px.
                Assert.That(view.Description.fontSize / MonolithView.CanvasUnitsPerWorld * 1080f / 19.4f, Is.GreaterThanOrEqualTo(18f));
                var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
                shapes.Activate();
                view.Build(shapes, FrontendTheme.Load());
                foreach (var face in Catalog.Faces)
                {
                    view.Bind(face, shapes);
                    for (int i = 0; i < face.effects.Length; i++)
                        Assert.That(view.Effect(i).preferredWidth * view.Effect(i).rectTransform.localScale.x,
                            Is.LessThanOrEqualTo(view.Effect(i).rectTransform.rect.width + .5f), face.title + " 효과 줄이 패널 폭을 넘음");
                    // 이미 가진 카드(2026-12-08): 이름 뒤 " Ⅱ"와 2장 강화 줄. 넘치는 이름은 줄여서 폭 안에 든다.
                    view.Bind(face, shapes, AugmentRarity.Common, true);
                    StringAssert.EndsWith(CardFaceCatalog.UpgradeSuffix, view.Title.text);
                    Assert.That(view.Title.preferredWidth * view.Title.rectTransform.localScale.x,
                        Is.LessThanOrEqualTo(view.Title.rectTransform.rect.width + .5f), face.title + " Ⅱ 이름이 패널 폭을 넘음");
                    var shown = CardFaceCatalog.ShownEffects(face, true);
                    for (int i = 0; i < shown.Length; i++)
                    {
                        Assert.AreEqual(shown[i].text, view.Effect(i).text);
                        Assert.That(view.Effect(i).preferredWidth * view.Effect(i).rectTransform.localScale.x,
                            Is.LessThanOrEqualTo(view.Effect(i).rectTransform.rect.width + .5f), face.title + " 강화 줄이 패널 폭을 넘음");
                    }
                }
                // 규칙 최대 길이의 줄도 줄여서 넘치지 않는다.
                var longest = new CardFace { cardId = 1, title = new string('가', CardFaceCatalog.TitleMaxChars), description = "임시",
                    effects = new[] { new CardEffectLine { text = new string('가', CardFaceCatalog.LineMaxChars) } } };
                view.Bind(longest, shapes);
                Assert.That(view.Effect(0).preferredWidth * view.Effect(0).rectTransform.localScale.x, Is.LessThanOrEqualTo(view.Effect(0).rectTransform.rect.width + .5f));
            }
            finally { Object.DestroyImmediate(view.gameObject); }
        }

        [Test]
        public void HoverTargets_FollowThreeStates_ThenChosenStaysLit()
        {
            void Expect(int index, int hovered, int chosen, bool ever, float lit, float silhouette)
            {
                CardPickLayout.HoverTargets(index, hovered, chosen, ever, out float l, out float s);
                Assert.AreEqual(lit, l, $"lit {index}/{hovered}/{chosen}/{ever}");
                Assert.AreEqual(silhouette, s, $"silhouette {index}/{hovered}/{chosen}/{ever}");
            }
            Expect(0, -1, -1, false, 0, 0); // 처음: 모두 꺼짐
            Expect(1, 1, -1, true, 1, 0);   // 호버한 것만 점등
            Expect(0, 1, -1, true, 0, 1);   // 나머지는 그림만 어둡게
            Expect(0, -1, -1, true, 0, 1);  // 호버를 뗀 뒤에도 꺼진 상태로 돌아가지 않는다
            Expect(2, 0, 2, true, 1, 0);    // 확정한 것은 켜 둔다
            Expect(0, 0, 2, true, 0, 1);
        }

        [Test]
        public void Depth_DarkensShorterSteles_TallestStays_AndLitSteleStaysBright()
        {
            Assert.AreEqual(0, CardPickStage.DepthFor(16, 16, 15, .3f), 1e-5f, "가장 높은(앞) 비석은 그대로");
            Assert.AreEqual(.3f, CardPickStage.DepthFor(15, 16, 15, .3f), 1e-5f, "가장 낮은(뒤) 비석이 가장 어둡다");
            Assert.AreEqual(.15f, CardPickStage.DepthFor(15.5f, 16, 15, .3f), 1e-5f, "사이는 높이 비율");
            Assert.AreEqual(0, CardPickStage.DepthFor(15, 15, 15, .3f), 1e-5f, "높이가 같으면 보정 없음");
            var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            shapes.Activate();
            var go = new GameObject("Monolith_depth_test");
            try
            {
                var view = go.AddComponent<MonolithView>();
                view.Build(shapes, FrontendTheme.Load());
                Catalog.TryGet(CardCollectionRules.FirstCardId, out var face);
                view.Bind(face, shapes);
                float Sum(Color c) => c.r + c.g + c.b;
                view.SetDepth(0); view.Present(0, 0, false); var near = view.BodyColor;
                view.SetDepth(.3f); view.Present(0, 0, false); var far = view.BodyColor;
                Assert.Less(Sum(far), Sum(near) * .85f, "뒤 비석은 꺼진 상태에서 어둡다");
                view.Present(1, 0, false);
                // 2026-12-05: 켜진 아이콘 배경은 등급색이다(시험 카드는 일반).
                Assert.AreEqual(Sum(view.FillColor), Sum(MonolithStyle.RarityColor(AugmentRarity.Common)), 1e-4f, "켜지면 원근 보정이 빠져 앞 비석과 같은 밝기로 켜진다");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void LitColors_FollowPickerHue_P1KeepsDefaultGold()
        {
            // 2026-11-17 CP7: 호버 점등과 흡수 점이 늘 P1(금색)으로 보이던 문제.
            var palette = AssetDatabase.LoadAssetAtPath<PaletteAsset>("Assets/_Project/Art/Palette.asset");
            Assert.IsNotNull(palette);
            float p1 = MonolithStyle.HueDelta(palette.FighterBody(0), palette.FighterBody(0));
            float p2 = MonolithStyle.HueDelta(palette.FighterBody(0), palette.FighterBody(1));
            Assert.AreEqual(0, p1, 1e-6f);
            var gold = PaletteAsset.MonolithDefaults.IconFill;
            Assert.AreEqual(gold, MonolithStyle.ShiftHue(gold, p1), "P1이 고를 때 색은 기존 그대로");
            Color.RGBToHSV(MonolithStyle.ShiftHue(gold, p2), out float shifted, out float s, out float v);
            Color.RGBToHSV(palette.FighterBody(1), out float target, out _, out _);
            Color.RGBToHSV(gold, out float h0, out float s0, out float v0);
            Color.RGBToHSV(palette.FighterBody(0), out float p1Hue, out _, out _);
            Assert.AreEqual(Mathf.Repeat(target + (h0 - p1Hue), 1), shifted, 1e-3f, "P2가 고르면 P2 색상 쪽으로 돈다");
            Assert.AreEqual(s0, s, 1e-3f); Assert.AreEqual(v0, v, 1e-3f);

            var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            shapes.Activate();
            var go = new GameObject("Monolith_hue_test");
            try
            {
                var view = go.AddComponent<MonolithView>();
                view.Build(shapes, FrontendTheme.Load());
                Catalog.TryGet(CardCollectionRules.FirstCardId, out var face);
                view.Bind(face, shapes);
                view.Present(1, 0, false);
                var bodyLit = PaletteAsset.MonolithDefaults.BodyLit;
                Assert.AreEqual(bodyLit, view.BodyGlowColor, "색상 회전을 받지 않은 비석(편집기 미리보기 등)은 기존 금색 발광");
                Assert.AreEqual(PaletteAsset.MonolithDefaults.NameLit, view.TitleColor, "플레이어 색을 받지 않은 비석의 이름은 기존 점등색");
                view.SetLitHue(p2);
                view.SetPlayerColor(palette.FighterBody(1));
                view.Present(1, 0, false);
                Assert.AreEqual(MonolithStyle.ShiftHue(bodyLit, p2), view.BodyGlowColor, "몸체 발광은 고르는 플레이어 색 계열(2026-12-05 사용자 확인: 의도)");
                // 2026-12-05 모놀리스 개편: 아이콘 배경은 등급색(플레이어 색으로 돌리지 않음), 외곽선·이름 글자는 플레이어 색.
                Assert.AreEqual(MonolithStyle.RarityColor(AugmentRarity.Common), view.FillColor, "아이콘 배경은 등급색 그대로");
                Assert.AreEqual(palette.FighterBody(1), view.TitleColor, "켜진 비석의 이름은 고르는 플레이어 색");
                var rim = view.RimColor;
                Assert.Less(Vector4.Distance(rim, palette.FighterBody(1)), Vector4.Distance(rim, PaletteAsset.MonolithDefaults.Rim), "켜진 외곽선은 플레이어 색 쪽");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void PowerCards_UseAnimatedIcons_FitIconArea_TintLikeShapes_PlayOnlyWhileLit()
        {
            // 2026-12-09: 아트 디자이너의 스킬 애니메이션 8종(Intro 씬의 리그를 Prefabs/CardPick/Icons 프리팹으로 복사)을 비석 아이콘으로 쓴다.
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/CardPick/Monolith.prefab");
            var view = Object.Instantiate(prefab).GetComponent<MonolithView>();
            try
            {
                var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
                shapes.Activate();
                view.Build(shapes, FrontendTheme.Load());
                var style = MonolithStyle.Default;
                foreach (var spec in CardCollectionRules.PowerCards)
                {
                    Assert.IsTrue(Catalog.TryGet(spec.Id, out var face), spec.Name);
                    Assert.NotNull(face.iconAnimation, spec.Name + " 움직이는 아이콘");
                    view.Bind(face, shapes, spec.Rarity);
                    Assert.IsTrue(view.IconAnimationVisible, spec.Name);
                    Assert.AreSame(face.iconAnimation, view.IconAnimationSource);
                    Assert.IsFalse(view.IconSpriteVisible);
                    for (int i = 0; i < 4; i++) Assert.IsFalse(view.IconPartVisible(i), spec.Name + " 도형 아이콘은 끔");
                    // 움직이는 내내 조각이 아이콘 칸(그림 영역) 안에 있다.
                    var root = view.IconAnimationRoot;
                    var clip = root.GetComponent<Animator>().runtimeAnimatorController.animationClips[0];
                    for (float t = 0; t <= clip.length; t += .1f)
                    {
                        clip.SampleAnimation(root.gameObject, t);
                        foreach (var part in root.GetComponentsInChildren<SpriteRenderer>())
                        {
                            var b = part.sprite.bounds;
                            for (int c = 0; c < 4; c++)
                            {
                                var p = view.transform.InverseTransformPoint(part.transform.TransformPoint(
                                    new Vector3((c & 1) == 0 ? b.min.x : b.max.x, (c & 2) == 0 ? b.min.y : b.max.y, 0)));
                                Assert.That(p.y, Is.InRange(view.IconBottom - .01f, view.FaceTop + .01f), spec.Name + " 세로 " + t);
                                Assert.That(Mathf.Abs(p.x), Is.LessThanOrEqualTo(view.Width * .5f), spec.Name + " 가로 " + t);
                            }
                        }
                    }
                    // 색은 도형 아이콘과 같다: 꺼짐 회색, 켜지면 등급색 위 진한 색. 켜져 있는 동안만 재생한다.
                    view.Present(0, 0, false);
                    Assert.AreEqual(style.icon, view.IconAnimationColor);
                    Assert.IsFalse(view.IconAnimationPlaying, "꺼진 비석은 첫 프레임 자세로 멈춤");
                    view.Present(1, 0, false);
                    Assert.AreEqual(PaletteAsset.MonolithDefaults.IconOnRarity, view.IconAnimationColor);
                    Assert.IsTrue(view.IconAnimationPlaying, "호버한 비석은 재생");
                    foreach (var part in root.GetComponentsInChildren<SpriteRenderer>())
                        Assert.AreEqual("Knockbox/SpriteFlatTint", part.sharedMaterial.shader.name, "검은 아트를 비석 색으로 칠하는 재질");
                }
                // 움직이는 아이콘이 없는 카드로 바꾸면 리그를 지우고 도형 아이콘으로.
                Assert.IsTrue(Catalog.TryGet(CardCollectionRules.FirstCardId, out var plain));
                Assert.IsNull(plain.iconAnimation);
                view.Bind(plain, shapes);
                Assert.IsFalse(view.IconAnimationVisible);
                Assert.IsTrue(view.IconPartVisible(0));
            }
            finally { Object.DestroyImmediate(view.gameObject); }
        }

        [TestCase(AugmentRarity.Common)] [TestCase(AugmentRarity.Rare)] [TestCase(AugmentRarity.Legendary)]
        public void LitIconBackground_UsesRarityColor_AndUnlitSteleHidesIt(AugmentRarity rarity)
        {
            var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            shapes.Activate();
            var go = new GameObject("Monolith_rarity_test");
            try
            {
                var view = go.AddComponent<MonolithView>();
                view.Build(shapes, FrontendTheme.Load());
                Catalog.TryGet(CardCollectionRules.FirstCardId, out var face);
                view.Bind(face, shapes, rarity);
                Assert.AreEqual(rarity, view.Rarity);
                view.Present(0, 1, false);
                Assert.AreEqual(0, view.GlowHeight, "호버하지 않은 비석은 발광·등급색이 없다");
                Assert.AreEqual(0, view.PatternCount, "호버하지 않은 비석은 무늬가 없다");
                view.Present(1, 0, false);
                Assert.AreEqual(MonolithStyle.RarityColor(rarity), view.FillColor);
            }
            finally { Object.DestroyImmediate(go); }
            Assert.AreEqual(PaletteAsset.MonolithDefaults.RarityCommon, MonolithStyle.RarityColor(AugmentRarity.Common));
            // 2026-12-05 사용자 확정 색(B안 + 일반 옥빛).
            Assert.AreEqual(new Color32(0x4F, 0x8C, 0x78, 0xFF), (Color32)MonolithStyle.RarityColor(AugmentRarity.Common), "일반 옥빛 #4F8C78");
            Assert.AreEqual(new Color32(0x4A, 0x78, 0xA8, 0xFF), (Color32)MonolithStyle.RarityColor(AugmentRarity.Rare), "희귀 강철 파랑 #4A78A8");
            Assert.AreEqual(new Color32(0xA8, 0x48, 0x3F, 0xFF), (Color32)MonolithStyle.RarityColor(AugmentRarity.Legendary), "전설 벽돌 빨강 #A8483F");
            // 2026-12-06: 무늬는 흰색 대신 등급색과 같은 색상(hue)의 밝은 파스텔을 옅게 얹는다.
            foreach (AugmentRarity r in System.Enum.GetValues(typeof(AugmentRarity)))
            {
                Color.RGBToHSV(MonolithStyle.RarityColor(r), out float hue, out _, out float value);
                var pattern = MonolithStyle.RarityPatternColor(r);
                Color.RGBToHSV(pattern, out float patternHue, out _, out float patternValue);
                Assert.AreEqual(hue, patternHue, .02f, r + " 무늬는 등급색과 같은 색상");
                Assert.Greater(patternValue, value, r + " 무늬는 바탕보다 밝은 톤");
                Assert.That(pattern.a, Is.InRange(.2f, .5f), r + " 무늬는 옅게 얹는다");
            }
        }

        [TestCase(CardIconShape.Arc)] [TestCase(CardIconShape.Shield)]
        public void IconCutouts_DrawnWithoutCover_SoBackgroundAndPatternShowThrough(CardIconShape icon)
        {
            // 2026-12-06: 아이콘을 깎아 내던 면 색 도형(멀리 던지기 고리 아래 절반, 맷집 홈)이 그 자리의 등급색·무늬를 가렸다.
            // 이제 덮는 조각 없이 깎인 모양(위 반원 고리, 홈을 사이에 둔 두 사각형)을 직접 그린다.
            var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            shapes.Activate();
            var go = new GameObject("Monolith_icon_cut_test");
            try
            {
                var view = go.AddComponent<MonolithView>();
                view.Build(shapes, FrontendTheme.Load());
                Catalog.TryGet(CardCollectionRules.FirstCardId, out var face);
                face.icon = icon;
                face.iconSprite = null;
                view.Bind(face, shapes);
                view.Present(1, 0, false);
                var drawn = new List<SpriteRenderer>();
                foreach (var r in go.GetComponentsInChildren<SpriteRenderer>(true))
                    if (r.name.StartsWith("Icon_part_") && r.enabled) drawn.Add(r);
                Assert.Greater(drawn.Count, 1);
                foreach (var r in drawn)
                {
                    Assert.AreEqual(drawn[0].color, r.color, "바탕색으로 덮는 아이콘 조각이 없다(모든 조각이 그림 색)");
                    Assert.AreEqual(drawn[0].sortingOrder, r.sortingOrder);
                    Assert.AreEqual(SpriteMaskInteraction.None, r.maskInteraction);
                }
                if (icon == CardIconShape.Arc)
                {
                    SpriteRenderer ring = null;
                    foreach (var r in drawn) if (ring == null || r.bounds.size.x > ring.bounds.size.x) ring = r;
                    StringAssert.EndsWith("_upper_half", ring.sprite.name, "멀리 던지기 고리는 위 반원 스프라이트");
                    var b = ring.bounds;
                    Assert.AreEqual(b.size.x * .5f, b.size.y, b.size.x * .02f, "반원은 폭의 절반 높이");
                    Assert.AreEqual(ring.transform.position.y, b.min.y, b.size.y * .02f, "반원의 아래 변이 고리 중심");
                }
            }
            finally { Object.DestroyImmediate(go); }
        }

        [TestCase(CardActivation.Always)] [TestCase(CardActivation.WhileCondition)] [TestCase(CardActivation.OnTrigger)]
        public void LitStele_DrawsActivationPattern_InsideIconBackground(CardActivation activation)
        {
            var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            shapes.Activate();
            var go = new GameObject("Monolith_pattern_test");
            try
            {
                var view = go.AddComponent<MonolithView>();
                view.Build(shapes, FrontendTheme.Load());
                Catalog.TryGet(CardCollectionRules.FirstCardId, out var face);
                face.activation = activation;
                view.Bind(face, shapes);
                Assert.AreEqual(activation, view.Activation);
                view.Present(1, 0, false);
                Assert.Greater(view.PatternCount, 0, "켜진 비석은 아이콘 뒤에 발동 방식 무늬를 그린다");
                // 2026-12-06: 그림 영역에서 잘린 띠 끝은 더 늘여 그리고(갈매기는 한 줄을 한 조각으로) 그림 영역 모양 마스크(Fill_mask)가
                // 테두리 선에 맞춰 자른다. 그래서 조각마다 그림 영역과 겹치는지만 본다(바깥으로 삐져나온 부분은 아래 마스크 검사가 맡는다).
                foreach (var r in go.GetComponentsInChildren<SpriteRenderer>(true))
                {
                    if (!r.enabled || r.sortingOrder != 10 || !(r.name.StartsWith("Stripe_") || r.name.StartsWith("Pattern_"))) continue;
                    Assert.Less(r.bounds.min.y, view.FaceTop, "무늬는 아이콘 배경(이름 띠 위)과 겹치는 조각만");
                    Assert.Greater(r.bounds.max.y, view.IconBottom);
                }
                SpriteMask fillMask = null;
                foreach (var mask in go.GetComponentsInChildren<SpriteMask>(true)) if (mask.name == "Fill_mask") fillMask = mask;
                Assert.NotNull(fillMask, "무늬를 그림 영역 모양으로 자르는 마스크");
                Assert.IsTrue(fillMask.enabled && fillMask.isCustomRangeActive);
                SpriteRenderer stripe = null;
                foreach (var r in go.GetComponentsInChildren<SpriteRenderer>(true)) if (r.name == "Stripe_0") stripe = r;
                Assert.AreEqual(SpriteMaskInteraction.VisibleInsideMask, stripe.maskInteraction);
                Assert.AreEqual(stripe.sortingOrder, fillMask.frontSortingOrder, "그림 영역 마스크는 무늬 순서만 맡는다");
                Assert.AreEqual(stripe.sortingOrder - 1, fillMask.backSortingOrder, "발광 부품(그림 영역 색 등)은 그림 영역 마스크의 영향을 받지 않는다");
                Assert.NotNull(fillMask.sprite, "그림 영역과 같은 모양 스프라이트");
                foreach (var mask in go.GetComponentsInChildren<SpriteMask>(true))
                    if (mask != fillMask) Assert.Less(mask.frontSortingOrder, stripe.sortingOrder, "발광 마스크는 무늬를 드러내지 않는다(겹치면 합쳐 보이므로)");
                view.Present(1, 0, true);
                Assert.Greater(view.PatternCount, 0, "확정 연출 중에도 무늬가 남아 움직인다");
            }
            finally { Object.DestroyImmediate(go); }
            Assert.AreEqual(CardActivation.OnTrigger, Catalog.Faces[0].activation, "한 방: 순간 발동(시험 배정)");
        }

        [TestCase(CardActivation.Always)] [TestCase(CardActivation.WhileCondition)] [TestCase(CardActivation.OnTrigger)]
        public void SavedMonolithPrefab_DrawsEveryPatternPart(CardActivation activation)
        {
            // 2026-12-05 버그: 저장된 Monolith 프리팹의 Stripe_1은 GameObject가 꺼져 있어, 렌더러만 켜던 무늬의 둘째 조각이 매 프레임 빠졌다
            // (사선 한 줄·고리 한 변·점 하나가 움직이며 끊겨 보임). 쓰는 조각은 GameObject까지 켜져야 한다.
            var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            shapes.Activate();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/CardPick/Monolith.prefab");
            var go = Object.Instantiate(prefab);
            try
            {
                var view = go.GetComponent<MonolithView>();
                view.Build(shapes, FrontendTheme.Load());
                Catalog.TryGet(CardCollectionRules.FirstCardId, out var face);
                face.activation = activation;
                view.Bind(face, shapes);
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var pattern = (List<SpriteRenderer>)typeof(MonolithView).GetField("pattern", flags).GetValue(view);
                var place = typeof(MonolithView).GetMethod("PlacePattern", flags);
                for (int s = 0; s < 12; s++)
                {
                    place.Invoke(view, new object[] { s * .37f, Color.white });
                    Assert.Greater(view.PatternCount, 1);
                    for (int i = 0; i < view.PatternCount; i++)
                        Assert.IsTrue(pattern[i].enabled && pattern[i].gameObject.activeInHierarchy, $"무늬 조각 {pattern[i].name}이 실제로 그려진다");
                }
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void PatternRhythm_EasesWithinBeat_KeepsAverageSpeed_SlotsDiffer_SurgesRepeatedlyAndOnHover()
        {
            // 2026-12-05 사용자 선택: 무늬가 정박으로만 흐르지 않게 완급(1)·비석별 박자(3)·힘주기(4)를 둔다.
            var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            shapes.Activate();
            var go = new GameObject("Monolith_rhythm_test");
            var other = new GameObject("Monolith_rhythm_test_2");
            try
            {
                var view = go.AddComponent<MonolithView>();
                view.Build(shapes, FrontendTheme.Load());
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                float beat = (float)typeof(MonolithView).GetField("stripeSpacing", flags).GetValue(view) / MonolithView.StripeFlowSpeed;
                // 2026-12-06 "슉 갔다가 움직이다가 슉", 이어서 "1초마다 한 번": 1초마다 줄 간격의 0.6배를 나아가며 그중 80%를 슉 나아갔다가 기어간다
                // (MonolithView.DashEverySeconds·DashSpacings·DashShare).
                float cycle = 1f, advance = .6f * beat, average = advance / cycle;
                for (int k = 0; k < 5; k++)
                    Assert.AreEqual(advance, view.PatternTime(10 + k * .7f + cycle) - view.PatternTime(10 + k * .7f), 2e-3f, "1초마다 줄 간격의 0.6배씩 나아간다");
                float Speed(float t) => (view.PatternTime(t + .01f) - view.PatternTime(t)) / .01f;
                float start = Mathf.Ceil(20 / cycle) * cycle + .005f;
                for (int c = 0; c < 2; c++)
                {
                    Assert.Greater(Speed(start + c * cycle), 4f * average, "바퀴 첫머리마다 슉 나아간다(평균의 4배 넘게)");
                    Assert.That(Speed(start + c * cycle + cycle * .8f), Is.InRange(.1f * average, .4f * average), "그 뒤에는 멈추지 않고 천천히 기어간다");
                }
                var second = other.AddComponent<MonolithView>();
                second.Build(shapes, FrontendTheme.Load());
                second.RhythmSlot = 1;
                Assert.Greater(Mathf.Abs(second.PatternTime(30) - view.PatternTime(30)), .1f, "비석 자리마다 박자가 어긋난다");
                var note = typeof(MonolithView).GetMethod("NoteHover", flags);
                float previous = float.MinValue;
                for (float t = 40; t < 41; t += 1 / 60f)
                {
                    note.Invoke(view, new object[] { t >= 40.2f ? 1f : 0f, t });
                    float now = view.PatternTime(t);
                    Assert.GreaterOrEqual(now, previous - 1e-4f, "힘주기 중에도 무늬가 뒤로 가지 않는다");
                    previous = now;
                }
                second.RhythmSlot = 0;
                Assert.AreEqual(.9f * beat, view.PatternTime(42) - second.PatternTime(42), .02f, "호버를 시작하면 무늬가 0.9박자만큼 한 번 더 나아가 있다");
            }
            finally { Object.DestroyImmediate(go); Object.DestroyImmediate(other); }
        }

        [Test]
        public void ActivationPatterns_CoverAboutTheSameShareOfTheIconBackground()
        {
            // 2026-12-05 사용자 확인: 순간 발동(퍼지는 고리)의 밀도가 적당하다. 사선·갈매기 줄도 칠해진 평균 면적을 고리에 맞춘다.
            var shapes = AssetDatabase.LoadAssetAtPath<ShapeLibrary>("Assets/_Project/Art/ShapeLibrary.asset");
            shapes.Activate();
            var go = new GameObject("Monolith_density_test");
            try
            {
                var view = go.AddComponent<MonolithView>();
                view.Build(shapes, FrontendTheme.Load());
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var place = typeof(MonolithView).GetMethod("PlacePattern", flags);
                var pattern = (List<SpriteRenderer>)typeof(MonolithView).GetField("pattern", flags).GetValue(view);
                var area = (Vector2[])typeof(MonolithView).GetField("fillArea", flags).GetValue(view);
                float size = 0;
                for (int i = 0; i < area.Length; i++) size += area[i].x * area[(i + 1) % area.Length].y - area[(i + 1) % area.Length].x * area[i].y;
                size = Mathf.Abs(size) * .5f;
                Vector2 lo = area[0], hi = area[0];
                foreach (var p in area) { lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p); }
                var grid = new List<Vector3>();
                const int cells = 48;
                for (int gx = 0; gx < cells; gx++)
                    for (int gy = 0; gy < cells; gy++)
                    {
                        var p = new Vector2(Mathf.Lerp(lo.x, hi.x, (gx + .5f) / cells), Mathf.Lerp(lo.y, hi.y, (gy + .5f) / cells));
                        if (InsideConvex(area, p)) grid.Add(go.transform.TransformPoint(p));
                    }
                Assert.Greater(grid.Count * (hi - lo).x * (hi - lo).y / (cells * cells), size * .95f, "고른 점이 그림 영역을 덮는다");
                Catalog.TryGet(CardCollectionRules.FirstCardId, out var face);
                var ink = new Dictionary<CardActivation, float>();
                foreach (CardActivation activation in System.Enum.GetValues(typeof(CardActivation)))
                {
                    face.activation = activation;
                    view.Bind(face, shapes);
                    double sum = 0;
                    const int samples = 40;
                    for (int s = 0; s < samples; s++)
                    {
                        place.Invoke(view, new object[] { s * view.RingPeriod / samples, Color.white });
                        // 2026-12-06: 조각이 그림 영역 밖으로 늘어나 마스크로 잘리므로(갈매기는 한 줄 한 조각), 상자 넓이 대신 그림 영역 안의
                        // 고른 점마다 덮은 조각의 투명도를 더해 실제로 보이는 칠을 잰다.
                        foreach (var point in grid)
                            foreach (var part in pattern)
                                if (part.enabled && Covers(part, point)) sum += part.color.a;
                    }
                    ink[activation] = (float)(sum / samples / grid.Count);
                }
                float rings = ink[CardActivation.OnTrigger];
                TestContext.WriteLine($"ink: always {ink[CardActivation.Always]:F3}, while {ink[CardActivation.WhileCondition]:F3}, trigger {rings:F3}");
                Assert.That(rings, Is.InRange(.03f, .08f), "기준(고리, 2026-12-06 선 굵기 0.2로 약 7%)");
                Assert.That(ink[CardActivation.Always] / rings, Is.InRange(.8f, 1.35f), "상시 적용 사선의 밀도가 고리와 비슷");
                Assert.That(ink[CardActivation.WhileCondition] / rings, Is.InRange(.8f, 1.35f), "조건 유지 갈매기 줄의 밀도가 고리와 비슷");
                // 2026-12-05 사용자 요청: 고리의 변은 사선과 같은 속도로 나아간다. 고리 간격이 사선 간격과 같으므로 다음 고리가 나오는 주기도 사선 한 칸이 흐르는 시간과 같다.
                float spacing = (float)typeof(MonolithView).GetField("stripeSpacing", flags).GetValue(view);
                float stripeStep = spacing / MonolithView.StripeFlowSpeed;
                TestContext.WriteLine($"ring period {view.RingPeriod:F2}s, ring step {view.RingPeriod / 3:F2}s, stripe step {stripeStep:F2}s");
                Assert.That(view.RingPeriod / 3 / stripeStep, Is.InRange(.85f, 1.15f), "고리가 사선과 같은 빠르기로 퍼진다");
            }
            finally { Object.DestroyImmediate(go); }
        }

        static bool InsideConvex(Vector2[] poly, Vector2 p)
        {
            bool pos = false, neg = false;
            for (int i = 0; i < poly.Length; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Length];
                float c = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
                if (c > 0) pos = true; else if (c < 0) neg = true;
            }
            return !(pos && neg);
        }

        /// <summary>점(월드)이 스프라이트 조각의 삼각형 안에 있는지.</summary>
        static bool Covers(SpriteRenderer part, Vector3 world)
        {
            var local = (Vector2)part.transform.InverseTransformPoint(world);
            var v = part.sprite.vertices;
            var t = part.sprite.triangles;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                Vector2 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                float d1 = (b.x - a.x) * (local.y - a.y) - (b.y - a.y) * (local.x - a.x);
                float d2 = (c.x - b.x) * (local.y - b.y) - (c.y - b.y) * (local.x - b.x);
                float d3 = (a.x - c.x) * (local.y - c.y) - (a.y - c.y) * (local.x - c.x);
                bool hasNeg = d1 < 0 || d2 < 0 || d3 < 0, hasPos = d1 > 0 || d2 > 0 || d3 > 0;
                if (!(hasNeg && hasPos)) return true;
            }
            return false;
        }

        [TestCase(0)] [TestCase(1)]
        public void FixedLight_StandsAbovePicker_AndMirrorsOffsetForP2(int picker)
        {
            var foot = new Vector2(picker == 0 ? -13.5f : 13.5f, -9);
            var light = CardPickLayout.FixedLight(foot, picker, 29, 0);
            Assert.AreEqual(foot.x, light.x, 1e-5f, "광원은 고르는 패자와 같은 x");
            Assert.AreEqual(20, light.y, 1e-5f);
            var shifted = CardPickLayout.FixedLight(foot, picker, 29, 2);
            Assert.AreEqual(foot.x + (picker == 1 ? -2 : 2), shifted.x, 1e-5f, "P2가 고르면 좌우 오프셋도 뒤집힌다");
        }
    }
}
