// Compile with src/{Core,Fast,Delta}.cs. Pass --live to check the published ZIP.
using System;
using System.IO;
using System.Net;
using YakuzaRu;

static class ReleaseTest
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("OK " + name);
    }

    static void Reject(string sums)
    {
        try { Net.RussianRelease(sums); }
        catch (UserError) { return; }
        throw new Exception("Invalid release accepted");
    }

    static void Main(string[] args)
    {
        string sha = new string('A', 64), name = "Yakuza_1_2_HD_RU_06.zip";
        string line = sha + "  " + name;
        Build b = Net.RussianRelease(sha + "  Yakuza-HD-Windows-06.zip\r\n" + line + "\r\n" + sha + "  OGRE1-Restored-06.zip");
        Check(b.Lang == "ru" && b.Channel == "release" && b.Url == App.RuRelease + name && b.Sha == sha.ToLowerInvariant(), "PS3 RU only");
        Check(Build.Phrase(b.Name) == "версия 06" && Build.Phrase("beta_20261228_2.zip") == "от 28.12.2026, № 2", "version and date labels");
        Reject(line.Substring(1));
        Reject(sha + "  ../" + name);
        Reject(line + "\n" + line.Replace("06.zip", "07.zip"));
        Reject(sha + "  Yakuza-HD-Windows-06.zip");
        Console.WriteLine("OK invalid or ambiguous checksum lists rejected");

        Checker.Load(File.ReadAllText("src/games/y12.json"));
        string root = Path.Combine(Path.GetTempPath(), "y12-builds-" + Guid.NewGuid().ToString("N"));
        try
        {
            App.Base = new Uri(root + Path.DirectorySeparatorChar).AbsoluteUri;
            foreach (string dir in new string[] { "beta", "nightly", "en/beta" })
            {
                string folder = Directory.CreateDirectory(Path.Combine(root, dir)).FullName;
                File.WriteAllText(Path.Combine(folder, "SHA256.txt"), sha + "  build.zip");
                Checker.Lang = dir.StartsWith("en/") ? "en" : "ru";
                Build other = Net.Latest(Path.GetFileName(dir));
                Check(other.Url == App.Base + dir + "/build.zip" && other.Lang == Checker.Lang, "--base " + dir);
            }
        }
        finally
        {
            App.Base = App.DefaultBase;
            Checker.Lang = "ru";
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        if (args.Length != 1 || args[0] != "--live") return;
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        App.Data = Path.Combine(Path.GetTempPath(), "y12-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Build live = Net.Latest("beta");
            Check(live != null && live.Channel == "release", "default Russian build");
            string zip = Net.Download(live.Url, live.Name, live.Sha, new Ctl());
            Build local = Installer.Local(zip, new Ctl());
            Check(local.Sha == live.Sha && (local.Lang == null || local.Lang == "ru"), "manifest and delta entries");
            Console.WriteLine("{0} {1} {2}", live.Name, new FileInfo(zip).Length, live.Sha);
        }
        finally
        {
            if (Directory.Exists(App.Data)) Directory.Delete(App.Data, true);
        }
    }
}
