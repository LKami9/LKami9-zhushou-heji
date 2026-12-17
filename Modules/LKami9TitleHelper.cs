using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Plugin.Services;

using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

using Lumina.Excel.Sheets;

using AchRow = Lumina.Excel.Sheets.Achievement;

using OmniToolbox.Common.Module.Abstractions;
using OmniToolbox.Common.Module.Enums;
using OmniToolbox.Common.Module.Models;
using OmniToolbox.Host;
using OmniToolbox.UI;
using OmniToolbox.UI.Controls;
using OmniToolbox.UI.Theme;

namespace LKami9.TitleHelper;

/// <summary>
/// LKami9 称号助手（在线模块版 · 独立窗口）
///
/// 独立窗口 + Omni 本体主题（OmniTheme.Tokens / OmniWindowChrome），不占用模块设置页。
/// 功能：
///   · 检索全部称号（称号名 / 成就名 / 成就描述 / 分类 / ID）
///   · 区分已解锁 / 未解锁；已解锁一键佩戴
///   · 未解锁显示获取方式（关联成就、成就分类、点数、描述）
///
/// 工具条照 wiki 成就检索器：名称 / 成就分类 / 排序，外加重置。
/// 成就分类按 AchievementKind（大类）筛，不按细分类名 —— 细分类在不同大类下会重名
/// （General / Dungeons / Currency / Seasonal Events 都是），按名字筛会把它们串在一起。
/// 没有「奖励」这一列：成就的 Title 与 Item 基本互斥，给称号的成就不给道具，
/// 而本模块只收有称号的成就，所以这一维恒为空。
///
/// 另有悬浮进度条（DrawBar）：追踪单个成就的进度（如「金曦S级精英杀手3 3/1000」）。
/// Omni 的多功能工具栏不对外开放挂件接口，所以自己画一条无标题栏的可拖动小窗。
/// 右键称号 →「在悬浮条追踪此成就」设定目标，/L9CHH bar 开关显示。
///
/// 接口（全公开，不写内存）：
///   UIState.Instance()->TitleList.IsTitleUnlocked(ushort)
///   UIState.Instance()->TitleController.SendTitleIdUpdate(ushort)
///   UIState.Instance()->TitleList.RequestTitleList()
/// </summary>
[ModuleApiVersion(1)]
public sealed class LKami9TitleHelper : OmniModuleBase
{
    public override ModuleInfo Info { get; } = new()
    {
        Category = ModuleCategory.Interface,
        Author   = "LKami9",
        Commands =
        [
            // 逐条声明，让设置页按「一行一条命令 + 独立复制按钮」展示。
            // 声明串里带空格本身不会影响分发：RegisterShortCommand 会先 RemoveHandler
            // 再 AddHandler，/L9CHH 的解析权始终在我们自己的 TryHandleCommand 手上。
            new("CmdToggle", ShortCommand),
            new("CmdSearch",  $"{ShortCommand} search <keyword>"),
            new("CmdEquip",   $"{ShortCommand} equip 123"),
            new("CmdRandom",  $"{ShortCommand} random"),
            new("CmdDetect",  $"{ShortCommand} detect"),
            new("CmdBar",     $"{ShortCommand} bar"),
            new("CmdWindow",  $"{ShortCommand} window"),
            new("CmdRefresh", $"{ShortCommand} refresh"),
        ],
    };

    public override ModuleLocalization Localization { get; } = ModuleLocalization.Create(
        new Dictionary<string, string>
        {
            ["Title"]       = "LKami9称号助手",
            ["Description"] = "独立窗口：检索称号、一键佩戴、查看未解锁称号的获取方式，可把某个成就的进度钉在悬浮条上。界面与配色跟随 Omni 本体主题。",

            ["CmdToggle"]  = "打开 / 关闭窗口",
            ["CmdSearch"]  = "按关键词搜索",
            ["CmdEquip"]   = "按 ID 佩戴称号",
            ["CmdRandom"]  = "随机佩戴已解锁称号",
            ["CmdDetect"]  = "立即检测已解锁称号",
            ["CmdBar"]     = "显示 / 隐藏悬浮进度条",
            ["CmdWindow"]  = "打开 / 关闭窗口（等价于不带参数）",
            ["CmdRefresh"] = "重新读取称号数据表",

            ["ShowBar"]    = "显示悬浮进度条",
            ["BarWaiting"] = "进度读取中…",
            ["BarCompleted"] = "已达成",
            ["StatusBarOn"]  = "悬浮进度条已显示",
            ["StatusBarOff"] = "悬浮进度条已隐藏",
            ["StatusTrackNone"]    = "还没有追踪目标：右键称号 → 在悬浮条追踪此成就",
            ["StatusTracking"]     = "已追踪：{0}",
            ["StatusTrackCleared"] = "已取消悬浮条追踪",

            ["WindowTitle"] = "LKami9 称号助手",
            ["ChatPrefix"]  = "[称号助手] {0}",
            ["CommandHelp"] = "LKami9 称号助手：/L9CHH [search 关键词 | equip ID | random | detect | bar | window | refresh]",

            ["SearchHint"]       = "请输入成就/称号名称",
            ["AllCategories"]    = "全部",
            ["SortAchOrder"]     = "成就顺序",
            ["SortTitleOrder"]   = "称号顺序",
            ["SortPoints"]       = "点数",
            ["SortName"]         = "名称",
            ["ResetFilters"]     = "重置",
            ["DetectButton"]     = "检测",
            ["RandomButton"]     = "随机称号",
            ["OnlyUnlocked"]     = "仅已解锁",
            ["OnlyLocked"]       = "仅未解锁",
            ["SortAscending"]    = "正序",
            ["Summary"]          = "共 {0} 个称号 · 已解锁 {1} · 当前 {2} 条",
            ["LastEquippedLine"] = "· 上次佩戴：{0}",

            ["EquipMenu"]      = "佩戴",
            ["WatchRemove"]    = "移出成就监视",
            ["WatchAdd"]       = "加入成就监视",
            ["TrackAdd"]       = "在悬浮条追踪此成就",
            ["TrackRemove"]    = "取消悬浮条追踪",
            ["CopyTitleName"]  = "复制称号名",
            ["Unfavorite"]     = "取消收藏",
            ["Favorite"]       = "收藏",
            ["FavoritePin"]    = "收藏并置顶",
            ["QueryProgress"]  = "查询进度",
            ["Progress"]       = "进度 {0} / {1}",
            ["NoAchievement"]  = "（数据表里没有关联成就，可能是特殊来源）",
            ["Watched"]        = "· 已监视",

            ["TitleLabel"]              = "{0}    · {1}",
            ["AchievementLine"]         = "获取：{0}",
            ["AchievementNamePart"]     = "【{0}】",
            ["AchievementCategoryPart"] = "   {0}",
            ["AchievementPointsPart"]   = "   {0} 点",

            ["OpenWindow"]        = "打开窗口",
            ["CloseWindow"]       = "关闭窗口",
            ["DetectNow"]         = "立即检测",
            ["AutoExpandLocked"]  = "默认展开未解锁称号",
            ["SettingsHint"]      = "主界面在独立窗口中，配色与窗口样式跟随 Omni 本体主题。",

            ["StatusIdle"]                  = "尚未检测。点击「立即检测」读取并保存已解锁称号。",
            ["StatusCommandServiceMissing"] = "/L9CHH 注册失败：找不到命令服务。",
            ["StatusSearchDone"]            = "搜索「{0}」，命中 {1} 条。",
            ["StatusEquipUsage"]            = "用法：/L9CHH equip <称号ID>",
            ["StatusEquipRange"]            = "称号 ID 超出范围（0 - {0}），已忽略。",
            ["StatusDrawFailed"]            = "界面绘制出错：{0}（详情见 /xllog）",
            ["StatusSheetMissing"]          = "取不到称号 / 成就数据表。",
            ["StatusBuildFailed"]           = "载入失败：{0}",
            ["StatusWaitingForPlayer"]      = "等待角色载入后检测称号…",
            ["StatusUiStateUnavailable"]    = "无法读取称号数据：UIState 不可用。",
            ["StatusRequestingData"]        = "正在请求称号数据，收到后会自动完成检测…",
            ["StatusDetectFailed"]          = "检测失败：无法读取称号状态。",
            ["StatusDetectTimeout"]         = "请求称号数据超时，请稍后再试（换个地图或重进游戏通常能好）。",
            ["StatusSnapshotLoadFailed"]    = "读取上次检测数据失败，请重新点击「立即检测」。",
            ["StatusSnapshotSaveFailed"]    = "检测完成，但保存本地数据失败。",
            ["StatusWatchRemoved"]          = "已移出成就监视。",
            ["StatusWatchFull"]             = "成就监视已满（上限 30）。",
            ["StatusWatchAdded"]            = "已加入成就监视。",
            ["StatusNoUnlocked"]            = "没有可用的已解锁称号。",
            ["StatusRandomEquipped"]        = "随机称号：{0}（{1}）",
            ["StatusNotInGame"]             = "还没进入游戏世界。",
            ["StatusTitleLocked"]           = "称号 {0} 未解锁，无法佩戴。",
            ["StatusEquipped"]              = "已佩戴：{0}",
            ["StatusEquipFailed"]           = "佩戴失败：{0}",
            ["StatusLoadedSnapshot"]        = "已载入 {0} 个称号 · 上次检测解锁 {1} 个 · {2}",
            ["StatusLoadedNoSnapshot"]      = "已载入 {0} 个称号 · 尚未检测，请点击「立即检测」。",
        });

    public override bool HasSettings => true;

    private const string WindowId      = "###LKami9TitleMainWindow";
    private const string CollapseId    = "###LKami9TitleCollapse";
    private const string CloseId       = "###LKami9TitleClose";
    private const string ShortCommand  = "/L9CHH";

    /// <summary>解锁检测最多轮询多少次（每次 500ms，约 10 秒）后放弃，避免无限重试。</summary>
    private const int MaxUnlockDetectAttempts = 20;
    private const string UnlockSnapshotFileName = "LKami9TitleHelper.unlocked.json";
    private ICommandManager shortCommandManager;
    private bool shortCommandRegistered;

    // 窗口统一字体：宿主统一字体入口 TreeTools.UI.Fonts（1.2.2 起在线模块不再提供 TreeToolKit 程序集）
    private Dalamud.Interface.ManagedFontAtlas.IFontHandle omniFont;


