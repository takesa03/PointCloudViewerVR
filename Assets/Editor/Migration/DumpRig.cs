using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Migration
{
    // リグの階層とコンポーネントを書き出す（調査用）
    public static class DumpRig
    {
        public static void Run()
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/ViewerScene.unity", OpenSceneMode.Single);
            var rig = scene.GetRootGameObjects().First(r => r.name.StartsWith("XR Origin"));
            var sb = new StringBuilder();
            Walk(rig.transform, 0, sb);
            Debug.Log("[DumpRig]\n" + sb);
            EditorApplication.Exit(0);
        }

        static void Walk(Transform t, int depth, StringBuilder sb)
        {
            if (depth > 6) return;
            var comps = string.Join(",", t.GetComponents<Component>().Where(c => c && !(c is Transform)).Select(c => c.GetType().Name));
            var r = t.GetComponent<Renderer>();
            sb.AppendLine($"{new string(' ', depth * 2)}{t.name} [{(t.gameObject.activeSelf ? "on" : "off")}] lp={t.localPosition} le={t.localEulerAngles} {comps}");
            foreach (Transform c in t) Walk(c, depth + 1, sb);
        }
    }
}
