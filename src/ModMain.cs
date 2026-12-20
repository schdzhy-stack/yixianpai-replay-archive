using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Yx.ModSdk;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.0")]

namespace WenDao
{
    // Archiving itself only reads the client's completed local cache.
    public sealed partial class ModMain : YxMod
    {
        internal string Source;
        internal string Destination;
        ConfigEntry<bool> enabled, shared;
        ConfigEntry<int> minRankScore;
        bool lobby, scheduled;
        int next, added, failures, filtered;
        // All archive and feed callbacks run synchronously on the SDK main thread.
        string step;

        string Failure(Exception error)
        {
            // File exceptions may contain user paths and record codes.
            Exception cause = error.InnerException ?? error;
            return step + "失败（" + cause.GetType().Name + "）。";
        }
        // A scene/config change invalidates outstanding callbacks, even on rapid re-entry.
        sealed class Batch
        {
            internal ModMain Owner;
            internal void Run()
            {
                if (Owner.active == this) Owner.Process();
            }
        }
        Batch active;
        List<string> queue = new List<string>();
        Dictionary<string,string> seen = new Dictionary<string,string>();
        Dictionary<string,string> pending = new Dictionary<string,string>();

        public override void OnLoad(ModContext ctx)
        {
            enabled = ctx.Config.Bind("archive", "enabled", false,
                "同意在大厅把本机最近天梯战绩原件（含玩家信息）保存至本地 YiXianCoach 归档。不上传，关闭即停止，已保存文件保留。");
            shared = ctx.Config.Bind("archive", "includeDownloaded", false,
                "同时归档通过游戏正常下载和收藏的天梯战绩。请仅保存获准研究的记录。");
            minRankScore = ctx.Config.Bind("archive", "minRankScore", 0,
                "开局天梯分下限（含本分）。填 0 不限，或 3000、4000、6000。道心局仍看天梯分。适用所有来源，不删除旧归档。");
            minRankScore.OnChanged(RankChanged);
            enabled.OnChanged(Changed);
            shared.OnChanged(Changed);
            if (!ctx.Input.RegisterHotkey("rescan", "Ctrl+Alt+J", Request))
                ctx.Log.Warn("手动归档快捷键冲突，自动归档仍可用。");
            Source = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                @"AppData\LocalLow\DarkSunStudio\YiXianPai\userLocalDatas");
            Destination = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"YiXianCoach\replay-inbox");
            BindYiWen(ctx);
        }

        public override void OnSceneChanged(GameScene scene)
        {
            lobby = scene == GameScene.Lobby;
            Changed(false);
        }

        public override void OnDisable()
        {
            feedRun = null;
            lobby = false;
            active = null;
            queue.Clear();
            pending.Clear();
            seen.Clear();
        }

        void Changed(bool unused)
        {
            ResetFeed();
            RestartScan();
        }

        void RankChanged(int value)
        {
            // Reconsider filtered files, including cached downloads, without
            // abandoning an open detail or issuing the same request twice.
            seen.Clear();
            if (value < 0) Context.Log.Warn("开局天梯分下限无效，请填 0、3000、4000 或 6000。");
            RestartScan();
        }

        void RestartScan()
        {
            active = null;
            queue.Clear();
            pending.Clear();
            Request();
        }

        void Request()
        {
            if (!enabled.Value || !lobby || queue.Count != 0) return;
            if (!scheduled)
            {
                scheduled = true;
                Context.MainThread.Delay(30f, Periodic);
            }
            try
            {
                step = "扫描战绩目录";
                if (!Path.IsPathRooted(Source) || !Path.IsPathRooted(Destination) ||
                    !Directory.Exists(Source) || Link(Source)) return;
                string account = SingleAccount();
                if (account == null) return;
                AddFolder(account, "recentBattleDatas");
                if (shared.Value)
                {
                    AddFolder(account, "downloadBattleDatas");
                    AddFolder(account, "starBattleDatas");
                }
                next = added = failures = filtered = 0;
                if (queue.Count > 0)
                {
                    active = new Batch();
                    active.Owner = this;
                    Context.MainThread.Delay(2f, active.Run);
                }
            }
            catch (Exception error) { queue.Clear(); pending.Clear(); Context.Log.Warn(Failure(error)); }
        }

        string SingleAccount()
        {
            if (!Path.IsPathRooted(Source) || !Path.IsPathRooted(Destination) ||
                !Directory.Exists(Source) || Link(Source)) return null;
            string account = null;
            string[] folders = Directory.GetDirectories(Source);
            for (int i=0; i<folders.Length; ++i)
            {
                if (Link(folders[i]) || !Directory.Exists(Path.Combine(folders[i],"recentBattleDatas"))) continue;
                if (account != null)
                {
                    Context.Log.Warn("检测到多个账号目录，已暂停，不合并账号战绩。");
                    return null;
                }
                account = folders[i];
            }
            return account;
        }

        void Periodic()
        {
            scheduled = false;
            Request();
        }

        static bool Link(string path)
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }

        static string Stamp(string path)
        {
            FileInfo f = new FileInfo(path);
            if (!f.Exists || f.Length <= 0 || f.Length > 2097152 || Link(path)) return null;
            string length = f.Length.ToString(CultureInfo.InvariantCulture);
            string ticks = f.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
            return length + "-" + ticks;
        }

        void AddFolder(string account, string name)
        {
            string dir = Path.Combine(account, name);
            if (!Directory.Exists(dir) || Link(dir)) return;
            string[] paths = Directory.GetFiles(dir, "*.bin");
            for (int i=0; i<paths.Length; ++i)
            {
                string path = paths[i];
                string mark = Stamp(path);
                if (mark == null || (seen.ContainsKey(path) && seen[path] == mark)) continue;
                queue.Add(path);
                pending[path] = mark;
            }
        }

        void Process()
        {
            if (!lobby || !enabled.Value || queue.Count == 0) return;
            for (int i=0; i<2 && next<queue.Count; ++i)
            {
                string path = queue[next++];
                try
                {
                    step = "读取战绩";
                    if (pending[path] != Stamp(path)) continue;
                    byte[] raw = File.ReadAllBytes(path);
                    if (pending[path] != Stamp(path)) continue;
                    step = "校验战绩头";
                    Header header = new Header();
                    int score = header.StartingScore(raw);
                    if (score >= 0)
                    {
                        if (!MeetsFloor(score)) filtered++;
                        else if (Save(path,raw)) added++;
                        if (header.HasIdentity) Remember(header.RecordCode());
                    }
                    seen[path] = pending[path];
                }
                catch (Exception error)
                {
                    if (++failures == 1) Context.Log.Warn(Failure(error));
                }
            }
            if (next < queue.Count) { Context.MainThread.Delay(0.03f, active.Run); return; }
            active = null;
            queue.Clear();
            pending.Clear();
            string count = added.ToString(CultureInfo.InvariantCulture);
            string failed = failures.ToString(CultureInfo.InvariantCulture);
            Context.Log.Info("本机战绩新增 " + count + " 份，按分数跳过 " +
                filtered.ToString(CultureInfo.InvariantCulture) + " 份，读取或保存失败 " + failed + " 份。");
        }

        bool MeetsFloor(int score)
        {
            return minRankScore.Value >= 0 && score >= minRankScore.Value;
        }

        bool Save(string path, byte[] raw)
        {
            step = "创建归档目录";
            string folder = Path.Combine(Destination, Path.GetFileName(Path.GetDirectoryName(path)));
            Directory.CreateDirectory(Destination);
            if (Link(Destination)) throw new IOException();
            Directory.CreateDirectory(folder);
            if (Link(folder)) throw new IOException();
            step = "计算战绩摘要";
            string file = Path.Combine(folder, Digest(raw) + ".bin");
            if (File.Exists(file)) return false;
            step = "写入临时归档";
            CreateNewFile(file,raw);
            return true;
        }

        static string Digest(byte[] raw)
        {
            using (SHA256 hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(raw)).Replace("-", "");
        }

        static void CreateNewFile(string file, byte[] raw)
        {
            string tmp = file + "." + Guid.NewGuid().ToString() + ".tmp";
            using (FileStream fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                fs.Write(raw, 0, raw.Length);
            File.Move(tmp, file);
        }
    }

    // Read only top-level metadata. Full validation belongs to the offline decoder.
    internal sealed class Header
    {
        int pos;
        byte[] data;
        long Read()
        {
            long value = 0;
            for (int i=0; i<10 && pos<data.Length; i++)
            {
                int b = data[pos++];
                if (i == 9 && b > 1) throw new InvalidDataException();
                value |= ((long)(b & 127)) << (7*i);
                if (b < 128) return value;
            }
            throw new InvalidDataException();
        }

        long codeId, beginTs, rank;
        public bool HasIdentity => (codeId > 0 || beginTs > 0) && rank >= 0 && rank <= 7;

        // Match BattleInfoExtension.GetRecordCode for this archived perspective only.
        // This key is never submitted to the client as a download request.
        public string RecordCode()
        {
            return ProjectUtils.EncodeToRecordCode(codeId > 0 ? codeId : beginTs, 0, (int)rank);
        }

        // -1 excludes unsupported records. Zero also covers omitted protobuf
        // defaults and only qualifies when the filter is disabled.
        public int StartingScore(byte[] bytes)
        {
            pos = 0;
            codeId = beginTs = rank = 0;
            data = bytes;
            bool ranked = false, version = false, rounds = false;
            int score = 0;
            while (pos < bytes.Length)
            {
                long tag = Read();
                if (tag <= 0) return -1;
                switch ((int)(tag & 7))
                {
                    case 0:
                        long val = Read();
                        if (tag == 16) ranked = val == 3;
                        if (tag == 32) beginTs = val;
                        if (tag == 64) rank = val;
                        if (tag == 160) codeId = val;
                        // Proto.RecentBattleInfo.beginRankScore, not the
                        // settlement delta or separate beginDaoXinRankScore.
                        if (tag == 72) score = val > 0 && val <= int.MaxValue ? (int)val : 0;
                        break;
                    case 2:
                        long n = Read();
                        if (n < 0 || n > bytes.Length-pos) return -1;
                        if (tag == 90 && n == 13)
                        {
                            string v = Encoding.UTF8.GetString(bytes,pos,(int)n);
                            if (v.Length != 13) return -1;
                            for (int j=0; j<13; ++j)
                            {
                                if (j == 3 || j == 8) { if (v[j] != '.') return -1; }
                                else if (v[j] < '0' || v[j] > '9') return -1;
                            }
                            version = string.CompareOrdinal(v, "001.0008.0011") >= 0;
                        }
                        if (tag == 802 && n > 0) rounds = true;
                        pos += (int)n;
                        break;
                    case 1: pos += 8; break;
                    case 5: pos += 4; break;
                    default: return -1;
                }
            }
            return ranked && version && rounds && pos == bytes.Length ? score : -1;
        }
    }
}
