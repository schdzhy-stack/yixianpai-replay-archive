# 战绩归档

《弈仙牌》Steam 版的非官方社区 MOD。把本机天梯战绩保存到独立的本地文件夹，支持按开局天梯分筛选、跨重启去重，也可以在弈闻里逐条查看并归档公开战绩。

[下载插件](https://github.com/schdzhy-stack/yixianpai-replay-archive/releases/latest) · [社区 MOD SDK](https://github.com/Airexplosion/yixianpai-mod-sdk) · [MIT 许可证](LICENSE)

## 安装与使用

1. 在 Releases 的 Assets 中下载 `org.wendao.replayarchive-0.3.1.zip`。管理器需要这个安装包，GitHub 自动生成的 Source code 仅供开发。
2. 退出游戏，在社区 MOD 管理器里点「安装」，选择 ZIP，启用「战绩归档」，再通过管理器启动游戏。
3. 进入大厅，确认运行日志显示「已加载 v0.3.1」。打开「已安装 → 战绩归档 → 配置」。若看不到新字段，切到运行日志再回来。
4. 先填开局天梯分下限，再按需要打开开关并保存。首次安装默认关闭，升级会沿用已有配置。

| 配置项 | 用途 |
| --- | --- |
| `archive.minRankScore` | 填 0 不限分，填 4500 表示只归档开局天梯分 ≥ 4500 的战绩。支持其他正整数。 |
| `archive.enabled` | 在大厅归档本机最近天梯战绩，约每 30 秒检查一次。 |
| `archive.includeDownloaded` | 同时归档客户端已下载和收藏的天梯战绩。 |
| `yiwen.enabled` | 配合上面两个开关，自动查看弈闻公开战绩。 |

**快捷键**　`Ctrl+Alt+J` 重新扫描本机缓存，`Ctrl+Alt+K` 暂停或继续弈闻采集。长期停用请关闭对应配置。

### 弈闻与筛选

打开「弈闻 → 战绩」，取消「仅关系」。插件只处理游戏已加载的公开天梯条目，每次查看一条，核对详情并等待文件稳定后关闭详情，再等 2.5 秒查看下一条。没有 20 条上限，手动加载更多后自动继续。遇到下载超时、详情不符等情况会暂停，请先看运行日志。

以战绩主人开局时的天梯分为准，道心局也沿用天梯分。能从升段信息确认分数不足时直接跳过，其他条目需要先由游戏下载再筛选。设置正数下限后，缺分记录不会归档。调高下限会保留旧归档，调低后会重新检查仍在游戏缓存中的记录。

## 数据与隐私

- 归档目录为 `%LOCALAPPDATA%\YiXianCoach\replay-inbox`，支持从 `001.0008.0011` 起的兼容天梯战绩。原件可能包含昵称、账号标识和双方对局信息，请勿公开或附在 Issue 里。
- 每个来源按文件内容摘要去重。首次使用弈闻会为已有归档建立索引。保留 `history-v1` 可避免重新下载已确认处理过的同一视角。低于门槛的战绩只留去重标记，游戏缓存清掉后不会自动重下。未完成确认的记录可能在重启后再尝试。
- 插件不上传战绩，不直接调用游戏服务器接口。开启弈闻采集会通过游戏自带的查看功能触发联网下载，使用游戏缓存。请遵守游戏和社区规则，仅保存有权使用的记录。
- 游戏会清理旧缓存。插件的独立归档不会随之清理，关闭插件后文件仍保留，请留意可用空间。

## 从源码构建

使用 Windows、PowerShell 7、Git、.NET SDK 8 或更高版本、匹配的运行时和系统 .NET Framework 4.x。构建脚本直接调用 Roslyn。以下命令在本仓库根目录运行。

先取得 [Yx.ModSdk 1.0.2](https://github.com/Airexplosion/yixianpai-mod-sdk/tree/b49e391effeba3ed96bd73cd0e1b536bb7fc7f4e)，运行合成数据测试。此步骤无需安装游戏。

```powershell
git clone https://github.com/Airexplosion/yixianpai-mod-sdk.git work/yx-sdk
git -C work/yx-sdk checkout --detach b49e391effeba3ed96bd73cd0e1b536bb7fc7f4e
./build.ps1 -TestOnly
```

编译插件需要从自己安装的游戏生成引用。把下面的路径换成本机游戏安装目录。

```powershell
./work/yx-sdk/tools/yx-patch.exe refs --game "D:\Steam\steamapps\common\YiXianPai" --out refs
./build.ps1
```

安装包在 `dist/`。也可用 `-Sdk`、`-Refs` 和 `-Dotnet` 指定本机工具路径。测试用的界面替身只参与 TestHost 编译，不进入发布 DLL。

本版针对 Steam Build 27467814 构建。SDK 校验对读取游戏原有的 `YiWenInfo.otherParams` 字段给出一条 YX014 提示，属于 [SDK 文档](https://github.com/Airexplosion/yixianpai-mod-sdk/blob/b49e391effeba3ed96bd73cd0e1b536bb7fc7f4e/docs/ilruntime-rules.md) 列出的 `List<int>` 情形，构建仍会阻止其他警告和错误。游戏更新后需要重新核对兼容性。

## 许可

本仓库的插件代码按 MIT 许可证发布。社区 SDK 遵循其自身许可。游戏、Unity、生成的引用程序集和玩家战绩均不随源码分发，也不在本项目授权范围内。