    private Settings config = new();

    /// <summary>一条成就的奖励信息。用 record struct 而不是长元组，字段多了容易看串。</summary>
    private readonly record struct AchInfo(
        string Name, string Desc, string Cat, string Kind, uint KindId, byte Points, uint AchId);

    private sealed class TitleEntry
    {
        public uint   Id;
        public string Name    = string.Empty;
        public string NameF   = string.Empty;
        public bool   IsPrefix;
        public ushort Order;
        public string AchName = string.Empty;
        public string AchDesc = string.Empty;
        public string AchCat  = string.Empty;
        public string AchKind = string.Empty;   // 大类（AchievementKind）名，如 任务 / 战斗
        public uint   AchKindId;                // 大类行 ID，筛选与排序都用 ID，不用名字
        public byte   AchPoints;
        public uint   AchId;
        public bool   Unlocked;
        public string Label           = string.Empty;
        public string AchievementLine = string.Empty;
        public string SearchKey       = string.Empty;
    }

    private readonly List<TitleEntry> all  = [];
    private readonly List<TitleEntry> view = [];
    private readonly Dictionary<uint, TitleEntry> byId = [];
    private readonly HashSet<uint> favoriteIds = [];
    private bool unlockDetectionPending;
    private DateTime nextUnlockDetectionCheck = DateTime.MinValue;
    private DateTime nextUnlockDetectionRequest = DateTime.MinValue;
    private DateTimeOffset? unlockSnapshotSavedAt;

    private int page = 1;
    private int jumpPage = 1;
    private readonly List<uint> expanded = [];
    private readonly List<(uint Id, string Name)> kinds = [];

    private bool   built;
    private string search  = string.Empty;
    private string lastEquipped = string.Empty;

    private string   statusKey  = "StatusIdle";
    private object[] statusArgs = Array.Empty<object>();
    private bool     statusBad;

    /// <summary>错误态文字颜色。与其它模块（农村人助手等）用同一个红，正常态沿用主题文字色。</summary>
    private static readonly System.Numerics.Vector4 StatusErrorColor = new(0.95f, 0.45f, 0.45f, 1f);

    /// <summary>排序下拉的词条键。索引与 SortMode 取值一一对应。</summary>
    private static readonly string[] SortKeys =
    [
        "SortAchOrder", "SortTitleOrder", "SortPoints", "SortName",
    ];

    private string StatusText => string.Format(OmniLoc.Get(this, this.statusKey), this.statusArgs);

    private void SetStatus(string key, bool bad = false, params object[] args)
    {
        this.statusKey  = key;
        this.statusArgs = args;
        this.statusBad  = bad;
    }

    private bool    unlockedOnly;
    private bool    lockedOnly;
    private int     unlockedCount;

    private bool                 collapsed;
    private bool                 resizePending;
    private System.Numerics.Vector2 expandedSize = new(820f, 560f);

    #region 生命周期

    protected override void OnStart(FeatureLifetime activation)
    {
        var uiBuilder = DalamudServices.PluginInterface.UiBuilder;
        var framework = DalamudServices.Framework;

        activation.OnStopping(() => uiBuilder.Draw -= this.DrawAll);
        uiBuilder.Draw += this.DrawAll;

        activation.OnStopping(() => framework.Update -= this.OnFrameworkUpdate);
        framework.Update += this.OnFrameworkUpdate;

        // 每次启用都拿到新的 FeatureLifetime，本次启用的检测状态必须清零
        this.unlockDetectionPending     = false;
        this.nextUnlockDetectionCheck   = DateTime.MinValue;
        this.nextUnlockDetectionRequest = DateTime.MinValue;

        this.NormalizeConfig();
        this.MigrateConfig();
        this.RefreshFavoriteCache();

        activation.OnStopping(this.UnregisterShortCommand);
        this.RegisterShortCommand();

        DalamudServices.PluginLog.Information(
            $"[LKami9TitleHelper] enabled local-manual: windowOpen={this.config.WindowOpen}, shortCommand={this.shortCommandRegistered}");
        if (this.config.WindowOpen) this.EnsureDataReady();
    }

    protected override void OnStop()
    {
        this.unlockDetectionPending = false;
    }

    private void RegisterShortCommand()
    {
        try
        {
            this.shortCommandManager =
                DalamudServices.PluginInterface.GetService(typeof(ICommandManager)) as ICommandManager;
            if (this.shortCommandManager == null)
            {
                this.SetStatus("StatusCommandServiceMissing", true);
                return;
            }

            // 宿主可能已按 Info.Commands 注册过同名命令。此时直接 AddHandler 会失败，
            // 之后 /L9CHH 落到宿主那个只认精确匹配的处理器上：单独敲有反应，
            // 带 random 这种参数就完全没人处理（表现为「没反应」）。
            // 先移除再注册，确保所有输入都进到我们自己的 TryHandleCommand。
            try { this.shortCommandManager.RemoveHandler(ShortCommand); } catch { }

            this.shortCommandRegistered = this.shortCommandManager.AddHandler(
                ShortCommand,
                new CommandInfo(this.OnShortCommand)
                {
                    HelpMessage = OmniLoc.Get(this, "CommandHelp"),
                });

            if (!this.shortCommandRegistered)
                DalamudServices.PluginLog.Warning(
                    $"[LKami9TitleHelper] {ShortCommand} 注册失败，短命令不可用（多半被别的插件占用）");
        }
        catch (Exception ex)
        {
            this.shortCommandRegistered = false;
            DalamudServices.PluginLog.Warning(ex, "[LKami9TitleHelper] register /L9CHH failed");
        }
    }

    private void UnregisterShortCommand()
    {
        if (!this.shortCommandRegistered) return;
        try { this.shortCommandManager?.RemoveHandler(ShortCommand); }
        catch { }
        this.shortCommandRegistered = false;
        this.shortCommandManager = null;
    }

    private void OnShortCommand(string command, string arguments) =>
        this.TryHandleCommand(arguments);

    public override bool ResetSettings()
    {
        var changed = false;

        if (this.config.WindowOpen)       { this.config.WindowOpen       = false; changed = true; }
        if (!this.config.Ascending)       { this.config.Ascending        = true;  changed = true; }
        if (this.config.ScanOnOpen)       { this.config.ScanOnOpen       = false; changed = true; }
        if (!this.config.DockToOmni)      { this.config.DockToOmni       = true;  changed = true; }
        if (this.config.AutoExpandLocked) { this.config.AutoExpandLocked = false; changed = true; }
        if (this.config.PageSize != 100)  { this.config.PageSize         = 100;   changed = true; }
        // 筛选条件一并归零（名称 / 大类 / 排序）
        if (this.config.KindFilter != 0 || this.config.SortMode != 0 ||
            !string.IsNullOrEmpty(this.config.CategoryFilter) || this.search.Length > 0)
        {
            this.config.KindFilter     = 0;
            this.config.SortMode       = 0;
            this.config.CategoryFilter = string.Empty;
            this.search                = string.Empty;
            changed = true;
        }
        // Favorites 是用户数据，重置设置时保留

        this.collapsed     = false;
        this.resizePending = true;
        if (changed) this.Rebuild();

        // 按官方规范：没有实际变更时必须返回 false，否则宿主会白白写一次盘
        return changed;
    }

