using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

// 読み込みの進み具合（別スレッドから書き、メインスレッドで表示する）
public class LoadProgress {
    public volatile string stage = "";
    public volatile float value;   // 0〜1
    public void Set(string s, float v) { stage = s; value = v; }
}

// 点群のバイナリ形式（.pcb）。ブロック分割・シャッフル済みの並びをそのまま保存するので、
// 読み込みはファイルから配列へのコピーだけで済む。
//   ヘッダ : "PCB1" / version / 点数 / ブロックの一辺 / ブロック数
//   ブロック: start, count, bounds.center(xyz), bounds.size(xyz)
//   本体   : positions (float3 × 点数, Y-up) / colors (float3 × 点数, ファイルの値そのまま)
public static class PcbFile {
    public const string Extension = ".pcb";
    public const string WallExtension = ".wall"; // 計算で補った建物の壁の点。中身は .pcb と同じ形式で、同名の点群と一緒に読む
    public const string WaterExtension = ".water"; // 計算で補った川・池・海の水面の点。扱いは .wall と同じ
    const uint Magic = 0x31424350; // "PCB1"
    const int Version = 1;
    const int Chunk = 1 << 22;     // 一度に読み書きする点数（約48MB）

    public static bool IsPcb(string path) =>
        string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase);

    public static void Save(string path, PtsReader.Result pts, PointBlocks blocks, float cellSize, LoadProgress progress = null) {
        string tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
        using (var w = new BinaryWriter(fs)) {
            int n = pts.Count;
            w.Write(Magic); w.Write(Version); w.Write(n); w.Write(cellSize); w.Write(blocks.blocks.Length);
            foreach (var b in blocks.blocks) {
                w.Write(b.start); w.Write(b.count);
                w.Write(b.bounds.center.x); w.Write(b.bounds.center.y); w.Write(b.bounds.center.z);
                w.Write(b.bounds.size.x); w.Write(b.bounds.size.y); w.Write(b.bounds.size.z);
            }
            w.Flush();
            WriteArray(fs, pts.positions, progress, 0f);
            WriteArray(fs, pts.colors, progress, 0.5f);
        }
        if (File.Exists(path)) File.Delete(path);
        File.Move(tmp, path);
    }

    public static (PtsReader.Result pts, PointBlocks blocks, float cellSize) Load(string path, LoadProgress progress = null) {
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
        using (var r = new BinaryReader(fs)) {
            if (r.ReadUInt32() != Magic) throw new InvalidDataException("Not a PCB file: " + Path.GetFileName(path));
            int ver = r.ReadInt32();
            if (ver != Version) throw new InvalidDataException($"Unsupported PCB version {ver}");
            int n = r.ReadInt32();
            float cellSize = r.ReadSingle();
            int nb = r.ReadInt32();
            var list = new PointBlocks.Block[nb];
            for (int i = 0; i < nb; i++) {
                int s = r.ReadInt32(), c = r.ReadInt32();
                var center = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                var size = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                list[i] = new PointBlocks.Block { start = s, count = c, bounds = new Bounds(center, size) };
            }
            var pos = new Vector3[n];
            var col = new Vector3[n];
            ReadArray(fs, pos, progress, 0f);
            ReadArray(fs, col, progress, 0.5f);
            return (new PtsReader.Result { positions = pos, colors = col }, new PointBlocks { blocks = list }, cellSize);
        }
    }

    static void WriteArray(Stream s, Vector3[] a, LoadProgress p, float baseValue) {
        for (int i = 0; i < a.Length; i += Chunk) {
            int len = Math.Min(Chunk, a.Length - i);
            s.Write(MemoryMarshal.AsBytes(new ReadOnlySpan<Vector3>(a, i, len)));
            p?.Set("Saving", baseValue + 0.5f * (i + len) / Math.Max(1, a.Length));
        }
    }

    static void ReadArray(Stream s, Vector3[] a, LoadProgress p, float baseValue) {
        for (int i = 0; i < a.Length; i += Chunk) {
            int len = Math.Min(Chunk, a.Length - i);
            var bytes = MemoryMarshal.AsBytes(new Span<Vector3>(a, i, len));
            while (bytes.Length > 0) {
                int got = s.Read(bytes);
                if (got <= 0) throw new EndOfStreamException("PCB file is truncated");
                bytes = bytes.Slice(got);
            }
            p?.Set("Reading", baseValue + 0.5f * (i + len) / Math.Max(1, a.Length));
        }
    }
}
