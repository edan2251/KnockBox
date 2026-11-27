using Knockbox.Presentation;
using UnityEditor;
using UnityEngine;

namespace Knockbox.EditorTools
{
    /// <summary>
    /// 프로젝트 경로와 효과음 묶음 연결.
    /// 2026-11-27 정리: 예전 CP0 초기화 메뉴(Knockbox/Setup: 씬·씬 오브젝트·튜닝·팔레트·프로젝트 설정 생성)와 Sandbox 관련 코드를 지웠다.
    /// 배치된 Main을 다시 만들 위험이 있어 일상 작업에 쓰지 않던 메뉴다. 빌드 도구와 검사가 쓰는 경로, 새 효과음 연결만 남겼다.
    /// </summary>
    public static class ProjectSetup
    {
        public const string ScenesFolder = "Assets/_Project/Scenes";
        public const string MainScenePath = ScenesFolder + "/Main.unity";
        public const string SfxFolder = "Assets/_Project/Audio/Sfx";
        public const string SfxLibraryPath = "Assets/_Project/Audio/SfxLibrary.asset";

        /// <summary>SfxLibrary 에셋을 만들고 Tools/sfx_synth.py가 만든 WAV를 필드 이름으로 연결한다(새 효과음을 추가할 때).</summary>
        [MenuItem("Knockbox/Audio/Ensure Sfx Library")]
        public static void EnsureSfxLibrary()
        {
            var library = AssetDatabase.LoadAssetAtPath<SfxLibrary>(SfxLibraryPath);
            if (library == null)
            {
                library = ScriptableObject.CreateInstance<SfxLibrary>();
                AssetDatabase.CreateAsset(library, SfxLibraryPath);
            }
            var so = new SerializedObject(library);
            bool changed = false;
            var field = so.GetIterator();
            field.NextVisible(true);
            while (field.NextVisible(false))
            {
                if (field.propertyType != SerializedPropertyType.ObjectReference)
                    continue;
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{SfxFolder}/{field.name}.wav");
                if (clip != null && field.objectReferenceValue != clip)
                {
                    field.objectReferenceValue = clip;
                    changed = true;
                }
            }
            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssets();
            }
        }
    }
}
