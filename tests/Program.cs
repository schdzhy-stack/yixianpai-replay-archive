using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Yx.ModSdk;
using Yx.ModSdk.Testing;
using WenDao;

class Program
{
    const string Id = "org.wendao.replayarchive";
    const string Version = "0.3.1";
    static void Check(bool ok, string msg) { if (!ok) throw new Exception(msg); }
    static Dictionary<string, object> Settings(bool yes, bool shared = false, bool yiwen = false, int floor = 0)
    {
        return new Dictionary<string, object> {
            ["archive"] = new Dictionary<string, object> { ["enabled"] = yes, ["includeDownloaded"] = shared, ["minRankScore"] = floor },
            ["yiwen"] = new Dictionary<string, object> { ["enabled"] = yiwen }
        };
    }
    static int Count(string path) => Directory.Exists(path) ?
        Directory.GetFiles(path, "*.bin", SearchOption.AllDirectories).Length : 0;
    static void Pump(TestHost h, int frames) { for (int i=0; i<frames; ++i) h.Tick(0.1); }

    public static void Main(string[] args)
    {
        string temp = Path.GetFullPath(args[0]);
        string output = Path.Combine(temp, "out");
        string root = Path.Combine(temp, "cache");
        string recent = Path.Combine(root, "one", "recentBattleDatas");
        string downloads = Path.Combine(root, "one", "downloadBattleDatas");
        Directory.CreateDirectory(recent);
        Directory.CreateDirectory(downloads);
        byte[] data = {16,3,90,13,48,48,49,46,48,48,48,56,46,48,48,49,49,162,6,1,0};
        string src = Path.Combine(recent, "a.bin");
        File.WriteAllBytes(src, data);
        File.WriteAllBytes(Path.Combine(recent,"another.bin"), data);
        File.WriteAllBytes(Path.Combine(downloads,"b.bin"), data);
        File.WriteAllBytes(Path.Combine(recent,"partial.bin"), data.Take(data.Length-1).ToArray());
        byte[] old = (byte[])data.Clone(); old[16] = 48;
        File.WriteAllBytes(Path.Combine(recent,"old.bin"), old);
        byte[] malformed = (byte[])data.Clone(); malformed[16] = 65;
        File.WriteAllBytes(Path.Combine(recent,"malformed.bin"), malformed);
        byte[] other = (byte[])data.Clone(); other[1] = 2;
        File.WriteAllBytes(Path.Combine(recent,"other.bin"), other);
        using (var h = TestHost.Start())
        {
            var m = h.Load<ModMain>(Id, Version);
            Check(m != null, "load");
            m.Source = root; m.Destination = output;
            h.SetScene(GameScene.Lobby);
            Pump(h, 50);
            Check(!Directory.Exists(output), "off by default");
            h.SetConfig(Id, Settings(true));
            Pump(h, 15);
            h.SetScene(GameScene.Placement);
            h.SetScene(GameScene.Lobby);
            Pump(h, 10);
            Check(!Directory.Exists(output), "old delayed tasks cannot process a new queue");
            Pump(h, 60);
            Check(Count(output)==1 && File.ReadAllBytes(src).SequenceEqual(data), "archive once / read only");
            h.SetScene(GameScene.Battle);
            h.SetConfig(Id, Settings(true,true));
            h.PressHotkey("Ctrl+Alt+J");
            Pump(h, 60);
            Check(Count(output)==1, "battle");
            h.SetScene(GameScene.Lobby);
            Pump(h, 60);
            Check(Count(output)==2, "opt-in download cache");
            h.SetConfig(Id, Settings(false));
            byte[] changed = (byte[])data.Clone(); changed[changed.Length-1] = 1;
            File.WriteAllBytes(src,changed);
            Pump(h, 400);
            Check(Count(output)==2, "revoked");
            Directory.CreateDirectory(Path.Combine(root, "two", "recentBattleDatas"));
            h.SetConfig(Id, Settings(true));
            Pump(h, 60);
            Check(Count(output)==2, "ambiguous account");
            Directory.Delete(Path.Combine(root, "two", "recentBattleDatas"));
            h.PressHotkey("Ctrl+Alt+J");
            Pump(h, 60);
            Check(Count(output)==3, "new content, same source");
            h.SoftDisable(Id);
            Check(h.PressHotkey("Ctrl+Alt+J")==0, "cleanup");
            var second = h.Reload<ModMain>(Id, Version);
            Check(second != null, "reload");
            second.Source = root; second.Destination = output;
            h.SetScene(GameScene.Placement);
            h.SetConfig(Id, Settings(true, true));
            h.SetScene(GameScene.Lobby);
            Pump(h, 60);
            Check(Count(output)==3, "dedup after reload");
            Check(!h.Logs(Id).Any(l => l.Lvl=="error"), "host error");
        }
        Console.WriteLine("TestHost OK: consent, scope, stable files, dedup, filters, disable");
        TestFeed(temp, data);
        TestFailedWrite(temp, data);
        TestRank(temp, data);
        TestContinuous(temp, data);
        TestRestart(temp, data);
    }

