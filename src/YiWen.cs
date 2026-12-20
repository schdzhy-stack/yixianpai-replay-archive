using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using Proto;
using UnityEngine;
using Yx.ModSdk;

namespace WenDao
{
    public sealed partial class ModMain
    {
        ConfigEntry<bool> feedEnabled;
        bool paused;
        FeedRun feedRun;
        readonly Dictionary<string,string> attempted = new Dictionary<string,string>();

        void BindYiWen(ModContext ctx)
        {
            feedEnabled = ctx.Config.Bind("yiwen", "enabled", false,
                "同时开启两项归档后，自动处理弈闻公开战绩页已加载的全部天梯记录。分数未知时先下载再筛选。Ctrl+Alt+K 暂停或继续。");
            feedEnabled.OnChanged(Changed);
            if (!ctx.Input.RegisterHotkey("yiwenPause", "Ctrl+Alt+K", ToggleFeed))
                ctx.Log.Warn("暂停键冲突，请在管理器重新绑定 yiwenPause。");
        }

        bool CanReadFeed()
        {
            return lobby && enabled.Value && shared.Value && feedEnabled != null && feedEnabled.Value;
        }

        void ResetFeed()
        {
            feedRun = null;
            if (!CanReadFeed() || paused) return;
            feedRun = new FeedRun();
            feedRun.Mod = this;
            Context.MainThread.Delay(1f, feedRun.Tick);
        }

        void ToggleFeed()
        {
            if (!CanReadFeed())
            {
                Context.Log.Info("请先在大厅开启本机归档、下载归档和弈闻采集。");
                return;
            }
            paused = !paused;
            ResetFeed();
            Context.Log.Info(paused ? "弈闻采集已暂停。" : "弈闻采集已恢复。");
        }

        static bool Cached(List<RecentBattleInfo> records, string code)
        {
            for (int i=0; i<records.Count; ++i)
                if (records[i] != null && records[i].GetRecordCode() == code) return true;
            return false;
        }

        static bool SafeName(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length > 32) return false;
            for (int i=0; i<code.Length; ++i)
            {
                char c = code[i];
                if (!(c >= '0' && c <= '9') && !(c >= 'A' && c <= 'Z') && !(c >= 'a' && c <= 'z')) return false;
            }
            return true;
        }

        // 1217 SettleRankScoreItem.RefreshYiWenRelate: promotion 3/4/5
        // started strictly below 4000/5000/6000. Other posts do not give
        // a reliable ladder score; verify the completed record instead.
        bool KnownBelowFloor(YiWenInfo item)
        {
            if (item.subType != 1 || item.otherParams == null || item.otherParams.Count != 1) return false;
            int segment = item.otherParams[0];
            return segment >= 3 && segment <= 5 && minRankScore.Value >= (segment+1)*1000;
        }

        static bool OnPublicRecords(LobbyPanel lobbyPanel)
        {
            YiWenPanel panel = lobbyPanel.FindILRSubPanel<YiWenPanel>();
            if (panel == null || panel.hiding || !panel.gameObject.activeInHierarchy) return false;
            ILRComponentBridge[] children = panel.gameObject.GetComponentsInChildren<ILRComponentBridge>();
            for (int i=0; i<children.Length; ++i)
            {
                if (children[i].scriptName != "YiWenMainLatest") continue;
                YiWenMainLatest view = children[i].GetILRObject<YiWenMainLatest>();
                if (view == null || view.owner == null ||
                    view.owner.GetChosenType() != YiWenType.YiWenType_Record) return false;
                GameObject button = view.FindGameObject("OnlyRelationshipButton");
                if (button == null) return false;
                Transform mark = button.transform.Find("Background/Checkmark");
                return mark != null && !mark.gameObject.activeSelf;
            }
            return false;
        }

        // One action in flight. Mod resets invalidate delayed callbacks by object identity.
        sealed class FeedRun
        {
            internal ModMain Mod;
            int issued, saved, waiting, filtered, alreadySeen;
            bool reportedIdle;
            string current, account, stable;
            RecordDetailPanel detail;

            void Stop(string reason)
            {
                Mod.paused = true;
                Mod.feedRun = null;
                Mod.Context.Log.Warn(reason + " 已暂停弈闻采集。Ctrl+Alt+K 继续。");
            }

            internal void Tick()
            {
                if (Mod.feedRun != this || !Mod.CanReadFeed()) return;
                try
                {
                    Mod.step = "检查弈闻界面";
                    float delay = Step();
                    if (Mod.feedRun == this) Mod.Context.MainThread.Delay(delay, Tick);
                }
                catch (Exception error)
                {
                    Stop(Mod.Failure(error));
                }
            }

