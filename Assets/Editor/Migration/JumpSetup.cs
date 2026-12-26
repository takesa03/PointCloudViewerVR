using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Comfort;

namespace Migration
{
    // 指した場所へのジャンプ（JumpLocomotion）を XR Origin に追加し、情報パネルを行数に合わせて広げる
    public static class JumpSetup
    {
        public static void Run()
        {
            int code = 0;
            try { Setup(); }
            catch (System.Exception e) { Debug.LogError("[JumpSetup] " + e); code = 1; }
            EditorApplication.Exit(code);
        }

        static void Setup()
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/ViewerScene.unity", OpenSceneMode.Single);
            var rig = scene.GetRootGameObjects().First(r => r.name.StartsWith("XR Origin"));
            var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/Overlay.shader");
            if (!shader) throw new System.Exception("Overlay.shader not found");

            if (!rig.TryGetComponent<JumpLocomotion>(out var jump)) jump = rig.AddComponent<JumpLocomotion>();
            var so = new SerializedObject(jump);
            so.FindProperty("loader").objectReferenceValue = Object.FindAnyObjectByType<PointCloudLoader>();
            so.FindProperty("fly").objectReferenceValue = rig.GetComponent<FlyLocomotion>();
            so.FindProperty("rig").objectReferenceValue = rig.transform;
            so.FindProperty("head").objectReferenceValue = rig.GetComponentInChildren<Camera>(true).transform;
            so.FindProperty("hand").objectReferenceValue = rig.GetComponentsInChildren<Transform>(true).First(t => t.name == "Right Controller");
            so.FindProperty("vignette").objectReferenceValue = rig.GetComponentInChildren<TunnelingVignetteController>(true);
            so.FindProperty("overlayShader").objectReferenceValue = shader;
            so.ApplyModifiedPropertiesWithoutUndo();

            var manager = new SerializedObject(Object.FindAnyObjectByType<ControllerManager>());
            manager.FindProperty("infoPanelSize").vector2Value = new Vector2(300, 196);
            manager.FindProperty("infoTextSize").vector2Value = new Vector2(2900, 1890);
            manager.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[JumpSetup] Done");
        }
    }
}
