using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Comfort;

namespace Migration
{
    // XRI 標準の移動・回転・テレポートを止め、FlyLocomotion（右スティックで進みながら旋回）に置き換える
    public static class FlySetup
    {
        public static void Run()
        {
            int code = 0;
            try { Setup(); }
            catch (System.Exception e) { Debug.LogError("[FlySetup] " + e); code = 1; }
            EditorApplication.Exit(code);
        }

        static void Setup()
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/ViewerScene.unity", OpenSceneMode.Single);
            var rig = scene.GetRootGameObjects().First(r => r.name.StartsWith("XR Origin"));
            var all = rig.GetComponentsInChildren<Transform>(true);

            // XRI 標準の移動・回転・テレポートを無効化（削除はしない）
            foreach (var name in new[] { "Move", "Turn", "Teleport Interactor", "Near-Far Interactor" })
                foreach (var t in all.Where(t => t.name == name))
                {
                    t.gameObject.SetActive(false);
                    Debug.Log("[FlySetup] Disabled " + t.parent.name + "/" + t.name);
                }

            // スティック操作でテレポート表示に切り替える処理も止める
            foreach (var m in rig.GetComponentsInChildren<UnityEngine.XR.Interaction.Toolkit.Samples.StarterAssets.ControllerInputActionManager>(true))
            {
                m.enabled = false;
                Debug.Log("[FlySetup] Disabled ControllerInputActionManager on " + m.name);
            }

            var cam = rig.GetComponentInChildren<Camera>(true);
            var vignette = rig.GetComponentInChildren<TunnelingVignetteController>(true);
            vignette.locomotionVignetteProviders = new System.Collections.Generic.List<LocomotionVignetteProvider>();
            EditorUtility.SetDirty(vignette);

            var fly = rig.GetComponent<FlyLocomotion>() ?? rig.AddComponent<FlyLocomotion>();
            var so = new SerializedObject(fly);
            so.FindProperty("rig").objectReferenceValue = rig.transform;
            so.FindProperty("head").objectReferenceValue = cam.transform;
            so.FindProperty("moveHand").objectReferenceValue = all.First(t => t.name == "Right Controller");
            so.FindProperty("vignette").objectReferenceValue = vignette;
            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("[FlySetup] FlyLocomotion added");

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
    }
}
