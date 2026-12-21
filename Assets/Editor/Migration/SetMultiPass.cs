using UnityEditor;
using UnityEngine;
using UnityEngine.XR.OpenXR;

namespace Migration
{
    // 点群シェーダーは Single Pass Instanced に未対応のため、左右の目を1回ずつ描く Multi-pass にする
    public static class SetMultiPass
    {
        public static void Run()
        {
            var s = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            s.renderMode = OpenXRSettings.RenderMode.MultiPass;
            EditorUtility.SetDirty(s);
            AssetDatabase.SaveAssets();
            Debug.Log("[MultiPass] renderMode=" + s.renderMode);
            EditorApplication.Exit(0);
        }
    }
}