    // 72 = ladder at start, 104 = DaoXin game, 112 = separate DaoXin score.
    static byte[] Rated(byte[] data, int score, int dao)
    {
        return data.Concat(new byte[] {72, (byte)(128|(score&127)), (byte)(score>>7),
            104, 1, 112, (byte)(128|(dao&127)), (byte)(dao>>7)}).ToArray();
    }

    static void TestRank(string temp, byte[] data)
    {
        string root = Path.Combine(temp,"rank");
        string output = Path.Combine(temp,"rank-out");
        foreach (string source in new[]{"recentBattleDatas","downloadBattleDatas","starBattleDatas"})
        {
            string dir = Directory.CreateDirectory(Path.Combine(root,"one",source)).FullName;
            foreach (int score in new[]{2999,3000,3999,4000,5999,6000,6800})
                File.WriteAllBytes(Path.Combine(dir,score+".bin"),Rated(data,score,score<6000?7100:4000));
            File.WriteAllBytes(Path.Combine(dir,"unknown.bin"),data);
        }
        using (var h = TestHost.Start())
        {
            var m = h.Load<ModMain>(Id, Version,Settings(true,true,false,6000));
            m.Source=root; m.Destination=output;
            h.SetScene(GameScene.Lobby);
            Pump(h,70);
            Check(Count(output)==6, "only 6000+ starting ladder across all sources");
            Check(Directory.GetFiles(output,"*.bin",SearchOption.AllDirectories)
                .All(p => File.ReadAllBytes(p).Last()==(4000>>7)), "DaoXin cannot promote low ladder");
            h.SetConfig(Id,Settings(true,true,false,4000));
            Pump(h,70);
            Check(Count(output)==12,"4000 inclusive rescan");
            h.SetConfig(Id,Settings(true,true,false,3000));
            Pump(h,70);
            Check(Count(output)==18,"3000 inclusive rescan");
            h.SetConfig(Id,Settings(true,true,false,6000));
            Pump(h,70);
            Check(Count(output)==18,"raising threshold keeps prior archive");
            h.SetConfig(Id,Settings(true,true,false,0));
            Pump(h,70);
            Check(Count(output)==24,"no threshold restores unknowns");
        }
        Console.WriteLine("TestHost OK: 3000/4000/6000 boundaries, DaoXin, missing, rescan, retention");
    }

    static void TestContinuous(string temp, byte[] data)
    {
        string root = Path.Combine(temp,"continuous");
        string output = Path.Combine(temp,"continuous-out");
        Directory.CreateDirectory(Path.Combine(root,"one","recentBattleDatas"));
        string downloads = Directory.CreateDirectory(Path.Combine(root,"one","downloadBattleDatas")).FullName;
        FeedFake.Requests.Clear();
        YiWenManager.Cache.infos.Clear();
        FeedFake.Add("below",1,5);
        for (int i=0;i<23;i++) FeedFake.Add("c"+i,i%2==0?2:3,3);
        using (var h = TestHost.Start())
        {
            var m=h.Load<ModMain>(Id,Version,Settings(true,true,true,6000));
            m.Source=root; m.Destination=output;
            h.SetScene(GameScene.Lobby);
            int frames=0;
            for (int i=0; i<23; ++i)
            {
                int elapsed=0;
                while (FeedFake.Requests.Count<=i && elapsed<65) { Pump(h,1); elapsed++; }
                Check(FeedFake.Requests.Count==i+1,"next record within 6.5s at "+i);
                Check(FeedFake.Requests[i]=="c"+i,"skip known low promotion only");
                if(i>0) frames+=elapsed;
                FeedFake.Complete("c"+i);
                File.WriteAllBytes(Path.Combine(downloads,"c"+i+".bin"),Rated(data, i==1?5999:6000+i,4000));
            }
            Pump(h,350);
            Check(Count(output)==22 && FeedFake.Detail.hiding,"no low record via periodic scan");
            Check(FeedFake.Requests.Count==23,"idle without duplicate");
            FeedFake.Add("more",3);
            Pump(h,40);
            Check(FeedFake.Requests.Last()=="more","continue when list grows");
            FeedFake.Complete("more");
            File.WriteAllBytes(Path.Combine(downloads,"more.bin"),Rated(data,4100,7000));
            h.SetConfig(Id,Settings(true,true,true,4000));
            Pump(h,90);
            Check(Count(output)==24 && FeedFake.Detail.hiding,"change floor in flight and backfill cached");
            Check(FeedFake.Requests.Last()=="below","relaxed filter revisits prefilter skips");
            Console.WriteLine("TestHost: 23 sequential records, simulated mean interval "+(frames/220.0)+" s");
        }
        FeedFake.Requests.Clear();
        FeedFake.Detail.Hide();
        YiWenManager.Cache.infos.RemoveAt(0);
        using (var h = TestHost.Start())
        {
            var m=h.Load<ModMain>(Id,Version,Settings(true,true,true,6000));
            m.Source=Path.Combine(temp,"reopened"); m.Destination=output;
            Directory.CreateDirectory(Path.Combine(m.Source,"one","recentBattleDatas"));
            h.SetScene(GameScene.Lobby);
            Pump(h,100);
            Check(FeedFake.Requests.Count==0 && h.Logs(Id).Any(l=>l.Msg.Contains("已缓存 24 条")),
                "24 completed items including low scores skipped on restart");
        }
    }