    public override bool TryHandleCommand(string arguments)
    {
        var text = (arguments ?? string.Empty).Trim();

        // 宿主到底传了什么参数，日志里留一条，命令行为不对时先看这里
        DalamudServices.PluginLog.Debug($"[LKami9TitleHelper] command arg=\"{text}\"");

        if (text.Length == 0) { this.ToggleWindow(!this.config.WindowOpen); return true; }

        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var cmd   = parts[0].ToLowerInvariant();
        var arg   = parts.Length > 1 ? parts[1] : string.Empty;

        switch (cmd)
        {
            case "window":
                this.ToggleWindow(!this.config.WindowOpen);
                return true;

            case "refresh":
                this.EnsureDataReady(force: true);
                this.PrintStatusToChat();
                return true;

            case "search":
                // 搜索本身就是要看结果，这里保留开窗
                this.EnsureDataReady();
                this.search = arg;
                this.Rebuild();
                this.SetStatus("StatusSearchDone", false, arg, this.view.Count);
                this.ToggleWindow(true);
                return true;

            case "random":
                // 不强制开窗：命令应该能后台执行，结果写聊天栏。
                // 但数据得先就绪，否则 all 为空会误报「没有可用的已解锁称号」。
                this.EnsureDataReady();
                this.EquipRandom();
                this.PrintStatusToChat();
                return true;

            case "detect":
                this.EnsureDataReady();
                this.RequestUnlockDetection();
                this.PrintStatusToChat();
                return true;

            case "equip":
                if (!uint.TryParse(arg, out var id))
                {
                    this.SetStatus("StatusEquipUsage", true);
                    this.PrintStatusToChat();
                    return true;
                }

                this.EnsureDataReady();
                this.Equip(id);
                this.PrintStatusToChat();
                return true;

            case "bar":
                this.config.ShowBar = !this.config.ShowBar;
                if (this.config.ShowBar && this.config.TrackAchId == 0)
                    this.SetStatus("StatusTrackNone", true);
                else
                    this.SetStatus(this.config.ShowBar ? "StatusBarOn" : "StatusBarOff");
                this.PrintStatusToChat();
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// 成就分类下拉。按 AchievementKind（大类）的 RowId 筛——细分类在不同大类下会重名
    /// （General / Dungeons / Currency / Seasonal Events 都是），按名字筛会串类。
    /// </summary>
    private void DrawKindCombo(float width)
    {
        var preview = this.config.KindFilter == 0
            ? OmniLoc.Get(this, "AllCategories")
            : this.KindName(this.config.KindFilter);

        if (!OmniControls.BeginCombo("##titlekind", preview, width)) return;

        if (ImGui.Selectable(OmniLoc.Get(this, "AllCategories"), this.config.KindFilter == 0))
        {
            this.config.KindFilter = 0;
            this.page = 1;
            this.Rebuild();
            ImGui.CloseCurrentPopup();   // Selectable 不会自动收下拉，MenuItem 才会
        }

        for (var index = 0; index < this.kinds.Count; index++)
        {
            var (id, name) = this.kinds[index];
            // 带 index 后缀，避免同名项 ID 撞车
            if (!ImGui.Selectable($"{name}##titlekind{index}", this.config.KindFilter == id)) continue;
            this.config.KindFilter = id;
            this.page = 1;
            this.Rebuild();
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndCombo();
    }

    /// <summary>排序下拉：成就顺序 / 称号顺序 / 点数 / 名称。</summary>
    private void DrawSortCombo(float width)
    {
        var current = Math.Clamp(this.config.SortMode, 0, SortKeys.Length - 1);
        if (!OmniControls.BeginCombo("##titlesort", OmniLoc.Get(this, SortKeys[current]), width)) return;

        for (var index = 0; index < SortKeys.Length; index++)
        {
            var text = $"{OmniLoc.Get(this, SortKeys[index])}##titlesort{index}";
            if (!ImGui.Selectable(text, this.config.SortMode == index)) continue;
            this.config.SortMode = index;
            this.page = 1;
            this.Rebuild();
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndCombo();
    }

    /// <summary>按大类 RowId 取显示名；取不到就退回「全部」，避免下拉显示空白。</summary>
    private string KindName(uint id)
    {
        foreach (var (kindId, name) in this.kinds)
        {
            if (kindId == id) return name;
        }

        return OmniLoc.Get(this, "AllCategories");
    }

    /// <summary>重置筛选条件（名称 / 分类 / 排序 / 两个开关），不动收藏和窗口状态。</summary>
    private void ResetFilters()
    {
        this.search                = string.Empty;
        this.config.KindFilter     = 0;
        this.config.SortMode       = 0;
        this.config.CategoryFilter = string.Empty;   // 遗留键，一并清掉
        this.unlockedOnly          = false;
        this.lockedOnly            = false;
        this.page                  = 1;
        this.Rebuild();
    }

    /// <summary>
    /// 配置里的引用类型可能是显式 null（用户手改过配置文件，或旧版写过 null），
    /// 用之前统一兜底，否则一进 OnStart 就 NRE，整个模块启用失败。
    /// </summary>
    private void NormalizeConfig()
    {
        this.config.Favorites      ??= [];
        this.config.CategoryFilter ??= string.Empty;

        if (this.config.SortMode is < 0 or > 3) this.config.SortMode = 0;
    }

    /// <summary>旧配置迁移：按 ConfigVersion 逐级递进，每一级只处理自己那一档。</summary>
    private void MigrateConfig()
    {
        if (this.config.ConfigVersion >= 6) return;

        var from = this.config.ConfigVersion;

        if (from < 2)
        {
            this.config.DockToOmni  = false;
            if (this.config.PageSize > 60) this.config.PageSize = 40;
        }

        if (from < 5)
        {
            this.config.ScanOnOpen       = false;
            this.config.AutoExpandLocked = false;
            this.config.PageSize         = 100;
        }

        if (from < 6)
        {
            // v6：分类筛选由「细分类名」改为「大分类 RowId」。旧值是名字，和 Kind 体系对不上，
            // 而且同名细分类本来就会串类，与其猜一个不如归零让用户重选。
            this.config.KindFilter     = 0;
            this.config.SortMode       = 0;
            this.config.CategoryFilter = string.Empty;
        }

        this.config.ConfigVersion = 6;
    }

    /// <summary>命令路径的反馈：只写聊天栏，不强制开窗。窗口开着时状态行照旧更新。</summary>
    private void PrintStatusToChat()
    {
        try
        {
            DalamudServices.ChatGUI.Print(string.Format(OmniLoc.Get(this, "ChatPrefix"), this.StatusText));
        }
        catch (Exception exception)
        {
            DalamudServices.PluginLog.Debug(exception, "[LKami9TitleHelper] 命令反馈打印失败");
        }
    }

    private void ToggleWindow(bool open)
    {
        if (open) this.EnsureDataReady();
        this.config.WindowOpen = open;
        if (open && this.collapsed) { this.collapsed = false; this.resizePending = true; }
    }

    private void EnsureDataReady(bool force = false)
    {
        if (force || !this.built) this.Build();
    }

    #endregion

    #region 数据

    private void Build()
    {
        this.all.Clear();
        this.byId.Clear();

        try
        {
            var achievements = DalamudServices.DataManager.GetExcelSheet<AchRow>();
            var titles       = DalamudServices.DataManager.GetExcelSheet<Title>();
            if (achievements == null || titles == null) { this.SetStatus("StatusSheetMissing", true); return; }

            var byTitle = new Dictionary<uint, AchInfo>(achievements.Count);
            foreach (var ach in achievements)
            {
                try
                {
                    var tid = ach.Title.RowId;
                    if (tid == 0 || byTitle.ContainsKey(tid)) continue;

                    // 分类有两级：AchievementCategory（细）与 AchievementKind（大）。
                    // 细分类名在不同大类下会重名（General / Dungeons / Currency…），
                    // 所以筛选一律用 Kind 的 RowId，名字只用来显示。
                    var cat    = string.Empty;
                    var kind   = string.Empty;
                    var kindId = 0u;
                    try
                    {
                        var catRow = ach.AchievementCategory.ValueNullable;
                        if (catRow.HasValue)
                        {
                            cat = catRow.Value.Name.ToString();
                            var kindRef = catRow.Value.AchievementKind;
                            kindId = kindRef.RowId;
                            kind   = kindRef.ValueNullable?.Name.ToString() ?? string.Empty;
                        }
                    }
                    catch { }

                    // 奖励：成就的 Title 与 Item 基本互斥（给称号的通常不给道具），
                    // 而本模块只收有称号的成就，所以这里不读 Item。

                    byTitle[tid] = new AchInfo(
                        ach.Name.ToString(), Condense(ach.Description.ToString()),
                        cat, kind, kindId, ach.Points, ach.RowId);
                }
                catch { }
            }

            this.all.Capacity = Math.Max(this.all.Capacity, titles.Count);
            foreach (var t in titles)
            {
                try
                {
                    var name = t.Masculine.ToString();
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    var e = new TitleEntry
                    {
                        Id       = t.RowId,
                        Name     = name,
                        NameF    = t.Feminine.ToString(),
                        IsPrefix = t.IsPrefix,
                        Order    = t.Order,
                    };

                    if (byTitle.TryGetValue(t.RowId, out var a))
                    {
                        e.AchName       = a.Name;
                        e.AchDesc       = a.Desc;
                        e.AchCat        = a.Cat;
                        e.AchKind       = a.Kind;
                        e.AchKindId     = a.KindId;
                        e.AchPoints     = a.Points;
                        e.AchId         = a.AchId;
                    }

                    PrepareEntry(e);
                    this.all.Add(e);
                    this.byId[e.Id] = e;
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            this.SetStatus("StatusBuildFailed", true, ex.Message);
            DalamudServices.PluginLog.Warning(ex, "[LKami9TitleHelper] build failed");
            return;
        }

        this.kinds.Clear();
        this.kinds.AddRange(this.all
            .Where(x => x.AchKindId != 0 && !string.IsNullOrWhiteSpace(x.AchKind))
            .Select(x => (x.AchKindId, x.AchKind))
            .Distinct()
            .OrderBy(x => x.Item1));

        // 大类筛选里存着的 ID 可能来自旧数据版本，找不到就归零，否则列表会莫名全空
        if (this.config.KindFilter != 0 && !this.kinds.Exists(x => x.Id == this.config.KindFilter))
            this.config.KindFilter = 0;

        this.built = true;
        this.LoadUnlockSnapshot();
        this.Rebuild();
        this.UpdateLoadedStatus();
        DalamudServices.PluginLog.Information(
            $"[LKami9TitleHelper] build complete: titles={this.all.Count}, savedUnlocked={this.unlockedCount}");
    }

    private void PrepareEntry(TitleEntry e)
    {
        // 不再显示前后缀：国服客户端上 Title.IsPrefix 恒为 true，显示出来是错的。
        // 字段仍保留在 TitleEntry 里，等能正确读取时再接回来。
        var id = e.Id.ToString();

        e.Label     = string.Format(OmniLoc.Get(this, "TitleLabel"), e.Name, id);
        e.SearchKey = string.Concat(e.Name, "\n", e.NameF, "\n", e.AchName, "\n",
            e.AchDesc, "\n", e.AchKind, "\n", e.AchCat, "\n", id);

        if (e.AchName.Length > 0 || e.AchDesc.Length > 0)
        {
            var namePart = e.AchName.Length > 0
                ? string.Format(OmniLoc.Get(this, "AchievementNamePart"), e.AchName)
                : string.Empty;
            var line = string.Format(OmniLoc.Get(this, "AchievementLine"), namePart);
            // 大类 / 细分类一起显示：细分类在不同大类下会重名，单看细分类无法区分
            var catText = e.AchKind.Length > 0 && e.AchCat.Length > 0
                ? $"{e.AchKind} / {e.AchCat}"
                : (e.AchKind.Length > 0 ? e.AchKind : e.AchCat);
            if (catText.Length > 0) line += string.Format(OmniLoc.Get(this, "AchievementCategoryPart"), catText);
            if (e.AchPoints > 0) line += string.Format(OmniLoc.Get(this, "AchievementPointsPart"), e.AchPoints);
            e.AchievementLine = line;
        }
    }

    private unsafe bool ScanUnlockedNow()
    {
        var ui = UIState.Instance();
        if (ui == null) return false;

        this.unlockedCount = 0;
        foreach (var e in this.all)
        {
            bool ok;
            try { ok = ui->TitleList.IsTitleUnlocked((ushort)e.Id); }
            catch { ok = false; }

            e.Unlocked = ok;
            if (ok) this.unlockedCount++;
        }

        DalamudServices.PluginLog.Information(
            $"[LKami9TitleHelper] manual detect complete: unlocked={this.unlockedCount}");

        return true;
    }

    private unsafe void RequestUnlockDetection()
    {
        this.EnsureDataReady();
        this.unlockDetectAttempts = 0;   // 每次手动触发都重新计数

        if (!DalamudServices.PlayerState.IsLoaded)
        {
            this.unlockDetectionPending = true;
            this.SetStatus("StatusWaitingForPlayer");
            return;
        }

        var ui = UIState.Instance();
        if (ui == null)
        {
            this.SetStatus("StatusUiStateUnavailable", true);
            return;
        }

        if (!ui->TitleList.DataReceived)
        {
            this.unlockDetectionPending = true;
            this.nextUnlockDetectionRequest = DateTime.UtcNow.AddSeconds(2);
            try { ui->TitleList.RequestTitleList(); } catch { }
            this.SetStatus("StatusRequestingData");
            return;
        }

        this.CompleteUnlockDetection();
    }

    private void CompleteUnlockDetection()
    {
        this.unlockDetectionPending = false;
        if (!this.ScanUnlockedNow())
        {
            this.SetStatus("StatusDetectFailed", true);
            return;
        }

        this.SaveUnlockSnapshot();
        this.Rebuild();
        this.UpdateLoadedStatus();
    }

    private string UnlockSnapshotPath()
    {
        var directory = DalamudServices.PluginInterface.ConfigDirectory;
        Directory.CreateDirectory(directory.FullName);
        return Path.Combine(directory.FullName, UnlockSnapshotFileName);
    }

    private void LoadUnlockSnapshot()
    {
        this.unlockSnapshotSavedAt = null;
        this.unlockedCount = 0;
        foreach (var entry in this.all) entry.Unlocked = false;

        try
        {
            var path = this.UnlockSnapshotPath();
            if (!File.Exists(path)) return;

            var snapshot = JsonSerializer.Deserialize<LKami9TitleUnlockSnapshot>(File.ReadAllText(path));
            if (snapshot?.UnlockedTitleIds == null) return;

            if (snapshot.Version != LKami9TitleUnlockSnapshot.CurrentVersion)
            {
                DalamudServices.PluginLog.Warning(
                    $"[LKami9TitleHelper] snapshot version {snapshot.Version} != {LKami9TitleUnlockSnapshot.CurrentVersion}, ignored");
                return;
            }

            var ids = snapshot.UnlockedTitleIds.ToHashSet();
            foreach (var entry in this.all)
            {
                entry.Unlocked = ids.Contains(entry.Id);
                if (entry.Unlocked) this.unlockedCount++;
            }

            this.unlockSnapshotSavedAt = snapshot.SavedAt;
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9TitleHelper] load unlock snapshot failed");
            this.SetStatus("StatusSnapshotLoadFailed", true);
        }
    }

    private void SaveUnlockSnapshot()
    {
        try
        {
            var snapshot = new LKami9TitleUnlockSnapshot
            {
                SavedAt = DateTimeOffset.Now,
                UnlockedTitleIds = this.all
                    .Where(x => x.Unlocked)
                    .Select(x => x.Id)
                    .OrderBy(x => x)
                    .ToList(),
            };

            var path = this.UnlockSnapshotPath();
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions
            {
                WriteIndented = true,
            }));
            File.Move(temp, path, true);
            this.unlockSnapshotSavedAt = snapshot.SavedAt;
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9TitleHelper] save unlock snapshot failed");
            this.SetStatus("StatusSnapshotSaveFailed", true);
        }
    }

    private static string Condense(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        s = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return s.Length > 200 ? s[..200] + "…" : s;
    }

    private readonly Dictionary<uint, (uint Cur, uint Max)> progress = [];
    private double nextProgressRequest;
    private double nextTrackRequest;
    private double nextDrawErrorLog;
    private int    unlockDetectAttempts;
    /// <summary>Begin 已调用、End 还没调用。异常路径靠它补收尾，避免 ImGui 窗口栈失衡。</summary>
    private bool pendingWindowEnd;
    private readonly Dictionary<ushort, bool> watchedCache = [];
    private double nextWatchedRefresh;

    private unsafe bool TryGetProgress(uint achId, out uint cur, out uint max)
    {
        cur = 0;
        max = 0;

        if (this.progress.TryGetValue(achId, out var cached) && cached.Max > 0)
        {
            cur = cached.Cur;
            max = cached.Max;
            return true;
        }

        var ach = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement.Instance();
        if (ach != null && ach->ProgressAchievementId == achId && ach->ProgressMax > 0)
        {
            this.progress[achId] = (ach->ProgressCurrent, ach->ProgressMax);
            cur = ach->ProgressCurrent;
            max = ach->ProgressMax;
            return true;
        }

        return false;
    }

    private unsafe void RequestProgress(uint achId)
    {
        var now = ImGui.GetTime();
        if (now < this.nextProgressRequest) return;
        this.nextProgressRequest = now + 0.25;

        var ach = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement.Instance();
        if (ach == null) return;

        ach->RequestAchievementProgress(achId);
    }

    private unsafe bool IsWatched(uint achId)
    {
        if (achId == 0 || achId > ushort.MaxValue) return false;

        var id  = (ushort)achId;
        var now = ImGui.GetTime();
        if (now >= this.nextWatchedRefresh)
        {
            this.watchedCache.Clear();
            this.nextWatchedRefresh = now + 5.0;
        }

        if (this.watchedCache.TryGetValue(id, out var cached)) return cached;

        var module = AchievementListModule.Instance();
        var watched = module != null && module->IsOnWatchlist(id);
        this.watchedCache[id] = watched;
        return watched;
    }

    private unsafe bool ToggleWatch(uint achId)
    {
        if (achId == 0 || achId > ushort.MaxValue) return false;

        var module = AchievementListModule.Instance();
        if (module == null) return false;

        var id = (ushort)achId;
        if (module->IsOnWatchlist(id))
        {
            module->RemoveFromWatchlist(id);
            this.watchedCache[id] = false;
            this.SetStatus("StatusWatchRemoved");
            return false;
        }

        if (module->IsWatchlistFull())
        {
            this.SetStatus("StatusWatchFull", true);
            return false;
        }

        module->AddToWatchlist(id);
        this.watchedCache[id] = true;
        this.SetStatus("StatusWatchAdded");
        return true;
    }

    private uint lastRandomId;

    private void EquipRandom()
    {
        var unlocked = new List<TitleEntry>(this.all.Count);
        foreach (var e in this.all)
        {
            if (e.Unlocked) unlocked.Add(e);
        }

        if (unlocked.Count == 0)
        {
            this.SetStatus("StatusNoUnlocked", true);
            return;
        }

        TitleEntry pick;
        if (unlocked.Count == 1)
        {
            // 只有一个已解锁称号时必须直接用它。老逻辑无差别排除 lastRandomId，
            // 这种账号点「随机称号」会误报「没有可用的已解锁称号」。
            pick = unlocked[0];
        }
        else
        {
            // 蓄水池抽样，尽量避开上一次随机到的那一个
            var candidates = 0;
            pick = unlocked[0];
            foreach (var e in unlocked)
            {
                if (e.Id == this.lastRandomId) continue;
                candidates++;
                if (Random.Shared.Next(candidates) == 0) pick = e;
            }
        }

        this.lastRandomId = pick.Id;
        this.Equip(pick.Id);
        this.SetStatus("StatusRandomEquipped", false, pick.Name, pick.Id);
    }

    private unsafe void Equip(uint id)
    {
        try
        {
            // 称号 ID 是 ushort 范围。不校验会让下面的 (ushort) 强转静默截断：
            // /L9CHH equip 65537 会变成"检查并佩戴称号 1"，用户完全看不出戴错了。
            if (id == 0 || id > ushort.MaxValue)
            {
                this.SetStatus("StatusEquipRange", true, ushort.MaxValue);
                return;
            }

            var ui = UIState.Instance();
            if (ui == null) { this.SetStatus("StatusNotInGame", true); return; }

            if (!ui->TitleList.IsTitleUnlocked((ushort)id))
            {
                this.SetStatus("StatusTitleLocked", true, id);
                return;
            }

            ui->TitleController.SendTitleIdUpdate((ushort)id);
            this.byId.TryGetValue(id, out var e);
            this.lastEquipped = e != null ? $"{e.Name}（{id}）" : id.ToString();
            this.SetStatus("StatusEquipped", false, this.lastEquipped);
        }
        catch (Exception ex)
        {
            this.SetStatus("StatusEquipFailed", true, ex.Message);
        }
    }

    private void Rebuild()
    {
        this.view.Clear();

        var kw = this.search.Trim();
        foreach (var e in this.all)
        {
            var ok = e.Unlocked;

            if (this.unlockedOnly && !ok) continue;
            if (this.lockedOnly && ok) continue;
            if (kw.Length > 0 && !e.SearchKey.Contains(kw, StringComparison.OrdinalIgnoreCase)) continue;

            // 分类按 Kind（大类）的 RowId 筛；按名字筛会把不同大类下的同名细分类串在一起
            if (this.config.KindFilter != 0 && e.AchKindId != this.config.KindFilter) continue;

            this.view.Add(e);
        }

        // 收藏优先，其余按 SortMode（成就顺序 / 称号顺序 / 点数 / 名称）
        this.view.Sort((a, b) =>
        {
            var fa = this.favoriteIds.Contains(a.Id);
            var fb = this.favoriteIds.Contains(b.Id);
            if (fa != fb) return fa ? -1 : 1;

            var cmp = this.config.SortMode switch
            {
                1 => a.Order.CompareTo(b.Order),                                        // 称号顺序
                2 => a.AchPoints.CompareTo(b.AchPoints),                                // 成就点数
                3 => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase), // 称号名称
                _ => a.AchId.CompareTo(b.AchId),                                        // 成就顺序（数据表顺序）
            };

            if (cmp == 0) cmp = a.Id.CompareTo(b.Id);   // 同值时固定按称号 ID，避免顺序抖动

            return this.config.Ascending ? cmp : -cmp;
        });
    }

    private void RefreshFavoriteCache()
    {
        this.favoriteIds.Clear();
        foreach (var id in this.config.Favorites) this.favoriteIds.Add(id);
    }

    private void ToggleFavorite(uint id, bool starred)
    {
        if (starred)
        {
            this.favoriteIds.Remove(id);
            this.config.Favorites.RemoveAll(x => x == id);
        }
        else if (this.favoriteIds.Add(id))
        {
            this.config.Favorites.Add(id);
        }

        this.Rebuild();
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        if (!this.unlockDetectionPending) return;
        if (!this.built) return;
        if (DateTime.UtcNow < this.nextUnlockDetectionCheck) return;
        this.nextUnlockDetectionCheck = DateTime.UtcNow.AddMilliseconds(500);

        if (!DalamudServices.PlayerState.IsLoaded)
        {
            this.SetStatus("StatusWaitingForPlayer");
            return;
        }

        unsafe
        {
            var ui = UIState.Instance();
            if (ui == null)
            {
                this.unlockDetectionPending = false;
                this.SetStatus("StatusDetectFailed", true);
                return;
            }

            if (!ui->TitleList.DataReceived)
            {
                // 必须有上限：客户端在部分状态下不会回称号数据，无限重试会永久轮询 + 刷日志
                if (++this.unlockDetectAttempts > MaxUnlockDetectAttempts)
                {
                    this.unlockDetectionPending = false;
                    this.SetStatus("StatusDetectTimeout", true);
                    return;
                }

                if (DateTime.UtcNow >= this.nextUnlockDetectionRequest)
                {
                    try { ui->TitleList.RequestTitleList(); } catch { }
                    this.nextUnlockDetectionRequest = DateTime.UtcNow.AddSeconds(2);

                    // 只在开头和每 5 次记一条，别让一次失败把日志刷满
                    if (this.unlockDetectAttempts == 1 || this.unlockDetectAttempts % 5 == 0)
                        DalamudServices.PluginLog.Information(
                            $"[LKami9TitleHelper] detect waiting #{this.unlockDetectAttempts}: " +
                            $"received=false, requested={ui->TitleList.DataRequested}, pending={ui->TitleList.DataPending}");
                }
                return;
            }
        }

        this.CompleteUnlockDetection();
    }

    private void UpdateLoadedStatus()
    {
        if (this.unlockSnapshotSavedAt is { } savedAt)
            this.SetStatus("StatusLoadedSnapshot", false,
                this.all.Count, this.unlockedCount, savedAt.ToString("MM-dd HH:mm:ss"));
        else
            this.SetStatus("StatusLoadedNoSnapshot", false, this.all.Count);
    }

    #endregion

    #region 窗口

    /// <summary>扫当前 ImGui 上下文，取名字含 Omni、本帧活跃、面积最大的根窗口。</summary>
    private static unsafe ImGuiWindowPtr FindOmniMainWindow()
    {
        var ctx = ImGui.GetCurrentContext();
        if (ctx.Handle == null) return ImGuiWindowPtr.Null;

        var list  = ctx.Handle->Windows;
        var frame = ctx.Handle->FrameCount;
        var best  = ImGuiWindowPtr.Null;

        for (var i = 0; i < list.Size; i++)
        {
            var w = list[i];
            if (w.IsNull) continue;
            if (w.Handle->Hidden != 0 || w.Handle->IsFallbackWindow != 0) continue;
            if (w.Handle->ParentWindow != null) continue;
            if (w.Handle->LastFrameActive != frame) continue;

            var name = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)w.Handle->Name) ?? string.Empty;
            if (!name.Contains("Omni", StringComparison.OrdinalIgnoreCase)) continue;

            if (best.IsNull ||
                w.Handle->Size.X * w.Handle->Size.Y > best.Handle->Size.X * best.Handle->Size.Y)
                best = w;
        }

