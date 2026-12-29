using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Threading.Tasks;

// Копия installer/tools/YakuzaDelta.cs. Отличия: исходник читается из любого потока (в том числе из ISO), есть прогресс и отмена.
// Меняется формат .ykd: сначала правим там, потом здесь, и поднимаем поле min в launcher.json.
public static partial class YakuzaDelta
{
    static byte[] Section(BinaryReader r)
    {
        long raw = r.ReadInt64(), packed = r.ReadInt64();
        if (raw < 0 || raw > int.MaxValue || packed < 0 || packed > int.MaxValue) throw new InvalidDataException("Повреждён раздел патча.");
        byte[] z = r.ReadBytes((int)packed);
        if (z.Length != packed) throw new InvalidDataException("Файл патча обрезан.");
        byte[] d = new byte[raw];
        using (DeflateStream s = new DeflateStream(new MemoryStream(z), CompressionMode.Decompress))
        {
            Fill(s, d, d.Length);
            if (s.ReadByte() != -1) throw new InvalidDataException("Лишние данные в патче.");
        }
        return d;
    }
    static void Fill(Stream s, byte[] b, int n)
    {
        int o = 0;
        while (o < n) { int k = s.Read(b, o, n - o); if (k <= 0) throw new EndOfStreamException("Неожиданный конец файла."); o += k; }
    }
    static ulong Var(byte[] b, ref int p)
    {
        ulong v = 0; int s = 0;
        while (true) { byte c = b[p++]; v |= (ulong)(c & 127) << s; if (c < 128) return v; s += 7; if (s > 63) throw new InvalidDataException("Повреждён патч."); }
    }
    static long Zig(ulong v) { return (v & 1) != 0 ? -(long)(v >> 1) - 1 : (long)(v >> 1); }

    // Распаковка CRILAYLA: стандартное сжатие записей в архивах CPK.
    static byte[] Unpack(byte[] d)
    {
        if (d.Length < 272 || BitConverter.ToUInt64(d, 0) != 0x414C59414C495243UL) throw new InvalidDataException("Неожиданный формат записи CPK.");
        int n = BitConverter.ToInt32(d, 8), z = BitConverter.ToInt32(d, 12);
        byte[] r = new byte[checked(n + 256)];
        Buffer.BlockCopy(d, 16 + z, r, 0, 256);
        int p = r.Length, pos = 16 + z, bits = 0; uint acc = 0;
        int[] w = { 2, 3, 5, 8 };
        while (p > 256)
        {
            if (Bits(d, ref pos, ref acc, ref bits, 1) != 0)
            {
                int off = (int)Bits(d, ref pos, ref acc, ref bits, 13) + 3, size = 3, i; uint q = 0;
                for (i = 0; i < 4; i++) { q = Bits(d, ref pos, ref acc, ref bits, w[i]); size += (int)q; if (q != (1u << w[i]) - 1) break; }
                if (i == 4) while (q == 255) { q = Bits(d, ref pos, ref acc, ref bits, 8); size += (int)q; }
                if (size > p - 256) throw new InvalidDataException("Повреждена запись CPK.");
                while (size-- > 0) { p--; r[p] = r[p + off]; }
            }
            else { p--; r[p] = (byte)Bits(d, ref pos, ref acc, ref bits, 8); }
        }
        return r;
    }
    static uint Bits(byte[] d, ref int pos, ref uint acc, ref int bits, int k)
    {
        while (bits < k) { acc = (acc << 8) | d[--pos]; bits += 8; }
        bits -= k;
        return (acc >> bits) & ((1u << k) - 1);
    }

