using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

// Быстрое обновление: сравнивает установленный патч с новым и пишет в готовый файл только изменившиеся места.
// Каждое место берётся из исходной игры, а не из старого файла, поэтому прерванную запись можно просто повторить.
public static partial class YakuzaDelta
{
    internal class Seg { public int Kind, Op, OpEnd; public long Pos, Len, Src, SLen, TLen, Pool; }
    internal class Ykd { public long SrcSize, DstSize; public List<Seg> Segs = new List<Seg>(); public byte[] Ops, Pool; }

    public struct Part { public long Pos, Len; internal int Seg; internal bool Lit; }
    public class Plan { internal Ykd New; public List<Part> Parts = new List<Part>(); public long Bytes, Size; }

    static Ykd Parse(string path)
    {
        Ykd y = new Ykd(); byte[] segs; uint count;
        using (BinaryReader r = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)))
        {
            if (r.ReadUInt32() != 0x31444B59) throw new InvalidDataException("Это не файл патча.");
            y.SrcSize = r.ReadInt64(); y.DstSize = r.ReadInt64(); count = r.ReadUInt32(); segs = Section(r); y.Ops = Section(r); y.Pool = Section(r);
        }
        int sp = 0, op = 0; long pos = 0, prev = 0, pool = 0;
        for (uint i = 0; i < count; i++)
        {
            Seg s = new Seg(); s.Kind = segs[sp++]; s.Pos = pos; s.Len = (long)Var(segs, ref sp); s.Op = op; s.Pool = pool;
            if (s.Kind > 4 || s.Len < 0 || s.Len > y.DstSize - pos) throw new InvalidDataException("Повреждён патч.");
            if (s.Kind != 3)
            {
                s.Src = prev + Zig(Var(segs, ref sp)); s.SLen = s.Kind == 0 ? s.Len : (long)Var(segs, ref sp); prev = s.Src + s.SLen;
                if (s.Src < 0 || s.SLen < 0 || s.Src > y.SrcSize - s.SLen) throw new InvalidDataException("Повреждён патч.");
                if (s.Kind != 0)
                {
                    s.TLen = s.Kind == 4 ? (long)Var(segs, ref sp) : s.Len; long t = 0;
                    while (t < s.TLen)
                    {
                        ulong v = Var(y.Ops, ref op); long n = (long)(v >> 1), d = Zig(Var(y.Ops, ref op));
                        if (n <= 0 || n > s.TLen - t) throw new InvalidDataException("Повреждён патч.");
                        if ((v & 1) != 0) { pool += d + n; if (pool - n < 0 || pool > y.Pool.Length) throw new InvalidDataException("Повреждён патч."); }
                        t += n;
                    }
                }
            }
            s.OpEnd = op; pos += s.Len; y.Segs.Add(s);
        }
        if (pos != y.DstSize) throw new InvalidDataException("Повреждён патч.");
        return y;
    }

    /// Отпечаток содержимого куска: совпал отпечаток, значит совпадут и готовые байты.
    static string Id(Ykd y, Seg s, HashAlgorithm h)
    {
        MemoryStream m = new MemoryStream(); BinaryWriter w = new BinaryWriter(m);
        w.Write(s.Kind); w.Write(s.Len); w.Write(s.Src); w.Write(s.SLen); w.Write(s.TLen);
        // Соседние команды склеиваем: сборщик может нарезать одни и те же данные по-разному.
        int op = s.Op; long pool = s.Pool, src = 0, run = 0; bool lit = false;
        while (op < s.OpEnd)
        {
            ulong v = Var(y.Ops, ref op); int n = (int)(v >> 1); long d = Zig(Var(y.Ops, ref op)); bool l = (v & 1) != 0;
            if (run > 0 && (l != lit || (!l && d != 0))) { w.Write(run); run = 0; }
            if (run == 0) { w.Write(l); if (!l) w.Write(src + d); }
            if (l) { w.Write(y.Pool, (int)(pool + d), n); pool += d + n; } else src += d + n;
            run += n; lit = l;
        }
        w.Write(run);
        return Convert.ToBase64String(h.ComputeHash(m.GetBuffer(), 0, (int)m.Length));
    }

    static void Add(Plan p, long pos, long len, int seg, bool lit)
    {
        if (len <= 0) return; Part x = new Part(); x.Pos = pos; x.Len = len; x.Seg = seg; x.Lit = lit; p.Parts.Add(x); p.Bytes += len;
    }

    struct Run { public long Pos, Len, From; public bool Lit; }
    static List<Run> Runs(Ykd y, Seg s)
    {
        List<Run> l = new List<Run>(); int op = s.Op; long t = 0, src = 0, pool = s.Pool;
        while (op < s.OpEnd)
        {
            ulong v = Var(y.Ops, ref op); Run x = new Run(); x.Len = (long)(v >> 1); long d = Zig(Var(y.Ops, ref op)); x.Lit = (v & 1) != 0; x.Pos = t;
            if (x.Lit) { x.From = pool + d; pool = x.From + x.Len; } else { x.From = src + d; src = x.From + x.Len; }
            t += x.Len; l.Add(x);
        }
        return l;
    }

    /// Отличия внутри одного несжатого куска. Соседние места ближе 64 КБ пишем одним заходом.
    static void Inner(Plan p, Ykd a, Seg q, Ykd b, Seg s, int seg)
    {
        const long Gap = 1 << 16; List<Run> x = Runs(a, q), y = Runs(b, s); int i = 0, j = 0; long at = 0, lo = -1, hi = 0; bool lit = true;
        while (at < s.TLen)
        {
            Run u = x[i], v = y[j]; long end = Math.Min(u.Pos + u.Len, v.Pos + v.Len), f = at, t = end;
            if (u.Lit && v.Lit)
            {
                long du = u.From - u.Pos, dv = v.From - v.Pos;
                while (f < t && a.Pool[f + du] == b.Pool[f + dv]) f++;
                while (t > f && a.Pool[t - 1 + du] == b.Pool[t - 1 + dv]) t--;
            }
            else if (!u.Lit && !v.Lit && u.From - u.Pos == v.From - v.Pos) f = t;
            if (f < t)
            {
                if (lo >= 0 && f - hi > Gap) { Add(p, s.Pos + lo, hi - lo, seg, lit); lo = -1; }
                if (lo < 0) { lo = f; lit = true; }
                hi = t; lit &= v.Lit;
            }
            at = end; if (u.Pos + u.Len == end) i++; if (v.Pos + v.Len == end) j++;
        }
        if (lo >= 0) Add(p, s.Pos + lo, hi - lo, seg, lit);
    }

    public static Plan Compare(string installed, string fresh)
    {
        Ykd a = Parse(installed), b = Parse(fresh); if (a.SrcSize != b.SrcSize) throw new InvalidDataException("Патчи от разных файлов.");
        Plan p = new Plan(); p.New = b; p.Size = b.DstSize; int o = 0;
        using (SHA256 h = new SHA256CryptoServiceProvider())
            for (int i = 0; i < b.Segs.Count; i++)
            {
                Seg s = b.Segs[i]; while (o < a.Segs.Count && a.Segs[o].Pos + a.Segs[o].Len <= s.Pos) o++;
                if (s.Kind != 0 && s.Kind != 3)
                {
                    Seg q = o < a.Segs.Count ? a.Segs[o] : null;
                    if (q == null || q.Pos != s.Pos || q.Len != s.Len || q.Kind != s.Kind || q.Src != s.Src || q.SLen != s.SLen) Add(p, s.Pos, s.Len, i, false);
                    else if (s.Kind != 4) Inner(p, a, q, b, s, i);
                    else if (Id(a, q, h) != Id(b, s, h)) Add(p, s.Pos, s.Len, i, false);
                    continue;
                }
                long at = s.Pos, end = s.Pos + s.Len;
                for (int k = o; k < a.Segs.Count && at < end && a.Segs[k].Pos < end; k++)
                {
                    Seg q = a.Segs[k]; if (q.Kind != s.Kind || (s.Kind == 0 && q.Src - q.Pos != s.Src - s.Pos)) continue;
                    long f = Math.Max(at, q.Pos), t = Math.Min(end, q.Pos + q.Len); if (t <= f) continue;
                    Add(p, at, f - at, i, false); at = t;
                }
                Add(p, at, end - at, i, false);
            }
        return p;
    }

    /// Пишет в target места из плана. progress получает число записанных байтов.
    public static void Patch(Stream f, Plan p, string target, Action<long> progress)
    {
        if (f.Length != p.New.SrcSize) throw new InvalidDataException("Размер исходного файла не подходит.");
        long done = 0; int madeFor = -1; byte[] made = null, buf = new byte[1 << 20], zero = new byte[1 << 16];
        using (FileStream o = new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1 << 16))
        {
            if (o.Length < p.Size) o.SetLength(p.Size);
            foreach (Part x in p.Parts)
            {
                Seg s = p.New.Segs[x.Seg]; o.Position = x.Pos;
                if (s.Kind == 3) for (long n = x.Len; n > 0; ) { int k = (int)Math.Min(n, zero.Length); o.Write(zero, 0, k); n -= k; }
                else if (s.Kind == 0) { f.Position = s.Src + x.Pos - s.Pos; for (long n = x.Len; n > 0; ) { int k = (int)Math.Min(n, buf.Length); Fill(f, buf, k); o.Write(buf, 0, k); n -= k; progress(done + x.Len - n); } }
                else if (x.Lit)
                {
                    // Меняются только новые данные: читаем место из файла, кладём их поверх и пишем обратно. Исходник не нужен.
                    byte[] t = new byte[checked((int)x.Len)]; Fill(o, t, t.Length); long from = x.Pos - s.Pos, to = from + x.Len;
                    foreach (Run q in Runs(p.New, s)) if (q.Lit) { long a = Math.Max(from, q.Pos), b = Math.Min(to, q.Pos + q.Len); if (a < b) Buffer.BlockCopy(p.New.Pool, (int)(q.From + a - q.Pos), t, (int)(a - from), (int)(b - a)); }
                    o.Position = x.Pos; o.Write(t, 0, t.Length);
                }
                else { if (madeFor != x.Seg) { made = Make(f, p.New, s); madeFor = x.Seg; } o.Write(made, (int)(x.Pos - s.Pos), (int)x.Len); }
                done += x.Len; progress(done);
            }
            o.SetLength(p.Size); o.Flush(true);
        }
    }
    static byte[] Make(Stream f, Ykd y, Seg s)
    {
        byte[] a = new byte[checked((int)s.SLen)]; f.Position = s.Src; Fill(f, a, a.Length);
        if (s.Kind == 2) a = Unpack(a); else if (s.Kind == 4) a = Split(a);
        byte[] t = new byte[checked((int)s.TLen)]; int tp = 0, op = s.Op; long src = 0, pool = s.Pool;
        while (op < s.OpEnd)
        {
            ulong v = Var(y.Ops, ref op); int n = (int)(v >> 1); long d = Zig(Var(y.Ops, ref op));
            if ((v & 1) == 0) { Buffer.BlockCopy(a, checked((int)(src + d)), t, tp, n); src += d + n; } else { Buffer.BlockCopy(y.Pool, (int)(pool + d), t, tp, n); pool += d + n; }
            tp += n;
        }
        return s.Kind == 4 ? Join(t, checked((int)s.Len)) : t;
    }
}
