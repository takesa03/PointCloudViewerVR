using System;
using System.Collections.Concurrent;
using System.Threading;
using UnityEngine;

// 各点の面の向き（法線）を、周りの点の並びから裏で求める。明暗を付けるのに使う。
//  ブロックごとに点を小さな立方体（ボクセル）に分け、隣の 27 個分の点に一番よく合う平面の向きをとる。
//  点ごとに近くの点を探すより速く、同じボクセルの点は同じ向きになる。
//  ブロックの境目では隣のブロックの点を見ないので、向きの精度が少し落ちる。
public class PointNormals {
    public readonly uint[] packed;     // 点ごとの向き（八面体展開、16bit×2）。上向き（y >= 0）にそろえてある
    public readonly int blockCount;
    public int FinishedBlocks => finishedBlocks;
    public float Seconds { get; private set; } // 全ブロックが終わるまでの時間

    readonly ConcurrentQueue<int> ready = new ConcurrentQueue<int>(); // 計算が終わり、GPU へ送れるブロック
    readonly Vector3[] positions;
    readonly PointBlocks.Block[] blocks;
    readonly int[] order;
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    int next = -1, finishedBlocks;
    volatile bool cancelled;

    // eye（点群の座標）に近いブロックから計算する
    public PointNormals(Vector3[] positions, PointBlocks.Block[] blocks, Vector3 eye) {
        this.positions = positions;
        this.blocks = blocks;
        packed = new uint[positions.Length];
        blockCount = blocks.Length;
        order = new int[blocks.Length];
        var dist = new float[blocks.Length];
        for (int i = 0; i < order.Length; i++) { order[i] = i; dist[i] = blocks[i].bounds.SqrDistance(eye); }
        Array.Sort(dist, order);

        // 描画のじゃまをしないよう、CPU の半分までを低い優先度で使う
        int threads = Mathf.Clamp(SystemInfo.processorCount / 2, 1, 8);
        for (int i = 0; i < threads; i++) {
            new Thread(Work) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "PointNormals" }.Start();
        }
    }

    public void Cancel() => cancelled = true;
    public bool TryTake(out int block) => ready.TryDequeue(out block);

    void Work() {
        var scratch = new Scratch();
        try {
            while (!cancelled) {
                int i = Interlocked.Increment(ref next);
                if (i >= order.Length) return;
                Compute(positions, blocks[order[i]], packed, scratch);
                if (Interlocked.Increment(ref finishedBlocks) == blockCount) Seconds = (float)clock.Elapsed.TotalSeconds;
                ready.Enqueue(order[i]);
            }
        } catch (Exception e) {
            Debug.LogException(e);
        }
    }

    // スレッドごとに使い回す作業領域
    class Scratch {
        public int[] voxelOf = new int[0], tableKey = new int[0], tableVoxel = new int[0], keys = new int[0];
        public double[] sums = new double[0];
        public uint[] result = new uint[0];
        public static void Fit<T>(ref T[] a, int n) { if (a.Length < n) a = new T[n + n / 4]; }
    }

    const int Sums = 10; // 点数、x y z、xx xy xz yy yz zz

    static void Compute(Vector3[] pos, PointBlocks.Block b, uint[] output, Scratch w) {
        Vector3 min = b.bounds.min, size = b.bounds.size;
        // 点の間隔に合わせてボクセルの大きさを決める
        float spacing = Mathf.Sqrt(Mathf.Max(size.x, 1f) * Mathf.Max(size.z, 1f) / b.count);
        float cell = Mathf.Max(0.5f, spacing * 1.2f);
        // 番号が int に収まる大きさにする
        while ((double)(size.x / cell + 3) * (size.y / cell + 3) * (size.z / cell + 3) > 2e9) cell *= 1.5f;
        int ny = (int)(size.y / cell) + 3, nz = (int)(size.z / cell) + 3;
        float inv = 1f / cell;

        // 各点のボクセルを決める（開番地法のハッシュ表）
        int bits = 4;
        while ((1 << bits) < b.count * 2L && bits < 30) bits++;
        int table = 1 << bits, mask = table - 1, shift = 32 - bits;
        Scratch.Fit(ref w.voxelOf, b.count);
        Scratch.Fit(ref w.keys, b.count);
        Scratch.Fit(ref w.tableKey, table);
        Scratch.Fit(ref w.tableVoxel, table);
        Array.Clear(w.tableKey, 0, table); // 0 = 空き。番号は必ず 1 以上になる
        int voxels = 0;
        for (int i = 0; i < b.count; i++) {
            Vector3 p = pos[b.start + i];
            int key = (((int)((p.x - min.x) * inv) + 1) * ny + (int)((p.y - min.y) * inv) + 1) * nz + (int)((p.z - min.z) * inv) + 1;
            int h = Hash(key, shift);
            while (w.tableKey[h] != 0 && w.tableKey[h] != key) h = (h + 1) & mask;
            if (w.tableKey[h] == 0) { w.tableKey[h] = key; w.tableVoxel[h] = voxels; w.keys[voxels++] = key; }
            w.voxelOf[i] = w.tableVoxel[h];
        }

        // ボクセルごとの合計（桁落ちを避けるため、ブロックの角からの位置で足す）
        Scratch.Fit(ref w.sums, voxels * Sums);
        Scratch.Fit(ref w.result, voxels);
        Array.Clear(w.sums, 0, voxels * Sums);
        var s = w.sums;
        for (int i = 0; i < b.count; i++) {
            Vector3 p = pos[b.start + i];
            double x = p.x - min.x, y = p.y - min.y, z = p.z - min.z;
            int o = w.voxelOf[i] * Sums;
            s[o]++; s[o + 1] += x; s[o + 2] += y; s[o + 3] += z;
            s[o + 4] += x * x; s[o + 5] += x * y; s[o + 6] += x * z; s[o + 7] += y * y; s[o + 8] += y * z; s[o + 9] += z * z;
        }

        for (int v = 0; v < voxels; v++) {
            double n = 0, x = 0, y = 0, z = 0, xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
            for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++) {
                int key = w.keys[v] + (dx * ny + dy) * nz + dz;
                if (key <= 0) continue;
                int h = Hash(key, shift);
                while (w.tableKey[h] != 0 && w.tableKey[h] != key) h = (h + 1) & mask;
                if (w.tableKey[h] == 0) continue;
                int o = w.tableVoxel[h] * Sums;
                n += s[o]; x += s[o + 1]; y += s[o + 2]; z += s[o + 3];
                xx += s[o + 4]; xy += s[o + 5]; xz += s[o + 6]; yy += s[o + 7]; yz += s[o + 8]; zz += s[o + 9];
            }
            Vector3 normal = Vector3.up; // 点が少なく決められない所は地面とみなす
            if (n >= 5) {
                x /= n; y /= n; z /= n;
                normal = SmallestAxis(xx / n - x * x, xy / n - x * y, xz / n - x * z, yy / n - y * y, yz / n - y * z, zz / n - z * z);
            }
            w.result[v] = Pack(normal);
        }
        for (int i = 0; i < b.count; i++) output[b.start + i] = w.result[w.voxelOf[i]];
    }

    static int Hash(int key, int shift) => (int)(((uint)key * 2654435769u) >> shift);

    // 3×3 の対称行列（点の散らばり）で、散らばりが一番小さい方向 = 面に垂直な方向
    static Vector3 SmallestAxis(double a, double b, double c, double d, double e, double f) {
        double q = (a + d + f) / 3;
        double p2 = (a - q) * (a - q) + (d - q) * (d - q) + (f - q) * (f - q) + 2 * (b * b + c * c + e * e);
        if (p2 < 1e-12) return Vector3.up;
        double p = Math.Sqrt(p2 / 6);
        double A = (a - q) / p, B = b / p, C = c / p, D = (d - q) / p, E = e / p, F = (f - q) / p;
        double half = (A * (D * F - E * E) - B * (B * F - E * C) + C * (B * E - D * C)) / 2;
        double phi = Math.Acos(Math.Max(-1, Math.Min(1, half))) / 3;
        double low = q + 2 * p * Math.Cos(phi + 2 * Math.PI / 3);
        // (行列 - low×単位行列) の行どうしの外積が、求める方向になる。一番長いものを使う
        double r0x = a - low, r1y = d - low, r2z = f - low;
        double x1 = b * e - c * r1y, y1 = c * b - r0x * e, z1 = r0x * r1y - b * b;     // 行0 × 行1
        double x2 = b * r2z - c * e, y2 = c * c - r0x * r2z, z2 = r0x * e - b * c;     // 行0 × 行2
        double x3 = r1y * r2z - e * e, y3 = e * c - b * r2z, z3 = b * e - r1y * c;     // 行1 × 行2
        double l1 = x1 * x1 + y1 * y1 + z1 * z1, l2 = x2 * x2 + y2 * y2 + z2 * z2, l3 = x3 * x3 + y3 * y3 + z3 * z3;
        if (l2 > l1) { x1 = x2; y1 = y2; z1 = z2; l1 = l2; }
        if (l3 > l1) { x1 = x3; y1 = y3; z1 = z3; l1 = l3; }
        if (l1 < 1e-8 * p2 * p2) return Vector3.up; // 点が一直線に並ぶなど、向きが決まらない
        double k = (y1 < 0 ? -1 : 1) / Math.Sqrt(l1);
        return new Vector3((float)(x1 * k), (float)(y1 * k), (float)(z1 * k));
    }

    // 上向きの半球だけなので、八面体の上半分をひし形のまま 2 つの値にする
    public static uint Pack(Vector3 n) {
        float k = 1f / (Mathf.Abs(n.x) + Mathf.Abs(n.y) + Mathf.Abs(n.z));
        uint x = (uint)Mathf.RoundToInt((n.x * k * 0.5f + 0.5f) * 65535f), z = (uint)Mathf.RoundToInt((n.z * k * 0.5f + 0.5f) * 65535f);
        return x | (z << 16);
    }
}