    // Сжатая запись, разложенная на команды: литерал = байт, копия = 1<<31 | смещение<<18 | длина.
    // Так отличия между двумя сжатыми записями остаются маленькими, а сборка обратно точна до байта.
    static byte[] Split(byte[] d)
    {
        if (d.Length < 272 || BitConverter.ToUInt64(d, 0) != 0x414C59414C495243UL) throw new InvalidDataException("Неожиданный формат записи CPK.");
        int n = BitConverter.ToInt32(d, 8), z = BitConverter.ToInt32(d, 12);
        if (n < 0 || z < 0 || 16L + z + 256 != d.Length) throw new InvalidDataException("Повреждена запись CPK.");
        uint[] t = new uint[checked(67 + n)];
        t[0] = (uint)n; t[1] = (uint)z; Buffer.BlockCopy(d, 16 + z, t, 12, 256);
        int c = 67, p = n, pos = 16 + z, bits = 0; ulong acc = 0;
        while (p > 0)
        {
            while (bits <= 48) { acc = acc << 8 | (pos > 0 ? d[pos - 1] : 0UL); pos--; bits += 8; }
            if ((acc >> (bits - 1) & 1) == 0) { t[c++] = (uint)(acc >> (bits - 9)) & 255; bits -= 9; p--; continue; }
            uint off = (uint)(acc >> (bits - 14)) & 8191, q; int size = 3; bits -= 14;
            q = (uint)(acc >> (bits - 2)) & 3; bits -= 2; size += (int)q;
            if (q == 3)
            {
                q = (uint)(acc >> (bits - 3)) & 7; bits -= 3; size += (int)q;
                if (q == 7)
                {
                    q = (uint)(acc >> (bits - 5)) & 31; bits -= 5; size += (int)q;
                    if (q == 31) do
                    {
                        if (bits < 8) { acc = acc << 8 | (pos > 0 ? d[pos - 1] : 0UL); pos--; bits += 8; }
                        q = (uint)(acc >> (bits - 8)) & 255; bits -= 8; size += (int)q;
                    } while (q == 255);
                }
            }
            if (size > p || size > 262143) throw new InvalidDataException("Повреждена запись CPK.");
            t[c++] = 0x80000000u | off << 18 | (uint)size; p -= size;
        }
        pos += bits / 8;
        if (pos < 16) throw new InvalidDataException("Повреждена запись CPK.");
        t[2] = (uint)(pos - 16);
        byte[] r = new byte[checked(c * 4)]; Buffer.BlockCopy(t, 0, r, 0, r.Length);
        return r;
    }
    static readonly int Lanes = Math.Max(1, Math.Min(4, Environment.ProcessorCount));
    static void Flush(Queue<Task<byte[]>> q, Stream o, int left)
    {
        while (q.Count > left) { byte[] b = q.Dequeue().Result; o.Write(b, 0, b.Length); }
    }
    // Очередь разобранных записей: первой стоит текущая, дальше ближайшие записи режима 4.
    static void Ahead(Stream f, Queue<Task<byte[]>> q, byte[] segs, int sp, long prev, uint next, uint count, long so, int sl, long srcSize)
    {
        if (q.Count == 0) q.Enqueue(Load(f, so, sl));
        int have = 1, len0 = (int)Var(segs, ref sp);
        for (uint i = next; i < count && have < Lanes; i++)
        {
            int kind = segs[sp++]; long len = (long)Var(segs, ref sp);
            if (kind == 3) continue;
            long s = prev + Zig(Var(segs, ref sp)), l = kind == 0 ? len : (long)Var(segs, ref sp);
            prev = s + l;
            if (kind != 4) continue;
            Var(segs, ref sp); have++;
            if (have > q.Count) { if (s < 0 || l < 0 || s > srcSize - l) return; q.Enqueue(Load(f, s, checked((int)l))); }
        }
    }
    static Task<byte[]> Load(Stream f, long so, int sl)
    {
        byte[] a = new byte[sl]; f.Position = so; Fill(f, a, sl);
        return Task.Factory.StartNew(() => Split(a));
    }
    static byte[] Join(byte[] b, int len)
    {
        if (b.Length < 268 || b.Length % 4 != 0) throw new InvalidDataException("Повреждён патч.");
        uint[] t = new uint[b.Length / 4]; Buffer.BlockCopy(b, 0, t, 0, b.Length);
        int z = checked((int)t[1]);
        if (16L + z + 256 != len) throw new InvalidDataException("Повреждён патч.");
        byte[] d = new byte[len];
        Buffer.BlockCopy(BitConverter.GetBytes(0x414C59414C495243UL), 0, d, 0, 8);
        Buffer.BlockCopy(b, 0, d, 8, 8); Buffer.BlockCopy(b, 12, d, 16 + z, 256);
        int pos = 16 + z, bits = 0; ulong acc = 0; int[] w = { 2, 3, 5, 8 };
        for (int i = 67; i < t.Length; i++)
        {
            uint x = t[i];
            if ((x >> 31) != 0)
            {
                uint s = (x & 262143) - 3; acc = acc << 14 | 8192 | ((x >> 18) & 8191); bits += 14;
                int j;
                for (j = 0; j < 4; j++) { uint m = (1u << w[j]) - 1, q = s < m ? s : m; acc = acc << w[j] | q; bits += w[j]; s -= q; if (q != m) break; }
                while (bits >= 8) { d[--pos] = (byte)(acc >> (bits - 8)); bits -= 8; }
                if (j == 4) { uint q; do { q = s < 255 ? s : 255; acc = acc << 8 | q; d[--pos] = (byte)(acc >> bits); s -= q; } while (q == 255); }
            }
            else { acc = acc << 9 | (x & 255); bits += 9; while (bits >= 8) { d[--pos] = (byte)(acc >> (bits - 8)); bits -= 8; } }
        }
        if (bits > 0) d[--pos] = (byte)(acc << (8 - bits));
        if (pos - 16 != t[2]) throw new InvalidDataException("Повреждён патч.");
        return d;
    }

