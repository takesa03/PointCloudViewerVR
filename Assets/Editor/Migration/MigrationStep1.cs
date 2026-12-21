using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager.UI;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;

namespace Migration
{
    // 移行ステップ1：XRI Starter Assets の取り込みと、Windows 向け OpenXR 設定
    public static class MigrationStep1
    {
        public static void Run()
        {
            int code = 0;
            try
            {
                ImportStarterAssets();
                SetupOpenXR();
                AssetDatabase.SaveAssets();
            }
            catch (System.Exception e)
            {
                Debug.LogError("[Migration1] " + e);
                code = 1;
            }
            EditorApplication.Exit(code);
        }

        static void ImportStarterAssets()
        {
            var samples = Sample.FindByPackage("com.unity.xr.interaction.toolkit", null).ToList();
            Debug.Log("[Migration1] Samples: " + string.Join(", ", samples.Select(s => s.displayName)));
            foreach (var s in samples.Where(s => s.displayName == "Starter Assets"))
            {
                bool ok = s.isImported || s.Import(Sample.ImportOptions.OverridePreviousImports);
                Debug.Log($"[Migration1] Import {s.displayName}: {ok} -> {s.importPath}");
            }
        }

        static void SetupOpenXR()
        {
            var group = BuildTargetGroup.Standalone;
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey,
                    out XRGeneralSettingsPerBuildTarget perTarget) || perTarget == null)
            {
                System.IO.Directory.CreateDirectory("Assets/XR");
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
            }
            if (!perTarget.HasManagerSettingsForBuildTarget(group))
                perTarget.CreateDefaultManagerSettingsForBuildTarget(group);

            var general = perTarget.SettingsForBuildTarget(group);
            general.InitManagerOnStart = true;
            bool assigned = XRPackageMetadataStore.AssignLoader(general.Manager,
                "UnityEngine.XR.OpenXR.OpenXRLoader", group);
            Debug.Log("[Migration1] OpenXR loader assigned: " + assigned);

            FeatureHelpers.RefreshFeatures(group);
            var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            string[] wanted = { "Oculus Touch", "PICO", "ByteDance", "Valve Index", "HTC Vive", "Khronos Simple" };
            foreach (var f in settings.GetFeatures<OpenXRInteractionFeature>())
            {
                string label = f.name + " / " + f.GetType().Name;
                if (wanted.Any(w => label.Replace(" ", "").IndexOf(w.Replace(" ", ""),
                        System.StringComparison.OrdinalIgnoreCase) >= 0))
                    f.enabled = true;
                Debug.Log($"[Migration1] Profile {label}: {f.enabled}");
            }
            EditorUtility.SetDirty(settings);
            EditorUtility.SetDirty(perTarget);
        }
    }
}
