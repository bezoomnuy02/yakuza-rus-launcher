// Проверка на настоящем образе без записи на диск. Real.exe quick ISO | sample ISO | diff ISO АРХИВ АРХИВ | hash ISO ФАЙЛ | apply ISO ФАЙЛ АРХИВ
using System; using System.IO; using System.IO.Compression; using System.Diagnostics; using System.Security.Cryptography; using YakuzaRu;
static class R
{
    static int Main(string[] a)
    {
        if (a[0] == "fuzz")
        {
            int bad = 0; long part = 0, all = 0;
            for (int i = 0; File.Exists(a[1] + "/" + i + ".src"); i++)
            {
                string b = a[1] + "/" + i; foreach (string k in new string[] { "a", "b" }) using (FileStream s = File.OpenRead(b + ".src")) using (FileStream u = File.Create(b + "." + k + "out")) YakuzaDelta.Apply(s, b + "." + k, u, delegate { });
                YakuzaDelta.Plan p = YakuzaDelta.Compare(b + ".a", b + ".b"); part += p.Bytes; all += p.Size;
                using (FileStream s = File.OpenRead(b + ".src"))
                {
                    int stop = i % 3; // часть прогонов обрываем и повторяем
                    if (stop > 0 && p.Bytes > 0) try { YakuzaDelta.Patch(s, p, b + ".aout", delegate(long n) { if (n >= p.Bytes * stop / 3) throw new OperationCanceledException(); }); } catch (OperationCanceledException) { }
                    YakuzaDelta.Patch(s, p, b + ".aout", delegate { });
                }
                if (Hash.File(b + ".aout", delegate { }) != Hash.File(b + ".bout", delegate { })) { bad++; Console.WriteLine("РАСХОЖДЕНИЕ " + i); }
            }
            Console.WriteLine("случайные патчи: ошибок " + bad + ", записано " + part * 100 / Math.Max(1, all) + "% объёма"); return bad;
        }
        Stopwatch w = Stopwatch.StartNew(); Checker.Load(File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "y12.json"))); Game g = Checker.Quick(a[1]);
        if (a[0] == "quick") { Checker.Content(g, new Ctl()); Console.WriteLine("проверка образа пройдена, " + w.Elapsed.TotalSeconds.ToString("0.0") + " с"); return 0; }
        if (a[0] == "sample") { foreach (Original x in Checker.Files) if (x.Size > 1 << 26) using (Stream s = g.Open(x.Path)) Console.WriteLine(Path.GetFileName(x.Path) + " " + Checker.Sample(s)); return 0; }
        if (a[0] == "diff") // сколько запишет обновление со сборки a[2] на a[3]
        {
            foreach (Original x in Checker.Files)
            {
                string n = Path.GetFileName(x.Path); if (!n.StartsWith("Ogre")) continue; string[] t = new string[2];
                for (int k = 0; k < 2; k++) { t[k] = Path.GetTempFileName(); using (ZipArchive z = ZipFile.OpenRead(a[2 + k])) using (Stream i = z.GetEntry("Yakuza_1_2_HD_RU/delta/" + n + ".ykd").Open()) using (FileStream u = File.Create(t[k])) i.CopyTo(u); }
                YakuzaDelta.Plan p = YakuzaDelta.Compare(t[0], t[1]); Console.WriteLine(n + ": записать " + (p.Bytes / 1e6).ToString("0.0") + " МБ из " + (p.Size / 1e6).ToString("0") + ", мест " + p.Parts.Count + ", " + w.Elapsed.TotalSeconds.ToString("0") + " с"); File.Delete(t[0]); File.Delete(t[1]);
            }
            return 0;
        }
        Original o = Checker.Files.Find(delegate(Original q) { return q.Path.EndsWith(a[2]); }); string want = o.Sha, got;
        if (a[0] == "hash") using (Stream s = g.Open(o.Path)) got = Hash.Of(s, delegate { });
        else using (ZipArchive z = ZipFile.OpenRead(a[3]))
        {
            string r = null; System.Collections.Generic.Dictionary<string, object> m = null; foreach (ZipArchiveEntry e in z.Entries) if (e.Name == "manifest.json") { r = e.FullName.Replace("manifest.json", ""); using (StreamReader t = new StreamReader(e.Open())) m = Json.Parse(t.ReadToEnd()); }
            string d = null; foreach (System.Collections.Generic.Dictionary<string, object> f in (object[])m["files"]) if (Json.Str(f, "path") == o.Path) { want = Json.Str(f, "target_sha256").ToLowerInvariant(); d = Json.Str(f, "delta"); }
            string tmp = Path.GetTempFileName(); using (Stream i = z.GetEntry(r + d).Open()) using (FileStream u = File.Create(tmp)) i.CopyTo(u);
            using (SHA256 h = new SHA256CryptoServiceProvider()) { using (Stream s = g.Open(o.Path)) using (CryptoStream c = new CryptoStream(Stream.Null, h, CryptoStreamMode.Write)) YakuzaDelta.Apply(s, tmp, c, delegate { }); got = Hash.Hex(h.Hash); } File.Delete(tmp);
        }
        Console.WriteLine((got == want ? "СОВПАЛ " : "НЕ СОВПАЛ ") + a[0] + " " + a[2] + " " + w.Elapsed.TotalSeconds.ToString("0") + " с"); return got == want ? 0 : 1;
    }
}