    public static void Apply(Stream f, string patch, Stream o, Action<long> progress)
    {
        byte[] segs, ops, pool; long srcSize, dstSize; uint count;
        using (BinaryReader r = new BinaryReader(new FileStream(patch, FileMode.Open, FileAccess.Read, FileShare.Read)))
        {
            if (r.ReadUInt32() != 0x31444B59) throw new InvalidDataException("Это не файл патча.");
            srcSize = r.ReadInt64(); dstSize = r.ReadInt64(); count = r.ReadUInt32();
            segs = Section(r); ops = Section(r); pool = Section(r);
        }
        byte[] buf = new byte[1 << 20], zero = new byte[4096];
        {
            if (f.Length != srcSize) throw new InvalidDataException("Размер исходного файла не подходит.");
            Queue<Task<byte[]>> ahead = new Queue<Task<byte[]>>(), output = new Queue<Task<byte[]>>();
            int sp = 0, op = 0; long done = 0, prev = 0, expPool = 0;
            for (uint i = 0; i < count; i++)
            {
                int kind = segs[sp++]; long len = (long)Var(segs, ref sp);
                if (len < 0 || len > dstSize - done) throw new InvalidDataException("Повреждён патч.");
                if (kind != 4 && (kind != 3 || output.Count > 0)) Flush(output, o, 0);
                if (kind == 3) { for (long n = len; n > 0; ) { int k = (int)Math.Min(n, zero.Length); o.Write(zero, 0, k); n -= k; } }
                else if (kind <= 2 || kind == 4)
                {
                    long so = prev + Zig(Var(segs, ref sp)), sl = kind == 0 ? len : (long)Var(segs, ref sp);
                    if (so < 0 || sl < 0 || so > srcSize - sl) throw new InvalidDataException("Повреждён патч.");
                    prev = so + sl; f.Position = so;
                    if (kind == 0) { for (long n = len; n > 0; ) { int k = (int)Math.Min(n, buf.Length); Fill(f, buf, k); o.Write(buf, 0, k); n -= k; } }
                    else
                    {
                        byte[] a;
                        if (kind == 4)
                        {
                            // Заранее разбираем несколько следующих записей в фоне.
                            Ahead(f, ahead, segs, sp, prev, i + 1, count, so, (int)sl, srcSize);
                            a = ahead.Dequeue().Result;
                        }
                        else { a = new byte[checked((int)sl)]; f.Position = so; Fill(f, a, a.Length); if (kind == 2) a = Unpack(a); }
                        byte[] t = new byte[checked((int)(kind == 4 ? (long)Var(segs, ref sp) : len))]; int tp = 0; long expSrc = 0;
                        while (tp < t.Length)
                        {
                            ulong v = Var(ops, ref op); int n = checked((int)(v >> 1)); long d = Zig(Var(ops, ref op));
                            if (n == 0) throw new InvalidDataException("Повреждён патч.");
                            if ((v & 1) == 0) { long s = expSrc + d; Buffer.BlockCopy(a, checked((int)s), t, tp, n); expSrc = s + n; }
                            else { long s = expPool + d; Buffer.BlockCopy(pool, checked((int)s), t, tp, n); expPool = s + n; }
                            tp += n;
                        }
                        if (kind == 4) { byte[] u = t; int ln = checked((int)len); output.Enqueue(Task.Factory.StartNew(() => Join(u, ln))); if (output.Count >= Lanes) Flush(output, o, 1); }
                        else { Flush(output, o, 0); o.Write(t, 0, t.Length); }
                    }
                }
                else throw new InvalidDataException("Повреждён патч.");
                done += len;
                progress(done);
            }
            Flush(output, o, 0);
            if (done != dstSize || op != ops.Length || sp != segs.Length) throw new InvalidDataException("Патч применён не полностью.");
        }
    }
}
