using UnityEngine;

// 点群を水平方向の格子（ブロック）に分ける。
// 各ブロックの中は点をランダムに並べ替えておくので、先頭から n 点だけ描けば一様に間引いた結果になる。
public class PointBlocks {
    public struct Block {
        public int start;     // 並べ替え後の配列での開始位置
        public int count;
        public Bounds bounds; // 点群のローカル座標
    }

    public Block[] blocks;

    // pts の配列は並べ替えた新しい配列に置き換わる
    public static PointBlocks Build(PtsReader.Result pts, float cellSize, LoadProgress progress = null) {
        var pos = pts.positions;
        var col = pts.colors;
        int n = pos.Length;
        var result = new PointBlocks();
        if (n == 0) { result.blocks = new Block[0]; return result; }

        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        for (int i = 0; i < n; i++) {
            var p = pos[i];
            if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
            if (p.z < minZ) minZ = p.z; if (p.z > maxZ) maxZ = p.z;
        }
        int nx = Mathf.Max(1, Mathf.CeilToInt((maxX - minX) / cellSize + 1e-3f));
        int nz = Mathf.Max(1, Mathf.CeilToInt((maxZ - minZ) / cellSize + 1e-3f));
        int cells = nx * nz;

        // 各点のセル番号と、セルごとの点数
        var cellOf = new int[n];
        var counts = new int[cells];
        for (int i = 0; i < n; i++) {
            int cx = Mathf.Min(nx - 1, (int)((pos[i].x - minX) / cellSize));
            int cz = Mathf.Min(nz - 1, (int)((pos[i].z - minZ) / cellSize));
            int c = cz * nx + cx;
            cellOf[i] = c;
            counts[c]++;
        }

        // セルごとの開始位置（計数ソート）
        var starts = new int[cells];
        var cursor = new int[cells];
        for (int c = 0, s = 0; c < cells; c++) { starts[c] = s; cursor[c] = s; s += counts[c]; }

        var newPos = new Vector3[n];
        var newCol = new Vector3[n];
        for (int i = 0; i < n; i++) {
            int d = cursor[cellOf[i]]++;
            newPos[d] = pos[i];
            newCol[d] = col[i];
        }
        cellOf = null;

        // セル内をシャッフルし、範囲を求める
        var rng = new System.Random(12345);
        var list = new System.Collections.Generic.List<Block>();
        for (int c = 0; c < cells; c++) {
            int s = starts[c], cnt = counts[c];
            if (cnt == 0) continue;
            if (progress != null && (c & 63) == 0) progress.Set("Building blocks", (float)s / n);
            for (int i = cnt - 1; i > 0; i--) {
                int j = rng.Next(i + 1);
                int a = s + i, b = s + j;
                var tp = newPos[a]; newPos[a] = newPos[b]; newPos[b] = tp;
                var tc = newCol[a]; newCol[a] = newCol[b]; newCol[b] = tc;
            }
            var bounds = new Bounds(newPos[s], Vector3.zero);
            for (int i = s + 1; i < s + cnt; i++) bounds.Encapsulate(newPos[i]);
            list.Add(new Block { start = s, count = cnt, bounds = bounds });
        }

        pts.positions = newPos;
        pts.colors = newCol;
        result.blocks = list.ToArray();
        return result;
    }
}