    static void TestRestart(string temp, byte[] data)
    {
        string root = Path.Combine(temp,"restart");
        string output = Path.Combine(temp,"restart-out");
        Directory.CreateDirectory(Path.Combine(root,"one","recentBattleDatas"));
        string downloads = Directory.CreateDirectory(Path.Combine(root,"one","downloadBattleDatas")).FullName;
        string old = Directory.CreateDirectory(Path.Combine(output,"downloadBattleDatas")).FullName;
        byte[] legacy = Rated(data,7000,4000).Concat(new byte[]{32,88,160,1,42,64,2}).ToArray();
        string name=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(legacy));
        File.WriteAllBytes(Path.Combine(old,name+".bin"),legacy);
        FeedFake.Requests.Clear();
        FeedFake.Detail.Hide();
        YiWenManager.Cache.infos.Clear();
        LocalDataManager.downloadBattleDatas.Clear();
        FeedFake.Add("prior42r2",3);
        FeedFake.Add("newHigh",3);
        FeedFake.Add("newLow",3);
        FeedFake.Add("unfinished",3);
        using (var h = TestHost.Start())
        {
            var m=h.Load<ModMain>(Id,Version,Settings(true,true,true,6000));
            m.Source=root; m.Destination=output;
            h.SetScene(GameScene.Lobby);
            Pump(h,40);
            Check(FeedFake.Requests.SequenceEqual(new[]{"newHigh"}),"legacy archive skips same perspective");
            foreach (string code in new[]{"newHigh","newLow"})
            {
                FeedFake.Complete(code);
                File.WriteAllBytes(Path.Combine(downloads,code+".bin"),Rated(data,code=="newLow"?4100:6200,4200));
                Pump(h,58);
            }
            Check(FeedFake.Requests.SequenceEqual(new[]{"newHigh","newLow","unfinished"}),"one per item");
            Check(Count(output)==2,"low score excluded");
        }
        FeedFake.Requests.Clear();
        FeedFake.Detail.Hide();
        // A fresh client with no download cache, retaining only the plugin's data.
        string empty = Path.Combine(temp,"empty-cache");
        Directory.CreateDirectory(Path.Combine(empty,"one","recentBattleDatas"));
        using (var h = TestHost.Start())
        {
            var m=h.Load<ModMain>(Id,Version,Settings(true,true,true,6000));
            m.Source=empty; m.Destination=output;
            h.SetScene(GameScene.Lobby);
            Pump(h,60);
            Check(FeedFake.Requests.SequenceEqual(new[]{"unfinished"}),"restart skips completed and filtered, retries unconfirmed");
            Check(Count(output)==2,"no new binaries");
        }
        Console.WriteLine("TestHost OK: legacy archive, empty game cache, full restart, no repeat, retry unconfirmed");
    }

    static void TestFailedWrite(string temp, byte[] bytes)
    {
        string root = Path.Combine(temp, "failed-write");
        string path = Directory.CreateDirectory(Path.Combine(root, "one", "recentBattleDatas")).FullName;
        string secret = "private-record";
        File.WriteAllBytes(Path.Combine(path, secret+".bin"), bytes);
        File.WriteAllBytes(Path.Combine(path, "other.bin"), bytes);
        string blocked = Path.Combine(temp, "blocked-output");
        File.WriteAllText(blocked, "keep");
        using (var h = TestHost.Start())
        {
            var m = h.Load<ModMain>(Id, Version, Settings(true));
            m.Source = root; m.Destination = blocked;
            h.SetScene(GameScene.Lobby);
            Pump(h, 50);
            Check(h.Logs(Id).Count(l => l.Msg.Contains("创建归档目录") && l.Msg.Contains("IOException")) == 1,
                "diagnose first write failure per scan");
            Check(!h.Logs(Id).Any(l => l.Msg.Contains(secret) || l.Msg.Contains(blocked)), "no path in log");
            Check(File.ReadAllText(blocked)=="keep", "do not overwrite");
            m.Destination = Path.Combine(temp, "retry");
            h.PressHotkey("Ctrl+Alt+J");
            Pump(h, 50);
            Check(Count(m.Destination)==1, "retry after failed save");
        }
    }

    static void TestFeed(string temp, byte[] bytes)
    {
        string root = Path.Combine(temp, "feed");
        string output = Path.Combine(temp, "feed-out");
        Directory.CreateDirectory(Path.Combine(root, "one", "recentBattleDatas"));
        string downloads = Directory.CreateDirectory(Path.Combine(root, "one", "downloadBattleDatas")).FullName;
        FeedFake.Add("skip", 5);
        FeedFake.Add("cached", 1);
        LocalDataManager.downloadBattleDatas.Add(new Proto.RecentBattleInfo("cached"));
        FeedFake.Add("alpha", 2);
        FeedFake.Add("alpha", 2);
        FeedFake.Add("beta", 3);
        using (var h = TestHost.Start("001.0008.0011"))
        {
            var m = h.Load<ModMain>(Id, Version);
            m.Source = root; m.Destination = output;
            h.SetScene(GameScene.Lobby);
            h.SetConfig(Id, Settings(true, true));
            Pump(h, 40);
            h.SetConfig(Id, Settings(true,false,true));
            Pump(h, 40);
            Check(FeedFake.Requests.Count==0, "three opt-ins required");
            FeedFake.Friends.activeSelf = true;
            h.SetConfig(Id, Settings(true,true,true));
            Pump(h, 40);
            Check(FeedFake.Requests.Count==0, "private feed");
            FeedFake.Friends.activeSelf = false;
            Pump(h, 50);
            Check(FeedFake.Requests.SequenceEqual(new[]{"alpha"}), "only public ranked uncached");
            Pump(h, 50);
            Check(FeedFake.Requests.Count==1, "one at a time");
            FeedFake.Complete("alpha");
            Pump(h, 12);
            Check(Count(output)==0 && !FeedFake.Detail.hiding, "no premature success");
            File.WriteAllBytes(Path.Combine(downloads,"alpha.bin"), bytes);
            Pump(h, 60);
            Check(Count(output)==1 && FeedFake.Detail.hiding, "confirmed and closed");
            Pump(h, 110);
            Check(FeedFake.Requests.SequenceEqual(new[]{"alpha","beta"}), "duplicate skipped");
            FeedFake.Complete("manual");
            Pump(h, 40);
            Check(!FeedFake.Detail.hiding, "do not close unrelated player view");
            FeedFake.Detail.Hide();
            FeedFake.Add("timeout",1);
            FeedFake.Add("after",1);
            Pump(h, 280);
            Check(FeedFake.Requests.Count==2, "stopped after intervention");
            h.PressHotkey("Ctrl+Alt+K");
            Pump(h, 360);
            Check(FeedFake.Requests.Count==3 && FeedFake.Requests[2]=="timeout", "timeout stops queue");
            h.PressHotkey("Ctrl+Alt+K");
            h.PressHotkey("Ctrl+Alt+K");
            Pump(h, 60);
            Check(FeedFake.Requests.Count==3, "hotkey paused");
            h.SetScene(GameScene.Battle);
            Pump(h, 300);
            Check(FeedFake.Requests.Count==3, "no battle calls");
            Check(!h.Logs(Id).Any(l=>l.Lvl=="error"), "feed host error");
        }
        Console.WriteLine("TestHost OK: public feed, archive confirmation, dedup, manual intervention, timeout, pause");
    }
}
