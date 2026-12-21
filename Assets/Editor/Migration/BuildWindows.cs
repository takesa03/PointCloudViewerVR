using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Migration
{
    // Windows 向けビルド（bin/PointCloudViewerVR.exe）
    public static class BuildWindows
    {
        const string IconPath = "Assets/Icons/AppIcon.png";

        // アプリアイコン（exe とウィンドウ）を設定する。ProjectSettings に保存される
        public static void ApplyIcon()
        {
            AssetDatabase.ImportAsset(IconPath, ImportAssetOptions.ForceUpdate);
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
            if (tex == null) { Debug.LogError("[Build] Icon not found: " + IconPath); return; }
            PlayerSettings.SetIcons(UnityEditor.Build.NamedBuildTarget.Unknown, new[] { tex }, IconKind.Any);
            AssetDatabase.SaveAssets();
        }

        // バージョン：Major.Minor.Build はここを直接編集する。リビジョン（4桁目）はビルドのたびに 1 増やし、
        // プロジェクト直下の revision.txt に保存する（AstroPhotoChecker・HDMI_CAPTURE と同じ方式）
        const string VersionMajorMinorBuild = "0.1.0";
        const string RevisionFile = "revision.txt";

        public static string IncrementVersion()
        {
            int rev = 0;
            if (System.IO.File.Exists(RevisionFile)) int.TryParse(System.IO.File.ReadAllText(RevisionFile).Trim(), out rev);
            rev++;
            System.IO.File.WriteAllText(RevisionFile, rev + "\r\n");
            string version = $"{VersionMajorMinorBuild}.{rev}";
            PlayerSettings.bundleVersion = version;
            AssetDatabase.SaveAssets();
            Debug.Log($"[Build] Version {version}");
            return version;
        }

        public static void Run()
        {
            ApplyIcon();
            IncrementVersion();
            var options = new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/ViewerScene.unity" },
                locationPathName = "bin/PointCloudViewerVR.exe",
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[Build] {report.summary.result} size={report.summary.totalSize} errors={report.summary.totalErrors}");
            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
