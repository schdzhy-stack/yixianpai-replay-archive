// TestHost substitutes ONLY. Never referenced by the release DLL.
using System.Collections.Generic;
using Proto;

static class FeedFake
{
    public static List<string> Requests = new List<string>();
    public static YiWenPanel Feed = new YiWenPanel { hiding=false };
    public static RecordDetailPanel Detail = new RecordDetailPanel();
    public static MatchingPanel Match = new MatchingPanel();
    public static UnityEngine.GameObject Friends = new UnityEngine.GameObject();
    public static void Add(string code, int kind, params int[] args)
    {
        YiWenManager.Cache.infos.Add(new YiWenInfo {type=YiWenType.YiWenType_Record,
            subType=kind, stringParams=new List<string>{code}, otherParams=new List<int>(args)});
    }
    public static void Complete(string code)
    {
        Detail.hiding=false;
        RecordDetailPanel.battleShowBackData=new RecordData {info=new RecentBattleInfo(code), type=LocalDataType.下载战绩};
    }
}
namespace Proto
{
    public enum YiWenType { YiWenType_Invalid, YiWenType_Record }
    public class YiWenInfo { public YiWenType type; public int subType; public List<string> stringParams; public List<int> otherParams; }
    public class RecentBattleInfo
    {
        string code;
        public RecentBattleInfo(string id) { code=id; }
        public string GetRecordCode() { return code; }
        public int gameMode=3;
        public string version="001.0008.0011";
        public List<int> roundStats=new List<int>{1};
    }
}
namespace UnityEngine
{
    public class GameObject
    {
        public bool activeSelf, activeInHierarchy=true;
        public Transform transform => new Transform();
        public T[] GetComponentsInChildren<T>() where T:new() { return new T[]{new T()}; }
    }
    public class Transform
    {
        public Transform Find(string text) { return this; }
        public GameObject gameObject => FeedFake.Friends;
    }
}
class ILRComponentBridge
{
    public string scriptName="YiWenMainLatest";
    public T GetILRObject<T>() where T:new() { return new T(); }
}
// Test identity only. The release uses the client's existing formatting.
static class ProjectUtils
{
    public static string EncodeToRecordCode(long id, int round, int rank) { return "prior"+id+"r"+rank; }
}
class YiWenMainLatest
{
    public YiWenMain owner = new YiWenMain();
    public UnityEngine.GameObject FindGameObject(string key) { return new UnityEngine.GameObject(); }
}
class YiWenMain { public YiWenType GetChosenType() { return YiWenType.YiWenType_Record; } }
class YiWenInfosCache { public List<YiWenInfo> infos = new List<YiWenInfo>(); }
static class YiWenManager
{
    public static bool isOpen=true;
    public static YiWenInfosCache Cache = new YiWenInfosCache();
    public static YiWenInfosCache GetCache(bool friends, YiWenType t) { return friends ? null : Cache; }
}
class ILRPanelBase { public static T FindILRPanel<T>() where T:new() { return new T(); } }
class LobbyPanel
{
    public T FindILRSubPanel<T>() where T:class
    {
        if(typeof(T)==typeof(YiWenPanel)) return FeedFake.Feed as T;
        if(typeof(T)==typeof(MatchingPanel)) return FeedFake.Match as T;
        return FeedFake.Detail as T;
    }
    public T FindILRSubPanelRuntime<T>() where T:class { return FindILRSubPanel<T>(); }
}
class MatchingPanel { public MatchingPanel panel => this; public bool isShow=false; }
class YiWenPanel { public bool hiding; public UnityEngine.GameObject gameObject=new UnityEngine.GameObject(); }
enum LocalDataType { 下载战绩 }
class RecordData { public RecentBattleInfo info; public LocalDataType type; }
class RecordDetailPanel
{
    public bool hiding=true;
    public static RecordData battleShowBackData;
    public void ShowFromRecordCode(string code) { FeedFake.Requests.Add(code); }
    public void Hide() { hiding=true; battleShowBackData=null; }
}
static class LocalDataManager
{
    public static List<RecentBattleInfo> recentBattleDatas=new List<RecentBattleInfo>();
    public static List<RecentBattleInfo> starBattleDatas=new List<RecentBattleInfo>();
    public static List<RecentBattleInfo> downloadBattleDatas=new List<RecentBattleInfo>();
}