        return best;
    }

    private unsafe System.Numerics.Vector2 ComputeDockedPosition(
        ImGuiWindowPtr omni, System.Numerics.Vector2 mySize)
    {
        var vp       = ImGui.GetMainViewport();
        var gap      = OmniTheme.Scale(12f);
        var fallback = OmniTheme.ClampWindowPosition(
            vp.WorkPos + vp.WorkSize - mySize - new System.Numerics.Vector2(gap, gap), mySize);

        if (omni.IsNull) return fallback;

        var oPos = omni.Handle->Pos;
        var oSz  = omni.Handle->Size;
        var candidates = new[]
        {
            new System.Numerics.Vector2(oPos.X + oSz.X + gap, oPos.Y),
            new System.Numerics.Vector2(oPos.X - mySize.X - gap, oPos.Y),
            new System.Numerics.Vector2(oPos.X, oPos.Y + oSz.Y + gap),
        };

        foreach (var cand in candidates)
        {
            var clamped = OmniTheme.ClampWindowPosition(cand, mySize);
            if (MathF.Abs(clamped.X - cand.X) < 1f &&
                MathF.Abs(clamped.Y - cand.Y) < 1f &&
                !Overlaps(clamped, mySize, oPos, oSz))
                return clamped;
        }

        return fallback;
    }

    private static bool Overlaps(
        System.Numerics.Vector2 aPos, System.Numerics.Vector2 aSize,
        System.Numerics.Vector2 bPos, System.Numerics.Vector2 bSize) =>
        aPos.X < bPos.X + bSize.X && aPos.X + aSize.X > bPos.X &&
        aPos.Y < bPos.Y + bSize.Y && aPos.Y + aSize.Y > bPos.Y;

    private static void DrawThemedRule(System.Numerics.Vector4 color)
    {
        var pos   = ImGui.GetCursorScreenPos();
        var width = MathF.Max(1f, ImGui.GetContentRegionAvail().X);
        var y     = pos.Y + OmniTheme.Scale(1f);
        ImGui.GetWindowDrawList().AddLine(pos with { Y = y }, new System.Numerics.Vector2(pos.X + width, y),
            ImGui.GetColorU32(color));
        ImGui.Dummy(new System.Numerics.Vector2(0f, OmniTheme.ContentGap()));
    }

    private static void WrappedTextColored(System.Numerics.Vector4 color, string text)
    {
        ImGui.PushTextWrapPos();
        ImGui.TextColored(color, text);
        ImGui.PopTextWrapPos();
    }

    private static void FillCurrentWindow(System.Numerics.Vector4 color, float radius)
    {
        var pos  = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        ImGui.GetWindowDrawList().AddRectFilled(pos, pos + size,
            ImGui.GetColorU32(Opaque(color)), radius);
    }

    /// <summary>每帧绘制入口：主窗口 + 悬浮进度条。两边各兜一层，一边挂掉不影响另一边。</summary>
    private void DrawAll()
    {
        try
        {
            this.DrawWindow();
        }
        catch (Exception exception)
        {
            // 如果异常发生在 Begin 之后，End 就被跳过了，窗口栈失衡会让之后每一帧
            // 布局都错位（内容下移、控件被切）。这里补上收尾，让故障只影响当前帧。
            if (this.pendingWindowEnd)
            {
                this.pendingWindowEnd = false;
                try { ImGui.End(); } catch { /* 已经关了就算了 */ }
            }

            this.LogDrawFailure(exception, "DrawWindow");
        }

        try
        {
            this.DrawBar();
        }
        catch (Exception exception)
        {
            this.LogDrawFailure(exception, "DrawBar");
        }
    }

    /// <summary>
    /// 绘制期异常统一记录。每帧都可能重复抛，所以按 5 秒节流，
    /// 否则一次布局故障就会把日志刷满。
    /// </summary>
    private void LogDrawFailure(Exception exception, string stage)
    {
        try
        {
            var now = ImGui.GetTime();
            if (now < this.nextDrawErrorLog) return;
            this.nextDrawErrorLog = now + 5.0;
            DalamudServices.PluginLog.Error(exception, $"[LKami9TitleHelper] {stage} failed");
        }
        catch
        {
            // 记日志本身失败就算了，不要在绘制路径里再抛一次
        }
    }

    /// <summary>
    /// 悬浮进度条：追踪**单个**成就的进度（例如「金曦S级精英杀手3 3/1000」）。
    /// Omni 的多功能工具栏没有对外开放的挂件接口，所以自己画一条无标题栏、可拖动的小窗。
    ///
    /// 进度的读法见 TryGetProgress：游戏一次只保留一个成就的进度槽（ProgressAchievementId），
    /// 所以必须隔几秒主动 RequestProgress 一次，否则数字一直停在第一次读到的值。
    /// </summary>
    private void DrawBar()
    {
        if (!this.config.ShowBar || this.config.TrackAchId == 0) return;

        this.EnsureDataReady();

        var entry = this.FindByAchId(this.config.TrackAchId);
        if (entry == null) return;

        var tokens = OmniTheme.Tokens;
        var barW   = OmniTheme.Scale(190f);
        var barH   = OmniTheme.Scale(7f);

        // 每 5 秒重新拉一次：先丢掉旧缓存，再请求，等游戏回填 ProgressCurrent。
        // 已解锁的成就没必要再拉进度。
        var now = ImGui.GetTime();
        if (!entry.Unlocked && now >= this.nextTrackRequest)
        {
            this.nextTrackRequest = now + 5.0;
            this.progress.Remove(this.config.TrackAchId);
            this.RequestProgress(this.config.TrackAchId);
        }

        uint cur = 0;
        uint max = 0;
        var hasProgress = !entry.Unlocked && this.TryGetProgress(this.config.TrackAchId, out cur, out max);
        var ratio       = entry.Unlocked
            ? 1f
            : hasProgress && max > 0 ? Math.Clamp(cur / (float)max, 0f, 1f) : 0f;

        // 首次显示时放左上角，之后位置由配置记着
        if (!this.config.BarPosSet)
        {
            var viewport = ImGui.GetMainViewport();
            this.config.BarX = viewport.WorkPos.X + OmniTheme.Scale(48f);
            this.config.BarY = viewport.WorkPos.Y + OmniTheme.Scale(48f);
            this.config.BarPosSet = true;
        }

        var barPos = new System.Numerics.Vector2(this.config.BarX, this.config.BarY);

        const ImGuiWindowFlags flags =
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar |
            ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoDocking |
            ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoNav |
            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoBringToFrontOnFocus;

        ImGui.SetNextWindowPos(barPos, ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.88f);

        using var style = new OmniStyleScope();
        PushOmniStyle(style);

        // 主窗口的 WindowPadding 是 0（内容自己撑边），悬浮条需要留白，这里覆盖回来。
        // 注意要在 PushOmniStyle 之后压，后压的生效；End 之后先弹这一个。
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,
            new System.Numerics.Vector2(OmniTheme.Scale(10f), OmniTheme.Scale(7f)));

        var open = true;
        if (ImGui.Begin("###LKami9TitleBar", ref open, flags))
        {
            // 无标题栏的窗口 ImGui 不会自己拖，这里手动累计鼠标位移
            if (ImGui.IsWindowHovered() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            {
                barPos += ImGui.GetIO().MouseDelta;
                this.config.BarX = barPos.X;
                this.config.BarY = barPos.Y;
            }

            ImGui.TextColored(Opaque(tokens.Text), entry.Name);

            if (entry.Unlocked)
                ImGui.TextDisabled(OmniLoc.Get(this, "BarCompleted"));
            else if (hasProgress && max > 0)
                ImGui.TextColored(Opaque(tokens.Text) with { W = tokens.Text.W * 0.75f },
                    string.Format(OmniLoc.Get(this, "Progress"), cur, max));
            else
                ImGui.TextDisabled(OmniLoc.Get(this, "BarWaiting"));

            ImGui.Dummy(new System.Numerics.Vector2(0f, OmniTheme.Scale(2f)));

            var p     = ImGui.GetCursorScreenPos();
            var draw  = ImGui.GetWindowDrawList();
            var round = barH * 0.5f;

            // 底槽用文字色压到低透明度：ThemeTokens.Border 在深色主题下和背景几乎同色，看不见
            var track = tokens.Text with { W = tokens.Text.W * 0.22f };

            draw.AddRectFilled(p, p + new System.Numerics.Vector2(barW, barH),
                ImGui.GetColorU32(track), round);

            if (ratio > 0f)
            {
                draw.AddRectFilled(p, p + new System.Numerics.Vector2(barW * ratio, barH),
                    ImGui.GetColorU32(Opaque(tokens.Accent)), round);
            }

            ImGui.Dummy(new System.Numerics.Vector2(barW, barH));
        }

        ImGui.End();
        ImGui.PopStyleVar();
    }

    /// <summary>按成就 ID 找对应的称号条目；找不到返回 null（数据表换了版本也会走到这里）。</summary>
    private TitleEntry? FindByAchId(uint achId)
    {
        foreach (var e in this.all)
        {
            if (e.AchId == achId) return e;
        }

        return null;
    }

    /// <summary>把某个成就钉到悬浮条上；对同一项再点一次就取消。</summary>
    private void ToggleTrack(uint achId, string achName)
    {
        if (this.config.TrackAchId == achId)
        {
            this.config.TrackAchId = 0;
            this.SetStatus("StatusTrackCleared");
            return;
        }

        this.config.TrackAchId = achId;
        this.config.ShowBar    = true;
        this.progress.Remove(achId);
        this.RequestProgress(achId);
        this.SetStatus("StatusTracking", false, achName);
    }

    private unsafe void DrawWindow()
    {
        if (!this.config.WindowOpen) return;

        var viewport = ImGui.GetMainViewport();
        var open     = this.config.WindowOpen;

        // 折叠 ↔ 展开的过渡里 expandedSize 有可能被记成折叠时的小尺寸，之后展开就是个
        // 又窄又矮的畸形窗口。低于主窗口最小值一律重置回默认尺寸。
        var mainMin = OmniTheme.MainWindowMinSize();
        if (this.expandedSize.X < mainMin.X || this.expandedSize.Y < mainMin.Y)
            this.expandedSize = new System.Numerics.Vector2(820f, 560f);

        var targetSize = this.collapsed
            ? new System.Numerics.Vector2(OmniTheme.Scale(420f), OmniTheme.TitleBarHeight() + OmniTheme.Scale(14f))
            : OmniTheme.ClampWindowSize(this.expandedSize);

        // 折叠时高度只有标题栏那么一点，绝不能用展开态的最小尺寸约束，
        // 否则 ImGui 会把高度顶回主窗口最小值 —— 表现为「折叠了但还是很大一块」。
        var minSize = this.collapsed
            ? new System.Numerics.Vector2(OmniTheme.Scale(240f), OmniTheme.TitleBarHeight() + OmniTheme.Scale(6f))
            : mainMin;

        ImGui.SetNextWindowSizeConstraints(minSize, viewport.WorkSize);

        if (this.resizePending)
        {
            ImGui.SetNextWindowSize(targetSize, ImGuiCond.Always);
            this.resizePending = false;
        }
        else if (!this.collapsed)
        {
            ImGui.SetNextWindowSize(OmniTheme.ClampWindowSize(this.expandedSize), ImGuiCond.FirstUseEver);
        }

        var omni = this.config.DockToOmni ? FindOmniMainWindow() : ImGuiWindowPtr.Null;

        if (this.config.DockToOmni)
        {
            // 贴靠模式：每帧跟随 Omni 主窗口
            var dockPos = this.ComputeDockedPosition(omni, targetSize);
            OmniWindowChrome.SetNextWindowPosition(WindowId, dockPos);
            ImGui.SetNextWindowPos(dockPos, ImGuiCond.Always);
        }
        else
        {
            // 自由模式：位置完全交给 ImGui 自己管理（按窗口名持久化），不每帧强制 → 可拖动
            ImGui.SetNextWindowPos(
                OmniTheme.ClampWindowPosition(
                    viewport.WorkPos + viewport.WorkSize - targetSize,
                    targetSize),
                ImGuiCond.FirstUseEver);
        }

        var self = ImGuiWindowPtr.Null;

        // 配色（含滚动条）：RAII 作用域，Dispose 必定按计数弹回
        using var style = new OmniStyleScope();
        PushOmniStyle(style);

        // 宿主字体入口：TreeTools.UI.Fonts（旧的 OmniFonts / TreeToolKit.Fonts 均已不在线模块引用集中）
        this.omniFont ??= TreeTools.UI.Fonts.GetUIFont();
        using var fontScope = this.omniFont is { Available: true } ? this.omniFont.Push() : null;
        if (ImGui.Begin(WindowId, ref open,
                ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse |
                ImGuiWindowFlags.NoDocking  | ImGuiWindowFlags.NoScrollbar |
                ImGuiWindowFlags.NoBringToFrontOnFocus))
        {
            this.pendingWindowEnd = true;
            self = ImGuiP.GetCurrentWindow();

            var framePos  = ImGui.GetWindowPos();
            var frameSize = ImGui.GetWindowSize();
            var tokens    = OmniTheme.Tokens;
            var radius    = OmniTheme.Scale(tokens.BorderRadius);
            var draw = ImGui.GetWindowDrawList();

            draw.AddRectFilled(framePos, framePos + frameSize,
                ImGui.GetColorU32(Opaque(tokens.Background)), radius);

            var chrome = OmniWindowChrome.Draw(
                framePos, frameSize, this.collapsed,
                OmniLoc.Get(this, "WindowTitle"), CollapseId, CloseId, true);

            if (this.config.DockToOmni)
            {
                // 贴靠是每帧强制位置；只要用户在标题栏按下并拖动，就自动解除贴靠
                var titleHeight = OmniTheme.TitleBarHeight();
                var inTitle = ImGui.IsWindowHovered()
                           && ImGui.GetIO().MousePos.Y < framePos.Y + titleHeight;

                if (inTitle && ImGui.IsMouseDragging(ImGuiMouseButton.Left, OmniTheme.Scale(3f)))
                    this.config.DockToOmni = false;
            }

            if (chrome.CloseClicked)
            {
                this.config.WindowOpen = false;
                this.collapsed         = false;
                this.resizePending     = true;
            }

            if (chrome.ToggleCollapse)
            {
                if (this.collapsed)
                {
                    this.collapsed     = false;
                    this.resizePending = true;
                }
                else
                {
                    this.expandedSize  = frameSize;
                    this.collapsed     = true;
                    this.resizePending = true;
                }
            }
            else if (!this.collapsed)
            {
                this.expandedSize = frameSize;
            }

            if (!this.collapsed)
            {
                var (contentPos, contentSize) = OmniWindowChrome.GetContentBounds(framePos, frameSize);
                if (contentSize.X > 1f && contentSize.Y > 1f)
                {
                    var panel = PanelColor(tokens);

                    ImGui.SetCursorScreenPos(contentPos);
                    ImGui.BeginChild("###LKami9TitleContent", contentSize, false,
                        ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
                    try
                    {
                        FillCurrentWindow(panel, radius);
                        this.DrawContent();
                    }
                    catch (Exception exception)
                    {
                        // 画到一半抛异常就会跳过 EndChild，ImGui 的窗口栈从此失衡，
                        // 之后每一帧布局都会错位（内容下移、控件被切）。这里兜住并保证收尾。
                        this.LogDrawFailure(exception, "DrawContent");
                        this.SetStatus("StatusDrawFailed", true, exception.Message);
                    }
                    finally
                    {
                        ImGui.EndChild();
                    }
                }
            }

            this.pendingWindowEnd = false;   // 正常走完，End 交给下面统一调用
        }

        ImGui.End();

        if (!self.IsNull && this.config.DockToOmni && !omni.IsNull)
            ImGuiP.BringWindowToDisplayBehind(self, omni);

        if (!open) this.config.WindowOpen = false;
    }

    /// <summary>Omni 外观作用域：自计数 push，Dispose 按计数 pop —— 结构上不可能泄漏。</summary>
    private sealed class OmniStyleScope : IDisposable
    {
        private int colors;
        private int vars;

        public void Color(ImGuiCol idx, System.Numerics.Vector4 c)
        {
            ImGui.PushStyleColor(idx, c);
            this.colors++;
        }

        public void Var(ImGuiStyleVar v, System.Numerics.Vector2 val)
        {
            ImGui.PushStyleVar(v, val);
            this.vars++;
        }

        public void Var(ImGuiStyleVar v, float val)
        {
            ImGui.PushStyleVar(v, val);
            this.vars++;
        }

        public void Dispose()
        {
            if (this.vars   > 0) ImGui.PopStyleVar(this.vars);
            if (this.colors > 0) ImGui.PopStyleColor(this.colors);
            this.vars   = 0;
            this.colors = 0;
        }
    }

    /// <summary>Omni 本体外观：32 个颜色 + 8 个样式变量（含滚动条），全部交给 scope 回收。</summary>
    private static void PushOmniStyle(OmniStyleScope style)
    {
        var t = OmniTheme.Tokens;

        var textDisabled    = t.Text with { W = t.Text.W * 0.55f };
        var titleBackground = System.Numerics.Vector4.Lerp(t.Background, t.Primary, 0.35f);
        var titleActive     = System.Numerics.Vector4.Lerp(t.Background, t.Accent,  0.65f);

        style.Color(ImGuiCol.WindowBg, Opaque(t.Background));
        style.Color(ImGuiCol.ChildBg, System.Numerics.Vector4.Zero);
        style.Color(ImGuiCol.PopupBg, Opaque(t.Background));
        style.Color(ImGuiCol.Border, t.Border);
        style.Color(ImGuiCol.Text, t.Text);
        style.Color(ImGuiCol.TextDisabled, textDisabled);
        style.Color(ImGuiCol.Button, t.Surface);
        style.Color(ImGuiCol.ButtonHovered, OmniTheme.HoverBackground);
        style.Color(ImGuiCol.ButtonActive, OmniTheme.ActiveBackground);
        style.Color(ImGuiCol.Header, t.Surface);
        style.Color(ImGuiCol.HeaderHovered, OmniTheme.HoverBackground);
        style.Color(ImGuiCol.HeaderActive, t.Accent);
        style.Color(ImGuiCol.FrameBg, t.Surface);
        style.Color(ImGuiCol.FrameBgHovered, OmniTheme.HoverBackground);
        style.Color(ImGuiCol.FrameBgActive, OmniTheme.ActiveBackground);
        style.Color(ImGuiCol.Tab, t.Surface);
        style.Color(ImGuiCol.TabHovered, OmniTheme.HoverBackground);
        style.Color(ImGuiCol.TabActive, t.Accent);
        style.Color(ImGuiCol.TitleBg, titleBackground);
        style.Color(ImGuiCol.TitleBgActive, titleActive);
        style.Color(ImGuiCol.TitleBgCollapsed, titleBackground);
        style.Color(ImGuiCol.ScrollbarBg, Opaque(t.Background));
        style.Color(ImGuiCol.ScrollbarGrab, t.Secondary);
        style.Color(ImGuiCol.ScrollbarGrabHovered, OmniTheme.HoverBackground);
        style.Color(ImGuiCol.ScrollbarGrabActive, t.Accent);
        style.Color(ImGuiCol.CheckMark, t.Success);
        style.Color(ImGuiCol.SliderGrab, t.Secondary);
        style.Color(ImGuiCol.SliderGrabActive, t.Accent);
        style.Color(ImGuiCol.Separator, t.Border);
        style.Color(ImGuiCol.ResizeGrip, t.Surface);
        style.Color(ImGuiCol.ResizeGripHovered, OmniTheme.HoverBackground);
        style.Color(ImGuiCol.ResizeGripActive, t.Accent);

        style.Var(ImGuiStyleVar.WindowPadding, System.Numerics.Vector2.Zero);
        style.Var(ImGuiStyleVar.WindowRounding, OmniTheme.Scale(t.BorderRadius));
        style.Var(ImGuiStyleVar.WindowBorderSize, OmniTheme.BorderThickness());
        style.Var(ImGuiStyleVar.FrameRounding, OmniTheme.Scale(t.ButtonRadius));
        style.Var(ImGuiStyleVar.PopupRounding, OmniTheme.Scale(t.BorderRadius));
        style.Var(ImGuiStyleVar.ScrollbarRounding, OmniTheme.Scale(t.ButtonRadius));
        style.Var(ImGuiStyleVar.GrabRounding, OmniTheme.Scale(t.ButtonRadius));
        style.Var(ImGuiStyleVar.FramePadding, OmniTheme.Scale(t.FramePadding));
        style.Var(ImGuiStyleVar.ItemSpacing, OmniTheme.Scale(t.ItemSpacing));
    }

    private void DrawContent()
    {
        var tokens  = OmniTheme.Tokens;
        var pad     = MathF.Max(OmniTheme.Scale(8f), OmniTheme.WindowInset());
        var panel   = PanelColor(tokens);
        var cText   = Opaque(tokens.Text);

        ImGui.Dummy(new System.Numerics.Vector2(0f, OmniTheme.ContentGap()));
        ImGui.Indent(pad);

        // 工具条：照 wiki 成就检索器的四列 —— 名称 / 成就分类 / 奖励 / 排序，外加重置
        var sText = this.search;
        if (OmniControls.InputTextWithHint("###titlesearch", OmniLoc.Get(this, "SearchHint"),
                ref sText, 120, OmniTheme.Scale(220f)))
        {
            this.search = sText;
            this.page   = 1;
            this.Rebuild();
        }

        // 两个下拉走独立方法 + BeginCombo 失败即 return，
        // 和本地好友列表里已验证可用的写法保持一致（选项用 ImGui.Selectable，带 index 后缀防 ID 撞车）
        ImGui.SameLine();
        this.DrawKindCombo(OmniTheme.Scale(140f));

        ImGui.SameLine();
        this.DrawSortCombo(OmniTheme.Scale(120f));

        ImGui.SameLine();
        if (OmniControls.SmallButton(OmniLoc.Get(this, "ResetFilters"), false)) this.ResetFilters();

        // 过滤
        ImGui.Spacing();
        var uo = this.unlockedOnly;
        if (OmniControls.Checkbox(OmniLoc.Get(this, "OnlyUnlocked"), ref uo)) { this.unlockedOnly = uo; if (uo) this.lockedOnly = false; this.page = 1; this.Rebuild(); }
        ImGui.SameLine();
        var lo = this.lockedOnly;
        if (OmniControls.Checkbox(OmniLoc.Get(this, "OnlyLocked"), ref lo)) { this.lockedOnly = lo; if (lo) this.unlockedOnly = false; this.page = 1; this.Rebuild(); }
        ImGui.SameLine();
        var asc = this.config.Ascending;
        if (OmniControls.Checkbox(OmniLoc.Get(this, "SortAscending"), ref asc)) { this.config.Ascending = asc; this.Rebuild(); }

        ImGui.SameLine();
        if (OmniControls.SmallButton(OmniLoc.Get(this, "DetectButton"), false)) this.RequestUnlockDetection();

        ImGui.SameLine();
        if (OmniControls.SmallButton(OmniLoc.Get(this, "RandomButton"), false,
                new System.Numerics.Vector2(OmniTheme.Scale(92f), OmniTheme.Scale(24f))))
            this.EquipRandom();

        // 摘要
        ImGui.Spacing();
        ImGui.TextColored(cText,
            string.Format(OmniLoc.Get(this, "Summary"), this.all.Count, this.unlockedCount, this.view.Count));
        if (this.lastEquipped.Length > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(cText, string.Format(OmniLoc.Get(this, "LastEquippedLine"), this.lastEquipped));
        }

        DrawThemedRule(tokens.Border);

        // 列表（分页）
        var pagerHeight = OmniTheme.Scale(34f);
        var listHeight  = MathF.Max(OmniTheme.Scale(160f), ImGui.GetContentRegionAvail().Y - pagerHeight);
        var pageSize    = Math.Max(20, this.config.PageSize);
        var pageCount   = Math.Max(1, (this.view.Count + pageSize - 1) / pageSize);
        if (this.page > pageCount) this.page = pageCount;
        if (this.page < 1) this.page = 1;
        var rowHeight     = OmniTheme.Scale(24f);
        var btnWidth      = OmniTheme.Scale(54f);
        var favoriteWidth = OmniControls.FavoriteButtonSize().X;

        using (var listScope = new OmniStyleScope())
        {
            listScope.Color(ImGuiCol.ChildBg, panel);
            listScope.Color(ImGuiCol.Border, tokens.Border);
            // 行本身（RoundedSelectable）用的是 Header 色，这里也换成底板色，
            // 否则每行会自带一层亮色背景，看起来就是"中间白、两边深"
            listScope.Color(ImGuiCol.Header, panel);
            listScope.Color(ImGuiCol.HeaderHovered, OmniTheme.HoverBackground);
            listScope.Color(ImGuiCol.HeaderActive, panel);
            listScope.Color(ImGuiCol.TableRowBg, panel);
            listScope.Color(ImGuiCol.TableRowBgAlt, panel);
            listScope.Color(ImGuiCol.TableHeaderBg, panel);
            listScope.Var(ImGuiStyleVar.ChildRounding, OmniTheme.Scale(tokens.BorderRadius));
            listScope.Var(ImGuiStyleVar.ChildBorderSize, OmniTheme.BorderThickness());

            ImGui.BeginChild("###LKami9TitleList", new System.Numerics.Vector2(0f, listHeight), true,
                ImGuiWindowFlags.None);

        var from = (this.page - 1) * pageSize;
        var to   = Math.Min(this.view.Count, from + pageSize);
        if (ImGui.BeginTable(
                "###LKami9TitleGrid",
                3,
                ImGuiTableFlags.SizingStretchSame |
                ImGuiTableFlags.RowBg |
                ImGuiTableFlags.BordersInnerV))
        {
            var column = 0;
            for (var i = from; i < to; i++)
            {
                if (column == 0) ImGui.TableNextRow();
                ImGui.TableNextColumn();
                this.DrawRow(this.view[i], tokens, cText, rowHeight, btnWidth, favoriteWidth);
                column = (column + 1) % 3;
            }

            ImGui.EndTable();
        }

            ImGui.EndChild();
        }

        // Omni 原生分页器
        var pageLocal = this.page;
        var jumpLocal = this.jumpPage;
        OmniPager.Draw("###LKami9TitlePager", ref pageLocal, ref jumpLocal, this.view.Count, pageSize);
        this.page     = pageLocal;
        this.jumpPage = jumpLocal;

        ImGui.TextColored(this.statusBad ? StatusErrorColor : cText, this.StatusText);
        ImGui.Unindent(pad);
    }

    /// <summary>面板色：沿用 Omni 主内容区正在使用的深色底板，列表不再退回浅色 Background。</summary>
    private static System.Numerics.Vector4 PanelColor(OmniToolbox.UI.Theme.ThemeTokens t)
    {
        return System.Numerics.Vector4.Lerp(Opaque(t.Background), Opaque(t.Surface), 0.5f);
    }

    private void DrawRow(TitleEntry e,
                         ThemeTokens tokens,
                         System.Numerics.Vector4 cText,
                         float rowHeight,
                         float btnWidth,
                         float favoriteWidth)
    {
        var ok      = e.Unlocked;
        var starred = this.favoriteIds.Contains(e.Id);

        ImGui.PushID((int)e.Id);

        var spacing   = ImGui.GetStyle().ItemSpacing.X;
        var actionGap = spacing * (ok ? 2f : 1f);
        var rowWidth  = MathF.Max(OmniTheme.Scale(56f),
            ImGui.GetContentRegionAvail().X - favoriteWidth - (ok ? btnWidth : 0f) - actionGap);
        if (OmniControls.RoundedSelectable(e.Label, this.expanded.Contains(e.Id),
                ImGuiSelectableFlags.None, new System.Numerics.Vector2(rowWidth, rowHeight)))
        {
            if (!this.expanded.Remove(e.Id)) this.expanded.Add(e.Id);
        }

        if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && ok)
            this.Equip(e.Id);

        if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            ImGui.SetNextWindowSizeConstraints(
                new System.Numerics.Vector2(OmniTheme.Scale(156f), 0f),
                new System.Numerics.Vector2(OmniTheme.Scale(240f), float.MaxValue));
        }

        if (ImGui.BeginPopupContextItem("###ctx"))
        {
            using var popupScope = new OmniStyleScope();
            var panel = PanelColor(tokens);
            popupScope.Color(ImGuiCol.PopupBg, panel);
            popupScope.Color(ImGuiCol.Text, cText);
            popupScope.Color(ImGuiCol.Header, panel);
            popupScope.Color(ImGuiCol.HeaderHovered, OmniTheme.HoverBackground);
            popupScope.Color(ImGuiCol.HeaderActive, panel);
            popupScope.Var(ImGuiStyleVar.ItemSpacing,
                OmniTheme.Scale(new System.Numerics.Vector2(8f, 3f)));

            var popupPos    = ImGui.GetWindowPos();
            var popupSize   = ImGui.GetWindowSize();
            var popupRadius = OmniTheme.Scale(tokens.BorderRadius);
            var popupDraw   = ImGui.GetWindowDrawList();
            popupDraw.AddRectFilled(popupPos, popupPos + popupSize,
                ImGui.GetColorU32(Opaque(panel)), popupRadius);
            popupDraw.AddRect(popupPos, popupPos + popupSize,
                ImGui.GetColorU32(tokens.Border), popupRadius,
                ImDrawFlags.None, OmniTheme.BorderThickness());

            var popupPad = OmniTheme.Scale(8f);
            ImGui.Dummy(new System.Numerics.Vector2(0f, OmniTheme.Scale(3f)));
            ImGui.Indent(popupPad);

            if (ok && OmniControls.RoundedMenuItem(OmniLoc.Get(this, "EquipMenu"))) this.Equip(e.Id);
            if (e.AchId is > 0 and <= ushort.MaxValue)
            {
                var watched = IsWatched(e.AchId);
                if (OmniControls.RoundedMenuItem(OmniLoc.Get(this, watched ? "WatchRemove" : "WatchAdd")))
                    this.ToggleWatch(e.AchId);

                var tracking = this.config.TrackAchId == e.AchId;
                if (OmniControls.RoundedMenuItem(OmniLoc.Get(this, tracking ? "TrackRemove" : "TrackAdd")))
                    this.ToggleTrack(e.AchId, e.AchName.Length > 0 ? e.AchName : e.Name);
            }
            if (OmniControls.RoundedMenuItem(OmniLoc.Get(this, "CopyTitleName"))) ImGui.SetClipboardText(e.Name);
            if (OmniControls.RoundedMenuItem(OmniLoc.Get(this, starred ? "Unfavorite" : "Favorite")))
                this.ToggleFavorite(e.Id, starred);

            ImGui.Dummy(new System.Numerics.Vector2(0f, OmniTheme.Scale(3f)));
            ImGui.Unindent(popupPad);
            ImGui.EndPopup();
        }

        ImGui.SameLine();
        if (OmniControls.FavoriteButton("###fav", starred,
                OmniLoc.Get(this, starred ? "Unfavorite" : "FavoritePin")))
            this.ToggleFavorite(e.Id, starred);

        if (ok)
        {
            ImGui.SameLine();
            if (OmniControls.SmallButton(OmniLoc.Get(this, "EquipMenu"), false,
                    new System.Numerics.Vector2(btnWidth, MathF.Min(rowHeight, OmniTheme.Scale(22f)))))
                this.Equip(e.Id);
        }

        var showDetail = this.expanded.Contains(e.Id) ||
                         (this.config.AutoExpandLocked && !ok);
        if (showDetail)
        {
            ImGui.Indent(OmniTheme.Scale(26f));

            if (e.AchName.Length > 0 || e.AchDesc.Length > 0)
            {
                ImGui.TextColored(cText, e.AchievementLine);

                if (e.AchDesc.Length > 0) WrappedTextColored(cText, e.AchDesc);
            }
            else
            {
                ImGui.TextColored(cText, OmniLoc.Get(this, "NoAchievement"));
            }

            if (!ok && e.AchId is > 0 and <= ushort.MaxValue)
            {
                if (this.TryGetProgress(e.AchId, out var cur, out var max))
                {
                    ImGui.TextColored(cText, string.Format(OmniLoc.Get(this, "Progress"), cur, max));
                    ImGui.SameLine();
                    var frac = max > 0 ? Math.Clamp((float)cur / max, 0f, 1f) : 0f;
                    ImGui.ProgressBar(frac,
                        new System.Numerics.Vector2(OmniTheme.Scale(150f), OmniTheme.Scale(8f)), string.Empty);
                }
                else if (OmniControls.SmallButton(OmniLoc.Get(this, "QueryProgress"), false))
                {
                    this.RequestProgress(e.AchId);
                }

                if (this.IsWatched(e.AchId)) { ImGui.SameLine(); ImGui.TextColored(cText, OmniLoc.Get(this, "Watched")); }
            }

            ImGui.Unindent(OmniTheme.Scale(26f));
        }

        ImGui.Dummy(new System.Numerics.Vector2(0f, OmniTheme.Scale(4f)));
        ImGui.PopID();
    }

    #endregion

    #region 设置页（极简）


    public override bool DrawSettings()
    {
        ImGui.TextUnformatted(OmniLoc.Get(this, "WindowTitle"));
        ImGui.TextDisabled(OmniLoc.Get(this, "SettingsHint"));

        var changed = false;

        ImGui.Spacing();
        if (ImGui.Button(OmniLoc.Get(this, this.config.WindowOpen ? "CloseWindow" : "OpenWindow")))
        {
            this.ToggleWindow(!this.config.WindowOpen);
            changed = true;
        }

        ImGui.SameLine();
        if (ImGui.Button(OmniLoc.Get(this, "DetectNow"))) this.RequestUnlockDetection();

        var autoExpand = this.config.AutoExpandLocked;
        if (ImGui.Checkbox(OmniLoc.Get(this, "AutoExpandLocked"), ref autoExpand))
        {
            this.config.AutoExpandLocked = autoExpand;
            changed = true;
        }

        var showBar = this.config.ShowBar;
        if (ImGui.Checkbox(OmniLoc.Get(this, "ShowBar"), ref showBar))
        {
            this.config.ShowBar = showBar;
            changed = true;
        }

        ImGui.Spacing();
        // 出错时给红字，否则和「待命中」看起来一样，用户容易漏看
        if (this.statusBad) ImGui.TextColored(StatusErrorColor, this.StatusText);
        else ImGui.TextDisabled(this.StatusText);

        // 按官方规范：只有配置真的变了才返回 true，让宿主保存
        return changed;
    }


    private static System.Numerics.Vector4 Opaque(System.Numerics.Vector4 c) => c with { W = 1f };

    private static float Lum(System.Numerics.Vector4 c) => 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;

    private static float Contrast(System.Numerics.Vector4 a, System.Numerics.Vector4 b)
    {
        var la = Lum(a) + 0.05f;
        var lb = Lum(b) + 0.05f;
        return la > lb ? la / lb : lb / la;
    }

    /// <summary>把前景色推到与背景对比度 ≥ 4.5（浅底推暗、深底推亮）。</summary>
    private static System.Numerics.Vector4 Readable(System.Numerics.Vector4 fg, System.Numerics.Vector4 bg)
    {
        fg = Opaque(fg);
        var lightBg = Lum(bg) > 0.5f;

        for (var i = 0; i < 24 && Contrast(fg, bg) < 4.5f; i++)
        {
            fg = lightBg
                ? new System.Numerics.Vector4(fg.X * 0.82f, fg.Y * 0.82f, fg.Z * 0.82f, 1f)
                : System.Numerics.Vector4.Lerp(fg, System.Numerics.Vector4.One, 0.18f);
        }

        return fg;
    }



    #endregion

    private sealed class Settings
    {
        public bool WindowOpen { get; set; }
        public bool Ascending  { get; set; } = true;
        public bool ScanOnOpen { get; set; }
        public bool DockToOmni { get; set; } = false;
        public bool AutoExpandLocked { get; set; }
        public int  ConfigVersion { get; set; }
        public int  PageSize   { get; set; } = 100;
        public string CategoryFilter { get; set; } = string.Empty;   // 遗留：v6 起改用 KindFilter，保留键名只为兼容旧 JSON
        public uint KindFilter   { get; set; }                       // 0 = 全部；否则是 AchievementKind 的 RowId
        public int  RewardFilter { get; set; }                       // 遗留：v6.1 起取消奖励筛选（成就的称号与道具互斥，本模块只收称号），保留键名只为兼容旧 JSON
        public int  SortMode     { get; set; }                       // 0 成就顺序 / 1 称号顺序 / 2 点数 / 3 名称
        public bool ShowBar      { get; set; }                       // 是否显示悬浮进度条
        public uint TrackAchId   { get; set; }                       // 悬浮条追踪的成就 ID（0 = 未设目标）
        public bool BarPosSet    { get; set; }                       // 位置是否已初始化过
        // 位置拆成两个 float 存：Vector2 的 X/Y 是字段，System.Text.Json 默认只序列化属性，
        // 整个存 Vector2 会导致重启后位置丢失（只剩 BarPosSet=true、坐标回到 0,0）。
        public float BarX        { get; set; }
        public float BarY        { get; set; }
        public List<uint> Favorites { get; set; } = [];
    }

}

internal sealed class LKami9TitleUnlockSnapshot
{
    /// <summary>当前快照格式版本。读取时严格比对，不一致就当没有快照，避免格式变更后静默误读。</summary>
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public DateTimeOffset SavedAt { get; set; }
    public List<uint> UnlockedTitleIds { get; set; } = [];
}
