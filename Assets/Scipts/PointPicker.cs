using System.Collections.Generic;
using UnityEngine;

// 光線が指している点を探す（座標はすべて点群のローカル座標）。
// ブロック内の点はシャッフル済みなので、先頭から必要な数だけ調べれば一様に間引いた点を調べたことになる。
public static class PointPicker {
    const float MinTolerance = 1f;        // 光線からこの距離以内の点を「当たり」とみなす（m）
    const float AngularTolerance = 0.003f; // 遠いほど許容幅を広げる（距離に対する割合）
    const int MaxSamples = 20000;         // 1ブロックで調べる最大の点数
    const float OffAxisWeight = 15f;      // 浅い角度で手前にずれないよう、光線に近い点を優先する

    static readonly List<(float enter, int index)> candidates = new List<(float, int)>();

    public static bool Raycast(Vector3[] pos, PointBlocks blocks, Ray ray, float maxDistance, out Vector3 hit) {
        hit = Vector3.zero;
        candidates.Clear();
        var list = blocks.blocks;
        for (int i = 0; i < list.Length; i++) {
            var b = list[i].bounds;
            float far = Vector3.Distance(ray.origin, b.center) + b.extents.magnitude;
            b.Expand(2f * Tolerance(far, Spacing(list[i])));
            if (b.Contains(ray.origin)) candidates.Add((0f, i));
            else if (b.IntersectRay(ray, out float enter) && enter <= maxDistance) candidates.Add((enter, i));
        }
        candidates.Sort((a, b) => a.enter.CompareTo(b.enter));

        Vector3 o = ray.origin, d = ray.direction;
        float best = float.MaxValue;
        foreach (var (enter, index) in candidates) {
            if (enter > best) break; // これより奥のブロックに、もっと手前の点はない
            var b = list[index];
            float spacing = Spacing(b);
            float need = Mathf.Max(b.bounds.size.x, b.bounds.size.z) / Tolerance(enter, spacing);
            int n = Mathf.Min(b.count, Mathf.Clamp((int)(need * need * 2f), 256, MaxSamples));
            for (int i = b.start, end = b.start + n; i < end; i++) {
                float vx = pos[i].x - o.x, vy = pos[i].y - o.y, vz = pos[i].z - o.z;
                float t = vx * d.x + vy * d.y + vz * d.z;
                if (t <= 0f || t >= best || t > maxDistance) continue;
                float off2 = vx * vx + vy * vy + vz * vz - t * t;
                float tol = Tolerance(t, spacing);
                if (off2 > tol * tol) continue;
                float score = t + Mathf.Sqrt(Mathf.Max(0f, off2)) * OffAxisWeight;
                if (score < best) { best = score; hit = pos[i]; }
            }
        }
        return best < float.MaxValue;
    }

    // center のまわり（水平距離 radius 以内）で一番高い点の高さ
    public static bool HighestAround(Vector3[] pos, PointBlocks blocks, Vector3 center, float radius, out float top) {
        top = float.MinValue;
        foreach (var b in blocks.blocks) {
            if (b.bounds.min.x > center.x + radius || b.bounds.max.x < center.x - radius ||
                b.bounds.min.z > center.z + radius || b.bounds.max.z < center.z - radius) continue;
            for (int i = b.start, end = b.start + b.count; i < end; i++) {
                float dx = pos[i].x - center.x, dz = pos[i].z - center.z;
                if (pos[i].y > top && dx * dx + dz * dz <= radius * radius) top = pos[i].y;
            }
        }
        return top > float.MinValue;
    }

    // p の足元に見えている表面の高さ。光線で拾った 1 点だけだと、まわりより低い点のときに目の高さが足りなくなるので、
    // まわりの点（水平 0.75 m、上下 0.6 m 以内）の高い方から 1 割の高さを採る。点が少なければ p の高さのまま
    public static float SurfaceHeight(Vector3[] pos, PointBlocks blocks, Vector3 p) {
        const float radius = 0.75f, range = 0.6f;
        var heights = new List<float>();
        foreach (var b in blocks.blocks) {
            if (b.bounds.min.x > p.x + radius || b.bounds.max.x < p.x - radius ||
                b.bounds.min.z > p.z + radius || b.bounds.max.z < p.z - radius) continue;
            for (int i = b.start, end = b.start + b.count; i < end; i++) {
                float dx = pos[i].x - p.x, dz = pos[i].z - p.z;
                if (dx * dx + dz * dz <= radius * radius && Mathf.Abs(pos[i].y - p.y) <= range) heights.Add(pos[i].y);
            }
        }
        if (heights.Count < 5) return p.y;
        heights.Sort();
        return Mathf.Max(p.y, heights[(int)(heights.Count * 0.9f)]);
    }

    static float Tolerance(float distance, float spacing) =>
        Mathf.Max(MinTolerance, spacing, distance * AngularTolerance);

    // ブロック内のおおよその点の間隔
    static float Spacing(in PointBlocks.Block b) =>
        Mathf.Sqrt(Mathf.Max(1f, b.bounds.size.x * b.bounds.size.z) / Mathf.Max(1, b.count));
}
