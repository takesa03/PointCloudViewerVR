using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Comfort;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;
using UnityEngine.XR.Interaction.Toolkit.Samples.StarterAssets;

namespace Migration
{
    // VR 酔いを減らす移動設定
    //  - 移動方向は左手コントローラーの向き基準（移動中に見回しても進路が変わらない）
    //  - 移動・回転中は周辺を暗くする（トンネリング）
    //  - 回転はスナップターン
    public static class ComfortSetup
    {
        const string VignettePath = "Assets/Samples/XR Interaction Toolkit/3.7.0/Starter Assets/TunnelingVignette/TunnelingVignette.prefab";

        public static void Run()
        {
            int code = 0;
            try { Setup(); }
            catch (System.Exception e) { Debug.LogError("[Comfort] " + e); code = 1; }
            EditorApplication.Exit(code);
        }

        static void Setup()
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/ViewerScene.unity", OpenSceneMode.Single);
            var rig = scene.GetRootGameObjects().First(r => r.name.StartsWith("XR Origin"));

            // 1. 移動方向をコントローラー基準に
            var move = rig.GetComponentInChildren<DynamicMoveProvider>(true);
            move.leftHandMovementDirection = DynamicMoveProvider.MovementDirection.HandRelative;
            move.rightHandMovementDirection = DynamicMoveProvider.MovementDirection.HandRelative;
            EditorUtility.SetDirty(move);
            Debug.Log("[Comfort] Move direction: HandRelative");

            // 2. スナップターン（連続回転を無効に）
            foreach (var m in rig.GetComponentsInChildren<ControllerInputActionManager>(true))
            {
                m.smoothTurnEnabled = false;
                EditorUtility.SetDirty(m);
            }
            var snap = rig.GetComponentInChildren<SnapTurnProvider>(true);
            Debug.Log("[Comfort] Snap turn amount: " + (snap ? snap.turnAmount.ToString() : "none"));

            // 3. トンネリング（カメラの子に配置）
            var cam = rig.GetComponentInChildren<Camera>(true);
            var old = cam.transform.Find("TunnelingVignette");
            if (old) Object.DestroyImmediate(old.gameObject);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(VignettePath);
            var vignette = (GameObject)PrefabUtility.InstantiatePrefab(prefab, cam.transform);
            vignette.name = "TunnelingVignette";
            var controller = vignette.GetComponent<TunnelingVignetteController>();
            var providers = new List<LocomotionVignetteProvider>();
            foreach (var p in new LocomotionProvider[] { move, snap }.Where(p => p != null))
                providers.Add(new LocomotionVignetteProvider { locomotionProvider = p, enabled = true });
            controller.locomotionVignetteProviders = providers;
            EditorUtility.SetDirty(controller);
            Debug.Log("[Comfort] Vignette providers: " + providers.Count);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
    }
}
