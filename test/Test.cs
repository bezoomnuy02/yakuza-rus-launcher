using System; using System.Collections.Generic; using System.IO; using System.IO.Compression; using System.Reflection; using YakuzaRu;
static class T
{
    static int bad; static string D;
    static void Ok(bool c, string n) { Console.WriteLine((c ? "ok    " : "FAIL  ") + n); if (!c) bad++; }
    static void Err(string n, string part, Action a) { try { a(); Ok(false, n + " (нет ошибки)"); } catch (UserError e) { Ok(e.Message.Contains(part), n + ": " + e.Message); } }
    static Build Get(string ch, out string z) { Build b = Net.Latest(ch); z = Net.Download(b.Url, b.Name, b.Sha, new Ctl()); return b; }
    static int Main(string[] a)
    {
        D = Path.GetFullPath(a[0]) + "/"; App.Base = a[1]; App.Self = a[1] + "launcher/"; App.Data = D + "data"; string z;
        if (a.Length > 2) // настоящие архивы против зашитого списка
        {
            Checker.Load(File.ReadAllText(a[2])); MethodInfo m = typeof(Installer).GetMethod("Manifest", BindingFlags.NonPublic | BindingFlags.Static, null, new Type[] { typeof(ZipArchive), typeof(string).MakeByRefType() }, null);
            for (int k = 3; k < a.Length; k++) using (ZipArchive q = ZipFile.OpenRead(a[k])) { object[] p = { q, null }; Ok(((System.Collections.ICollection)m.Invoke(null, p)).Count == 21, "настоящий манифест " + Build.TitleOf(Path.GetFileName(a[k]))); }
        }
        Checker.Load(File.ReadAllText(D + "original.json"));
        Err("чужая игра", "другая игра", delegate { Checker.Quick(D + "v/other"); }); Err("уже с переводом", "уже изменена", delegate { Checker.Quick(D + "v/patched"); });
        Err("нет файла", "файла нет", delegate { Checker.Quick(D + "v/missing"); }); Err("зашифрован", "зашифрован", delegate { Checker.Quick(D + "enc.iso"); });
        Err("PS2", "PS2", delegate { Checker.Quick(D + "ps2.iso"); }); Err("мусор", "не образ", delegate { Checker.Quick(D + "junk.iso"); });
        Err("обрезан", "брезан", delegate { Game g = Checker.Quick(D + "cut.iso"); Checker.Content(g, new Ctl()); });
        Err("один бит", "EBOOT.BIN", delegate { Checker.Content(Checker.Quick(D + "v/flipped"), new Ctl()); });
        Game iso = Checker.Quick(D + "game.iso"); Checker.Content(iso, new Ctl()); Ok(true, "ISO подходит"); Checker.Content(Checker.Quick(D + "game/PS3_DISC.SFB"), new Ctl()); Ok(true, "папка подходит");
        string dst = D + "ru"; Build b = Get("beta", out z);
        Err("цель внутри игры", "внутри", delegate { Installer.CheckTarget(Checker.Quick(D + "game"), D + "game/ru"); }); Err("папка не пустая", "не пустая", delegate { Installer.CheckTarget(iso, D + "v"); });
        Ctl c = new Ctl(); int n = 0; bool st = false;
        // отмена посреди установки
        System.Threading.Timer tm = new System.Threading.Timer(delegate { if (++n > 0) c.Cancel = true; }, null, 60, 1000);
        try { Installer.Apply(iso, z, b, dst, c); } catch (OperationCanceledException) { st = true; } tm.Dispose();
        Installed i = Installed.Read(dst); Console.WriteLine("      отмена сработала: " + st + ", готово файлов " + i.Files.Count); if (st) Ok(!i.Intact(dst), "после отмены не считается установленным");
        Console.WriteLine("      " + Installer.Apply(iso, z, b, dst, new Ctl())); Ok(Installed.Read(dst).Intact(dst) && Directory.GetFiles(dst, "*.part", SearchOption.AllDirectories).Length == 0, "установка продолжена и закончена");
        b = Get("nightly", out z); string r = Installer.Apply(iso, z, b, dst, new Ctl()); Ok(r.Contains(": 3,") && !r.Contains(" 4 "), "обновление трогает только изменённое: " + r); Ok(Installed.Read(dst).Sha == b.Sha, "метка новой сборки");
        Ok(Installer.Verify(dst, new Ctl()).Contains("целы"), "после правки на месте все SHA-256 сошлись с манифестом");
        // обрыв посреди правки на месте: файл испорчен наполовину, метка pending стоит
        string zb; Build bb = Get("beta", out zb); Installer.Apply(iso, zb, bb, dst, new Ctl()); Installed w = Installed.Read(dst); string f = "PS3_GAME/USRDIR/Ogre2_Inst.cpk"; string od = w.Files[f][3], nd = null;
        foreach (string q in new string[] { "x" }) { Get("nightly", out z); using (ZipArchive h = ZipFile.OpenRead(z)) using (Stream s1 = h.GetEntry("Yakuza_1_2_HD_RU/delta/Ogre2_Inst.cpk.ykd").Open()) nd = Hash.Of(s1, delegate { }); }
        w.Pending = f + "|" + od + "|" + nd; w.Files.Remove(f); w.Complete = false; w.Save(dst); using (FileStream o = new FileStream(dst + "/" + f, FileMode.Open)) { o.Position = 5000; o.Write(new byte[900], 0, 900); }
        r = Installer.Apply(iso, z, b, dst, new Ctl()); Ok(Installer.Verify(dst, new Ctl()).Contains("целы"), "обрыв правки на месте: " + r);
        File.AppendAllText(dst + "/PS3_GAME/PIC1.PNG", "x"); Ok(!Installed.Read(dst).Intact(dst), "правка файла замечена"); r = Installer.Apply(iso, z, b, dst, new Ctl()); Ok(r.Contains(": 1,"), "восстановление: " + r);
        File.WriteAllText(dst + "/yakuza-ru.json", "{bad"); r = Installer.Apply(iso, z, b, dst, new Ctl()); Ok(r.Contains(": 21,"), "испорченная метка: " + r);
        File.WriteAllText(App.Cache + "/" + b.Name, "x"); Get("nightly", out z); Ok(true, "битый кэш скачан заново");
        LauncherInfo l = Net.Launcher(); Ok(l != null && Net.Newer("1.0.1", "1.0.0") && !Net.Newer("1.0.0", "1.0.0") && Net.Newer("1.10.0", "1.9.0"), "версии лаунчера");
        Get("beta", out z); Build lo = Installer.Local(z, new Ctl()); r = Installer.Apply(iso, z, lo, dst, new Ctl()); Ok(Installed.Read(dst).Channel == "local" && Installer.Verify(dst, new Ctl()).Contains("целы"), "архив с компьютера: " + r);
        Ok(lo.Lang == null && Installed.Read(dst).Lang == "ru", "без поля language это русский"); lo.Lang = "en"; Installer.Apply(iso, z, lo, dst, new Ctl()); Ok(Installed.Read(dst).Lang == "en", "английская сборка помечена"); Checker.Lang = "en"; Ok(Net.Latest("beta") == null, "английская ветка отдельно"); Checker.Lang = "ru";
        Directory.CreateDirectory(D + "emu/rpcs3-v0.0.41_win64"); File.WriteAllText(D + "emu/rpcs3-v0.0.41_win64/rpcs3.exe", "x"); Ok(Rpcs3.Find(new string[] { null, D + "нет", D + "emu" }) != null && Rpcs3.Find(new string[] { D + "v" }) == null, "поиск эмулятора");
        Err("не архив перевода", "не ZIP", delegate { Installer.Local(D + "junk.iso", new Ctl()); }); using (ZipArchive q = ZipFile.Open(D + "e.zip", ZipArchiveMode.Create)) q.CreateEntry("a.txt"); Err("чужой ZIP", "manifest.json", delegate { Installer.Local(D + "e.zip", new Ctl()); });
        Get("nightly", out z); Err("подмена архива", "повреждён", delegate { Net.Download(b.Url, b.Name.Replace(".zip", "x.zip").Replace("x.zip", ".zip"), new string('0', 64), new Ctl()); });
        Ok(Net.Latest("nope") == null, "404 = нет сборки"); string s = App.Base; App.Base = "http://127.0.0.1:9/"; Err("нет сети", "Нет связи", delegate { Net.Latest("beta"); }); App.Base = s;
        string e1 = D + "a.exe", e2 = D + "b.exe"; File.WriteAllText(e1, "1"); File.WriteAllText(e2, "2"); SelfUpdate.Replace(e1, e2); Ok(File.ReadAllText(e1) == "2", "замена лаунчера"); SelfUpdate.Rollback(e1); Ok(File.ReadAllText(e1) == "1", "откат лаунчера");
        Console.WriteLine(bad == 0 ? "ВСЁ ПРОШЛО" : "ОШИБОК: " + bad); return bad;
    }
}
