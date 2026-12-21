using UnityEngine;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

public static class PtsReader {
    // 読み込み結果：位置と色（0〜1 ではなくファイルの値そのまま）
    public class Result {
        public Vector3[] positions;
        public Vector3[] colors;
        public int Count => positions.Length;
    }

    // テキストを1行ずつ読み、別スレッドでパースする（数GBのファイルでも文字列全体をメモリに載せない）
    public static Task<Result> Load(string path, LoadProgress progress = null) {
        return Task.Run(() => {
            // 1行およそ 35 バイトとして容量を先に確保する（List の拡張で巨大な配列を何度もコピーしないため）
            long fileLen = new FileInfo(path).Length;
            int cap = (int)Math.Min(int.MaxValue / 2, Math.Max(1 << 16, fileLen / 35));
            var pos = new List<Vector3>(cap);
            var col = new List<Vector3>(cap);
            var buf = new float[6];
            int skipped = 0, lines = 0;
            using (var reader = new StreamReader(path, System.Text.Encoding.ASCII, false, 1 << 20)) {
                string line;
                while ((line = reader.ReadLine()) != null) {
                    if (progress != null && (++lines & 0xFFFF) == 0)
                        progress.Set("Reading", (float)((double)reader.BaseStream.Position / Math.Max(1, fileLen)));
                    if (!ParseRow(line, buf)) { skipped++; continue; }
                    // 測量データは Z が高さ。Unity は Y が上なので入れ替える
                    pos.Add(new Vector3(buf[0], buf[2], buf[1]));
                    col.Add(new Vector3(buf[3], buf[4], buf[5]));
                }
            }
            if (skipped > 0) Debug.LogWarning($"PtsReader: {skipped} 行を読み飛ばしました ({path})");
            return new Result { positions = pos.ToArray(), colors = col.ToArray() };
        });
    }

    // 区切りは空白・タブの連続も許容。CR も無視する。6列未満の行は読み飛ばす
    private static bool ParseRow(string row, float[] buf) {
        int n = 0, i = 0, len = row.Length;
        while (n < 6) {
            while (i < len && char.IsWhiteSpace(row[i])) i++;
            if (i >= len) return false;
            int start = i;
            while (i < len && !char.IsWhiteSpace(row[i])) i++;
            if (!float.TryParse(row.AsSpan(start, i - start), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out buf[n])) return false;
            n++;
        }
        return true;
    }
}
