using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace WenDao
{
    public sealed partial class ModMain
    {
        // The client prunes its cache on load. Keep only a digest of each
        // completed record code, never the literal code or a player's profile.
        string HistoryDir => Path.Combine(Destination, "history-v1");
        bool indexed;
        List<string> legacy;
        int legacyNext;

        void EnsureHistory()
        {
            Directory.CreateDirectory(Destination);
            if (Link(Destination)) throw new IOException();
            Directory.CreateDirectory(HistoryDir);
            if (Link(HistoryDir)) throw new IOException();
        }

        string Receipt(string code)
        {
            return Path.Combine(HistoryDir, Digest(Encoding.UTF8.GetBytes(code)) + ".done");
        }

        bool Processed(string code)
        {
            return File.Exists(Receipt(code));
        }

        void Remember(string code)
        {
            step = "写入战绩去重记录";
            if (!SafeName(code)) throw new InvalidDataException();
            EnsureHistory();
            string file = Receipt(code);
            if (!File.Exists(file)) CreateNewFile(file, new byte[]{1});
        }

        // Import pre-0.3 archives once before the first public feed request.
        // Interrupted imports resume safely: receipts are idempotent, and the
        // completion flag is created only after all files were examined.
        bool HistoryReady()
        {
            if (indexed) return true;
            EnsureHistory();
            string ready = Path.Combine(HistoryDir, "imported");
            if (File.Exists(ready)) return indexed = true;
            if (legacy == null)
            {
                var paths = new List<string>();
                foreach (string name in new[]{"recentBattleDatas","downloadBattleDatas","starBattleDatas"})
                {
                    string folder = Path.Combine(Destination,name);
                    if (!Directory.Exists(folder)) continue;
                    if (Link(folder)) throw new IOException();
                    foreach (string path in Directory.GetFiles(folder,"*.bin")) paths.Add(path);
                }
                legacy = paths;
            }
            for (int i=0; i<4 && legacyNext<legacy.Count; ++i)
            {
                string path = legacy[legacyNext];
                step = "核对历史归档";
                if (Stamp(path) == null) throw new InvalidDataException();
                byte[] bytes = File.ReadAllBytes(path);
                if (Path.GetFileName(path) != Digest(bytes)+".bin") throw new InvalidDataException();
                Header header = new Header();
                if (header.StartingScore(bytes) < 0 || !header.HasIdentity) throw new InvalidDataException();
                Remember(header.RecordCode());
                legacyNext++;
            }
            if (legacyNext < legacy.Count) return false;
            CreateNewFile(ready, new byte[]{1});
            legacy = null;
            indexed = true;
            Context.Log.Info("历史归档去重索引已就绪。");
            return true;
        }
    }
}
