using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;

namespace Knockbox.Tests.EditMode
{
    /// <summary>
    /// 검사가 만드는 임시 에셋 폴더(LocalOnly 아래 Run_·검증 폴더)와 비공개 필드 설정 도우미.
    /// 2026-11-27 정리: 일회성 이관 도구(MaintenanceSceneMigration)를 지우며 검사가 쓰던 두 도우미만 옮겼다.
    /// 예전에는 검사가 끝나도 Run_ 폴더가 남아 LocalOnly에 수천 개가 쌓였다. 이제 검사가 새로 만든 폴더는 전체 검사가 끝날 때 지운다.
    /// </summary>
    public static class TestAssetFolders
    {
        static readonly List<string> created = new List<string>();

        /// <summary>폴더가 없으면 부모까지 만든다. 이번 검사에서 새로 만든 마지막 폴더는 검사가 끝나면 지운다.</summary>
        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            Create(path);
            created.Add(path);
        }

        static void Create(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            Create(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        /// <summary>비공개 직렬화 필드 하나를 설정하고 저장 대상으로 표시한다.</summary>
        public static void Set(UnityEngine.Object target, string field, object value)
        {
            target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(target, value);
            EditorUtility.SetDirty(target);
        }

        internal static void DeleteCreated()
        {
            foreach (string path in created)
                if (AssetDatabase.IsValidFolder(path))
                    AssetDatabase.DeleteAsset(path);
            created.Clear();
        }
    }

    /// <summary>EditMode 검사 전체가 끝나면 검사가 만든 임시 폴더를 지운다(사용자가 둔 다른 LocalOnly 자료는 건드리지 않는다).</summary>
    [SetUpFixture]
    public sealed class TestAssetFolderCleanup
    {
        [OneTimeTearDown]
        public void DeleteTestFolders() => TestAssetFolders.DeleteCreated();
    }
}
