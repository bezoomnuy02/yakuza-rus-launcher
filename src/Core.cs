using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace YakuzaRu
{
    /// Ошибка, текст которой показываем игроку как есть.
    public class UserError : Exception { public UserError(string m) : base(m) { } }

    public static class App
    {
        public const string Version = "1.3.1";
        public const string Repo = "bezoomnuy02/yakuza-1-2-hd-ru";
        // Откуда берутся сборки. Ключ --base заменяет адрес (сайт или папка с веткой builds) для проверки перед публикацией.
        public const string DefaultBase = "https://raw.githubusercontent.com/" + Repo + "/builds/";
        public static string Base = DefaultBase;
        public const string RuReleasePage = "https://github.com/kovrolin/Yakuza-PS3-Recomp/releases/latest";
        public const string RuRelease = RuReleasePage + "/download/";
        // Откуда лаунчер обновляет сам себя: ветка release его собственного репозитория.
        public static string Self = "https://raw.githubusercontent.com/bezoomnuy02/yakuza-rus-launcher/release/";
        public static string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YakuzaRU");
        public static string Cache { get { string p = Path.Combine(Data, "cache"); Directory.CreateDirectory(p); return p; } }

        public static void Log(string s)
        {
            try
            {
                Directory.CreateDirectory(Data); string p = Path.Combine(Data, "log.txt");
                if (File.Exists(p) && new FileInfo(p).Length > 1000000) File.Delete(p);
                File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + Environment.NewLine, Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static class Json
    {
        static JavaScriptSerializer S() { JavaScriptSerializer s = new JavaScriptSerializer(); s.MaxJsonLength = 8 << 20; return s; }
        public static Dictionary<string, object> Parse(string t)
        {
            Dictionary<string, object> d = null;
            try { d = S().DeserializeObject(t.TrimStart('\ufeff')) as Dictionary<string, object>; }
            catch (ArgumentException) { }
            if (d == null) throw new UserError("Повреждён служебный файл (JSON).");
            return d;
        }
        public static string Write(object o) { return S().Serialize(o); }
        public static string Str(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) ? v as string : null; }
        public static bool Bool(Dictionary<string, object> d, string k, bool def) { object v; return d.TryGetValue(k, out v) && v is bool ? (bool)v : def; }
        public static long Num(Dictionary<string, object> d, string k)
        {
            object v; if (d.TryGetValue(k, out v) && (v is int || v is long)) return Convert.ToInt64(v);
            throw new UserError("Повреждён служебный файл: нет поля " + k + ".");
        }
        /// Пишет через временный файл, чтобы обрыв питания не оставил половину.
        public static void Save(string path, object o)
        {
            string t = path + ".new"; File.WriteAllText(t, Write(o), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(t, path);
        }
    }

    /// Прогресс и отмена одной долгой операции.
    public class Ctl
    {
        public volatile bool Cancel;
        public Action<string, double> Report = delegate { };
        public string Text = ""; public long Total = 1, Done;
        int last;
        public void Step(long absolute)
        {
            if (Cancel) throw new OperationCanceledException();
            int now = Environment.TickCount;
            if (unchecked(now - last) < 80 && unchecked(now - last) >= 0) return;
            last = now; Report(Text, Math.Min(1.0, (double)(Done + absolute) / Math.Max(1, Total)));
        }
    }

    // ───────────── Исходная игра: папка или ISO ─────────────

    public abstract class Game
    {
        public string Location;
        public abstract bool Has(string rel);
        public abstract long Size(string rel);
        public abstract Stream Open(string rel);
        public abstract string Signature(IEnumerable<string> files);
        public byte[] Bytes(string rel, int max)
        {
            using (Stream s = Open(rel))
            {
                byte[] b = new byte[(int)Math.Min(max, s.Length)]; int o = 0;
                while (o < b.Length) { int k = s.Read(b, o, b.Length - o); if (k <= 0) throw new EndOfStreamException(); o += k; }
                return b;
            }
        }
        /// path: .iso, папка игры, папка PS3_GAME или файл PS3_DISC.SFB из неё.
        public static Game From(string path)
        {
            path = Path.GetFullPath(path);
            if (File.Exists(path))
            {
                if (Path.GetFileName(path).Equals("PS3_DISC.SFB", StringComparison.OrdinalIgnoreCase)) return new FolderGame(Path.GetDirectoryName(path));
                return new IsoGame(path);
            }
            if (!Directory.Exists(path)) throw new UserError("Файл или папка не найдены: " + path);
            if (new DirectoryInfo(path).Name.Equals("PS3_GAME", StringComparison.OrdinalIgnoreCase)) path = Path.GetDirectoryName(path);
            return new FolderGame(path);
        }
    }

    public class FolderGame : Game
    {
        public FolderGame(string p) { Location = p; }
        string P(string rel) { return Path.Combine(Location, rel.Replace('/', Path.DirectorySeparatorChar)); }
        public override bool Has(string rel) { return File.Exists(P(rel)); }
        public override long Size(string rel) { return new FileInfo(P(rel)).Length; }
        public override Stream Open(string rel) { return new FileStream(P(rel), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16); }
        public override string Signature(IEnumerable<string> files)
        {
            StringBuilder b = new StringBuilder(Location.ToLowerInvariant());
            foreach (string f in files) { FileInfo i = new FileInfo(P(f)); b.Append('|').Append(i.Exists ? i.Length + ":" + i.LastWriteTimeUtc.Ticks : "-"); }
            return Hash.Text(b.ToString());
        }
    }

    /// Чтение ISO 9660 / Joliet. Файлы больше 4 ГБ записаны несколькими кусками (multi-extent), их склеивает ExtentStream.
    public class IsoGame : Game
    {
        const int Sec = 2048;
        class Entry { public List<long[]> Parts = new List<long[]>(); public long Size; }
        readonly Dictionary<string, Entry> files = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        readonly long length;

        public IsoGame(string p)
        {
            Location = p;
            using (FileStream f = Raw())
            {
                length = f.Length; byte[] root = null; bool joliet = false;
                for (int n = 16; n < 64 && (n + 1L) * Sec <= length; n++)
                {
                    byte[] d = Read(f, (long)n * Sec, Sec);
                    if (Encoding.ASCII.GetString(d, 1, 5) != "CD001" || d[0] == 255) break;
                    bool j = d[0] == 2 && d[88] == 0x25 && d[89] == 0x2F && (d[90] == 0x40 || d[90] == 0x43 || d[90] == 0x45);
                    if (j || (d[0] == 1 && root == null)) { root = new byte[34]; Buffer.BlockCopy(d, 156, root, 0, 34); joliet = j; }
                }
                if (root == null) throw new UserError("Это не образ диска ISO, или файл повреждён: " + Path.GetFileName(p));
                Walk(f, BitConverter.ToUInt32(root, 2) + root[1], BitConverter.ToUInt32(root, 10), "", joliet, 0);
            }
        }
        FileStream Raw() { return new FileStream(Location, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16); }
        byte[] Read(FileStream f, long pos, long n)
        {
            if (pos < 0 || n < 0 || pos > length - n) throw new UserError("Образ обрезан: не хватает данных в конце. Скопируйте или снимите его заново.");
            byte[] b = new byte[n]; f.Position = pos; int o = 0;
            while (o < n) { int k = f.Read(b, o, (int)n - o); if (k <= 0) throw new EndOfStreamException(); o += k; }
            return b;
        }
        void Walk(FileStream f, long lba, long size, string prefix, bool joliet, int depth)
        {
            if (depth > 8 || size > 4 << 20) throw new UserError("Повреждена структура папок в образе.");
            byte[] d = Read(f, lba * Sec, size); int p = 0; Entry open = null;
            while (p < d.Length)
            {
                int len = d[p];
                if (len == 0) { p = (p / Sec + 1) * Sec; continue; }
                if (len < 34 || p + len > d.Length || 33 + d[p + 32] > len) throw new UserError("Повреждена структура папок в образе.");
                long at = BitConverter.ToUInt32(d, p + 2) + (long)d[p + 1], sz = BitConverter.ToUInt32(d, p + 10); int flags = d[p + 25], nl = d[p + 32];
                if (!(nl == 1 && d[p + 33] <= 1))
                {
                    string name = (joliet ? Encoding.BigEndianUnicode : Encoding.ASCII).GetString(d, p + 33, nl);
                    int v = name.LastIndexOf(';'); if (v > 0) name = name.Substring(0, v);
                    name = prefix + name.TrimEnd('.');
                    if ((flags & 2) != 0) Walk(f, at, sz, name + "/", joliet, depth + 1);
                    else
                    {
                        if (open == null) { open = new Entry(); files[name] = open; }
                        open.Parts.Add(new long[] { at * Sec, sz }); open.Size += sz;
                        if ((flags & 0x80) == 0) open = null;
                    }
                }
                p += len;
            }
        }
        public override bool Has(string rel) { return files.ContainsKey(rel); }
        public override long Size(string rel) { return files[rel].Size; }
        public override Stream Open(string rel)
        {
            Entry e = files[rel];
            foreach (long[] x in e.Parts) if (x[0] > length - x[1]) throw new UserError("Образ обрезан: файл " + rel + " выходит за его конец. Скопируйте или снимите образ заново.");
            return new ExtentStream(Raw(), e.Parts, e.Size);
        }
        public override string Signature(IEnumerable<string> unused)
        {
            FileInfo i = new FileInfo(Location); return Hash.Text(Location.ToLowerInvariant() + "|" + i.Length + ":" + i.LastWriteTimeUtc.Ticks);
        }

        class ExtentStream : Stream
        {
            readonly FileStream f; readonly List<long[]> parts; readonly long size; long pos;
            public ExtentStream(FileStream f, List<long[]> parts, long size) { this.f = f; this.parts = parts; this.size = size; }
            public override int Read(byte[] b, int o, int n)
            {
                long s = 0;
                foreach (long[] x in parts)
                {
                    if (pos < s + x[1])
                    {
                        long at = x[0] + pos - s; if (f.Position != at) f.Position = at;
                        int k = f.Read(b, o, (int)Math.Min(n, s + x[1] - pos)); pos += k; return k;
                    }
                    s += x[1];
                }
                return 0;
            }
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return true; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { return size; } }
            public override long Position { get { return pos; } set { if (value < 0) throw new IOException(); pos = value; } }
            public override long Seek(long o, SeekOrigin w) { Position = w == SeekOrigin.Begin ? o : w == SeekOrigin.Current ? pos + o : size + o; return pos; }
            public override void Flush() { }
            public override void SetLength(long v) { throw new NotSupportedException(); }
            public override void Write(byte[] b, int o, int n) { throw new NotSupportedException(); }
            protected override void Dispose(bool d) { if (d) f.Dispose(); base.Dispose(d); }
        }
    }

    // ───────────── Проверка образа ─────────────

    public class Original { public string Path; public long Size; public string Sha, Sample; }

    public static class Checker
    {
        public static string Lang = "ru"; // язык перевода: ru или en
        public static string LangDir { get { return Builds + (Lang == "ru" ? "" : Lang + "/"); } }
        public static string Id, Name, Edition, Folder, Builds, GameId; public static readonly List<Original> Files = new List<Original>();
        public static void Load(string json)
        {
            Files.Clear(); Dictionary<string, object> d = Json.Parse(json); GameId = Json.Str(d, "game_id"); Id = Json.Str(d, "id"); Name = Json.Str(d, "name"); Edition = Json.Str(d, "edition"); Folder = Json.Str(d, "folder"); Builds = Json.Str(d, "builds");
            foreach (Dictionary<string, object> f in (object[])d["files"]) { Original o = new Original(); o.Path = Json.Str(f, "path"); o.Size = Json.Num(f, "size"); o.Sha = Json.Str(f, "sha256"); o.Sample = Json.Str(f, "sample"); Files.Add(o); }
        }
        /// Описания игр зашиты в лаунчер: src/games/*.json. Новая игра = новый файл и новая вкладка.
        public static List<string> All()
        {
            List<string> l = new List<string>(); Assembly a = Assembly.GetExecutingAssembly(); string[] n = a.GetManifestResourceNames(); Array.Sort(n, StringComparer.Ordinal);
            foreach (string x in n) if (x.StartsWith("game.", StringComparison.Ordinal)) using (StreamReader r = new StreamReader(a.GetManifestResourceStream(x))) l.Add(r.ReadToEnd());
            return l;
        }
        public static IEnumerable<string> Names { get { foreach (Original o in Files) yield return o.Path; } }

        static Dictionary<string, string> Sfo(byte[] b)
        {
            Dictionary<string, string> r = new Dictionary<string, string>();
            int keys = BitConverter.ToInt32(b, 8), data = BitConverter.ToInt32(b, 12), n = BitConverter.ToInt32(b, 16);
            for (int i = 0; i < n && i < 64; i++)
            {
                int e = 20 + i * 16, k = keys + BitConverter.ToUInt16(b, e), z = k; while (b[z] != 0) z++;
                if (BitConverter.ToUInt16(b, e + 2) != 0x0204) continue;
                r[Encoding.ASCII.GetString(b, k, z - k)] = Encoding.UTF8.GetString(b, data + BitConverter.ToInt32(b, e + 12), BitConverter.ToInt32(b, e + 4)).TrimEnd('\0');
            }
            return r;
        }

        /// Мгновенная проверка: та ли это игра, расшифрована ли, все ли файлы на месте.
        public static Game Quick(string path)
        {
            Game g = Game.From(path); bool iso = g is IsoGame; const string sfo = "PS3_GAME/PARAM.SFO";
            if (!g.Has(sfo))
            {
                if (g.Has("SYSTEM.CNF")) throw new UserError("Это диск PS2 или PS1. Нужна " + Edition + ", издание " + GameId + ".");
                throw new UserError(iso ? "В образе нет папки PS3_GAME. Это не диск PS3." : "В папке нет PS3_GAME. Укажите папку, где лежат PS3_DISC.SFB и PS3_GAME.");
            }
            byte[] b = g.Bytes(sfo, 1 << 16);
            if (b.Length < 20 || b[0] != 0 || b[1] != 'P' || b[2] != 'S' || b[3] != 'F')
                throw new UserError(iso ? "Образ зашифрован или повреждён: PARAM.SFO не читается. Нужен расшифрованный ISO или распакованная папка с игрой." : "Повреждён файл PS3_GAME/PARAM.SFO.");
            string id = null, title = null;
            try { Dictionary<string, string> s = Sfo(b); s.TryGetValue("TITLE_ID", out id); s.TryGetValue("TITLE", out title); }
            catch (ArgumentException) { }
            catch (IndexOutOfRangeException) { }
            if (id != GameId) throw new UserError("Это другая игра: " + (title ?? "без названия").Replace('\n', ' ') + " (" + (id ?? "?") + "). Перевод подходит только к японскому изданию " + GameId + ".");
            List<string> bad = new List<string>();
            foreach (Original o in Files)
                if (!g.Has(o.Path)) bad.Add(o.Path + ": файла нет");
                else if (g.Size(o.Path) != o.Size) bad.Add(o.Path + ": размер " + g.Size(o.Path).ToString("N0") + " вместо " + o.Size.ToString("N0"));
            Original so = Files.Find(delegate(Original o) { return o.Path == sfo; });
            if (so != null && Hash.Bytes(b) != so.Sha)
                throw new UserError("Эта копия уже изменена, возможно, на неё ставили перевод. Нужна чистая японская " + GameId + ".");
            if (bad.Count > 0) throw new UserError("Копия неполная или изменена. " + Head(bad));
            return g;
        }
        static string Head(List<string> b) { return string.Join("; ", b.GetRange(0, Math.Min(3, b.Count)).ToArray()) + (b.Count > 3 ? " и ещё " + (b.Count - 3) : "") + "."; }

        const int Points = 64, Piece = 1 << 18;
        /// Отпечаток большого файла: 64 места по 256 КБ, от начала до конца.
        public static string Sample(Stream s)
        {
            using (SHA256 h = new SHA256CryptoServiceProvider())
            {
                byte[] b = new byte[Piece];
                for (int i = 0; i < Points; i++)
                {
                    s.Position = (s.Length - Piece) / (Points - 1) * i; int o = 0;
                    while (o < Piece) { int k = s.Read(b, o, Piece - o); if (k <= 0) throw new EndOfStreamException(); o += k; }
                    h.TransformBlock(b, 0, Piece, null, 0);
                }
                h.TransformFinalBlock(b, 0, 0); return Hash.Hex(h.Hash);
            }
        }
        /// Проверка содержимого за секунды: мелкие файлы целиком, у больших выборка.
        /// Всё остальное сверяется при сборке: у каждого готового файла своя сумма SHA-256.
        public static void Content(Game g, Ctl c)
        {
            List<string> bad = new List<string>(); int n = 0; c.Total = Files.Count; c.Text = "Проверяю образ";
            foreach (Original o in Files)
            {
                c.Done = n++; c.Step(0); string h;
                try { using (Stream s = g.Open(o.Path)) h = o.Sample != null ? Sample(s) : Hash.Of(s, delegate { c.Step(0); }); }
                catch (IOException e) { throw new UserError("Не удалось прочитать " + o.Path + ": " + e.Message); }
                if (h != (o.Sample ?? o.Sha)) { bad.Add(o.Path); App.Log("не совпал " + o.Path + " " + h); }
            }
            if (bad.Count > 0) throw new UserError("Образ не подходит: содержимое отличается от оригинала. " + Head(bad) + " Копия изменена или скачана с ошибками.");
        }
    }

    public static class Hash
    {
        public static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
        public static string Bytes(byte[] b) { using (SHA256 h = new SHA256CryptoServiceProvider()) return Hex(h.ComputeHash(b)); }
        public static string Text(string s) { return Bytes(Encoding.UTF8.GetBytes(s)); }
        public static string Of(Stream s, Action<long> step)
        {
            using (SHA256 h = new SHA256CryptoServiceProvider())
            {
                byte[] b = new byte[1 << 20]; long n = 0; int k;
                while ((k = s.Read(b, 0, b.Length)) > 0) { h.TransformBlock(b, 0, k, null, 0); n += k; step(n); }
                h.TransformFinalBlock(b, 0, 0); return Hex(h.Hash);
            }
        }
        public static string File(string p, Action<long> step) { using (FileStream f = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16)) return Of(f, step); }
        public static bool Valid(string s) { return s != null && Regex.IsMatch(s, "^[0-9a-f]{64}$"); }
    }

    // ───────────── GitHub ─────────────

    public class Build
    {
        public string Channel, Name, Sha, File, Lang; // File: архив с компьютера (канал local)
        public string Url { get { return (Channel == "release" ? App.RuRelease : App.Base + Checker.LangDir + Channel + "/") + Name; } }
        public static string Phrase(string name) { return TitleOf(name, true); }
        public static string TitleOf(string name, bool withDatePrefix = false)
        {
            Match release = Regex.Match(name ?? "", @"^Yakuza_1_2_HD_RU_([0-9]+)\.zip$");
            if (release.Success) return "версия " + release.Groups[1].Value;
            Match m = Regex.Match(name ?? "", @"(20\d\d)(\d\d)(\d\d)(?:_(\d+))?");
            return m.Success ? (withDatePrefix ? "от " : "") + m.Groups[3].Value + "." + m.Groups[2].Value + "." + m.Groups[1].Value + (m.Groups[4].Success ? ", № " + m.Groups[4].Value : "") : name;
        }
    }
    public class LauncherInfo { public string Version, File, Sha, Min; }

    public static class Net
    {
        static WebResponse Get(string url)
        {
            WebRequest q = WebRequest.Create(url); q.Timeout = 20000;
            HttpWebRequest h = q as HttpWebRequest;
            if (h != null) { h.UserAgent = "YakuzaRU-Launcher/" + App.Version; h.ReadWriteTimeout = 30000; h.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore); }
            return q.GetResponse();
        }
        /// null, если файла нет (404).
        public static string Text(string url)
        {
            try { using (WebResponse r = Get(url)) using (StreamReader s = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) { char[] b = new char[65536]; int n = s.ReadBlock(b, 0, b.Length); return new string(b, 0, n); } }
            catch (WebException e)
            {
                HttpWebResponse r = e.Response as HttpWebResponse;
                if ((r != null && r.StatusCode == HttpStatusCode.NotFound) || e.InnerException is FileNotFoundException || e.InnerException is DirectoryNotFoundException) return null;
                App.Log(url + " " + e.Message); throw new UserError("Нет связи с GitHub. Проверьте интернет и нажмите «Повторить».");
            }
            catch (IOException e) { App.Log(url + " " + e.Message); throw new UserError("Связь с GitHub оборвалась. Нажмите «Повторить»."); }
        }
        // В релизе есть также исходники, Windows и английские патчи. Берём только PS3 RU.
        internal static Build RussianRelease(string sums)
        {
            MatchCollection rows = Regex.Matches(sums, @"^([0-9a-fA-F]{64})[ \t]+\*?(Yakuza_1_2_HD_RU_[0-9]+\.zip)[ \t]*\r?$", RegexOptions.Multiline);
            if (rows.Count != 1) throw new UserError("В списке SHA-256 нет однозначной версии русского патча PS3.");
            return new Build { Channel = "release", Lang = "ru", Name = rows[0].Groups[2].Value, Sha = rows[0].Groups[1].Value.ToLowerInvariant() };
        }

        public static Build Latest(string channel)
        {
            if (channel == "beta" && Checker.Id == "y12" && Checker.Lang == "ru" && App.Base == App.DefaultBase)
            {
                string sums = Text(App.RuRelease + "SHA256SUMS.txt");
                if (sums != null) return RussianRelease(sums);
            }
            string t = Text(App.Base + Checker.LangDir + channel + "/SHA256.txt"); if (t == null) return null;
            Match m = Regex.Match(t.Trim(), @"^([0-9a-fA-F]{64})\s+\*?([A-Za-z0-9_.\-]+\.zip)$");
            if (!m.Success) throw new UserError("На GitHub лежит неверный список сборок. Сообщите автору перевода.");
            Build b = new Build(); b.Channel = channel; b.Lang = Checker.Lang; b.Sha = m.Groups[1].Value.ToLowerInvariant(); b.Name = m.Groups[2].Value; return b;
        }
        public static LauncherInfo Launcher()
        {
            string t = Text(App.Self + "launcher.json"); if (t == null) return null;
            Dictionary<string, object> d = Json.Parse(t); LauncherInfo i = new LauncherInfo();
            i.Version = Json.Str(d, "version"); i.File = Json.Str(d, "file"); i.Sha = Json.Str(d, "sha256"); i.Min = Json.Str(d, "min") ?? "0.0.0"; Version v;
            if (!System.Version.TryParse(i.Version, out v) || !System.Version.TryParse(i.Min, out v) || !Hash.Valid(i.Sha) || !Regex.IsMatch(i.File ?? "", @"^[A-Za-z0-9_.\-]+\.exe$")) throw new UserError("На GitHub лежит неверное описание лаунчера.");
            return i;
        }
        public static bool Newer(string a, string b) { return new Version(a) > new Version(b); }

        /// Скачивает в кэш и сверяет SHA-256. Готовый файл второй раз не качает.
        public static string Download(string url, string name, string sha, Ctl c)
        {
            string p = Path.Combine(App.Cache, name), part = p + ".part"; c.Done = 0; c.Total = 1;
            if (File.Exists(p)) { if (Hash.File(p, delegate { }) == sha) return p; File.Delete(p); }
            try
            {
                using (WebResponse r = Get(url)) using (Stream s = r.GetResponseStream()) using (FileStream o = new FileStream(part, FileMode.Create))
                {
                    c.Total = r.ContentLength > 0 ? r.ContentLength : 100 << 20; byte[] b = new byte[1 << 16]; long n = 0; int k;
                    while ((k = s.Read(b, 0, b.Length)) > 0) { o.Write(b, 0, k); n += k; if (n > 1L << 31) throw new UserError("Файл на GitHub неожиданно большой."); c.Step(n); }
                }
            }
            catch (WebException e) { App.Log(url + " " + e.Message); throw new UserError("Не удалось скачать " + name + ". Проверьте интернет и повторите."); }
            catch (IOException e) { App.Log(url + " " + e.Message); throw new UserError("Скачивание прервалось: " + e.Message); }
            if (Hash.File(part, delegate { }) != sha) { File.Delete(part); throw new UserError("Скачанный файл повреждён или на GitHub как раз меняется сборка. Повторите через несколько минут."); }
            File.Move(part, p);
            foreach (string f in Directory.GetFiles(App.Cache)) if (f != p && Path.GetExtension(f) == Path.GetExtension(p)) try { File.Delete(f); } catch (IOException) { }
            return p;
        }
    }

    // ───────────── Установка и обновление перевода ─────────────

    public class Installed
    {
        public const string Marker = "yakuza-ru.json";
        public string Zip, Sha, Channel, Pending, Lang = "ru"; public bool Complete; // Pending: файл, который правится на месте, "путь|старая дельта|новая"
        public Dictionary<string, string[]> Files = new Dictionary<string, string[]>(); // путь -> sha, размер, время, дельта
        public static string Native(string dir, string rel) { return Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar)); }

        public static Installed Read(string dir)
        {
            string p = Path.Combine(dir ?? "", Marker); if (string.IsNullOrEmpty(dir) || !File.Exists(p)) return null;
            try
            {
                Dictionary<string, object> d = Json.Parse(File.ReadAllText(p)); Installed i = new Installed();
                i.Zip = Json.Str(d, "zip"); i.Sha = Json.Str(d, "sha256"); i.Channel = Json.Str(d, "channel"); i.Complete = Json.Bool(d, "complete", false);
                foreach (KeyValuePair<string, object> f in (Dictionary<string, object>)d["files"]) { object[] a = (object[])f.Value; i.Files[f.Key] = new string[] { (string)a[0], (string)a[1], (string)a[2], a.Length > 3 ? (string)a[3] : "" }; }
                i.Pending = Json.Str(d, "pending"); i.Lang = Json.Str(d, "language") ?? "ru";
                return i;
            }
            catch (Exception e) { App.Log("метка установки: " + e.Message); return new Installed(); } // метка испорчена: соберём всё заново
        }
        public void Save(string dir)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["zip"] = Zip; d["sha256"] = Sha; d["channel"] = Channel; d["complete"] = Complete; d["files"] = Files; d["pending"] = Pending; d["language"] = Lang; Json.Save(Path.Combine(dir, Marker), d);
        }
        static string Time(FileInfo f) { return f.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture); }
        public void Put(string dir, string rel, string sha, string delta) { FileInfo f = new FileInfo(Native(dir, rel)); Files[rel] = new string[] { sha, f.Length.ToString(CultureInfo.InvariantCulture), Time(f), delta }; }
        public bool Has(string dir, string rel, string sha)
        {
            string[] a; FileInfo f = new FileInfo(Native(dir, rel));
            return Files.TryGetValue(rel, out a) && a[0] == sha && f.Exists && a[1] == f.Length.ToString(CultureInfo.InvariantCulture) && a[2] == Time(f);
        }
        public bool Intact(string dir)
        {
            if (!Complete) return false;
            foreach (Original o in Checker.Files) { string[] a; if (!Files.TryGetValue(o.Path, out a) || !Has(dir, o.Path, a[0])) return false; }
            return true;
        }
    }

    public static class Installer
    {
        class Item { public Original Src; public long Size; public string Sha, Delta, DeltaSha; }

        static List<Item> Manifest(ZipArchive z, out string root) { string l; return Manifest(z, out root, out l); }
        static List<Item> Manifest(ZipArchive z, out string root, out string lang)
        {
            ZipArchiveEntry e = null;
            foreach (ZipArchiveEntry x in z.Entries) if (x.Name == "manifest.json") { e = x; break; }
            if (e == null || e.Length > 1 << 20) throw new UserError("В архиве перевода нет manifest.json.");
            root = e.FullName.Substring(0, e.FullName.Length - e.Name.Length); Dictionary<string, object> m;
            using (StreamReader r = new StreamReader(e.Open(), Encoding.UTF8)) m = Json.Parse(r.ReadToEnd());
            lang = Json.Str(m, "language"); if (lang != null && lang != "ru" && lang != "en") throw new UserError("Перевод на неизвестном языке: " + lang + ". Обновите лаунчер.");
            if (Json.Str(m, "format") != "yakuza-hd-ru-entry-v2") throw new UserError("Эта сборка сделана для новой версии лаунчера. Обновите лаунчер.");
            object[] fs = m.ContainsKey("files") ? m["files"] as object[] : null;
            if (Json.Str(m, "game_id") != Checker.GameId || fs == null || fs.Length != Checker.Files.Count) throw new UserError("Сборка перевода не для этого издания игры.");
            List<Item> l = new List<Item>(); HashSet<string> seen = new HashSet<string>();
            foreach (object q in fs)
            {
                Dictionary<string, object> f = (Dictionary<string, object>)q; Item i = new Item(); string path = Json.Str(f, "path");
                // Список файлов и суммы оригинала зашиты в лаунчер: архив не может записать ничего мимо них.
                i.Src = Checker.Files.Find(delegate(Original o) { return o.Path == path; });
                if (i.Src == null || !seen.Add(path) || Json.Num(f, "source_size") != i.Src.Size || (Json.Str(f, "source_sha256") ?? "").ToLowerInvariant() != i.Src.Sha) throw new UserError("Сборка перевода сделана для другой копии игры: " + path);
                i.Size = Json.Num(f, "target_size"); i.Sha = (Json.Str(f, "target_sha256") ?? "").ToLowerInvariant(); i.Delta = Json.Str(f, "delta"); i.DeltaSha = (Json.Str(f, "delta_sha256") ?? "").ToLowerInvariant();
                if (i.Size < 0 || !Hash.Valid(i.Sha) || (i.Delta != null ? !Hash.Valid(i.DeltaSha) : i.Sha != i.Src.Sha)) throw new UserError("Повреждён manifest.json в сборке перевода.");
                l.Add(i);
            }
            return l;
        }

        /// Архив перевода с компьютера: проверяет, что это сборка для этой игры, и считает его сумму.
        public static Build Local(string path, Ctl c)
        {
            if (!File.Exists(path)) throw new UserError("Архив не найден: " + path);
            string lang; try { using (ZipArchive z = ZipFile.OpenRead(path)) { string root; foreach (Item i in Manifest(z, out root, out lang)) if (i.Delta != null && z.GetEntry(root + i.Delta) == null) throw new UserError("В архиве перевода нет " + i.Delta); } }
            catch (InvalidDataException) { throw new UserError("Это не ZIP или архив повреждён: " + Path.GetFileName(path)); }
            Build b = new Build(); b.Channel = "local"; b.Lang = lang; b.Name = Path.GetFileName(path); b.File = path; c.Text = "Читаю архив"; c.Total = new FileInfo(path).Length; c.Done = 0; b.Sha = Hash.File(path, c.Step); return b;
        }

        static bool Inside(string a, string b)
        {
            a = Path.GetFullPath(a).TrimEnd('\\', '/') + Path.DirectorySeparatorChar; b = Path.GetFullPath(b).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
        }
        /// Можно ли ставить в эту папку. Бросает UserError с причиной.
        public static void CheckTarget(Game g, string dir)
        {
            if (string.IsNullOrEmpty(dir)) throw new UserError("Выберите папку для русской версии.");
            string root = Path.GetPathRoot(Path.GetFullPath(dir));
            if (Path.GetFullPath(dir).TrimEnd('\\', '/') == root.TrimEnd('\\', '/')) throw new UserError("Нельзя ставить в корень диска. Выберите папку.");
            if (g is FolderGame && (Inside(dir, g.Location) || Inside(g.Location, dir))) throw new UserError("Папка для русской версии не должна совпадать с папкой исходной игры или лежать внутри неё.");
            if (Directory.Exists(dir) && !File.Exists(Path.Combine(dir, Installed.Marker)) && Directory.GetFileSystemEntries(dir).Length > 0) throw new UserError("Папка не пустая: " + dir + ". Выберите новую или пустую.");
            DriveInfo d = new DriveInfo(root);
            if (d.IsReady && d.DriveFormat.StartsWith("FAT", StringComparison.OrdinalIgnoreCase)) throw new UserError("На диске " + root + " файловая система FAT32, она не хранит файлы больше 4 ГБ. Нужен NTFS или exFAT.");
        }

        static string Kept(string sha) { string d = Path.Combine(App.Data, "deltas", Checker.Id); Directory.CreateDirectory(d); return Path.Combine(d, sha + ".ykd"); }

        /// Дельта файла: из архива в папку данных. Она же пригодится следующему обновлению.
        static string Unzip(ZipArchive z, string root, Item i)
        {
            string p = Kept(i.DeltaSha); if (File.Exists(p) && Hash.File(p, delegate { }) == i.DeltaSha) return p;
            ZipArchiveEntry e = z.GetEntry(root + i.Delta); if (e == null) throw new UserError("В архиве перевода нет " + i.Delta);
            using (Stream a = e.Open()) using (FileStream b = File.Create(p)) a.CopyTo(b);
            if (Hash.File(p, delegate { }) != i.DeltaSha) { File.Delete(p); throw new UserError("Повреждён файл перевода " + i.Delta); }
            return p;
        }

        /// Дельта, с которой собран файл на диске, если его можно править на месте. Иначе null.
        static string Base(Installed st, string dir, Item i)
        {
            string[] a; string old = null, p = i.Src.Path; if (i.Delta == null) return null;
            string[] w = (st.Pending ?? "").Split('|');
            if (w.Length == 3 && w[0] == p) { if (w[2] == i.DeltaSha && File.Exists(Installed.Native(dir, p))) old = w[1]; } // прошлую запись прервали: повторяем её
            else if (st.Files.TryGetValue(p, out a) && st.Has(dir, p, a[0])) old = a[3];
            return Hash.Valid(old) && File.Exists(Kept(old)) && Hash.File(Kept(old), delegate { }) == old ? old : null;
        }

        static void Free(string dir, long need)
        {
            long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))).AvailableFreeSpace; need += 64 << 20;
            if (free < need) throw new UserError(string.Format("Мало места на диске: нужно {0:0.0} ГБ, свободно {1:0.0} ГБ.", need / 1e9, free / 1e9));
        }

        public static string Apply(Game g, string zip, Build build, string dir, Ctl c)
        {
            CheckTarget(g, dir); Installed st = Installed.Read(dir) ?? new Installed(); int built = 0; long wrote = 0;
            using (ZipArchive z = ZipFile.OpenRead(zip))
            {
                string root, lang; List<Item> all = Manifest(z, out root, out lang), todo = new List<Item>(); long run = 0, peak = 0; c.Total = 0; c.Done = 0;
                if (lang != null && lang != build.Lang) throw new UserError("В архиве перевод на другом языке.");
                foreach (Item i in all)
                {
                    if (st.Has(dir, i.Src.Path, i.Sha)) continue;
                    todo.Add(i); c.Total += i.Size; if (Base(st, dir, i) != null) continue;
                    run += i.Size; peak = Math.Max(peak, run); FileInfo old = new FileInfo(Installed.Native(dir, i.Src.Path)); if (old.Exists) run -= old.Length;
                }
                if (peak > 0) Free(dir, peak);
                Directory.CreateDirectory(dir); st.Complete = false; st.Save(dir);
                foreach (Item i in todo)
                {
                    c.Text = "Файл " + (++built) + " из " + todo.Count + ": " + Path.GetFileName(i.Src.Path); c.Step(0);
                    string p = Installed.Native(dir, i.Src.Path), part = p + ".part"; Directory.CreateDirectory(Path.GetDirectoryName(p));
                    try
                    {
                        string dp = i.Delta != null ? Unzip(z, root, i) : null, old = Base(st, dir, i);
                        YakuzaDelta.Plan plan = old != null ? YakuzaDelta.Compare(Kept(old), dp) : null;
                        if (plan != null && plan.Size == i.Size && plan.Bytes < i.Size / 2)
                        {
                            st.Pending = i.Src.Path + "|" + old + "|" + i.DeltaSha; st.Files.Remove(i.Src.Path); st.Save(dir);
                            using (Stream src = g.Open(i.Src.Path)) YakuzaDelta.Patch(src, plan, p, delegate(long n) { c.Step((long)((double)i.Size * n / Math.Max(1, plan.Bytes))); });
                            wrote += plan.Bytes;
                        }
                        else { Free(dir, i.Size); Full(g, i, dp, p, part, c); wrote += i.Size; }
                        st.Pending = null; st.Put(dir, i.Src.Path, i.Sha, i.DeltaSha); st.Save(dir);
                    }
                    catch (InvalidDataException e) { throw new UserError("Не удалось применить перевод к " + i.Src.Path + ": " + e.Message); }
                    catch (IOException e) { throw new UserError("Не удалось записать " + p + ": " + e.Message + " Если игра запущена, закройте её."); }
                    catch (UnauthorizedAccessException) { throw new UserError("Нет доступа к " + p + ". Закройте игру или выберите другую папку."); }
                    finally { try { File.Delete(part); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
                    c.Done += i.Size;
                }
                foreach (string f in Directory.GetFiles(Path.GetDirectoryName(Kept("x")))) if (!all.Exists(delegate(Item i) { return i.DeltaSha == Path.GetFileNameWithoutExtension(f); })) try { File.Delete(f); } catch (IOException) { }
            }
            st.Zip = build.Name; st.Sha = build.Sha; st.Channel = build.Channel; st.Lang = build.Lang ?? "ru"; st.Complete = true; st.Save(dir);
            string res = built == 0 ? "Файлы перевода не изменились." : "Готово. Обновлено файлов: " + built + ", записано " + (wrote / 1e6).ToString(wrote < 10000000 ? "0.0" : "N0") + " МБ.";
            App.Log(build.Name + ": " + res); return res;
        }

        /// Сборка файла целиком: первая установка или слишком много отличий.
        static void Full(Game g, Item i, string dp, string p, string part, Ctl c)
        {
            string sha;
            using (Stream src = g.Open(i.Src.Path))
            using (SHA256 h = new SHA256CryptoServiceProvider())
            {
                using (FileStream o = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                using (CryptoStream w = new CryptoStream(o, h, CryptoStreamMode.Write))
                    if (dp != null) YakuzaDelta.Apply(src, dp, w, c.Step);
                    else { byte[] b = new byte[1 << 20]; long n = 0; int k; while ((k = src.Read(b, 0, b.Length)) > 0) { w.Write(b, 0, k); n += k; c.Step(n); } }
                sha = Hash.Hex(h.Hash);
            }
            if (sha != i.Sha || new FileInfo(part).Length != i.Size) throw new UserError("Готовый файл " + i.Src.Path + " не сошёлся с контрольной суммой. Скорее всего, образ повреждён в этом файле.");
            if (File.Exists(p)) File.Delete(p);
            File.Move(part, p);
        }

        /// Полная сверка установленных файлов по SHA-256. Несовпавшие будут собраны заново при следующей установке.
        public static string Verify(string dir, Ctl c)
        {
            Installed st = Installed.Read(dir); if (st == null) throw new UserError("Перевод ещё не установлен."); int bad = 0, n = 0; c.Total = 0; c.Done = 0;
            foreach (string rel in st.Files.Keys) { FileInfo f = new FileInfo(Installed.Native(dir, rel)); if (f.Exists) c.Total += f.Length; }
            foreach (string rel in new List<string>(st.Files.Keys))
            {
                c.Text = "Сверяю файл " + (++n) + " из " + st.Files.Count; string p = Installed.Native(dir, rel);
                if (File.Exists(p) && Hash.File(p, c.Step) == st.Files[rel][0]) st.Put(dir, rel, st.Files[rel][0], st.Files[rel][3]); else { bad++; st.Files.Remove(rel); App.Log("повреждён " + rel); }
                if (File.Exists(p)) c.Done += new FileInfo(p).Length;
            }
            if (bad > 0) st.Complete = false; st.Save(dir);
            if (bad > 0) throw new UserError("Повреждено файлов: " + bad + ". Нажмите «Продолжить установку», соберу их заново.");
            return "Все файлы целы.";
        }
    }

    // ───────────── Эмулятор ─────────────

    public static class Rpcs3
    {
        public const string Exe = "rpcs3.exe";
        /// Обычные места. У RPCS3 нет установщика с постоянной папкой, сайт советует "Рабочий стол, RPCS3".
        static IEnumerable<string> Places()
        {
            Environment.SpecialFolder[] f = { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 };
            foreach (Environment.SpecialFolder x in f) yield return Environment.GetFolderPath(x);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), roam = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            foreach (string x in new string[] { "Downloads", "Games", "Emulators", "Emulation", "emudeck/EmulationStation-DE/Emulators" }) yield return Path.Combine(home, x);
            yield return Path.Combine(local, "Programs"); yield return Path.Combine(roam, "EmuDeck/Emulators"); yield return AppDomain.CurrentDomain.BaseDirectory;
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                bool ok = false; try { ok = d.DriveType == DriveType.Fixed && d.IsReady; } catch (IOException) { } catch (UnauthorizedAccessException) { }
                if (ok) foreach (string x in new string[] { "", "Games", "Emulators", "Emulation", "Program Files" }) yield return Path.Combine(d.RootDirectory.FullName, x);
            }
        }
        /// В каждом месте: сам rpcs3.exe и папки, в имени которых есть rpcs3. Глубже не ищем.
        public static string Find() { return Find(Places()); }
        public static string Find(IEnumerable<string> places)
        {
            foreach (string p in places)
            {
                if (string.IsNullOrEmpty(p)) continue;
                try
                {
                    if (!Directory.Exists(p)) continue; string e = Path.Combine(p, Exe); if (File.Exists(e)) return Path.GetFullPath(e);
                    foreach (string d in Directory.GetDirectories(p, "*rpcs3*")) { e = Path.Combine(d, Exe); if (File.Exists(e)) return Path.GetFullPath(e); foreach (string q in Directory.GetDirectories(d, "*rpcs3*")) { e = Path.Combine(q, Exe); if (File.Exists(e)) return Path.GetFullPath(e); } }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return null;
        }
    }

    // ───────────── Обновление самого лаунчера ─────────────

    public static class SelfUpdate
    {
        /// Запущенный .exe в Windows нельзя перезаписать, но можно переименовать. Возвращает путь к новой версии.
        public static void Replace(string exe, string fresh)
        {
            string old = exe + ".old", tmp = exe + ".new";
            try
            {
                File.Copy(fresh, tmp, true); if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                try { File.Move(tmp, exe); } catch { File.Move(old, exe); throw; }
            }
            catch (UnauthorizedAccessException) { throw new UserError("Нет прав на запись в папку лаунчера. Перенесите его, например, на рабочий стол."); }
            catch (IOException e) { throw new UserError("Не удалось заменить лаунчер: " + e.Message); }
        }
        public static void Rollback(string exe) { if (File.Exists(exe + ".old")) { File.Delete(exe); File.Move(exe + ".old", exe); } }
        public static void Clean(string exe)
        {
            for (int i = 0; i < 20 && File.Exists(exe + ".old"); i++) try { File.Delete(exe + ".old"); } catch (IOException) { Thread.Sleep(250); } catch (UnauthorizedAccessException) { Thread.Sleep(250); }
        }
    }
}