            float Step()
            {
                LobbyPanel panel = ILRPanelBase.FindILRPanel<LobbyPanel>();
                MatchingPanel match = panel == null ? null : panel.FindILRSubPanel<MatchingPanel>();
                if (panel == null || match == null || match.panel.isShow || !YiWenManager.isOpen ||
                    !OnPublicRecords(panel))
                {
                    if (current != null) Stop("已离开公开战绩页或进入匹配。");
                    return 2f;
                }
                if (current != null) return Confirm();
                if (Mod.minRankScore.Value < 0) return 3f;
                if (RecordDetailPanel.battleShowBackData != null) return 2f;
                Mod.step = "补登历史战绩";
                if (!Mod.HistoryReady()) return 0.05f;
                Mod.step = "读取公开战绩列表";
                YiWenInfosCache cache = YiWenManager.GetCache(false, YiWenType.YiWenType_Record);
                if (cache == null || cache.infos == null) return 2f;
                int skipped = 0;
                for (int i=0; i<cache.infos.Count; ++i)
                {
                    YiWenInfo item = cache.infos[i];
                    if (item == null || item.type != YiWenType.YiWenType_Record ||
                        item.subType < 1 || item.subType > 3 || item.stringParams == null ||
                        item.stringParams.Count == 0) continue;
                    string code = item.stringParams[0];
                    if (!SafeName(code) || Mod.attempted.ContainsKey(code)) continue;
                    if (Mod.KnownBelowFloor(item)) { skipped++; continue; }
                    if (Mod.Processed(code) || Cached(LocalDataManager.recentBattleDatas,code) ||
                        Cached(LocalDataManager.downloadBattleDatas,code) ||
                        Cached(LocalDataManager.starBattleDatas,code))
                    {
                        Mod.attempted[code] = "";
                        alreadySeen++;
                        continue;
                    }
                    account = Mod.SingleAccount();
                    if (account == null) { Stop("无法确定唯一战绩目录。"); return 0f; }
                    detail = panel.FindILRSubPanelRuntime<RecordDetailPanel>();
                    if (detail == null || !detail.hiding) return 2f;
                    current = code;
                    reportedIdle = false;
                    waiting = 0;
                    stable = null;
                    Mod.attempted[current] = "";
                    issued++;
                    // Same UI action as YiWenPublishedItem.OnGotoButtonClick; use only
                    // the public item's exact value, never construct another perspective.
                    Mod.step = "打开战绩详情";
                    detail.ShowFromRecordCode(current);
                    return 1f;
                }
                if (!reportedIdle && cache.infos.Count > 0)
                {
                    reportedIdle = true;
                    Mod.Context.Log.Info("当前列表已处理完，本次累计跳过已处理或已缓存 " +
                        alreadySeen.ToString(CultureInfo.InvariantCulture) + " 条，按升段信息跳过 " +
                        skipped.ToString(CultureInfo.InvariantCulture) + " 条。加载更多战绩后自动继续。");
                }
                return 3f;
            }

            float Confirm()
            {
                Mod.step = "核对下载详情";
                if (++waiting > 20) { Stop("客户端未确认下载，未重试。"); return 0f; }
                RecordData shown = RecordDetailPanel.battleShowBackData;
                if (shown == null || detail.hiding) return 1f;
                if (shown.info == null || shown.type != LocalDataType.下载战绩 ||
                    shown.info.GetRecordCode() != current || shown.info.gameMode != 3 ||
                    shown.info.roundStats == null || shown.info.roundStats.Count == 0)
                {
                    Stop("详情与预期不同，保留当前界面。");
                    return 0f;
                }
                if (Mod.SingleAccount() != account) { Stop("战绩目录已改变。"); return 0f; }
                Mod.step = "核对下载文件";
                string folder = Path.Combine(account,"downloadBattleDatas");
                if (!Directory.Exists(folder)) return 1f;
                if (Link(folder)) { Stop("下载目录不可用。"); return 0f; }
                string path = Path.Combine(folder,current+".bin");
                string mark = Stamp(path);
                if (mark == null || stable != mark) { stable = mark; return 2f; }
                byte[] bytes = File.ReadAllBytes(path);
                if (mark != Stamp(path)) { stable = null; return 2f; }
                Header header = new Header();
                int score = header.StartingScore(bytes);
                if (header.HasIdentity && header.RecordCode() != current)
                {
                    Stop("下载文件与详情不符，保留当前界面。");
                    return 0f;
                }
                if (score >= 0)
                {
                    if (Mod.MeetsFloor(score))
                    {
                        Mod.Save(path,bytes);
                        saved++;
                    }
                    else filtered++;
                    Mod.seen[path] = mark;
                }
                else if (string.CompareOrdinal(shown.info.version,"001.0008.0011") >= 0)
                {
                    Stop("战绩文件无法验证。");
                    return 0f;
                }
                Mod.Remember(current);
                Mod.step = "关闭已确认的详情";
                detail.Hide();
                current = null;
                string n = issued.ToString(CultureInfo.InvariantCulture);
                string done = saved.ToString(CultureInfo.InvariantCulture);
                Mod.Context.Log.Info("公开天梯战绩已查看 " + n + "，确认归档 " + done +
                    "，下载后按分数跳过 " + filtered.ToString(CultureInfo.InvariantCulture) + "。");
                // Keep the initial 1s check and 2s file-stability window.
                return 2.5f;
            }
        }
    }
}
