using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;

using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FFXIVClientStructs.Interop;

using Lumina.Excel.Sheets;

using OmniToolbox.Common.Module.Abstractions;
using OmniToolbox.Common.Module.Enums;
using OmniToolbox.Common.Module.Models;
using OmniToolbox.Host;
using OmniToolbox.UI;
using OmniToolbox.UI.Controls;
using OmniToolbox.UI.Theme;

using OmenTools;
using OmenTools.Extensions;
using OmenTools.OmenService;
using TreeToolKit;
using TreeTools.Lifecycle;

namespace LKami9.SquadronHelper;

/// <summary>
/// LKami9 分队助手（在线模块 · API 1）
///
/// 覆盖冒险者分队除「分队攻略任务」以外的功能：
///   · 队员总览：姓名 / 职业 / 等级 / 状态 / 基础能力值 / 吉兆
///   · 训练规划：按目标任务求解分队能力分配，并给出今日课程顺序
///   · 任务匹配：需求、军票、经验、按当前分配预估成功率，推荐出场 4 人
///   · 面试筛选：读取桌面待处理志愿书候选，按阵容缺口给出录取建议
///   · 吉兆查看：生效 / 待设置的吉兆
///
/// 只读游戏内存，不写入、不代点。读取接口均为 FFXIVClientStructs 公开类型：
///   GcArmyManager.Instance()->Data->Members / BonusPhysical / BonusMental / BonusTactical
///                                              / RecruitMember / RecruitENpcResidentId
/// </summary>
[ModuleApiVersion(1)]
public sealed class LKami9SquadronHelper : OmniModuleBase, IModuleAutomation
{
    public override ModuleInfo Info { get; } = new()
    {
        Category = ModuleCategory.Automation,
        Author = "LKami9",
        // 卡片按钮来自 IModuleAutomation.AutomationActions。
        // ShowsAutoPathStatus 是「自动寻路」类的状态行，本模块不寻路，必须保持 false。
        ShowsAutoPathStatus = false,
    };

    public override bool HasSettings => true;

    public override ModuleLocalization Localization { get; } = ModuleLocalization.Create(
        new Dictionary<string, string>
        {
            ["Title"] = "LKami9分队助手",
            ["Description"] = "冒险者分队全自动助手：队员总览、训练求解与自动训练、任务需求缺口与自动派遣/结算、目标队伍构筑与自动面试（锁定保留/满员替换）、目标吉兆监控、成就进度。",


            ["Tab.Overview"] = "概览",
            ["Tab.Training"] = "训练",
            ["Tab.Missions"] = "任务",
            ["Tab.Recruit"] = "面试",
            ["Tab.Traits"] = "吉兆",
            ["Tab.Achievements"] = "成就",
            ["Tab.Settings"] = "设置",

            ["Btn.OpenUi"] = "打开界面",
            ["Btn.Close"] = "关闭窗口",
            ["Automation.Reload"] = "重新读取",
            ["Automation.NotLoaded"] = "尚未读取",
            ["Automation.Ready"] = "已读取 {0} 名队员",
            ["Automation.UnknownAction"] = "不支持的操作：{0}",
            ["Btn.Reload"] = "重新读取",
            ["Btn.Solve"] = "求解最佳分配",
            ["Btn.Refresh"] = "刷新志愿书",
            ["Btn.Diag"] = "导出诊断到日志",
            ["Btn.AutoTrain"] = "自动训练",
            ["Btn.AutoTrainStop"] = "停止自动训练",
            ["Btn.AutoRecruit"] = "自动面试",
            ["Btn.AutoRecruitStop"] = "停止自动面试",
            ["Hint.DiagNote"] = "志愿书的数据不在分队结构里。打开志愿书面板后点「导出诊断」，日志里会写出当前所有界面与数值，把那段发我即可定位。",
            ["Btn.OpenWindow"] = "打开游戏任务窗口",
            ["Btn.Choose"] = "选用",

            ["Hint.InBarracks"] = "进入军营后数值才准确",
            ["Hint.SolveStep"] = "按 20 点步长穷举，取成功率最高的一档",
            ["Hint.SuccessModel"] = "达成项数按「出场 4 人基础值之和 + 分队能力分配」计算；游戏表里的百分比字段不是成功率，这里不做百分比推测。",
            ["Hint.CapUnknown"] = "上限为推测值，可在设置页指定",
            ["Hint.CourseNote"] = "训练课程作用于全体队员，需回军营在会议板执行。",
            ["Hint.DailyLimit"] = "每日 3 次训练，每次 1 小时，4 点刷新。本次共需 {0} 次。",
            ["Hint.Predicted"] = "预期结果 {0} / {1} / {2}（以游戏内会议板为准）",
            ["Hint.RecruitNote"] = "自动面试会代点面板上的「面试」，并在确认框里按目标名单录取 / 拒绝；满员时替换未锁定成员。",
            ["Hint.RecruitSource"] = "志愿者申请在军营桌上，最多保留 8 本",
            ["Hint.TraitNote"] = "吉兆由「条件 + 效果」组成，任务结束后随机获得，必须在会议板「查看分队情报 → 吉兆管理」里设置，下一次任务才会生效。",
            ["Hint.OpenMissionNote"] = "在军营内与分队副X士对话后可用",
            ["Hint.TrainingTotal"] = "分队能力总量有上限，训练是在上限内重新分配，不是累加。",

            ["Label.Capability"] = "分队能力",
            ["Label.Members"] = "队员",
            ["Label.Target"] = "目标分配",
            ["Label.Team"] = "推荐队伍",
            ["Label.TodayCourses"] = "今日课程",
            ["Label.TeamTotal"] = "队伍合计 {0} / {1} / {2}，达成 {3}/3",
            ["Label.Session"] = "第 {0} 次",
            ["Label.SessionNext"] = "第 {0} 次（隔日）",
            ["Label.CapabilityLine"] = "体能 {0}　心智 {1}　战术 {2}",
            ["Label.CapabilityTotal"] = "合计 {0} / {1}",

            ["Col.Position"] = "位置",
            ["Col.Name"] = "姓名",
            ["Col.Job"] = "职业",
            ["Col.Level"] = "等级",
            ["Col.Base"] = "基础能力（体/心/战）",
            ["Col.Status"] = "状态",
            ["Col.Trait"] = "吉兆",
            ["Col.Mission"] = "任务",
            ["Col.Requirement"] = "需求（体/心/战）",
            ["Col.Seals"] = "军票",
            ["Col.Exp"] = "经验",
            ["Col.Success"] = "达成",
            ["Label.Gap"] = "差",
            ["Col.ActiveTrait"] = "生效吉兆",
            ["Col.InactiveTrait"] = "待设置",

            ["Status.OnMission"] = "出任务中",
            ["Status.InTraining"] = "训练中",
            ["Status.Idle"] = "待命",
            ["Special.Mark"] = " ★特殊",
            ["Special.Tooltip"] = "特殊外观：自带固定时装，武器随等级变化",
            ["Status.NotReady"] = "尚未读取。进入军营后点「重新读取」。",
            ["Status.NoAgent"] = "找不到任务 Agent，需在军营内。",
            ["Status.OpenFailed"] = "打开任务窗口失败：{0}",
            ["Status.NoMission"] = "没有可选任务：先在游戏里解锁分队任务，或确认队员等级。",
            ["Status.SolveFailed"] = "求解失败：没有可用队员。",
            ["Status.NotSolved"] = "还没求解。先选目标任务，再点「求解最佳分配」。",
            ["Status.PlanTarget"] = "目标：{0}（需求 {1}/{2}/{3}）",

            ["Fallback.Member"] = "队员 {0}",
            ["Fallback.Recruit"] = "志愿兵",
            ["Fallback.Mission"] = "任务 {0}",

            ["Recruit.None"] = "桌面上没有待处理的志愿书。完成挑战笔记项目后会出现志愿兵。",
            ["Recruit.Header"] = "{0}　职业 {1}（{2}）　{3} 级　种族 {4}",
            ["Recruit.Accept"] = "建议录取",
            ["Recruit.Decline"] = "可以放行",
            ["Recruit.Score"] = "评分 {0}",
            ["Recruit.Stats"] = "能力 {0}/{1}/{2}",
            ["Recruit.SourceAddon"] = "（来源：志愿书面板）",
            ["Recruit.Reason.Fill"] = "军营只有 {0} 人，缺 {1} 个位置，优先补满。",
            ["Recruit.Reason.NewGroup"] = "当前阵容没有「{0}」，可以补位。",
            ["Recruit.Reason.ManyGroup"] = "已有 {0} 个「{1}」，同组过多，对任务需求覆盖帮助有限。",
            ["Recruit.Reason.NewRace"] = "种族「{0}」当前队列里没有，对吉兆「与同族 / 异族同行」类条件有额外价值。",
            ["Recruit.Reason.LevelHigh"] = "等级 {0} 不低于队列平均 {1} 级。",
            ["Recruit.Reason.LevelLow"] = "等级 {0} 低于队列平均 {1} 级，需要额外带练。",
            ["Recruit.Reason.WantedTarget"] = "「{0}」在目标名单里，录取。",
            ["Recruit.Reason.NotTarget"] = "「{0}」不在目标名单里，拒绝。",
            ["Recruit.Reason.WantedTrait"] = "带目标吉兆「{0}」，录取。",
            ["Recruit.Reason.NotTrait"] = "不带目标吉兆，拒绝。",
            ["Recruit.Reason.WantedSpecial"] = "该志愿兵拥有特殊外观，录取。",
            ["Recruit.Reason.NotSpecial"] = "该志愿兵不是特殊外观，拒绝。",
            ["Recruit.Reason.Replace"] = "军营已满，将替换未锁定的「{0}」。",
            ["Recruit.Reason.NoSlot"] = "军营已满且无可替换的未锁定成员，拒绝。",
            ["Recruit.Build.Title"] = "目标队伍（勾选想要招募的志愿兵，遇目标即录取）",
            ["Recruit.Build.Filter"] = "筛选：",
            ["Recruit.Build.RaceAll"] = "全部种族",
            ["Recruit.Build.GenderAll"] = "全部",
            ["Recruit.Build.Male"] = "男",
            ["Recruit.Build.Female"] = "女",
            ["Recruit.Build.SpecialOnly"] = "只看特殊外观",
            ["Recruit.Build.SpecialCat"] = "特殊外观",
            ["Recruit.Build.Count"] = "已选 {0} 名目标",
            ["Recruit.Lock.Title"] = "锁定保留（这些成员遇到目标时不会被替换）",
            ["Recruit.Lock.Hint"] = "勾选想要保留的现有成员；未勾选的会在军营满员时被目标替换。",
            ["Recruit.AutoReplace"] = "满员时自动替换未锁定成员",
            ["Recruit.TraitTarget"] = "目标吉兆",
            ["Recruit.TraitTargetNone"] = "（不限）",

            ["Trait.Target.Title"] = "目标吉兆（监控）",
            ["Trait.Target.Hint"] = "选一个想要的吉兆，后台自动监控：当某个队员获得该吉兆时，自动把它加入「锁定保留」名单。",
            ["Trait.Target.Locked"] = "已自动锁定",
            ["Trait.Matches"] = "已命中目标吉兆",
            ["Trait.TargetNone"] = "（不监控）",
            ["Trait.Recommend"] = "推荐吉兆：{0}（目标任务「{1}」最缺{2}）",
            ["Trait.RecommendNone"] = "先在「任务」页选一个目标任务，这里会给出推荐吉兆",
            ["Trait.NoStat"] = "不加战力",

            ["Group.Tank"] = "坦克",
            ["Group.Healer"] = "治疗",
            ["Group.Melee"] = "近战",
            ["Group.Ranged"] = "远程",
            ["Group.Caster"] = "法系",
            ["Group.Other"] = "其它",

            ["Race.Hyur"] = "人族",
            ["Race.Elezen"] = "精灵族",
            ["Race.Lalafell"] = "拉拉菲尔族",
            ["Race.Miqote"] = "猫魅族",
            ["Race.Roegadyn"] = "鲁加族",
            ["Race.AuRa"] = "敖龙族",

            ["Course.Phys"] = "基础训练：体能（体能 +40）",
            ["Course.Ment"] = "基础训练：心智（心智 +40）",
            ["Course.Tact"] = "基础训练：战术（战术 +40）",
            ["Course.PhysMent"] = "组合训练：体能＆心智（各 +20）",
            ["Course.PhysTact"] = "组合训练：体能＆战术（各 +20）",
            ["Course.MentTact"] = "组合训练：心智＆战术（各 +20）",
            ["Course.Mixed"] = "综合训练（仅经验，不改分配）",

            ["Settings.Title"] = "LKami9 分队助手",
            ["Settings.Desc"] = "主界面在独立窗口中，配色跟随 Omni 本体主题。",
            ["Settings.OpenHint"] = "启用模块时界面会自动弹出；关掉之后从这里重新打开。",
            ["Settings.Dock"] = "贴靠到 Omni 主窗口",
            ["Settings.Calibration"] = "校准",
            ["Settings.ParamIndex"] = "任务参数索引",
            ["Settings.ParamIndexNote"] = "同一任务有 6 组随机需求变体（0-5），默认 3。与游戏内任务面板数值不符时改这里。",
            ["Settings.CapOverride"] = "能力上限覆盖",
            ["Settings.CapOverrideNote"] = "0 = 自动推测（200 / 280 / 400）。若分队等级识别不准，直接指定。",
            ["Settings.BaseCalibration"] = "基础值校正",
            ["Settings.BaseCalibrationNote"] = "队员基础值总量 = 96 + (等级 - 1) × 2 + 校正。对不上游戏内数值时微调。",

            ["Achievements.Title"] = "冒险者分队相关成就",
            ["Achievements.Done"] = "已完成",
            ["Achievements.Undone"] = "未完成",
            ["Achievements.Progress"] = "已完成 {0} / {1} 项",
            ["Achievements.Group.Squadron"] = "任务派遣",
            ["Achievements.Group.Duty"] = "分队攻略任务",
            ["Achievements.Col.Progress"] = "进度",
            ["Achievements.ProgressValue"] = "{0} / {1} 次",
            ["Achievements.Target"] = "完成 {0} 次",
            ["Achievements.ProgressHint"] = "进度需登录后由服务器回传，刚进入游戏时可能显示为 0。",

            ["AutoTrain.Hint"] = "自动打开训练窗口、选中课程并点掉确认框；万一确认框点不到，会停下来等你手动点「确定」。",
            ["AutoTrain.State.Idle"] = "空闲",
            ["AutoTrain.State.WaitAddon"] = "等待训练界面…",
            ["AutoTrain.State.SelectCourse"] = "选择课程…",
            ["AutoTrain.State.Confirm"] = "等待确认…",
            ["AutoTrain.State.Done"] = "训练已全部执行",
            ["AutoTrain.State.NoPlan"] = "请先求解出训练课程",
            ["AutoTrain.Progress"] = "进度 {0}/{1}",
            ["AutoTrain.NeedAddon"] = "未找到训练界面，请在军营会议板打开训练页。",
            ["AutoRecruit.Hint"] = "先手动打开志愿书面板，再点自动面试：模块会按目标名单点「面试」并录取/拒绝，满员时替换未锁定成员。",
            ["AutoRecruit.State.Idle"] = "空闲",
            ["AutoRecruit.State.WaitProfile"] = "等待志愿书面板…",
            ["AutoRecruit.State.WaitProfileManual"] = "请先打开志愿书面板（别用模块自动开，会崩）",
            ["AutoRecruit.State.Decide"] = "执行录取/拒绝…",
            ["AutoRecruit.State.Done"] = "面试完成",
            ["AutoRecruit.State.NoCandidate"] = "没有可面试的候选",
            ["AutoRecruit.Progress"] = "处理 {0}/{1}",
            ["AutoRecruit.Action.Accept"] = "录取",
            ["AutoRecruit.Action.Decline"] = "拒绝",
            ["AutoRecruit.Action.Interview"] = "面试",
            ["AutoRecruit.Action.NotAccept"] = "不采用",
            ["AutoRecruit.CannotClick"] = "找不到面板按钮，已转储结构到日志",

            ["AutoTrain.State.Stuck"] = "卡住，详见日志",
            ["AutoTrain.State.AlreadyTraining"] = "已有训练在进行（1 小时一轮），等结束再开下一门",
            ["AutoTrain.State.TargetDone"] = "目标分配已达成，可在设置页清除记录重新求解",
            ["AutoTrain.State.Refused"] = "确认被游戏拒绝（训练进行中），请等本轮结束再点",
            ["Train.Progress"] = "训练进度（记录在配置里，重开游戏也不丢）",
            ["Train.ProgressLine"] = "已训练 {0} 次",
            ["Train.TargetLine"] = "目标分配：{0} / {1} / {2}",
            ["Train.CurrentLine"] = "当前分配：{0} / {1} / {2}",
            ["Train.NextLine"] = "下一门：{0}",
            ["Train.NoTarget"] = "还没有记录目标，点「求解最佳分配」生成",
            ["Train.Achievable"] = "该目标最高可达 {0}/3（需求合计 {1}，队伍上限 {2}）",
            ["Btn.ClearTrainRecord"] = "清除训练记录",
            ["Btn.IgnoreCooldown"] = "忽略 1 小时冷却",
            ["Btn.ClearTrainRecordNote"] = "清掉记录的目标与已训练次数，下次「求解」会重新生成",
            ["AutoTrain.State.Started"] = "已开始训练，剩余课程等本次结束再跑",
            ["AutoTrain.State.WaitManual"] = "请手动点「确定」…",

            ["Btn.AutoDispatch"] = "自动派遣",
            ["Btn.AutoDispatchStop"] = "停止自动派遣",
            ["Btn.ClaimResult"] = "领取结算",
            ["AutoDispatch.Hint"] = "自动打开分队任务板（与「打开游戏任务窗口」同一个）→ 选中目标任务 → 任务开始并确认。",
            ["AutoDispatch.DiagNote"] = "自动派遣依赖任务板的具体按钮，卡住时日志里会写出全部可见界面与按钮，把 [DIAG] 段发我即可校准。",
            ["AutoDispatch.State.Idle"] = "空闲",
            ["AutoDispatch.State.OpenMenu"] = "打开分队会议板…",
            ["AutoDispatch.State.PickTaskMenu"] = "选「确认分队任务」…",
            ["AutoDispatch.State.OpenBoard"] = "打开任务板…",
            ["AutoDispatch.State.SelectMission"] = "选择任务…",
            ["AutoDispatch.State.Dispatch"] = "点击出发…",
            ["AutoDispatch.State.Confirm"] = "等待确认…",
            ["AutoDispatch.State.Done"] = "已派遣",
            ["AutoDispatch.State.Stuck"] = "卡住，详见日志",
            ["AutoDispatch.State.NoTarget"] = "先在下面的任务列表里选一个目标任务",
            ["AutoDispatch.State.Verify"] = "确认选中任务…",
            ["AutoDispatch.State.NotSelected"] = "读不到当前选中任务，未点击开始（详见日志）",
            ["AutoDispatch.State.NotOnBoard"] = "目标任务不在当前任务板可选列表里（任务板只列当前可接的任务）",
            ["AutoDispatch.State.Ambiguous"] = "任务板上有多个同等级任务，无法可靠区分，已停止",
            ["AutoDispatch.Action.Start"] = "任务开始",
            ["AutoDispatch.Action.Dispatch"] = "出发",
            ["AutoDispatch.Action.Dispatch2"] = "派遣",
            ["AutoDispatch.Status"] = "任务状态",
            ["AutoDispatch.Current"] = "进行中的任务：{0}",
            ["AutoDispatch.None"] = "当前没有进行中的任务",
            ["Board.Title"] = "任务板（游戏内实时）",
            ["Board.Requirement"] = "需求：{0} / {1} / {2}",
            ["Board.Current"] = "当前战力：{0} / {1} / {2}",
            ["Board.ReadFail"] = "读取失败（先打开任务板）",
            ["Board.Calibrate"] = "用任务板校准参数",
            ["Board.Calibrated"] = "已校准为参数索引 {0}",
            ["Board.CalibrateFail"] = "校准失败：任务板上不是本模块选中的任务",
            ["Board.Team"] = "任务板上场：{0}",
            ["Diag.Title"] = "自动化诊断",
            ["Diag.DumpAll"] = "转储全部界面",
            ["Diag.DumpAllNote"] = "把当前所有可见界面、按钮、AtkValues 写进日志，用于校准自动流程。",
        });

    // ── 窗口 ────────────────────────────────────────────────────────────────
    private const string WindowId = "###LKami9SquadronMainWindow";
    private const string CollapseId = "###LKami9SquadronCollapse";
    private const string CloseId = "###LKami9SquadronClose";
    private const string ContentId = "###LKami9SquadronContent";
    private Settings config = new();

    private bool collapsed;
    private bool resizePending;
    private Vector2 expandedSize = new(880f, 620f);
    private Vector2 lastPos;
    private Dalamud.Interface.ManagedFontAtlas.IFontHandle? omniFont;

    private int activeTab = -1;
    private bool drawErrorLogged;

    // ── 数据 ────────────────────────────────────────────────────────────────
    private readonly List<MemberView> members = new();
    private readonly List<MissionView> missions = new();
    private readonly List<SquadStats> allocations = new();
    private readonly Dictionary<uint, (List<string> Team, int Met, SquadStats Stats)> missionCache = new();

    private SquadStats bonus = new(0, 0, 0);
    private int squadCap = 400;
    private bool capDetected;
    private byte progress;
    private byte recruitClassJob;
    private byte recruitLevel;
    private byte recruitRace;
    private uint recruitEnpcId;
    private bool recruitFromAddon;
    private bool recruitPresent;
    private DateTime nextRecruitScan = DateTime.MinValue;
    private DateTime nextRecruitMetaScan = DateTime.MinValue;
    private string recruitName = string.Empty;
    private SquadStats recruitStats;

    private PlanResult plan = new();
    private bool loaded;

    // ── 自动训练 / 自动面试状态机 ───────────────────────────────────────────
    private bool autoTraining;
    private int autoTrainCourseIndex;
    private DateTime autoTrainNextStep = DateTime.MinValue;
    private string autoTrainStatusKey = "AutoTrain.State.Idle";

    private bool autoRecruiting;
    private DateTime autoRecruitNextStep = DateTime.MinValue;
    private string autoRecruitStatusKey = "AutoRecruit.State.Idle";

    // 自动流程的节流 / 兜底 / 诊断
    private DateTime nextTrainOpen = DateTime.MinValue;
    private DateTime nextRecruitOpen = DateTime.MinValue;
    private DateTime nextDispatchOpen = DateTime.MinValue;
    private DateTime nextResultScan = DateTime.MinValue;
    private DateTime autoTrainDeadline = DateTime.MinValue;
    private bool autoTrainDiagDumped;
    private int autoTrainOpenAttempts;
    private int autoTrainClicksWithoutProgress;
    private int autoTrainLastCourseIndex;
    private bool autoTrainYesnoPending;
    private bool trainingGridLogged;
    private int courseClickVariant;
    private DateTime courseClickAt = DateTime.MinValue;
    private DateTime autoTrainVerifyAt = DateTime.MinValue;
    private DateTime confirmDialogFiredAt = DateTime.MinValue;
    private int confirmDialogAttempts;
    private int trainingSameCourseClicks;
    private bool courseConfirmPending;
    private DateTime courseConfirmDeadline = DateTime.MinValue;
    private DateTime courseConfirmGiveUp = DateTime.MinValue;
    private ushort activeTrainingBefore;
    private int autoRecruitFailCount;
    private DateTime autoRecruitDeadline = DateTime.MinValue;

    // 志愿书面板解析出的展示字段
    private string recruitJobName = string.Empty;
    private string recruitRaceText = string.Empty;
    private string recruitGenderText = string.Empty;
    private string recruitExpText = string.Empty;
    private string recruitReasonText = string.Empty;
    private string recruitLastLogged = string.Empty;

    // 自动派遣
    private bool autoDispatching;
    private string autoDispatchStatusKey = "AutoDispatch.State.Idle";
    private DateTime autoDispatchNextStep = DateTime.MinValue;
    private DateTime autoDispatchDeadline = DateTime.MinValue;
    private DispatchPhase dispatchPhase = DispatchPhase.OpenBoard;
    private bool autoDispatchDiagDumped;
    private int autoDispatchOpenAttempts;
    private int autoDispatchAttempts;
    private bool dispatchYesnoPending;
    private string dispatchMissionName = string.Empty;

    #region 数据类型

    /// <summary>体能 / 心智 / 战术。分队能力与队员基础值都用它表示。</summary>
    public readonly struct SquadStats
    {
        public readonly int Physical;
        public readonly int Mental;
        public readonly int Tactical;

        public SquadStats(int physical, int mental, int tactical)
        {
            this.Physical = physical;
            this.Mental = mental;
            this.Tactical = tactical;
        }

        public int Total => this.Physical + this.Mental + this.Tactical;

        public static SquadStats operator +(SquadStats a, SquadStats b) =>
            new(a.Physical + b.Physical, a.Mental + b.Mental, a.Tactical + b.Tactical);

        public int MetCount(SquadStats requirement)
        {
            var count = 0;
            if (this.Physical >= requirement.Physical) count++;
            if (this.Mental >= requirement.Mental) count++;
            if (this.Tactical >= requirement.Tactical) count++;
            return count;
        }

        public int Distance(SquadStats other) =>
            Math.Abs(this.Physical - other.Physical)
            + Math.Abs(this.Mental - other.Mental)
            + Math.Abs(this.Tactical - other.Tactical);
    }

    /// <summary>训练课程。数值取自游戏内会议板：基础 40、组合 20/20、综合 0。</summary>
    private enum CourseKind
    {
        Phys,
        Ment,
        Tact,
        PhysMent,
        PhysTact,
        MentTact,
    }

    private sealed class MemberView
    {
        public int Index;
        public uint EnpcId;
        public string Name = string.Empty;
        public byte JobId;
        public string JobName = string.Empty;
        public byte Level;
        public uint Experience;
        public byte RaceId;
        public string RaceName = string.Empty;
        public bool OnMission;
        public bool InTraining;
        public bool IsSpecial;
        public SquadStats Base;
        public string TraitActive = string.Empty;
        public string TraitInactive = string.Empty;
        public byte TraitActiveId;
        public byte TraitInactiveId;
        public byte TraitActiveCond;
        public byte TraitTier;
        public byte TraitInactiveCond;
    }

    /// <summary>
    /// 志愿兵种族（ENpcBase.Race 的 RowId）。固定属性，不随职业变化。
    /// </summary>
    private enum RecruitRace
    {
        Hyur = 1,    // 人族
        Elezen = 2,  // 精灵族
        Lalafell = 3,// 拉拉菲尔族
        Miqote = 4,  // 猫魅族
        Roegadyn = 5,// 鲁加族
        AuRa = 6,    // 敖龙族
    }

    /// <summary>志愿兵性别。固定属性。</summary>
    private enum RecruitGender
    {
        Male = 0,
        Female = 1,
    }

    /// <summary>
    /// 一名可招募的志愿兵（静态档案）。
    /// 志愿兵的职业可用《战斗技巧教材》后天变更，因此这里只记录不会变的属性：
    /// 姓名、种族、性别、是否特殊外观。职业是玩家可自由配置的目标，不作为固定属性。
    /// 数据来源：游戏内 ENpcResident（RowId 1016926–1016985）+ ENpcBase（种族/性别）。
    /// </summary>
    private sealed record RecruitEntry(uint EnpcId, string Name, RecruitRace Race, RecruitGender Gender, bool IsSpecial);

    /// <summary>
    /// 全部 60 名志愿兵的静态档案。
    /// 特殊外观（IsSpecial = true）名单：多尔芬、西莉亚、默力艾尔、克利尔朵、
    /// 克鲁莫莫、塞塞力库、艾·帕特尔密、凯达·托·莫伊、雷尔拖塔、瑞京·奥克斯、
    /// 雷电、科尔琪 —— 共 12 名，来自灰机 wiki「冒险者分队」特殊外观志愿兵表。
    /// </summary>
    private static readonly RecruitEntry[] RecruitCatalog =
    {
        new(1016926, "塞西莉", RecruitRace.Hyur, RecruitGender.Female, false),
        new(1016927, "奥琳", RecruitRace.Hyur, RecruitGender.Female, false),
        new(1016928, "莫莱尔", RecruitRace.Hyur, RecruitGender.Male, false),
        new(1016929, "赫罗克", RecruitRace.Hyur, RecruitGender.Male, false),
        new(1016930, "克里莎贝尔", RecruitRace.Hyur, RecruitGender.Female, false),
        new(1016931, "艾丽丝", RecruitRace.Hyur, RecruitGender.Female, false),
        new(1016932, "多尔芬", RecruitRace.Hyur, RecruitGender.Male, true),
        new(1016933, "西莉亚", RecruitRace.Hyur, RecruitGender.Female, true),
        new(1016934, "帕尼尔", RecruitRace.Elezen, RecruitGender.Male, false),
        new(1016935, "德尔布瓦斯", RecruitRace.Elezen, RecruitGender.Male, false),
        new(1016936, "索莉", RecruitRace.Elezen, RecruitGender.Female, false),
        new(1016937, "里维恩娜", RecruitRace.Elezen, RecruitGender.Female, false),
        new(1016938, "拉邦里", RecruitRace.Elezen, RecruitGender.Male, false),
        new(1016939, "特勒扎克", RecruitRace.Elezen, RecruitGender.Male, false),
        new(1016940, "若莱娜", RecruitRace.Elezen, RecruitGender.Female, false),
        new(1016941, "索菲娜", RecruitRace.Elezen, RecruitGender.Female, false),
        new(1016942, "默力艾尔", RecruitRace.Elezen, RecruitGender.Male, true),
        new(1016943, "克利尔朵", RecruitRace.Elezen, RecruitGender.Female, true),
        new(1016944, "奴奴鲁帕·塔塔鲁帕", RecruitRace.Lalafell, RecruitGender.Male, false),
        new(1016945, "纳纳索米", RecruitRace.Lalafell, RecruitGender.Male, false),
        new(1016946, "莉莉芭", RecruitRace.Lalafell, RecruitGender.Female, false),
        new(1016947, "萨萨修", RecruitRace.Lalafell, RecruitGender.Female, false),
        new(1016948, "姆吉恩·珀拉吉恩", RecruitRace.Lalafell, RecruitGender.Male, false),
        new(1016949, "穆穆塔诺", RecruitRace.Lalafell, RecruitGender.Male, false),
        new(1016950, "特瓦瓦", RecruitRace.Lalafell, RecruitGender.Female, false),
        new(1016951, "托托蒂", RecruitRace.Lalafell, RecruitGender.Female, false),
        new(1016952, "克鲁莫莫", RecruitRace.Lalafell, RecruitGender.Female, true),
        new(1016953, "塞塞力库", RecruitRace.Lalafell, RecruitGender.Male, true),
        new(1016954, "碧·贝纳·提亚", RecruitRace.Miqote, RecruitGender.Male, false),
        new(1016955, "玖兹·阿·嘉奇亚", RecruitRace.Miqote, RecruitGender.Male, false),
        new(1016956, "维·恩波萝", RecruitRace.Miqote, RecruitGender.Female, false),
        new(1016957, "奥雅·奈尔赫", RecruitRace.Miqote, RecruitGender.Female, false),
        new(1016958, "德·福尔·提亚", RecruitRace.Miqote, RecruitGender.Male, false),
        new(1016959, "格塔·阿·帕尼帕尔", RecruitRace.Miqote, RecruitGender.Male, false),
        new(1016960, "嘉·鲁达巴", RecruitRace.Miqote, RecruitGender.Female, false),
        new(1016961, "伊恩·雅玛里约", RecruitRace.Miqote, RecruitGender.Female, false),
        new(1016962, "艾·帕特尔密", RecruitRace.Miqote, RecruitGender.Female, true),
        new(1016963, "凯达·托·莫伊", RecruitRace.Miqote, RecruitGender.Male, true),
        new(1016964, "哈斯塔尔乌雅", RecruitRace.Roegadyn, RecruitGender.Male, false),
        new(1016965, "纳因·戈特", RecruitRace.Roegadyn, RecruitGender.Male, false),
        new(1016966, "库恩布瑞达", RecruitRace.Roegadyn, RecruitGender.Female, false),
        new(1016967, "科尔蕾丝·威斯帕", RecruitRace.Roegadyn, RecruitGender.Female, false),
        new(1016968, "里尔哈厄", RecruitRace.Roegadyn, RecruitGender.Male, false),
        new(1016969, "卡拉斯·斯泰德", RecruitRace.Roegadyn, RecruitGender.Male, false),
        new(1016970, "因格希尔希斯", RecruitRace.Roegadyn, RecruitGender.Female, false),
        new(1016971, "菲尔莱丝·冯", RecruitRace.Roegadyn, RecruitGender.Female, false),
        new(1016972, "雷尔拖塔", RecruitRace.Roegadyn, RecruitGender.Female, true),
        new(1016973, "瑞京·奥克斯", RecruitRace.Roegadyn, RecruitGender.Male, true),
        new(1016974, "彩云", RecruitRace.AuRa, RecruitGender.Male, false),
        new(1016975, "艾尔齐", RecruitRace.AuRa, RecruitGender.Male, false),
        new(1016976, "淡雪", RecruitRace.AuRa, RecruitGender.Female, false),
        new(1016977, "萨姆嘉", RecruitRace.AuRa, RecruitGender.Female, false),
        new(1016978, "梅园", RecruitRace.AuRa, RecruitGender.Male, false),
        new(1016979, "贝科特尔", RecruitRace.AuRa, RecruitGender.Male, false),
        new(1016980, "云切", RecruitRace.AuRa, RecruitGender.Female, false),
        new(1016981, "多拉嘉娜", RecruitRace.AuRa, RecruitGender.Female, false),
        new(1016982, "雷电", RecruitRace.AuRa, RecruitGender.Male, true),
        new(1016983, "科尔琪", RecruitRace.AuRa, RecruitGender.Female, true),
        new(1016984, "休巴尔德", RecruitRace.Hyur, RecruitGender.Male, false),
        new(1016985, "阿里马乌斯", RecruitRace.Hyur, RecruitGender.Male, false),
    };

    /// <summary>按 ENpcResidentId 索引志愿兵档案，找不到返回 null。</summary>
    private static RecruitEntry? LookupRecruit(uint enpcId) =>
        RecruitCatalog.FirstOrDefault(x => x.EnpcId == enpcId) is { EnpcId: > 0 } entry ? entry : null;

    /// <summary>拥有特殊时装外观的志愿兵 ENpcResidentId 集合（从 RecruitCatalog 派生）。</summary>
    private static readonly HashSet<uint> SpecialAppearanceNpcs =
        new(RecruitCatalog.Where(x => x.IsSpecial).Select(x => x.EnpcId));

    /// <summary>冒险者分队相关的成就（Achievement 表 RowId + 分类 + 目标次数）。</summary>
    private sealed record SquadronAchievement(uint RowId, string Group, string Name, uint Target);

    private static readonly SquadronAchievement[] SquadronAchievements =
    {
        new(1556, "Achievements.Group.Squadron", "大家的队长1", 10),
        new(1557, "Achievements.Group.Squadron", "大家的队长2", 30),
        new(1558, "Achievements.Group.Squadron", "大家的队长3", 100),
        new(1966, "Achievements.Group.Duty", "可靠的队长1", 10),
        new(1967, "Achievements.Group.Duty", "可靠的队长2", 30),
        new(1968, "Achievements.Group.Duty", "可靠的队长3", 100),
    };

    // 成就进度轮询：RequestAchievementProgress 是异步的（服务器回传后填充 ProgressCurrent/ProgressMax），
    // 需要逐个请求并缓存结果，避免每帧都发请求。
    private int achieveProgressIndex;
    private DateTime nextAchieveProgressRequest = DateTime.MinValue;
    private readonly Dictionary<uint, (uint Current, uint Max)> achieveProgressCache = new();

    private DateTime nextTraitMonitor = DateTime.MinValue;

    private sealed class MissionView
    {
        public uint RowId;
        public string Name = string.Empty;
        public byte RequiredLevel;
        public ushort Seals;
        public uint Exp;
        public SquadStats Requirement;
        public int PercentBase;
        public int PercentPhysical;
        public int PercentMental;
        public int PercentTactical;
        public int PercentAll;
        public byte RequiredFlag;
        public bool LevelOk;
    }

    private sealed class PlanResult
    {
        public bool Ok;
        public string Message = string.Empty;
        public SquadStats Target = new(0, 0, 0);
        public SquadStats Predicted = new(0, 0, 0);
        public int MetCount;
        public int SessionsNeeded;
        public List<CourseKind> Courses = new();
        public List<string> Team = new();
        public SquadStats TeamFinal = new(0, 0, 0);
    }

    private sealed class Settings
    {
        public int ConfigVersion { get; set; }
        public bool WindowOpen { get; set; }
        public bool DockToOmni { get; set; } = true;
        public int TargetMissionRowId { get; set; }
        public int CapOverride { get; set; }
        public int ParamIndex { get; set; } = 3;
        public int BaseCalibration { get; set; }

        // 面试目标：用户勾选的想要的具体志愿兵（ENpcResidentId 列表）。
        // 空 = 沿用自动评分建议。非空 = 只有名单里的候选才录取，其余拒绝。
        public List<uint> TargetRecruits { get; set; } = new();
        // 锁定的现有成员（ENpcResidentId 列表）：绝不替换，遇到目标时保留。
        public List<uint> LockedMembers { get; set; } = new();
        // 是否自动替换：军营满员时，遇目标成员会从「未锁定」的现有成员里腾出位置录取。
        public bool AutoReplace { get; set; } = true;
        // 目标吉兆（GcArmyExpeditionTrait 的 RowId，0 = 不限）。新招募队员若带此吉兆则保留。
        public uint TargetTraitId { get; set; }
        // 任务结算界面出现时自动确认领取。
        public bool AutoClaimResult { get; set; } = true;

        // 训练进度记录：目标分配 + 已完成次数。训练会改变分队分配，靠这份记录跨会话推进。
        public int TrainTargetPhysical { get; set; }
        public int TrainTargetMental { get; set; }
        public int TrainTargetTactical { get; set; }
        public int TrainSessionsDone { get; set; }

        // 上一次训练开始的 UTC ticks。游戏里 PlayerState.ActiveGcArmyTraining 在训练进行中读出来是 0，
        // 所以只能自己记时间来判断「本轮还没结束」。
        public long TrainStartedAtUtcTicks { get; set; }

        // 记录不准时可以关掉 1 小时冷却，强行尝试开始（游戏仍会自己拒绝）。
        public bool IgnoreTrainCooldown { get; set; }
    }

    #endregion

    #region 生命周期

    protected override void OnStart(FeatureLifetime activation)
    {
        this.MigrateConfig();

        DalamudServices.PluginInterface.UiBuilder.Draw += this.DrawWindow;
        activation.OnStopping(() => DalamudServices.PluginInterface.UiBuilder.Draw -= this.DrawWindow);

        // 后台循环：让面试读取、训练/面试自动化和数据刷新与窗口开合无关。
        // 窗口关闭时 DrawWindow 直接返回，不订阅 framework 就会完全读不到志愿书。
        activation.OnStopping(() => FrameworkManager.Instance().Unreg(this.OnFrameworkUpdate));
        if (!FrameworkManager.Instance().Reg(this.OnFrameworkUpdate, 500))
        {
            DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] framework 注册失败");
        }

        this.loaded = false;

        // 模块启用即打开界面：不再依赖任何命令入口
        this.config.WindowOpen = true;
        this.collapsed = false;
        this.resizePending = true;
        this.Reload();

        DalamudServices.PluginLog.Information(
            $"[LKami9SquadronHelper] started: members={this.members.Count}, windowOpen={this.config.WindowOpen}");
    }

    protected override void OnStop()
    {
        this.collapsed = false;
        this.loaded = false;
    }

    /// <summary>
    /// 后台 tick（每 500ms）。窗口关闭时也持续运行：
    ///   · 先刷新志愿书元数据（职业/等级/种族，来自 GcArmyData，不依赖窗口）；
    ///   · 再扫描志愿书面板 AtkValues，翻页 / 切换候选时自动读到。
    /// </summary>
    private void OnFrameworkUpdate(IFramework framework)
    {
        // 志愿书元数据：每 1 秒刷新一次（GcArmyData.RecruitMember），
        // 保证窗口关闭时也能发现桌面上新出现的志愿书。
        if (DateTime.UtcNow >= this.nextRecruitMetaScan)
        {
            this.nextRecruitMetaScan = DateTime.UtcNow.AddSeconds(1);
            this.RefreshRecruitMeta();
        }

        // 面板扫描：志愿书面板打开时才有数据；面板没开就一次 GetAddon 早退，不刷日志。
        if (DateTime.UtcNow >= this.nextRecruitScan)
        {
            this.nextRecruitScan = DateTime.UtcNow.AddSeconds(1);
            this.RefreshRecruit();
        }

        // 训练确认框守卫：不管自动训练在不在跑，只要「训练项」窗口在、又弹出了 SelectYesno，就自动点确定
        this.WatchTrainingConfirmDialog();

        // 自动训练 / 自动面试 / 自动派遣状态机
        if (this.autoTraining) this.StepAutoTrain();
        if (this.autoRecruiting) this.StepAutoRecruit();
        if (this.autoDispatching) this.StepAutoDispatch();

        // 任务结算：结算界面出现时自动确认领取
        if (this.config.AutoClaimResult) this.TryClaimExpeditionResult();

        // 目标吉兆监控：命中自动锁定（每 2 秒）
        if (DateTime.UtcNow >= this.nextTraitMonitor)
        {
            this.nextTraitMonitor = DateTime.UtcNow.AddSeconds(2);
            this.MonitorTargetTrait();
        }

        // 成就进度轮询：逐个请求并缓存，读取服务器回传的 ProgressCurrent/ProgressMax
        this.PollAchievementProgress();
    }

    /// <summary>
    /// 轮流请求 6 个分队成就的进度。RequestAchievementProgress 是异步的，
    /// 服务器回传后 Achievement 结构体里的 ProgressCurrent/ProgressMax 会更新；
    /// 我们按「当前请求的成就 id」把回传值缓存下来。
    /// </summary>
    private unsafe void PollAchievementProgress()
    {
        if (DateTime.UtcNow < this.nextAchieveProgressRequest) return;
        this.nextAchieveProgressRequest = DateTime.UtcNow.AddSeconds(1);

        try
        {
            var achievement = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement.Instance();
            if (achievement == null) return;

            // 先读回传缓冲：ProgressAchievementId 标记上一次请求的成就，ProgressCurrent/ProgressMax 是它的进度。
            var lastId = achievement->ProgressAchievementId;
            if (lastId != 0 && this.achieveProgressCache != null)
            {
                var current = achievement->ProgressCurrent;
                var max = achievement->ProgressMax;
                if (max > 0) this.achieveProgressCache[(uint)lastId] = (current, max);
            }

            // 请求下一个成就的进度（轮询）
            var achievements = SquadronAchievements;
            var target = achievements[this.achieveProgressIndex % achievements.Length];
            achievement->RequestAchievementProgress(target.RowId);
            this.achieveProgressIndex++;
        }
        catch { }
    }

    /// <summary>从 GcArmyData 读取志愿书候选的职业/等级/种族/ENpc 元数据，不依赖任何界面。</summary>
    private unsafe void RefreshRecruitMeta()
    {
        try
        {
            var data = GcArmyManager.Instance()->Data;
            if (data == null) return;

            this.recruitEnpcId = data->RecruitENpcResidentId;
            this.recruitClassJob = data->RecruitMember.ClassJob;
            this.recruitLevel = data->RecruitMember.Level;
            this.recruitRace = data->RecruitMember.Race;
        }
        catch { }
    }

    private void MigrateConfig()
    {
        if (this.config.ConfigVersion >= 3) return;

        if (this.config.ConfigVersion < 2)
        {
            if (this.config.ParamIndex <= 0) this.config.ParamIndex = 3;
        }

        // 新字段默认值由属性初始化器提供，无需迁移旧面试字段（旧 WantedGroups/WantedSpecialOnly 已废弃）。
        this.config.ConfigVersion = 3;
    }

    private string T(string key) => OmniLoc.Get(this, key);

    private void ToggleWindow(bool open)
    {
        if (open && !this.loaded) this.Reload();
        this.config.WindowOpen = open;
        if (open && this.collapsed)
        {
            this.collapsed = false;
            this.resizePending = true;
        }
    }

    #endregion

    #region 读取

    private void Reload()
    {
        this.members.Clear();
        this.missions.Clear();
        this.plan = new PlanResult();

        if (!this.ReadSquadron())
        {
            this.loaded = false;
            return;
        }

        this.RefreshRecruit();
        this.ReadMissions();
        this.BuildAllocations();
        this.RebuildMissionCache();
        this.loaded = true;

        DalamudServices.PluginLog.Information(
            $"[LKami9SquadronHelper] reload: members={this.members.Count}, bonus={this.bonus.Physical}/{this.bonus.Mental}/{this.bonus.Tactical}, cap={this.squadCap}, missions={this.missions.Count}");
    }

    private unsafe bool ReadSquadron()
    {
        var manager = GcArmyManager.Instance();
        if (manager == null || manager->Data == null) return false;

        var data = manager->Data;
        this.bonus = new SquadStats(data->BonusPhysical, data->BonusMental, data->BonusTactical);
        this.progress = data->Progress;

        this.recruitEnpcId = data->RecruitENpcResidentId;
        this.recruitClassJob = data->RecruitMember.ClassJob;
        this.recruitLevel = data->RecruitMember.Level;
        this.recruitRace = data->RecruitMember.Race;

        this.squadCap = this.ResolveCap(this.bonus.Total, out this.capDetected);

        var npcSheet = DalamudServices.DataManager.GetExcelSheet<ENpcResident>();
        var jobSheet = DalamudServices.DataManager.GetExcelSheet<ClassJob>();
        var raceSheet = DalamudServices.DataManager.GetExcelSheet<Race>();

        var span = data->Members;
        for (var i = 0; i < span.Length; i++)
        {
            var raw = span[i];
            if (raw.ENpcResidentId == 0) continue;

            var name = string.Format(this.T("Fallback.Member"), i + 1);
            try
            {
                var resolved = npcSheet.GetRowOrDefault(raw.ENpcResidentId);
                if (resolved is not null)
                {
                    var singular = resolved.Value.Singular.ToString();
                    if (!string.IsNullOrWhiteSpace(singular)) name = singular;
                }
            }
            catch { }

            var jobName = raw.ClassJob.ToString();
            try
            {
                var resolved = jobSheet.GetRowOrDefault(raw.ClassJob);
                if (resolved is not null)
                {
                    var fullName = resolved.Value.Name.ToString();
                    if (!string.IsNullOrWhiteSpace(fullName)) jobName = fullName;
                }
            }
            catch { }

            var raceName = string.Empty;
            try
            {
                var resolved = raceSheet.GetRowOrDefault(raw.Race);
                if (resolved is not null) raceName = resolved.Value.Masculine.ToString();
            }
            catch { }

            var flags = raw.Flags;
            this.members.Add(new MemberView
            {
                Index = i,
                EnpcId = raw.ENpcResidentId,
                Name = name,
                JobId = raw.ClassJob,
                JobName = jobName,
                Level = raw.Level,
                Experience = raw.Experience,
                RaceId = raw.Race,
                RaceName = raceName,
                OnMission = (flags & GcArmyMemberFlag.OnSquadronMission) != 0,
                InTraining = (flags & GcArmyMemberFlag.InTraining) != 0,
                IsSpecial = SpecialAppearanceNpcs.Contains(raw.ENpcResidentId),
                Base = this.DeriveBaseStats(raw.ClassJob, raw.Level),
                TraitActiveCond = raw.ActiveTraitCond,
                TraitTier = ((byte*)&raw)[33],
                TraitInactiveCond = raw.InactiveTraitCond,
                TraitActiveId = raw.ActiveTrait,
                TraitInactiveId = raw.InactiveTrait,
                TraitActive = this.BuildTraitText(raw.ActiveTrait, raw.ActiveTraitCond)
                              + TraitTierSuffix(raw.ActiveTrait, ((byte*)&raw)[33]),
                TraitInactive = this.BuildTraitText(raw.InactiveTrait, raw.InactiveTraitCond),
            });
        }

        return this.members.Count > 0;
    }

    /// <summary>
    /// 吉兆文本 = 条件（GcArmyExpeditionTraitCond）+ 效果（GcArmyExpeditionTrait）。
    /// 效果表里 Unknown0 是带 % 占位的模板，实际数值在同行的 10 个字节：
    /// 前 5 个是普通状态各档，后 5 个是强化状态各档（前 5 个全 0 时用后 5 个，如「教材」类）。
    /// </summary>
    private string BuildTraitText(byte traitId, byte condId)
    {
        if (traitId == 0) return string.Empty;

        var effect = string.Empty;
        var values = string.Empty;

        try
        {
            var sheet = DalamudServices.DataManager.GetExcelSheet<GcArmyExpeditionTrait>();
            var row = sheet.GetRowOrDefault(traitId);
            if (row is not null)
            {
                effect = row.Value.Unknown0.ToString();

                var normal = new[] { row.Value.Unknown1, row.Value.Unknown2, row.Value.Unknown3, row.Value.Unknown4, row.Value.Unknown5 };
                var strong = new[] { row.Value.Unknown6, row.Value.Unknown7, row.Value.Unknown8, row.Value.Unknown9, row.Value.Unknown10 };

                var pick = normal.Where(v => v > 0).Distinct().OrderBy(v => v).ToArray();
                if (pick.Length == 0) pick = strong.Where(v => v > 0).Distinct().OrderBy(v => v).ToArray();

                if (pick.Length == 1) values = pick[0].ToString();
                else if (pick.Length > 1) values = pick[0] + "~" + pick[pick.Length - 1];
            }
        }
        catch { }

        if (values.Length > 0 && effect.IndexOf('%') >= 0) effect = effect.Replace("%", values + "%");
        if (string.IsNullOrEmpty(effect)) effect = "#" + traitId;

        var cond = string.Empty;
        if (condId != 0)
        {
            try
            {
                var condSheet = DalamudServices.DataManager.GetExcelSheet<GcArmyExpeditionTraitCond>();
                var condRow = condSheet.GetRowOrDefault(condId);
                if (condRow is not null) cond = condRow.Value.Unknown0.ToString();
            }
            catch { }
        }

        return string.IsNullOrEmpty(cond) ? effect : cond + "｜" + effect;
    }

    /// <summary>
    /// 分队综合能力上限：分队等级 1/2/3 分别对应 200 / 280 / 400。
    /// 客户端结构里没有独立的等级字段，因此按当前分配总量反推；反推不到就取总档 400。
    /// 设置页可手动指定覆盖值。
    /// </summary>
    private int ResolveCap(int currentTotal, out bool detected)
    {
        if (this.config.CapOverride >= 120) { detected = true; return this.config.CapOverride; }

        detected = false;
        try
        {
            var sheet = DalamudServices.DataManager.GetExcelSheet<GcArmyProgress>();
            var cap = 0;

            var byRow = sheet.GetRowOrDefault(this.progress);
            if (byRow is not null) cap = byRow.Value.Unknown1;

            if (cap == 0)
            {
                foreach (var row in sheet)
                {
                    if (row.Unknown0 != this.progress) continue;
                    cap = row.Unknown1;
                    break;
                }
            }

            if (cap > 0) { detected = true; return cap; }
        }
        catch { }

        foreach (var tier in new[] { 120, 200, 280, 400 })
        {
            if (currentTotal == tier) { detected = true; return tier; }
        }

        foreach (var tier in new[] { 120, 200, 280, 400 })
        {
            if (currentTotal <= tier) return tier;
        }

        return 400;
    }

    private void ReadMissions()
    {
        var maxLevel = this.members.Count == 0 ? 1 : this.members.Max(x => (int)x.Level);

        try
        {
            var sheet = DalamudServices.DataManager.GetExcelSheet<GcArmyExpedition>();

            foreach (var row in sheet)
            {
                if (row.RequiredLevel == 0) continue;

                var name = row.Name.ToString();
                if (string.IsNullOrWhiteSpace(name)) name = string.Format(this.T("Fallback.Mission"), row.RowId);

                var requirement = this.ReadRequirement(row);
                if (requirement is null) continue;

                this.missions.Add(new MissionView
                {
                    RowId = row.RowId,
                    Name = name,
                    RequiredLevel = row.RequiredLevel,
                    Seals = row.RequiredSeals,
                    Exp = row.RewardExperience,
                    Requirement = requirement.Value.Stats,
                    PercentBase = row.PercentBase,
                    PercentPhysical = requirement.Value.PercentPhysical,
                    PercentMental = requirement.Value.PercentMental,
                    PercentTactical = requirement.Value.PercentTactical,
                    PercentAll = requirement.Value.PercentAll,
                    RequiredFlag = row.RequiredFlag,
                    LevelOk = maxLevel >= row.RequiredLevel,
                });
            }
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] read missions failed");
        }
    }

    private readonly record struct RequirementPick(
        SquadStats Stats,
        int PercentPhysical,
        int PercentMental,
        int PercentTactical,
        int PercentAll);

    /// <summary>
    /// 取任务的需求值。ExpeditionParams 是按队伍规模分档的数组，默认索引 3（4 人队伍）。
    /// 该集合不暴露长度，按「配置值 → 3 → 0」依次尝试。
    /// </summary>
    private RequirementPick? ReadRequirement(GcArmyExpedition row)
    {
        var preferred = Math.Clamp(this.config.ParamIndex, 0, 7);
        foreach (var index in new[] { preferred, 3, 0 })
        {
            var pick = this.ReadRequirementAt(row, index);
            if (pick is not null) return pick;
        }

        return null;
    }

    /// <summary>按指定参数索引读需求（越界返回 null）。</summary>
    private RequirementPick? ReadRequirementAt(GcArmyExpedition row, int index)
    {
        try
        {
            var entry = row.ExpeditionParams[index];
            return new RequirementPick(
                new SquadStats(entry.RequiredPhysical, entry.RequiredMental, entry.RequiredTactical),
                entry.PercentPhysicalMet,
                entry.PercentMentalMet,
                entry.PercentTacticalMet,
                entry.PercentAllMet);
        }
        catch
        {
            return null;
        }
    }

    #endregion

    #region 能力值模型

    // 队员基础能力值 = 职业比例 × 总量。
    // 总量按「等级 1 为 96，每级 +2」估算——依据是游戏中 38 级合计 170、49 级合计 192 两个实测点。
    // 职业比例来自同一批实测样本的取整拟合，并非官方数据；对不上可在设置页整体校正。
    private static readonly (byte Job, int P, int M, int T)[] JobRatios =
    {
        (1, 60, 15, 25),   // 剑术师
        (3, 60, 15, 25),   // 斧术师
        (2, 50, 20, 30),   // 格斗家
        (4, 23, 15, 62),   // 枪术师
        (5, 23, 15, 62),   // 弓箭手
        (29, 23, 15, 62),  // 双剑师
        (6, 15, 66, 19),   // 幻术师
        (7, 15, 57, 28),   // 咒术师
        (26, 15, 57, 28),  // 秘术师
    };

    private SquadStats DeriveBaseStats(byte jobId, int level)
    {
        if (level <= 0) return new SquadStats(0, 0, 0);

        var total = 96 + (level - 1) * 2 + this.config.BaseCalibration;

        foreach (var ratio in JobRatios)
        {
            if (ratio.Job != jobId) continue;
            return new SquadStats(
                total * ratio.P / 100,
                total * ratio.M / 100,
                total * ratio.T / 100);
        }

        var third = total / 3;
        return new SquadStats(third, third, total - third * 2);
    }

    private static SquadStats CourseDelta(CourseKind kind) => kind switch
    {
        CourseKind.Phys => new SquadStats(40, 0, 0),
        CourseKind.Ment => new SquadStats(0, 40, 0),
        CourseKind.Tact => new SquadStats(0, 0, 40),
        CourseKind.PhysMent => new SquadStats(20, 20, 0),
        CourseKind.PhysTact => new SquadStats(20, 0, 20),
        CourseKind.MentTact => new SquadStats(0, 20, 20),
        _ => new SquadStats(0, 0, 0),
    };

    private string CourseName(CourseKind kind) => this.T(kind switch
    {
        CourseKind.Phys => "Course.Phys",
        CourseKind.Ment => "Course.Ment",
        CourseKind.Tact => "Course.Tact",
        CourseKind.PhysMent => "Course.PhysMent",
        CourseKind.PhysTact => "Course.PhysTact",
        CourseKind.MentTact => "Course.MentTact",
        _ => "Course.Phys",
    });

    private void BuildAllocations()
    {
        this.allocations.Clear();
        var cap = this.squadCap;
        for (var p = 0; p <= cap; p += 20)
        {
            for (var m = 0; m <= cap - p; m += 20)
            {
                this.allocations.Add(new SquadStats(p, m, cap - p - m));
            }
        }
    }

    /// <summary>按当前分配，为每个任务算一次最优 4 人组合与成功率。</summary>
    private void RebuildMissionCache()
    {
        this.missionCache.Clear();
        if (this.members.Count == 0) return;

        foreach (var mission in this.missions)
        {
            var team = this.BestTeam(this.bonus, mission);
            var stats = team.Count > 0
                ? team.Aggregate(this.bonus, (acc, member) => acc + member.Base)
                : this.bonus;

            this.missionCache[mission.RowId] = (team.Select(x => x.Name).ToList(), MetCountOf(mission, stats), stats);
        }
    }

    #endregion

    #region 求解

    private MissionView? TargetMission()
    {
        if (this.config.TargetMissionRowId != 0)
        {
            foreach (var mission in this.missions)
            {
                if (mission.RowId == this.config.TargetMissionRowId) return mission;
            }
        }

        return this.missions
            .Where(x => x.LevelOk)
            .OrderByDescending(x => x.Requirement.Total)
            .FirstOrDefault();
    }

    /// <summary>
    /// 需求达成项数（0..3）。游戏表里的 Percent 字段并不是成功率（实机 6 个随机变体全是 20），
    /// 所以这里只报「达成几项」和「缺口」，不编造百分比。
    /// </summary>
    private static int MetCountOf(MissionView mission, SquadStats stats) => stats.MetCount(mission.Requirement);

    /// <summary>三项里最接近达标的那一项的差值（负数表示差多少）。</summary>
    private static int BestMargin(MissionView mission, SquadStats stats)
    {
        var p = stats.Physical - mission.Requirement.Physical;
        var m = stats.Mental - mission.Requirement.Mental;
        var t = stats.Tactical - mission.Requirement.Tactical;
        return Math.Min(p, Math.Min(m, t));
    }

    private List<MemberView> BestTeam(SquadStats allocation, MissionView mission)
    {
        var pool = this.members.Where(x => !x.OnMission).ToList();
        if (pool.Count < 4) pool = this.members.ToList();
        if (pool.Count == 0) return new List<MemberView>();

        var best = new List<MemberView>();
        var bestScore = int.MinValue;

        foreach (var team in Combinations(pool, Math.Min(4, pool.Count)))
        {
            var stats = team.Aggregate(allocation, (acc, member) => acc + member.Base);
            var score = MetCountOf(mission, stats) * 1000000 + Math.Clamp(BestMargin(mission, stats), -9999, 9999) * 10
                        + Math.Min(stats.Total, 2000);
            if (score <= bestScore) continue;

            bestScore = score;
            best = team.ToList();
        }

        return best;
    }

    /// <summary>
    /// 该任务在「现有 8 名队员 + 上限内任意分配」下最高能到几项达成。
    /// 训练是上限内重分配，队伍总能力有硬上限（4 人基础之和 + 分配上限），
    /// 需求合计超过它就不可能 3/3。
    /// </summary>
    private (int Met, SquadStats Total) BestAchievable(MissionView mission)
    {
        var bestMet = 0;
        var bestTotal = this.bonus;

        if (this.members.Count == 0) return (0, bestTotal);
        if (this.allocations.Count == 0) this.BuildAllocations();

        foreach (var team in Combinations(this.members, Math.Min(4, this.members.Count)))
        {
            var teamList = team.ToList();
            var teamBase = teamList.Aggregate(new SquadStats(0, 0, 0), (acc, member) => acc + EffectiveBase(member, teamList));

            foreach (var allocation in this.allocations)
            {
                var total = teamBase + allocation;
                var met = total.MetCount(mission.Requirement);
                if (met <= bestMet) continue;

                bestMet = met;
                bestTotal = total;
            }
        }

        return (bestMet, bestTotal);
    }

    /// <summary>属性类吉兆的「本档 X%」后缀；非属性吉兆返回空。</summary>
    private static string TraitTierSuffix(byte traitId, byte tier)
        => TraitStatIndex(traitId) < 0 ? string.Empty : $"（本档 {TraitPercent(tier)}%）";

    /// <summary>清除训练进度记录（目标、次数、开始时间）。记录被误计或训练已提前结束时用它。</summary>
    private void ClearTrainProgress()
    {
        this.config.TrainTargetPhysical = 0;
        this.config.TrainTargetMental = 0;
        this.config.TrainTargetTactical = 0;
        this.config.TrainSessionsDone = 0;
        this.config.TrainStartedAtUtcTicks = 0;
        this.autoTrainStatusKey = "AutoTrain.State.Idle";
        this.plan = new PlanResult();
        DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 已清除训练进度记录");
    }

    /// <summary>吉兆档位 → 百分比（实机：10/10/15/15/20）。</summary>
    private static int TraitPercent(int tier) => tier switch
    {
        0 or 1 => 10,
        2 or 3 => 15,
        _ => 20,
    };

    /// <summary>吉兆效果行 1/2/3 = 体能/心智/战术＋%；其它行（经验、教材、金币…）不加属性。</summary>
    private static int TraitStatIndex(byte traitId) => traitId switch
    {
        1 => 0,
        2 => 1,
        3 => 2,
        _ => -1,
    };

    /// <summary>吉兆条件是否在给定的 4 人队伍里成立。</summary>
    private static bool TraitConditionMet(MemberView member, IReadOnlyList<MemberView> team)
    {
        var others = team.Where(x => !ReferenceEquals(x, member)).ToList();
        var race = (int)member.RaceId;
        var job = (int)member.JobId;

        switch (member.TraitActiveCond)
        {
            case 0:
            case 1:
            case 2:
                return true;
            case 3:
                return member.Level >= 50;
            case >= 4 and <= 9:
                return others.Any(x => x.RaceId == member.TraitActiveCond - 3);
            case 10:
                return others.Any(x => x.JobId == 1);
            case 11:
                return others.Any(x => x.JobId == 3);
            case 12:
                return others.Any(x => x.JobId == 5);
            case 13:
                return others.Any(x => x.JobId == 4);
            case 14:
                return others.Any(x => x.JobId == 29);
            case 15:
                return others.Any(x => x.JobId == 2);
            case 16:
                return others.Any(x => x.JobId == 6);
            case 17:
                return others.Any(x => x.JobId == 7);
            case 18:
                return others.Any(x => x.JobId == 26);
            case 19:
                return others.Any(x => x.RaceId == race);
            case 20:
                return others.Any(x => x.RaceId != race);
            case 21:
                return others.Any(x => x.JobId == job);
            case 22:
                return others.Any(x => x.JobId != job);
            case 23:
                return others.Select(x => x.RaceId).Distinct().Count() == others.Count
                       && others.All(x => x.RaceId != race);
            case 24:
                return others.Select(x => x.JobId).Distinct().Count() == others.Count
                       && others.All(x => x.JobId != job);
            case 25:
                return team.Count(x => x.RaceId == race) >= 3;
            case 26:
                return team.Count(x => x.JobId == job) >= 3;
            default:
                return false;
        }
    }

    /// <summary>队员在该队伍里的实际基础值（把生效的吉兆百分比算进去）。</summary>
    private static SquadStats EffectiveBase(MemberView member, IReadOnlyList<MemberView> team)
    {
        var stat = TraitStatIndex(member.TraitActiveId);
        if (stat < 0 || !TraitConditionMet(member, team)) return member.Base;

        var percent = TraitPercent(member.TraitTier);
        var physical = member.Base.Physical;
        var mental = member.Base.Mental;
        var tactical = member.Base.Tactical;

        switch (stat)
        {
            case 0: physical = physical * (100 + percent) / 100; break;
            case 1: mental = mental * (100 + percent) / 100; break;
            case 2: tactical = tactical * (100 + percent) / 100; break;
        }

        return new SquadStats(physical, mental, tactical);
    }

    /// <summary>4 人基础值之和 + 分配上限 = 队伍总能力的硬上限。</summary>
    private int MaxTeamTotal()
    {
        var best = 0;
        foreach (var team in Combinations(this.members, Math.Min(4, this.members.Count)))
        {
            var list = team.ToList();
            best = Math.Max(best, list.Sum(x => EffectiveBase(x, list).Total) + this.squadCap);
        }

        return best;
    }

    private static IEnumerable<IEnumerable<T>> Combinations<T>(IReadOnlyList<T> source, int length)
    {
        if (length <= 0) yield break;
        if (length >= source.Count)
        {
            yield return source;
            yield break;
        }

        var indices = Enumerable.Range(0, length).ToArray();
        while (true)
        {
            yield return indices.Select(i => source[i]);

            var position = length - 1;
            while (position >= 0 && indices[position] == source.Count - length + position) position--;
            if (position < 0) yield break;

            indices[position]++;
            for (var i = position + 1; i < length; i++) indices[i] = indices[i - 1] + 1;
        }
    }

    /// <summary>
    /// 求解：在分队上限内枚举所有 20 点步长的分配，对每个分配取最优 4 人组合，
    /// 选成功率最高的一档，再算出从当前分配走到目标分配的课程顺序。
    /// </summary>
    private void Solve()
    {
        this.plan = new PlanResult();

        var mission = this.TargetMission();
        if (mission is null)
        {
            this.plan.Message = this.T("Status.NoMission");
            return;
        }

        if (this.allocations.Count == 0) this.BuildAllocations();

        var bestScore = int.MinValue;
        var bestAllocation = this.bonus;
        var bestTeam = new List<MemberView>();

        foreach (var allocation in this.allocations)
        {
            var pool = this.members.Where(x => !x.OnMission).ToList();
            if (pool.Count < 4) pool = this.members.ToList();
            if (pool.Count == 0) continue;

            foreach (var team in Combinations(pool, Math.Min(4, pool.Count)))
            {
                var teamList = team.ToList();
                var stats = teamList.Aggregate(allocation, (acc, member) => acc + EffectiveBase(member, teamList));
                var met = MetCountOf(mission, stats);
                var score = met * 100000 + Math.Clamp(BestMargin(mission, stats), -9999, 9999) * 10 + Math.Min(stats.Total, 5000);
                if (score <= bestScore) continue;

                bestScore = score;
                bestAllocation = allocation;
                bestTeam = team.ToList();
            }
        }

        if (bestTeam.Count == 0)
        {
            this.plan.Message = this.T("Status.SolveFailed");
            return;
        }

        var finalStats = bestTeam.Aggregate(bestAllocation, (acc, member) => acc + EffectiveBase(member, bestTeam));

        var courses = this.PlanCourses(this.bonus, bestAllocation, out var predicted);

        this.config.TrainTargetPhysical = bestAllocation.Physical;
        this.config.TrainTargetMental = bestAllocation.Mental;
        this.config.TrainTargetTactical = bestAllocation.Tactical;

        this.plan = new PlanResult
        {
            Ok = true,
            Target = bestAllocation,
            Predicted = predicted,
            MetCount = MetCountOf(mission, finalStats),
            SessionsNeeded = courses.Count,
            Courses = courses,
            Team = bestTeam.Select(x => x.Name).ToList(),
            TeamFinal = finalStats,
            Message = string.Format(this.T("Status.PlanTarget"), mission.Name,
                mission.Requirement.Physical, mission.Requirement.Mental, mission.Requirement.Tactical),
        };

        DalamudServices.PluginLog.Information(
            $"[LKami9SquadronHelper] plan: target={bestAllocation.Physical}/{bestAllocation.Mental}/{bestAllocation.Tactical}, met={this.plan.MetCount}/3, courses={courses.Count}");
    }

    /// <summary>
    /// 从当前分配走到目标分配。每次课程按 +40 或 +20/+20 推进；
    /// 达到上限后游戏会把多出来的点从其它项扣掉，所以这里只算方向，末值标为预期。
    /// </summary>
    private static readonly CourseKind[] AllCourses =
    {
        CourseKind.Phys, CourseKind.Ment, CourseKind.Tact,
        CourseKind.PhysMent, CourseKind.PhysTact, CourseKind.MentTact,
    };

    /// <summary>
    /// 一次训练后的分配，规则取自 SquadronPlanner：
    /// 超出上限的部分由「本课程没有提升的能力」按 20 一次补足；某一项扣不动就轮到下一项；补不平则这次不可行。
    /// （ffxivsquadron.com 与 cycleapple 的计算器都是这个规则，游戏内未逐项验证。）
    /// </summary>
    private SquadStats? ApplyCourse(SquadStats pool, CourseKind kind)
    {
        var gain = CourseDelta(kind);
        var physical = pool.Physical + gain.Physical;
        var mental = pool.Mental + gain.Mental;
        var tactical = pool.Tactical + gain.Tactical;

        var owed = physical + mental + tactical - this.squadCap;
        var guard = 0;
        while (owed > 0 && guard++ < 64)
        {
            var paid = false;
            if (gain.Physical == 0 && physical >= 20) { physical -= 20; owed -= 20; paid = true; }
            if (owed > 0 && gain.Mental == 0 && mental >= 20) { mental -= 20; owed -= 20; paid = true; }
            if (owed > 0 && gain.Tactical == 0 && tactical >= 20) { tactical -= 20; owed -= 20; paid = true; }
            if (!paid) return null;
        }

        if (owed > 0 || physical < 0 || mental < 0 || tactical < 0) return null;
        return new SquadStats(physical, mental, tactical);
    }

    /// <summary>
    /// 从当前分配 BFS 到目标分配，返回最短课程序列（模拟游戏的实际扣减，不是简单相加）。
    /// 找不到完全一致时返回最接近的一次。
    /// </summary>
    private List<CourseKind> PlanCourses(SquadStats from, SquadStats to, out SquadStats predicted)
    {
        const int maxSessions = 9;

        var seen = new HashSet<(int, int, int)> { (from.Physical, from.Mental, from.Tactical) };
        var queue = new Queue<(SquadStats Pool, List<CourseKind> Path)>();
        queue.Enqueue((from, new List<CourseKind>()));

        var best = from;
        var bestPath = new List<CourseKind>();

        while (queue.Count > 0)
        {
            var (pool, path) = queue.Dequeue();
            var distance = pool.Distance(to);

            if (distance < best.Distance(to)
                || (distance == best.Distance(to) && path.Count < bestPath.Count))
            {
                best = pool;
                bestPath = path;
            }

            if (distance == 0)
            {
                predicted = pool;
                return path;
            }

            if (path.Count >= maxSessions) continue;

            foreach (var kind in AllCourses)
            {
                var next = this.ApplyCourse(pool, kind);
                if (next is null) continue;
                if (!seen.Add((next.Value.Physical, next.Value.Mental, next.Value.Tactical))) continue;

                queue.Enqueue((next.Value, new List<CourseKind>(path) { kind }));
            }
        }

        predicted = best;
        return bestPath;
    }

    private string JobGroupKey(byte jobId) => jobId switch
    {
        1 or 3 => "Group.Tank",
        6 => "Group.Healer",
        2 or 4 or 29 => "Group.Melee",
        5 => "Group.Ranged",
        7 or 26 => "Group.Caster",
        _ => "Group.Other",
    };

    /// <summary>种族 → 本地化词条 key。</summary>
    private static string RaceKey(RecruitRace race) => race switch
    {
        RecruitRace.Hyur => "Race.Hyur",
        RecruitRace.Elezen => "Race.Elezen",
        RecruitRace.Lalafell => "Race.Lalafell",
        RecruitRace.Miqote => "Race.Miqote",
        RecruitRace.Roegadyn => "Race.Roegadyn",
        RecruitRace.AuRa => "Race.AuRa",
        _ => "Race.Hyur",
    };

    /// <summary>按名字取一个已加载界面（不依赖 IGameGui）。</summary>
    private unsafe AtkUnitBase* FindAddon(params string[] names)
    {
        var mgr = RaptureAtkUnitManager.Instance();
        if (mgr == null) return null;

        foreach (var entry in mgr->AllLoadedUnitsList.Entries)
        {
            var unit = entry.Value;
            if (unit == null) continue;

            var current = unit->NameString.ToString();
            foreach (var name in names)
            {
                if (string.Equals(current, name, StringComparison.OrdinalIgnoreCase)) return unit;
            }
        }

        return null;
    }

    /// <summary>
    /// 打开一个 GcArmy 相关的游戏界面（全自动：不依赖玩家手动点击）。
    /// 通过 AgentModule 取对应 AgentId 的 AgentInterface 并 Show()。
    /// </summary>
    private unsafe bool OpenArmyAgent(AgentId agentId, string label)
    {
        try
        {
            var agent = AgentModule.Instance()->GetAgentByInternalId(agentId);
            if (agent == null)
            {
                DalamudServices.PluginLog.Warning($"[LKami9SquadronHelper] 打开 {label} 失败：Agent 不存在");
                return false;
            }

            agent->Show();
            DalamudServices.PluginLog.Information($"[LKami9SquadronHelper] 已请求打开 {label}（AgentId={agentId}）");
            return true;
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, $"[LKami9SquadronHelper] 打开 {label} 异常");
            return false;
        }
    }

    /// <summary>
    /// 志愿书候选。数据全部来自志愿书面板 GcArmyMenberProfile（官方拼写就是 Menber）的 AtkValues：
    /// [1]=姓名 [2]="敖龙族 ♀" [5]="弓箭手" [6]="54级" [7]="0/60000"
    /// [8][9][10]=体能/心智/战术 [13]=入队理由 [15..17]=面试/不采用/稍后再定。
    /// GcArmyData.RecruitMember 只有职业/等级/种族，RecruitENpcResidentId 恒为 0，
    /// 所以「目标名单」按姓名到 60 人档案里反查 ENpcResidentId。
    /// </summary>
    private unsafe void RefreshRecruit()
    {
        this.recruitFromAddon = false;
        this.recruitPresent = false;
        this.recruitName = string.Empty;
        this.recruitJobName = string.Empty;
        this.recruitRaceText = string.Empty;
        this.recruitGenderText = string.Empty;
        this.recruitExpText = string.Empty;
        this.recruitReasonText = string.Empty;
        this.recruitStats = new SquadStats(0, 0, 0);

        var unit = this.FindAddon("GcArmyMenberProfile", "GcArmyMemberProfile");
        if (unit == null || !unit->IsVisible) return;

        this.recruitPresent = true;
        if (unit->AtkValuesCount < 11) return;

        var name = AtkStr(unit, 1).Trim();
        if (name.Length > 0 && name.Length <= 16 && name.IndexOf('/') < 0) this.recruitName = name;

        this.recruitRaceText = AtkStr(unit, 2).Trim();
        this.recruitJobName = AtkStr(unit, 5).Trim();
        this.recruitExpText = AtkStr(unit, 7).Trim();
        this.recruitReasonText = AtkStr(unit, 13).Trim();

        if (TryParseLeadingInt(AtkStr(unit, 6), out var level) && level > 0 && level < 100)
            this.recruitLevel = (byte)level;

        var physical = AtkInt(unit, 8);
        var mental = AtkInt(unit, 9);
        var tactical = AtkInt(unit, 10);
        if (physical > 0 && mental >= 0 && tactical >= 0
            && physical < 400 && mental < 400 && tactical < 400)
        {
            this.recruitStats = new SquadStats(physical, mental, tactical);
        }

        // [2] 形如「敖龙族 ♀」：补性别文本
        if (this.recruitRaceText.Contains('♀')) this.recruitGenderText = this.T("Recruit.Build.Female");
        else if (this.recruitRaceText.Contains('♂')) this.recruitGenderText = this.T("Recruit.Build.Male");

        // RecruitENpcResidentId 恒为 0：按姓名反查 60 人档案，否则目标名单永远匹配不上
        var entry = LookupRecruitByName(this.recruitName);
        if (entry is not null) this.recruitEnpcId = entry.EnpcId;

        if (this.recruitClassJob == 0)
        {
            var jobId = this.ResolveJobIdByName(this.recruitJobName);
            if (jobId != 0) this.recruitClassJob = jobId;
        }

        this.recruitFromAddon = true;

        if (!string.Equals(this.recruitLastLogged, this.recruitName, StringComparison.Ordinal))
        {
            this.recruitLastLogged = this.recruitName;
            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 志愿书：{this.recruitName} {this.recruitJobName} {this.recruitLevel}级 " +
                $"种族{this.recruitRace} 能力{this.recruitStats.Physical}/{this.recruitStats.Mental}/{this.recruitStats.Tactical} enpc={this.recruitEnpcId}");
        }
    }

    private string EvaluateRecruit(out bool recommend)
    {
        recommend = false;

        if (!this.recruitPresent) return this.T("Recruit.None");

        var entry = LookupRecruitByName(this.recruitName) ?? LookupRecruit(this.recruitEnpcId);

        var jobName = this.recruitJobName.Length > 0 ? this.recruitJobName : this.recruitClassJob.ToString();
        if (this.recruitJobName.Length == 0)
        {
            try
            {
                var jobSheet = DalamudServices.DataManager.GetExcelSheet<ClassJob>();
                var resolved = jobSheet.GetRowOrDefault(this.recruitClassJob);
                if (resolved is not null)
                {
                    var fullName = resolved.Value.Name.ToString();
                    if (!string.IsNullOrWhiteSpace(fullName)) jobName = fullName;
                }
            }
            catch { }
        }

        var name = entry?.Name
            ?? (this.recruitFromAddon && this.recruitName.Length > 0
                ? this.recruitName
                : this.T("Fallback.Recruit"));

        var raceName = entry is not null ? this.T(RaceKey(entry.Race)) : this.recruitRaceText;
        var genderText = entry is not null
            ? (entry.Gender == RecruitGender.Female ? this.T("Recruit.Build.Female") : this.T("Recruit.Build.Male"))
            : this.recruitGenderText;

        var reasons = new List<string>();
        var score = 0;

        var hasTargets = this.config.TargetRecruits is { Count: > 0 };

        // ── 用户目标优先 ──
        if (hasTargets)
        {
            var isTarget = this.config.TargetRecruits.Contains(this.recruitEnpcId);

            if (isTarget)
            {
                score += 100;
                reasons.Add(string.Format(this.T("Recruit.Reason.WantedTarget"), name));
            }
            else
            {
                score -= 100;
                reasons.Add(string.Format(this.T("Recruit.Reason.NotTarget"), name));
            }

            recommend = score >= 50;
        }
        else
        {
            // 无目标时沿用自动评分（阵容缺口 / 种族多样性 / 等级）。
            if (this.members.Count < 8)
            {
                score += 40;
                reasons.Add(string.Format(this.T("Recruit.Reason.Fill"), this.members.Count, 8 - this.members.Count));
            }

            var groupKey = this.JobGroupKey(this.recruitClassJob);
            var groupName = this.T(groupKey);
            var existing = this.members.Select(x => this.JobGroupKey(x.JobId)).ToList();

            if (!existing.Contains(groupKey))
            {
                score += 25;
                reasons.Add(string.Format(this.T("Recruit.Reason.NewGroup"), groupName));
            }
            else
            {
                var sameGroup = existing.Count(x => x == groupKey);
                if (sameGroup >= 3)
                {
                    score -= 15;
                    reasons.Add(string.Format(this.T("Recruit.Reason.ManyGroup"), sameGroup, groupName));
                }
            }

            if (!string.IsNullOrWhiteSpace(raceName) && this.members.All(x => x.RaceId != this.recruitRace))
            {
                score += 8;
                reasons.Add(string.Format(this.T("Recruit.Reason.NewRace"), raceName));
            }

            if (this.members.Count > 0)
            {
                var average = this.members.Average(x => (double)x.Level);
                if (this.recruitLevel >= average)
                {
                    score += 10;
                    reasons.Add(string.Format(this.T("Recruit.Reason.LevelHigh"), this.recruitLevel, average.ToString("0.#")));
                }
                else
                {
                    reasons.Add(string.Format(this.T("Recruit.Reason.LevelLow"), this.recruitLevel, average.ToString("0.#")));
                }
            }

            recommend = score >= 25;
        }

        // ── 替换决策（仅建议层面）：满员且录取时，提示会替换哪个未锁定成员 ──
        string? replaceHint = null;
        if (recommend && this.members.Count >= 8 && this.config.AutoReplace)
        {
            var victim = this.members
                .Where(m => !this.config.LockedMembers.Contains(m.EnpcId))
                .OrderBy(m => m.Level)
                .FirstOrDefault();
            if (victim is not null)
                replaceHint = string.Format(this.T("Recruit.Reason.Replace"), victim.Name);
            else
            {
                recommend = false;
                reasons.Add(this.T("Recruit.Reason.NoSlot"));
            }
        }

        var specialTag = entry is { IsSpecial: true } ? this.T("Special.Mark") : string.Empty;
        var header = $"{name}{specialTag}　{jobName}（{raceName}·{genderText}）　{this.recruitLevel} 级";
        if (this.recruitExpText.Length > 0) header += $"　经验 {this.recruitExpText}";
        if (this.recruitFromAddon && this.recruitStats.Total > 0)
        {
            header += "\n" + string.Format(this.T("Recruit.Stats"),
                          this.recruitStats.Physical, this.recruitStats.Mental, this.recruitStats.Tactical)
                      + this.T("Recruit.SourceAddon");
        }
        var verdict = recommend ? this.T("Recruit.Accept") : this.T("Recruit.Decline");
        if (replaceHint is not null) reasons.Add(replaceHint);

        return header + "\n" + verdict + "\n"
               + string.Format(this.T("Recruit.Score"), score) + "\n"
               + string.Join("\n", reasons.Select(x => "· " + x));
    }

    /// <summary>吉兆效果文本（用于提示）。</summary>
    private string TraitEffectText(uint traitId)
    {
        try
        {
            var sheet = DalamudServices.DataManager.GetExcelSheet<GcArmyExpeditionTrait>();
            var row = sheet.GetRowOrDefault(traitId);
            if (row is not null)
            {
                var text = row.Value.Unknown0.ToString();
                if (!string.IsNullOrWhiteSpace(text)) return text;
            }
        }
        catch { }
        return "#" + traitId;
    }

    #endregion

    #region 界面

    private static Vector4 Opaque(Vector4 color) => color with { W = 1f };

    private void DrawWindow()
    {
        try
        {
            this.DrawWindowCore();
        }
        catch (Exception ex)
        {
            if (this.drawErrorLogged) return;
            this.drawErrorLogged = true;
            DalamudServices.PluginLog.Error(ex, "[LKami9SquadronHelper] window draw failed");
        }
    }

    private void DrawWindowCore()
    {
        if (!this.config.WindowOpen) return;

        var viewport = ImGui.GetMainViewport();
        var open = this.config.WindowOpen;

        var targetSize = this.collapsed
            ? new Vector2(OmniTheme.Scale(460f), OmniTheme.TitleBarHeight() + OmniTheme.Scale(14f))
            : OmniTheme.ClampWindowSize(this.expandedSize);

        // 折叠时必须放开最小高度，否则 240px 的下限会把标题栏撑成一大块空白
        var minSize = this.collapsed
            ? new Vector2(OmniTheme.Scale(320f), targetSize.Y)
            : OmniTheme.MainWindowMinSize();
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
            var dockPos = this.ComputeDockedPosition(omni, targetSize);
            OmniWindowChrome.SetNextWindowPosition(WindowId, dockPos);
            ImGui.SetNextWindowPos(dockPos, ImGuiCond.Always);
        }
        else
        {
            ImGui.SetNextWindowPos(
                OmniTheme.ClampWindowPosition(viewport.WorkPos + viewport.WorkSize - targetSize, targetSize),
                ImGuiCond.FirstUseEver);
        }

        var self = ImGuiWindowPtr.Null;

        using var style = new OmniStyleScope();
        PushOmniStyle(style);

        this.omniFont ??= Fonts.GetUIFont();
        IDisposable? fontScope = this.omniFont is { Available: true } ? this.omniFont.Push() : null;

        try
        {
            if (ImGui.Begin(WindowId, ref open,
                    ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse |
                    ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoScrollbar |
                    ImGuiWindowFlags.NoBringToFrontOnFocus))
            {
                self = ImGuiP.GetCurrentWindow();

                var framePos = ImGui.GetWindowPos();
                var frameSize = ImGui.GetWindowSize();
                this.lastPos = framePos;
                var tokens = OmniTheme.Tokens;
                var radius = OmniTheme.Scale(tokens.BorderRadius);
                var draw = ImGui.GetWindowDrawList();

                draw.AddRectFilled(framePos, framePos + frameSize, ImGui.GetColorU32(Opaque(tokens.Background)), radius);

                var chrome = OmniWindowChrome.Draw(
                    framePos, frameSize, this.collapsed,
                    this.T("Title"), CollapseId, CloseId, true);

                if (this.config.DockToOmni)
                {
                    var titleHeight = OmniTheme.TitleBarHeight();
                    var inTitle = ImGui.IsWindowHovered() && ImGui.GetIO().MousePos.Y < framePos.Y + titleHeight;
                    if (inTitle && ImGui.IsMouseDragging(ImGuiMouseButton.Left, OmniTheme.Scale(3f)))
                        this.config.DockToOmni = false;
                }

                if (chrome.CloseClicked)
                {
                    this.config.WindowOpen = false;
                    this.collapsed = false;
                    this.resizePending = true;
                }

                if (chrome.ToggleCollapse)
                {
                    if (this.collapsed)
                    {
                        this.collapsed = false;
                        this.resizePending = true;
                    }
                    else
                    {
                        this.expandedSize = frameSize;
                        this.collapsed = true;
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
                        ImGui.SetCursorScreenPos(contentPos);
                        ImGui.BeginChild(ContentId, contentSize, false, ImGuiWindowFlags.None);
                        ImGui.GetWindowDrawList().AddRectFilled(
                            ImGui.GetWindowPos(), ImGui.GetWindowPos() + ImGui.GetWindowSize(),
                            ImGui.GetColorU32(Opaque(PanelColor(tokens))), radius);

                        this.DrawContent();
                        ImGui.EndChild();
                    }
                }
            }

            ImGui.End();
        }
        finally
        {
            fontScope?.Dispose();
        }

        if (!self.IsNull && this.config.DockToOmni && !omni.IsNull)
            ImGuiP.BringWindowToDisplayBehind(self, omni);

        if (!open) this.config.WindowOpen = false;
    }

    private static Vector4 PanelColor(ThemeTokens tokens) =>
        Vector4.Lerp(tokens.Background, tokens.Surface, 0.35f);

    private unsafe Vector2 ComputeDockedPosition(ImGuiWindowPtr omni, Vector2 mySize)
    {
        var viewport = ImGui.GetMainViewport();
        var gap = OmniTheme.Scale(12f);
        var fallback = OmniTheme.ClampWindowPosition(
            viewport.WorkPos + viewport.WorkSize - mySize - new Vector2(gap, gap), mySize);

        if (omni.IsNull) return fallback;

        var omniPos = omni.Handle->Pos;
        var omniSize = omni.Handle->Size;

        var candidates = new[]
        {
            new Vector2(omniPos.X + omniSize.X + gap, omniPos.Y),
            new Vector2(omniPos.X - mySize.X - gap, omniPos.Y),
            new Vector2(omniPos.X, omniPos.Y + omniSize.Y + gap),
        };

        foreach (var candidate in candidates)
        {
            var clamped = OmniTheme.ClampWindowPosition(candidate, mySize);
            if (MathF.Abs(clamped.X - candidate.X) < 1f &&
                MathF.Abs(clamped.Y - candidate.Y) < 1f &&
                !Overlaps(clamped, mySize, omniPos, omniSize))
                return clamped;
        }

        return fallback;
    }

    private static bool Overlaps(Vector2 aPos, Vector2 aSize, Vector2 bPos, Vector2 bSize) =>
        aPos.X < bPos.X + bSize.X && aPos.X + aSize.X > bPos.X &&
        aPos.Y < bPos.Y + bSize.Y && aPos.Y + aSize.Y > bPos.Y;

    private static unsafe ImGuiWindowPtr FindOmniMainWindow()
    {
        var window = ImGuiP.FindWindowByName("###OmniToolboxMainWindow");
        if (!window.IsNull) return window;
        return ImGuiP.FindWindowByName("###OmniToolbox");
    }

    /// <summary>Omni 外观作用域：自计数 push，Dispose 按计数 pop。</summary>
    private sealed class OmniStyleScope : IDisposable
    {
        private int colors;
        private int vars;

        public void Color(ImGuiCol index, Vector4 color)
        {
            ImGui.PushStyleColor(index, color);
            this.colors++;
        }

        public void Var(ImGuiStyleVar kind, Vector2 value)
        {
            ImGui.PushStyleVar(kind, value);
            this.vars++;
        }

        public void Var(ImGuiStyleVar kind, float value)
        {
            ImGui.PushStyleVar(kind, value);
            this.vars++;
        }

        public void Dispose()
        {
            if (this.vars > 0) ImGui.PopStyleVar(this.vars);
            if (this.colors > 0) ImGui.PopStyleColor(this.colors);
            this.vars = 0;
            this.colors = 0;
        }
    }

    private static void PushOmniStyle(OmniStyleScope style)
    {
        var t = OmniTheme.Tokens;

        var textDisabled = t.Text with { W = t.Text.W * 0.55f };

        style.Color(ImGuiCol.WindowBg, Opaque(t.Background));
        style.Color(ImGuiCol.ChildBg, Vector4.Zero);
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
        style.Color(ImGuiCol.ScrollbarBg, Opaque(t.Background));
        style.Color(ImGuiCol.ScrollbarGrab, t.Secondary);
        style.Color(ImGuiCol.ScrollbarGrabHovered, OmniTheme.HoverBackground);
        style.Color(ImGuiCol.ScrollbarGrabActive, t.Accent);
        style.Color(ImGuiCol.CheckMark, t.Success);
        style.Color(ImGuiCol.SliderGrab, t.Secondary);
        style.Color(ImGuiCol.SliderGrabActive, t.Accent);
        style.Color(ImGuiCol.Separator, t.Border);
        style.Color(ImGuiCol.PlotHistogram, t.Accent);

        style.Var(ImGuiStyleVar.WindowPadding, new Vector2(0f, 0f));
        style.Var(ImGuiStyleVar.WindowRounding, OmniTheme.Scale(t.BorderRadius));
        style.Var(ImGuiStyleVar.ChildRounding, OmniTheme.Scale(t.BorderRadius));
        style.Var(ImGuiStyleVar.FrameRounding, OmniTheme.Scale(t.ButtonRadius));
        style.Var(ImGuiStyleVar.PopupRounding, OmniTheme.Scale(t.BorderRadius));
        style.Var(ImGuiStyleVar.GrabRounding, OmniTheme.Scale(t.ButtonRadius));
        style.Var(ImGuiStyleVar.TabRounding, OmniTheme.Scale(t.ButtonRadius));
        style.Var(ImGuiStyleVar.ItemSpacing, t.ItemSpacing);
    }

    private void DrawContent()
    {
        ImGui.Indent(OmniTheme.WindowInset());
        ImGui.Spacing();

        this.DrawToolbar();
        ImGui.Separator();

        if (ImGui.BeginTabBar("###LKami9SquadronTabs"))
        {
            if (this.BeginTab(this.T("Tab.Overview"), 0))
            {
                this.DrawOverviewTab();
                ImGui.EndTabItem();
            }

            if (this.BeginTab(this.T("Tab.Training"), 1))
            {
                this.DrawTrainingTab();
                ImGui.EndTabItem();
            }

            if (this.BeginTab(this.T("Tab.Missions"), 2))
            {
                this.DrawMissionTab();
                ImGui.EndTabItem();
            }

            if (this.BeginTab(this.T("Tab.Recruit"), 3))
            {
                this.DrawRecruitTab();
                ImGui.EndTabItem();
            }

            if (this.BeginTab(this.T("Tab.Traits"), 4))
            {
                this.DrawTraitTab();
                ImGui.EndTabItem();
            }

            if (this.BeginTab(this.T("Tab.Achievements"), 5))
            {
                this.DrawAchievementsTab();
                ImGui.EndTabItem();
            }

            if (this.BeginTab(this.T("Tab.Settings"), 6))
            {
                this.DrawSettingsTab();
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();

            if (this.activeTab >= 0) this.activeTab = -1;
        }

        ImGui.Spacing();
        if (!this.loaded) ImGui.TextDisabled(this.T("Status.NotReady"));
        ImGui.Unindent(OmniTheme.WindowInset());
    }

    private bool BeginTab(string label, int index) =>
        ImGui.BeginTabItem(label, this.activeTab == index ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None);

    private void DrawToolbar()
    {
        var tokens = OmniTheme.Tokens;

        if (OmniControls.SmallButton(this.T("Btn.Reload"), false)) this.Reload();

        ImGui.SameLine();
        if (OmniControls.SmallButton(this.T("Btn.Solve"), false))
        {
            if (!this.loaded) this.Reload();
            this.Solve();
            this.activeTab = 1;
        }

        ImGui.SameLine();
        ImGui.TextColored(tokens.Text with { W = 0.6f }, this.T("Hint.InBarracks"));
    }

    private void DrawOverviewTab()
    {
        var tokens = OmniTheme.Tokens;

        ImGui.Spacing();
        ImGui.TextColored(tokens.Accent, this.T("Label.Capability"));

        var total = this.bonus.Total;
        ImGui.Text(string.Format(this.T("Label.CapabilityLine"),
            this.bonus.Physical, this.bonus.Mental, this.bonus.Tactical));

        var totalText = string.Format(this.T("Label.CapabilityTotal"), total, this.squadCap);
        ImGui.TextDisabled(this.capDetected ? totalText : totalText + "（" + this.T("Hint.CapUnknown") + "）");

        var ratio = this.squadCap > 0 ? Math.Clamp(total / (float)this.squadCap, 0f, 1f) : 0f;
        ImGui.ProgressBar(ratio, new Vector2(-1, OmniTheme.Scale(14f)), string.Empty);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(tokens.Accent, this.T("Label.Members"));
        ImGui.Spacing();

        if (!ImGui.BeginTable("###SquadronMembers", 7,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;

        ImGui.TableSetupColumn(this.T("Col.Position"), ImGuiTableColumnFlags.WidthFixed, 44f);
        ImGui.TableSetupColumn(this.T("Col.Name"));
        ImGui.TableSetupColumn(this.T("Col.Job"), ImGuiTableColumnFlags.WidthFixed, 70f);
        ImGui.TableSetupColumn(this.T("Col.Level"), ImGuiTableColumnFlags.WidthFixed, 50f);
        ImGui.TableSetupColumn(this.T("Col.Base"));
        ImGui.TableSetupColumn(this.T("Col.Status"));
        ImGui.TableSetupColumn(this.T("Col.Trait"));
        ImGui.TableHeadersRow();

        foreach (var member in this.members)
        {
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.TextUnformatted((member.Index + 1).ToString());

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(member.Name);
            if (member.IsSpecial)
            {
                ImGui.SameLine();
                var markColor = tokens.Warning;
                ImGui.PushStyleColor(ImGuiCol.Text, markColor);
                ImGui.TextUnformatted(this.T("Special.Mark"));
                ImGui.PopStyleColor();
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(this.T("Special.Tooltip"));
            }

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(member.JobName);

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(member.Level.ToString());

            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{member.Base.Physical} / {member.Base.Mental} / {member.Base.Tactical}");

            ImGui.TableNextColumn();
            if (member.OnMission) ImGui.TextColored(tokens.Warning, this.T("Status.OnMission"));
            else if (member.InTraining) ImGui.TextColored(tokens.Warning, this.T("Status.InTraining"));
            else ImGui.TextDisabled(this.T("Status.Idle"));

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(string.IsNullOrEmpty(member.TraitActive) ? "—" : member.TraitActive);
        }

        ImGui.EndTable();
    }

    private void DrawTrainingTab()
    {
        var tokens = OmniTheme.Tokens;

        ImGui.Spacing();
        this.DrawMissionSelector();
        ImGui.Spacing();

        if (ImGui.Button(this.T("Btn.Solve"), new Vector2(OmniTheme.Scale(180f), OmniTheme.Scale(30f))))
        {
            if (!this.loaded) this.Reload();
            this.Solve();
        }

        ImGui.SameLine();
        ImGui.TextDisabled(this.T("Hint.SolveStep"));

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (!this.plan.Ok)
        {
            ImGui.TextWrapped(this.plan.Message.Length > 0 ? this.plan.Message : this.T("Status.NotSolved"));
            ImGui.Spacing();
            ImGui.TextDisabled(this.T("Hint.TrainingTotal"));
            return;
        }

        ImGui.TextWrapped(this.plan.Message);
        ImGui.Spacing();

        ImGui.TextColored(tokens.Accent, this.T("Label.Target"));
        ImGui.Text(string.Format(this.T("Label.CapabilityLine"),
            this.plan.Target.Physical, this.plan.Target.Mental, this.plan.Target.Tactical));
        ImGui.TextDisabled(string.Format(this.T("Hint.Predicted"),
            this.plan.Predicted.Physical, this.plan.Predicted.Mental, this.plan.Predicted.Tactical));

        var targetMission = this.TargetMission();
        if (targetMission is not null)
        {
            var achievable = this.BestAchievable(targetMission);
            ImGui.TextDisabled(string.Format(this.T("Train.Achievable"),
                achievable.Met,
                targetMission.Requirement.Total,
                this.MaxTeamTotal()));
        }

        ImGui.Spacing();
        ImGui.TextColored(tokens.Accent, this.T("Label.Team"));
        ImGui.TextUnformatted(string.Join("　", this.plan.Team));
        ImGui.TextDisabled(string.Format(this.T("Label.TeamTotal"),
            this.plan.TeamFinal.Physical, this.plan.TeamFinal.Mental, this.plan.TeamFinal.Tactical,
            this.plan.MetCount));

        ImGui.Spacing();
        ImGui.TextColored(tokens.Accent, this.T("Label.TodayCourses"));
        ImGui.TextDisabled(string.Format(this.T("Hint.DailyLimit"), this.plan.SessionsNeeded));

        for (var i = 0; i < this.plan.Courses.Count; i++)
        {
            var prefix = i < 3
                ? string.Format(this.T("Label.Session"), i + 1)
                : string.Format(this.T("Label.SessionNext"), i + 1);
            ImGui.BulletText(prefix + "：" + this.CourseName(this.plan.Courses[i]));
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // 训练进度（记录在配置里，跨会话保留）
        ImGui.TextColored(tokens.Accent, this.T("Train.Progress"));

        var recorded = new SquadStats(
            this.config.TrainTargetPhysical,
            this.config.TrainTargetMental,
            this.config.TrainTargetTactical);

        if (recorded.Total == 0)
        {
            ImGui.TextDisabled(this.T("Train.NoTarget"));
        }
        else
        {
            ImGui.TextUnformatted(string.Format(this.T("Train.ProgressLine"), this.config.TrainSessionsDone));
            ImGui.TextUnformatted(string.Format(this.T("Train.CurrentLine"),
                this.bonus.Physical, this.bonus.Mental, this.bonus.Tactical));
            ImGui.TextUnformatted(string.Format(this.T("Train.TargetLine"),
                recorded.Physical, recorded.Mental, recorded.Tactical));

            if (this.plan.Ok && this.plan.Courses.Count > 0)
                ImGui.TextDisabled(string.Format(this.T("Train.NextLine"), this.CourseName(this.plan.Courses[0])));
            else if (recorded.Distance(this.bonus) == 0)
                ImGui.TextColored(tokens.Success, this.T("AutoTrain.State.TargetDone"));
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // 自动训练入口
        if (this.autoTraining)
        {
            if (ImGui.Button(this.T("Btn.AutoTrainStop"), new Vector2(OmniTheme.Scale(180f), OmniTheme.Scale(30f))))
                this.StopAutoTrain();
            ImGui.SameLine();
            ImGui.TextUnformatted(this.T(this.autoTrainStatusKey));
            ImGui.SameLine();
            ImGui.TextDisabled(string.Format(this.T("AutoTrain.Progress"),
                Math.Min(this.autoTrainCourseIndex, this.plan.Courses.Count), this.plan.Courses.Count));
        }
        else
        {
            if (ImGui.Button(this.T("Btn.AutoTrain"), new Vector2(OmniTheme.Scale(180f), OmniTheme.Scale(30f))))
                this.StartAutoTrain();

            ImGui.SameLine();
            if (OmniControls.SmallButton(this.T("Btn.ClearTrainRecord"), false))
                this.ClearTrainProgress();

            ImGui.SameLine();
            ImGui.TextDisabled(this.T("AutoTrain.Hint"));
        }

        // 状态永远显示（被冷却挡住、被游戏拒绝、目标达成等都要能看见）
        if (this.autoTrainStatusKey != "AutoTrain.State.Idle")
            ImGui.TextColored(tokens.Accent, this.T(this.autoTrainStatusKey));

        ImGui.Spacing();
        ImGui.TextDisabled(this.T("Hint.CourseNote"));
    }

    private void DrawMissionSelector()
    {
        var current = this.TargetMission();
        var label = current is null
            ? this.T("Status.NoMission")
            : $"[{current.RequiredLevel}] {current.Name}";

        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("###TargetMission", label))
        {
            foreach (var mission in this.missions)
            {
                var text = $"[{mission.RequiredLevel}] {mission.Name}　" +
                           $"{mission.Requirement.Physical}/{mission.Requirement.Mental}/{mission.Requirement.Tactical}";
                if (ImGui.Selectable($"{text}###m{mission.RowId}", this.config.TargetMissionRowId == mission.RowId))
                    this.config.TargetMissionRowId = (int)mission.RowId;
            }

            ImGui.EndCombo();
        }
    }

    private unsafe void DrawMissionTab()
    {
        var tokens = OmniTheme.Tokens;

        ImGui.Spacing();
        ImGui.TextDisabled(this.T("Hint.SuccessModel"));
        ImGui.Spacing();

        if (ImGui.BeginTable("###SquadronMissions", 7,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp,
                new Vector2(0f, OmniTheme.Scale(360f))))
        {
            ImGui.TableSetupColumn(this.T("Col.Level"), ImGuiTableColumnFlags.WidthFixed, 46f);
            ImGui.TableSetupColumn(this.T("Col.Mission"));
            ImGui.TableSetupColumn(this.T("Col.Requirement"));
            ImGui.TableSetupColumn(this.T("Col.Seals"), ImGuiTableColumnFlags.WidthFixed, 60f);
            ImGui.TableSetupColumn(this.T("Col.Exp"), ImGuiTableColumnFlags.WidthFixed, 70f);
            ImGui.TableSetupColumn(this.T("Col.Success"));
            ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 56f);
            ImGui.TableHeadersRow();

            foreach (var mission in this.missions.OrderByDescending(x => x.LevelOk).ThenBy(x => x.RequiredLevel))
            {
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(mission.RequiredLevel.ToString());

                ImGui.TableNextColumn();
                if (mission.RequiredFlag != 0)
                {
                    ImGui.TextColored(tokens.Accent, "★ ");
                    ImGui.SameLine();
                    ImGui.TextUnformatted(mission.Name);
                }
                else
                {
                    ImGui.TextUnformatted(mission.Name);
                }

                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{mission.Requirement.Physical} / {mission.Requirement.Mental} / {mission.Requirement.Tactical}");

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(mission.Seals.ToString());

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(mission.Exp.ToString());

                ImGui.TableNextColumn();
                if (this.missionCache.TryGetValue(mission.RowId, out var cached))
                {
                    var color = cached.Met >= 3 ? tokens.Success : cached.Met == 2 ? tokens.Warning : tokens.Error;
                    var gapP = Math.Max(0, mission.Requirement.Physical - cached.Stats.Physical);
                    var gapM = Math.Max(0, mission.Requirement.Mental - cached.Stats.Mental);
                    var gapT = Math.Max(0, mission.Requirement.Tactical - cached.Stats.Tactical);
                    var hasGap = gapP + gapM + gapT > 0;

                    if (hasGap)
                    {
                        ImGui.TextColored(color, $"{cached.Met}/3");
                        ImGui.SameLine();
                        ImGui.TextDisabled(this.T("Label.Gap") + $" {gapP}/{gapM}/{gapT}");
                    }
                    else
                    {
                        ImGui.TextColored(tokens.Success, $"{cached.Met}/3");
                    }
                }
                else
                {
                    ImGui.TextDisabled("—");
                }

                ImGui.TableNextColumn();
                if (OmniControls.SmallButton(this.T("Btn.Choose"), false))
                {
                    this.config.TargetMissionRowId = (int)mission.RowId;
                    this.activeTab = 1;
                    this.Solve();
                }
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // 任务板实时信息（游戏内真实需求 / 当前战力 / 上场队员）
        var boardAddon = this.FindAddon("GcArmyExpedition");
        if (boardAddon != null && boardAddon->IsVisible)
        {
            var boardRequirement = this.ReadBoardRequirement();
            var boardCurrent = this.ReadBoardCurrent();

            ImGui.TextColored(tokens.Accent, this.T("Board.Title"));

            if (boardRequirement is { } need)
                ImGui.TextUnformatted(string.Format(this.T("Board.Requirement"), need.Physical, need.Mental, need.Tactical));
            else
                ImGui.TextDisabled(this.T("Board.ReadFail"));

            if (boardCurrent is { } have)
                ImGui.TextUnformatted(string.Format(this.T("Board.Current"), have.Physical, have.Mental, have.Tactical));

            var team = this.ReadBoardMemberSelection();
            if (team.Count > 0)
                ImGui.TextDisabled(string.Format(this.T("Board.Team"), string.Join("、", team)));

            if (OmniControls.SmallButton(this.T("Board.Calibrate"), false)) this.CalibrateParamIndexFromBoard();
            if (!string.IsNullOrEmpty(this.boardCalibrateMessage))
            {
                ImGui.SameLine();
                ImGui.TextDisabled(this.boardCalibrateMessage);
            }

            ImGui.Spacing();
        }

        var inProgress = this.CurrentExpeditionName();
        ImGui.TextColored(tokens.Accent, this.T("AutoDispatch.Status"));
        ImGui.TextUnformatted(inProgress is null
            ? this.T("AutoDispatch.None")
            : string.Format(this.T("AutoDispatch.Current"), inProgress));

        ImGui.Spacing();

        if (this.autoDispatching)
        {
            if (ImGui.Button(this.T("Btn.AutoDispatchStop"), new Vector2(OmniTheme.Scale(180f), OmniTheme.Scale(30f))))
                this.StopAutoDispatch();
            ImGui.SameLine();
            ImGui.TextUnformatted(this.T(this.autoDispatchStatusKey));
        }
        else
        {
            if (ImGui.Button(this.T("Btn.AutoDispatch"), new Vector2(OmniTheme.Scale(180f), OmniTheme.Scale(30f))))
                this.StartAutoDispatch();
            ImGui.SameLine();
            if (OmniControls.SmallButton(this.T("Btn.ClaimResult"), false)) this.TryClaimExpeditionResult(true);
            ImGui.SameLine();
            ImGui.TextDisabled(this.T("AutoDispatch.Hint"));
        }

        ImGui.Spacing();
        ImGui.TextDisabled(this.T("AutoDispatch.DiagNote"));
        ImGui.Spacing();

        if (OmniControls.SmallButton(this.T("Btn.OpenWindow"), false)) this.OpenMissionWindow();

        ImGui.SameLine();
        ImGui.TextDisabled(this.T("Hint.OpenMissionNote"));
    }

    private unsafe void OpenMissionWindow()
    {
        try
        {
            var agent = AgentModule.Instance()->GetAgentByInternalId(AgentId.GcArmyExpedition);
            if (agent == null)
            {
                DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] " + this.T("Status.NoAgent"));
                return;
            }

            agent->Show();
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] " + string.Format(this.T("Status.OpenFailed"), ex.Message));
        }
    }

    /// <summary>
    /// 志愿书面板的数据不在 GcArmyData.RecruitMember 里（实机验证为 0）。
    /// 这里把当前加载的所有相关界面名与 AtkValues 写进日志，用于定位真正的数据来源。
    /// </summary>
    private unsafe void DumpRecruitDiagnostics()
    {
        try
        {
            DalamudServices.PluginLog.Information("[LKami9SquadronHelper] === 志愿书诊断开始 ===");

            var data = GcArmyManager.Instance()->Data;
            if (data != null)
            {
                DalamudServices.PluginLog.Information(
                    $"[DIAG] RecruitENpc={data->RecruitENpcResidentId} job={data->RecruitMember.ClassJob} lv={data->RecruitMember.Level} race={data->RecruitMember.Race} memberCount={data->MemberCount} progress={data->Progress}");
            }
            else
            {
                DalamudServices.PluginLog.Information("[DIAG] GcArmyData 为 null");
            }

            var mgr = RaptureAtkUnitManager.Instance();
            if (mgr == null)
            {
                DalamudServices.PluginLog.Information("[DIAG] RaptureAtkUnitManager 为 null");
                return;
            }

            var found = 0;
            foreach (var entry in mgr->AllLoadedUnitsList.Entries)
            {
                var unit = entry.Value;
                if (unit == null) continue;

                var name = unit->NameString.ToString();
                if (string.IsNullOrEmpty(name)) continue;

                if (name.IndexOf("army", StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf("recruit", StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf("profile", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                found++;
                DalamudServices.PluginLog.Information($"[DIAG] addon '{name}' visible={unit->IsVisible} values={unit->AtkValuesCount}");

                for (var i = 0; i < Math.Min((int)unit->AtkValuesCount, 40); i++)
                {
                    var value = unit->AtkValues[i];
                    var text = value.Type == AtkValueType.String ? (value.String.ToString() ?? string.Empty) : string.Empty;

                    DalamudServices.PluginLog.Information($"[DIAG]   [{i}] type={value.Type} int={value.Int} float={value.Float:0.##} str='{text}'");
                }
            }

            if (found == 0)
                DalamudServices.PluginLog.Information("[DIAG] 没有找到名字含 army/recruit/profile 的界面，请确认志愿书面板已打开。");

            DalamudServices.PluginLog.Information("[LKami9SquadronHelper] === 志愿书诊断结束 ===");
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 诊断导出失败");
        }
    }

    private void DrawRecruitTab()
    {
        var tokens = OmniTheme.Tokens;

        ImGui.Spacing();

        if (OmniControls.SmallButton(this.T("Btn.Refresh"), false)) this.Reload();

        ImGui.SameLine();
        if (OmniControls.SmallButton(this.T("Btn.Diag"), false)) this.DumpRecruitDiagnostics();

        ImGui.SameLine();
        ImGui.TextDisabled(this.T("Hint.RecruitSource"));

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        var verdict = this.EvaluateRecruit(out var recommend);
        var color = !this.recruitPresent
            ? tokens.Text
            : recommend ? tokens.Success : tokens.Warning;

        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(verdict);
        ImGui.PopStyleColor();

        ImGui.Spacing();
        ImGui.TextDisabled(this.T("Hint.RecruitNote"));
        ImGui.Spacing();
        ImGui.TextWrapped(this.T("Hint.DiagNote"));

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // ── 目标队伍构筑 ──
        ImGui.TextColored(tokens.Accent, this.T("Recruit.Build.Title"));
        ImGui.SameLine();
        ImGui.TextDisabled(string.Format(this.T("Recruit.Build.Count"),
            this.config.TargetRecruits?.Count ?? 0));
        ImGui.Spacing();

        this.DrawRecruitBuilder();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // ── 锁定保留 ──
        ImGui.TextColored(tokens.Accent, this.T("Recruit.Lock.Title"));
        ImGui.Spacing();
        ImGui.TextDisabled(this.T("Recruit.Lock.Hint"));

        var locked = this.config.LockedMembers ?? new List<uint>();
        var lockChanged = false;
        foreach (var member in this.members)
        {
            var on = locked.Contains(member.EnpcId);
            var label = $"{member.Name}（{member.JobName}·{member.Level}级）";
            if (ImGui.Checkbox(label, ref on))
            {
                if (on) { if (!locked.Contains(member.EnpcId)) locked.Add(member.EnpcId); }
                else locked.Remove(member.EnpcId);
                lockChanged = true;
            }
        }
        if (this.members.Count == 0)
            ImGui.TextDisabled(this.T("Status.NotReady"));

        var autoReplace = this.config.AutoReplace;
        if (ImGui.Checkbox(this.T("Recruit.AutoReplace"), ref autoReplace))
        {
            this.config.AutoReplace = autoReplace;
            lockChanged = true;
        }

        if (lockChanged)
        {
            this.config.LockedMembers = locked;
            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 锁定更新：锁定=[{string.Join(",", locked)}] 自动替换={this.config.AutoReplace}");
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // 自动面试入口
        if (this.autoRecruiting)
        {
            if (ImGui.Button(this.T("Btn.AutoRecruitStop"), new Vector2(OmniTheme.Scale(180f), OmniTheme.Scale(30f))))
                this.StopAutoRecruit();
            ImGui.SameLine();
            ImGui.TextUnformatted(this.T(this.autoRecruitStatusKey));
        }
        else
        {
            if (ImGui.Button(this.T("Btn.AutoRecruit"), new Vector2(OmniTheme.Scale(180f), OmniTheme.Scale(30f))))
                this.StartAutoRecruit();
            ImGui.SameLine();
            ImGui.TextDisabled(this.T("AutoRecruit.Hint"));
        }
    }

    // 目标队伍构筑的筛选状态（只影响展示，不影响决策）
    private int recruitFilterRace = -1; // -1 = 全部，0..5 = 种族 RowId-1
    private int recruitFilterGender = -1; // -1 = 全部，0 = 男，1 = 女
    private bool recruitFilterSpecialOnly;

    /// <summary>按种族/性别/特殊外观分类展示 60 名志愿兵，勾选即加入目标名单。</summary>
    private void DrawRecruitBuilder()
    {
        var tokens = OmniTheme.Tokens;

        // 筛选栏
        ImGui.TextDisabled(this.T("Recruit.Build.Filter"));

        ImGui.SameLine();
        var raceIdx = this.recruitFilterRace;
        var raceItems = new List<string> { this.T("Recruit.Build.RaceAll") };
        var raceValues = new List<RecruitRace?> { null };
        foreach (var r in new[] { RecruitRace.Hyur, RecruitRace.Elezen, RecruitRace.Lalafell, RecruitRace.Miqote, RecruitRace.Roegadyn, RecruitRace.AuRa })
        {
            raceItems.Add(this.T(RaceKey(r)));
            raceValues.Add(r);
        }
        ImGui.SetNextItemWidth(OmniTheme.Scale(110f));
        if (ImGui.BeginCombo("###RecruitRace", raceItems[raceIdx + 1]))
        {
            for (var i = 0; i < raceItems.Count; i++)
            {
                if (ImGui.Selectable(raceItems[i], raceIdx == i - 1))
                    this.recruitFilterRace = i - 1;
            }
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        var genderIdx = this.recruitFilterGender;
        var genderItems = new[] { this.T("Recruit.Build.GenderAll"), this.T("Recruit.Build.Male"), this.T("Recruit.Build.Female") };
        ImGui.SetNextItemWidth(OmniTheme.Scale(70f));
        if (ImGui.BeginCombo("###RecruitGender", genderItems[genderIdx + 1]))
        {
            for (var i = 0; i < genderItems.Length; i++)
            {
                if (ImGui.Selectable(genderItems[i], genderIdx == i - 1))
                    this.recruitFilterGender = i - 1;
            }
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        var spOnly = this.recruitFilterSpecialOnly;
        if (ImGui.Checkbox(this.T("Recruit.Build.SpecialOnly"), ref spOnly))
            this.recruitFilterSpecialOnly = spOnly;

        ImGui.Spacing();

        // 全选 / 清空
        if (OmniControls.SmallButton("全选当前筛选", false))
        {
            foreach (var entry in this.FilteredCatalog())
                if (!this.config.TargetRecruits.Contains(entry.EnpcId)) this.config.TargetRecruits.Add(entry.EnpcId);
        }
        ImGui.SameLine();
        if (OmniControls.SmallButton("清空当前筛选", false))
        {
            foreach (var entry in this.FilteredCatalog())
                this.config.TargetRecruits.Remove(entry.EnpcId);
        }
        ImGui.SameLine();
        if (OmniControls.SmallButton("清空全部目标", false))
            this.config.TargetRecruits.Clear();

        ImGui.Spacing();

        // 志愿兵网格（按种族分组）
        if (!ImGui.BeginTable("###RecruitCatalog", 4,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp,
                new Vector2(0f, OmniTheme.Scale(300f))))
            return;

        ImGui.TableSetupColumn(this.T("Col.Name"));
        ImGui.TableSetupColumn(this.T("Recruit.Build.GenderAll"), ImGuiTableColumnFlags.WidthFixed, 60f);
        ImGui.TableSetupColumn(this.T("Recruit.Build.SpecialCat"), ImGuiTableColumnFlags.WidthFixed, 90f);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 60f);
        ImGui.TableHeadersRow();

        var selectedRace = this.recruitFilterRace >= 0 ? (RecruitRace?)(this.recruitFilterRace + 1) : null;

        var groups = RecruitCatalog
            .Where(e => selectedRace is null || e.Race == selectedRace)
            .Where(e => this.recruitFilterGender < 0 || (int)e.Gender == this.recruitFilterGender)
            .Where(e => !this.recruitFilterSpecialOnly || e.IsSpecial)
            .GroupBy(e => e.Race)
            .OrderBy(g => (int)g.Key);

        foreach (var group in groups)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(tokens.Accent, this.T(RaceKey(group.Key)));
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.Separator();

            foreach (var entry in group)
            {
                ImGui.TableNextRow();

                var isTarget = this.config.TargetRecruits.Contains(entry.EnpcId);
                var inSquad = this.members.Any(m => m.EnpcId == entry.EnpcId);

                ImGui.TableNextColumn();
                var label = entry.Name;
                if (entry.IsSpecial) label += " ★";
                if (inSquad) label += "（已入队）";
                ImGui.TextUnformatted(label);

                ImGui.TableNextColumn();
                ImGui.TextDisabled(entry.Gender == RecruitGender.Female ? this.T("Recruit.Build.Female") : this.T("Recruit.Build.Male"));

                ImGui.TableNextColumn();
                if (entry.IsSpecial)
                {
                    ImGui.TextColored(tokens.Warning, this.T("Recruit.Build.SpecialCat"));
                }
                else
                {
                    ImGui.TextDisabled("—");
                }

                ImGui.TableNextColumn();
                var target = isTarget;
                if (ImGui.Checkbox($"###tgt{entry.EnpcId}", ref target))
                {
                    if (target) { if (!this.config.TargetRecruits.Contains(entry.EnpcId)) this.config.TargetRecruits.Add(entry.EnpcId); }
                    else this.config.TargetRecruits.Remove(entry.EnpcId);
                }
            }
        }

        ImGui.EndTable();
    }

    /// <summary>按当前筛选条件返回志愿兵列表。</summary>
    private IEnumerable<RecruitEntry> FilteredCatalog()
    {
        var selectedRace = this.recruitFilterRace >= 0 ? (RecruitRace?)(this.recruitFilterRace + 1) : null;
        return RecruitCatalog
            .Where(e => selectedRace is null || e.Race == selectedRace)
            .Where(e => this.recruitFilterGender < 0 || (int)e.Gender == this.recruitFilterGender)
            .Where(e => !this.recruitFilterSpecialOnly || e.IsSpecial);
    }

    #region 自动化（自动训练 / 自动面试）

    /// <summary>自动训练：按求解出的课程序列，逐门在会议板训练界面里点击对应课程按钮。</summary>
    private void StartAutoTrain()
    {
        if (!this.loaded) this.Reload();

        // 训练会改变分队分配：优先按「记录下来的目标」从当前分配继续推进；
        // 没有记录（或已达成）时才重新求解，避免目标每次漂移。
        var recordedTarget = new SquadStats(
            this.config.TrainTargetPhysical,
            this.config.TrainTargetMental,
            this.config.TrainTargetTactical);

        if (recordedTarget.Total == 0)
        {
            this.Solve();
        }
        else if (recordedTarget.Distance(this.bonus) > 0)
        {
            var remaining = this.PlanCourses(this.bonus, recordedTarget, out var predicted);
            this.plan = new PlanResult
            {
                Ok = true,
                Target = recordedTarget,
                Predicted = predicted,
                Courses = remaining,
                SessionsNeeded = remaining.Count,
                Message = string.Format(this.T("Status.PlanTarget"), this.TargetMission()?.Name ?? "（记录目标）",
                    recordedTarget.Physical, recordedTarget.Mental, recordedTarget.Tactical),
            };

            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 自动训练：按记录目标推进，当前 {this.bonus.Physical}/{this.bonus.Mental}/{this.bonus.Tactical} → " +
                $"目标 {recordedTarget.Physical}/{recordedTarget.Mental}/{recordedTarget.Tactical}，剩余 {remaining.Count} 门，已训练 {this.config.TrainSessionsDone} 次");
        }
        else
        {
            this.autoTraining = false;
            this.autoTrainStatusKey = "AutoTrain.State.TargetDone";
            DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 自动训练：目标分配已达成");
            return;
        }

        if (!this.plan.Ok || this.plan.Courses.Count == 0)
        {
            this.autoTrainStatusKey = "AutoTrain.State.NoPlan";
            DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] 自动训练：无课程计划，请先求解");
            return;
        }

        // 一次只能训一门（1 小时）。游戏的 ActiveGcArmyTraining 在训练中读出来是 0，不可靠，
        // 所以以「上一次开始训练的时间」为准：不足 58 分钟就不再点，免得被游戏拒绝、对话框挂住。
        if (!this.config.IgnoreTrainCooldown && this.config.TrainStartedAtUtcTicks > 0)
        {
            var startedAt = new DateTime(this.config.TrainStartedAtUtcTicks, DateTimeKind.Utc);
            var elapsed = DateTime.UtcNow - startedAt;
            if (elapsed < TimeSpan.FromMinutes(58) && this.ActiveTrainingCourse() == 0)
            {
                this.autoTraining = false;
                this.autoTrainStatusKey = "AutoTrain.State.AlreadyTraining";
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动训练：上次训练才开始 {elapsed.TotalMinutes:0} 分钟（1 小时一轮），跳过");
                return;
            }
        }

        if (this.ActiveTrainingCourse() != 0)
        {
            this.autoTraining = false;
            this.autoTrainStatusKey = "AutoTrain.State.AlreadyTraining";
            DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 自动训练：已有训练在进行，跳过");
            return;
        }

        this.autoTraining = true;
        this.autoTrainCourseIndex = 0;
        this.autoTrainNextStep = DateTime.MinValue;
        this.autoTrainStatusKey = "AutoTrain.State.WaitAddon";
        this.autoTrainDeadline = DateTime.UtcNow.AddSeconds(120);
        this.autoTrainDiagDumped = false;
        this.autoTrainOpenAttempts = 0;
        this.nextTrainOpen = DateTime.MinValue;
        this.trainingSameCourseClicks = 0;
        this.activeTrainingBefore = this.ActiveTrainingCourse();

        // 关键：清掉上一次运行残留的等待状态，否则新一次会被卡在「等确认」分支，永远打不开训练窗口
        this.courseConfirmPending = false;
        this.courseConfirmDeadline = DateTime.MinValue;
        this.courseConfirmGiveUp = DateTime.MinValue;
        this.autoTrainYesnoPending = false;
        this.courseClickVariant = 0;
        this.courseClickAt = DateTime.MinValue;
        this.autoTrainVerifyAt = DateTime.MinValue;
        this.autoTrainClicksWithoutProgress = 0;
        this.autoTrainLastCourseIndex = -1;
        this.autoTrainDeadline = DateTime.UtcNow.AddSeconds(120);
        DalamudServices.PluginLog.Information(
            $"[LKami9SquadronHelper] 自动训练开始：共 {this.plan.Courses.Count} 门课程（全自动，将自动打开训练界面）");
    }

    private void StopAutoTrain()
    {
        this.autoTraining = false;
        this.autoTrainNextStep = DateTime.MinValue;
        this.courseConfirmPending = false;
        this.autoTrainYesnoPending = false;
        this.autoTrainStatusKey = "AutoTrain.State.Idle";
        DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 自动训练已停止");
    }

    private enum TrainPhase
    {
        OpenMenu,      // 打开会议板 / 训练界面
        PickTraining,  // 在主菜单里选「打开训练菜单」
        PickCourse,    // 在课程列表里选当前课程
        Confirm,       // 等待确认
    }


    /// <summary>
    /// 自动训练状态机（每 500ms 推进一次）。
    /// 实机菜单（2026-12-06 日志）：会议板 SelectString 共 4 项
    /// 「打开训练菜单 / 中止进行中的训练 / 查看分队情报 / 取消」。
    /// 旧实现在「没有可见 SelectString」时无条件反复 Show(GcArmyTraining)，界面不出来就无限重试；
    /// 现在改成：任何可见菜单都按内容分类处理，菜单一直不出现则轮换打开会议板 / 训练界面并写诊断。
    /// </summary>
    /// <summary>
    /// 「训练项」窗口的确认框守卫。
    /// 实机确认：确认框就是标准 SelectYesno，只要它出现、并且边上开着 GcArmyTraining，
    /// 就直接发 FireCallbackInt(0) 点「确定」——不依赖任何按钮文本，也不要求在自动训练流程里。
    /// 同一个对话框最多试 3 次，避免被游戏拒绝时每帧狂点。
    /// </summary>
    private unsafe void WatchTrainingConfirmDialog()
    {
        var yesno = this.FindAddon("SelectYesno");
        if (yesno == null || !yesno->IsVisible)
        {
            this.confirmDialogFiredAt = DateTime.MinValue;
            this.confirmDialogAttempts = 0;
            return;
        }

        // 只在训练窗口在旁边时才确认，不碰其它界面的确认框
        var training = this.FindAddon("GcArmyTraining");
        if (training == null || !training->IsVisible) return;

        if (this.confirmDialogAttempts >= 3) return;
        if (this.confirmDialogFiredAt != DateTime.MinValue
            && DateTime.UtcNow - this.confirmDialogFiredAt < TimeSpan.FromSeconds(1.2)) return;

        this.confirmDialogFiredAt = DateTime.UtcNow;
        this.confirmDialogAttempts++;

        DalamudServices.PluginLog.Information(
            $"[LKami9SquadronHelper] 训练确认框守卫：自动点「确定」第 {this.confirmDialogAttempts} 次");
        this.ConfirmSelectYesno(yesno);
    }

    private unsafe void StepAutoTrain()
    {
        if (DateTime.UtcNow < this.autoTrainNextStep) return;

        if (this.autoTrainCourseIndex >= this.plan.Courses.Count)
        {
            this.autoTrainStatusKey = "AutoTrain.State.Done";
            this.autoTraining = false;
            DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 自动训练全部完成");
            return;
        }

        if (DateTime.UtcNow > this.autoTrainDeadline)
        {
            this.autoTrainStatusKey = "AutoTrain.State.Stuck";
            this.autoTraining = false;
            DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] 自动训练超时（90 秒没有进展），已停止");
            this.DumpAutomationSnapshot("自动训练超时");
            return;
        }

        // 确认之后回查：对话框还在 = 游戏没接受（通常已有训练在进行）
        if (this.autoTrainVerifyAt != DateTime.MinValue)
        {
            if (DateTime.UtcNow < this.autoTrainVerifyAt) return;

            this.autoTrainVerifyAt = DateTime.MinValue;
            this.autoTraining = false;

            var leftover = this.FindAddon("SelectYesno");
            if (leftover != null && leftover->IsVisible)
            {
                this.config.TrainStartedAtUtcTicks = 0;
                this.autoTrainStatusKey = "AutoTrain.State.Refused";
                DalamudServices.PluginLog.Warning(
                    "[LKami9SquadronHelper] 自动训练：确认没有被游戏接受（对话框仍在），可能已有训练在进行");
            }
            else
            {
                this.config.TrainSessionsDone++;
                this.config.TrainStartedAtUtcTicks = DateTime.UtcNow.Ticks;
                this.autoTrainStatusKey = "AutoTrain.State.Started";
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动训练：本轮训练已开始（{this.autoTrainCourseIndex}/{this.plan.Courses.Count}），" +
                    $"1 小时内不能开下一门，剩余 {Math.Max(0, this.plan.Courses.Count - this.autoTrainCourseIndex)} 门下次再跑");
            }

            return;
        }

        var course = this.plan.Courses[this.autoTrainCourseIndex];

        // 进度守卫：连续点菜单但课程索引没动，说明点击没生效，别无限刷
        if (this.autoTrainLastCourseIndex != this.autoTrainCourseIndex)
        {
            this.autoTrainLastCourseIndex = this.autoTrainCourseIndex;
            this.autoTrainClicksWithoutProgress = 0;
            this.trainingSameCourseClicks = 0;
        }

        if (this.autoTrainClicksWithoutProgress > 15)
        {
            this.autoTraining = false;
            this.autoTrainStatusKey = "AutoTrain.State.Stuck";
            DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] 自动训练：连续点了 15 次菜单仍没有进展，已停止");
            this.DumpAutomationSnapshot("自动训练：菜单点击无效");
            return;
        }

        // 点完课程后等确认：这段时间**绝不能再点课程格子**，点在模态框背后等于取消
        // ⓪ 确认框：实机确认它就是一个标准的 SelectYesno 窗口（addon 名 "SelectYesno"）。
        //    玩家手动点课程格也会弹它，所以只要自动训练在跑就每帧检查，不再限定在「点完课程后 3 秒内」。
        if (this.TryConfirmYesNo())
        {
            this.courseConfirmPending = false;
            this.autoTrainCourseIndex++;
            this.autoTrainClicksWithoutProgress = 0;
            this.autoTrainStatusKey = "AutoTrain.State.Confirm";

            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 自动训练：点了 SelectYesno 的「确定」({this.autoTrainCourseIndex}/{this.plan.Courses.Count})");

            // 一轮只跑一门。不马上宣布成功：1.5 秒后回查对话框是否真的关了——
            // 游戏拒绝时回调同样返回 true，但对话框会留着。
            this.autoTrainStatusKey = "AutoTrain.State.Confirm";
            this.autoTrainVerifyAt = DateTime.UtcNow.AddMilliseconds(1500);
            this.autoTrainNextStep = DateTime.UtcNow.AddMilliseconds(300);
            return;
        }

        if (this.courseConfirmPending)
        {
            // A) 其它可能的确认界面（GcArmy* 里的「确定」/ 训练窗口自己的按钮）
            if (this.TryConfirmTrainingCourse())
            {
                this.courseConfirmPending = false;
                this.autoTrainCourseIndex++;
                this.autoTrainClicksWithoutProgress = 0;
                this.autoTrainStatusKey = "AutoTrain.State.Confirm";

                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动训练：确认课程 ({this.autoTrainCourseIndex}/{this.plan.Courses.Count})");

                this.StopIfTrainingStarted();
                this.TouchAutoTrain(1200);
                return;
            }

            // A2) 没等到确认框：0（合成点击）之后再补一次真实鼠标点击（图标格子只认真实左键）
            if (this.courseClickVariant < 9
                && DateTime.UtcNow > this.courseClickAt.AddMilliseconds(700))
            {
                var trainingAddon = this.FindAddon("GcArmyTraining");
                if (trainingAddon != null && trainingAddon->IsVisible)
                {
                    this.courseClickVariant = this.courseClickVariant switch
                    {
                        0 => 9,
                        9 => 8,
                        _ => 8,
                    };
                    this.courseClickAt = DateTime.UtcNow;
                    var clicked = this.ClickTrainingCourse(trainingAddon, course);

                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 自动训练：换点击变体 {this.courseClickVariant} 重试课程格（结果 {clicked}）");

                    this.autoTrainStatusKey = "AutoTrain.State.Confirm";
                    this.autoTrainNextStep = DateTime.UtcNow.AddMilliseconds(500);
                    return;
                }
            }

            // B) 自动点不到就等玩家手动点「确定」：训练真正开始时 ActiveGcArmyTraining 会从 0 变为课程 id
            var active = this.ActiveTrainingCourse();
            if (active != 0 && active != this.activeTrainingBefore)
            {
                this.courseConfirmPending = false;
                this.autoTrainCourseIndex++;
                this.autoTraining = false;
                this.autoTrainStatusKey = "AutoTrain.State.Started";
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动训练：训练已开始（course={active}，手动确认），剩余 {Math.Max(0, this.plan.Courses.Count - this.autoTrainCourseIndex)} 门等本次结束");
                return;
            }

            if (DateTime.UtcNow > this.courseConfirmGiveUp)
            {
                this.courseConfirmPending = false;
                this.autoTraining = false;
                this.autoTrainStatusKey = "AutoTrain.State.Stuck";
                DalamudServices.PluginLog.Warning(
                    "[LKami9SquadronHelper] 自动训练：等待确认 60 秒仍未开始训练，已停止（节点表已转储）");
                var stuck = this.FindAddon("GcArmyTraining");
                this.DumpAddonNodes(stuck);
                this.DumpAutomationSnapshot("自动训练：点完课程没有出现确认框");
                return;
            }

            this.autoTrainStatusKey = "AutoTrain.State.WaitManual";
            this.autoTrainNextStep = DateTime.UtcNow.AddMilliseconds(400);
            return;
        }

        // ② 任何可见的 SelectString / SelectIconString 都按内容分类，不依赖 phase 顺序
        var menu = this.FindAddon("SelectString", "SelectIconString");
        if (menu != null && menu->IsVisible)
        {
            var entries = this.ReadMenuEntries(menu);

            var openIndex = this.FindTrainingEntry(entries);
            if (openIndex >= 0)
            {
                this.autoTrainClicksWithoutProgress++;
                menu->FireCallbackInt(openIndex);
                this.autoTrainStatusKey = "AutoTrain.State.SelectCourse";
                this.TouchAutoTrain(1000);
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动训练：主菜单选中「{entries[openIndex].Trim()}」（第 {openIndex} 项）");
                return;
            }

            var courseIndex = this.FindCourseInEntries(entries, course);
            if (courseIndex >= 0)
            {
                this.autoTrainClicksWithoutProgress++;
                menu->FireCallbackInt(courseIndex);
                this.autoTrainStatusKey = "AutoTrain.State.Confirm";
                this.TouchAutoTrain(1000);
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动训练：选中课程「{entries[courseIndex].Trim()}」({this.autoTrainCourseIndex + 1}/{this.plan.Courses.Count})");
                return;
            }

            if (!this.autoTrainDiagDumped)
            {
                this.autoTrainDiagDumped = true;
                this.DumpMenuEntries(menu);
                this.DumpAutomationSnapshot("自动训练：菜单里既没有「训练」也没有匹配的课程");
            }

            this.autoTrainClicksWithoutProgress++;
            this.autoTrainStatusKey = "AutoTrain.State.SelectCourse";
            this.autoTrainNextStep = DateTime.UtcNow.AddMilliseconds(1500);
            return;
        }

        // ③ 训练窗口 GcArmyTraining 已打开：7 个课程是纯图标按钮（实机截图确认，没有文字），
        //    只能按格子的屏幕位置「先行后列」排序后按下标点击。
        var training = this.FindAddon("GcArmyTraining");
        if (training != null && training->IsVisible)
        {
            // 3b) 点当前计划的课程格
            if (this.ClickTrainingCourse(training, course))
            {
                this.trainingSameCourseClicks++;

                if (this.trainingSameCourseClicks > 3)
                {
                    this.autoTraining = false;
                    this.autoTrainStatusKey = "AutoTrain.State.Stuck";
                    DalamudServices.PluginLog.Warning(
                        "[LKami9SquadronHelper] 自动训练：同一课程点了 3 次都没有确认框，已停止（请看 [DIAG] 按钮清单）");
                    this.DumpAddonNodes(training);
                    this.DumpAutomationSnapshot("自动训练：点了课程但没出现确认框");
                    return;
                }

                this.autoTrainStatusKey = "AutoTrain.State.Confirm";
                this.courseConfirmPending = true;
                this.courseClickVariant = 0;
                this.courseClickAt = DateTime.UtcNow;
                this.courseConfirmDeadline = DateTime.UtcNow.AddSeconds(3);
                this.courseConfirmGiveUp = DateTime.UtcNow.AddSeconds(60);
                this.TouchAutoTrain(600);
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动训练：点了课程格 #{((int)course) + 1}「{this.CourseName(course)}」，等确认框 ({this.autoTrainCourseIndex + 1}/{this.plan.Courses.Count})");
                return;
            }

            this.autoTrainStatusKey = "AutoTrain.State.SelectCourse";
            this.autoTrainNextStep = DateTime.UtcNow.AddMilliseconds(1200);
            return;
        }

        // ④ 训练窗口没开：只开 GcArmyTraining（GcArmyCapture 是分队攻略任务板，不是训练）
        if (DateTime.UtcNow >= this.nextTrainOpen)
        {
            this.nextTrainOpen = DateTime.UtcNow.AddSeconds(2);
            this.autoTrainOpenAttempts++;
            this.OpenArmyAgent(AgentId.GcArmyTraining, "训练界面");

            if (this.autoTrainOpenAttempts == 4 && !this.autoTrainDiagDumped)
            {
                this.autoTrainDiagDumped = true;
                this.DumpAutomationSnapshot("自动训练：训练窗口没有出现");
            }
        }

        this.autoTrainStatusKey = "AutoTrain.State.WaitAddon";
        this.autoTrainNextStep = DateTime.UtcNow.AddMilliseconds(800);
    }

    /// <summary>训练窗口里的一个可点按钮（图标按钮没有文本，只能靠屏幕位置排序）。</summary>
    private unsafe struct TrainingButtonHit
    {
        public AtkComponentButton* Button;
        public uint NodeId;
        public float X;
        public float Y;
        public string Text;
        public bool ViaCallback;
    }

    /// <summary>只检查这一个节点是不是可点按钮（不递归），NodeId 去重。</summary>
    private unsafe void TryAddButton(AtkResNode* node, List<TrainingButtonHit> hits)
    {
        if (node == null) return;

        var componentNode = node->GetAsAtkComponentNode();
        if (componentNode == null || componentNode->Component == null) return;
        if (componentNode->Component->GetComponentType() != ComponentType.Button) return;

        var button = (AtkComponentButton*)componentNode->Component;
        var owner = button->OwnerNode;
        if (owner == null || !owner->IsVisible() || !button->IsEnabled) return;

        var id = owner->AtkResNode.NodeId;
        foreach (var existing in hits)
        {
            if (existing.NodeId == id && !existing.ViaCallback) return;
        }

        hits.Add(new TrainingButtonHit
        {
            Button = button,
            NodeId = id,
            X = owner->AtkResNode.ScreenX,
            Y = owner->AtkResNode.ScreenY,
            Text = this.ReadButtonText(button),
        });
    }

    private unsafe void CollectVisibleButtons(AtkResNode* node, List<TrainingButtonHit> hits)
    {
        if (node == null) return;

        this.TryAddButton(node, hits);

        var child = node->ChildNode;
        while (child != null)
        {
            this.CollectVisibleButtons(child, hits);
            child = child->NextSiblingNode;
        }
    }

    /// <summary>
    /// 收集窗口里可点的按钮。RootNode 树遍历不到时退回 UldManager.NodeList
    /// （动态构建的界面，如 GcArmyTraining，RootNode 可能是空的）。
    /// </summary>
    private unsafe List<TrainingButtonHit> CollectTrainingButtons(AtkUnitBase* addon)
    {
        var hits = new List<TrainingButtonHit>();
        if (addon == null) return hits;

        // 1) 常规：RootNode / UldManager.RootNode 树遍历
        var root = addon->RootNode != null ? addon->RootNode : addon->UldManager.RootNode;
        this.CollectVisibleButtons(root, hits);
        if (hits.Count > 0) return hits;

        // 2) 退回节点数组（每个节点只看自己，不递归，否则子节点会被重复收集）
        var count = addon->UldManager.NodeListCount;
        var nodes = addon->UldManager.NodeList;
        if (nodes == null) return hits;

        for (var i = 0; i < count; i++)
        {
            this.TryAddButton(nodes[i], hits);
        }

        if (hits.Count > 0) return hits;

        // 3) 仍然没有：把「带事件 + 有尺寸」的节点当作可点目标（按 NodeId 发回调）
        for (var i = 0; i < count; i++)
        {
            var node = nodes[i];
            if (node == null) continue;
            if (!node->IsVisible()) continue;
            if (node->AtkEventManager.Event == null) continue;
            if (node->Width < 24 || node->Height < 24) continue;

            hits.Add(new TrainingButtonHit
            {
                NodeId = node->NodeId,
                X = node->ScreenX,
                Y = node->ScreenY,
                Text = string.Empty,
                ViaCallback = true,
            });
        }

        return hits;
    }

    /// <summary>把一个窗口的完整节点表写进日志（id / 类型 / 组件类型 / 坐标 / 尺寸 / 是否有事件）。</summary>
    private unsafe void DumpAddonNodes(AtkUnitBase* addon)
    {
        if (addon == null) return;

        try
        {
            var count = addon->UldManager.NodeListCount;
            DalamudServices.PluginLog.Information(
                $"[DIAG] 界面「{addon->NameString}」RootNode={(addon->RootNode != null)} " +
                $"UldRoot={(addon->UldManager.RootNode != null)} nodes={count}");

            for (var i = 0; i < count && i < 200; i++)
            {
                var node = addon->UldManager.NodeList[i];
                if (node == null) continue;

                var componentNode = node->GetAsAtkComponentNode();
                var componentType = componentNode != null && componentNode->Component != null
                    ? componentNode->Component->GetComponentType().ToString()
                    : "-";

                DalamudServices.PluginLog.Information(
                    $"[DIAG]  node#{i} id={node->NodeId} type={node->Type} comp={componentType} " +
                    $"vis={node->IsVisible()} pos=({node->ScreenX:0},{node->ScreenY:0}) " +
                    $"size=({node->Width}x{node->Height}) evt={(node->AtkEventManager.Event != null)}");
            }

            DalamudServices.PluginLog.Information($"[DIAG] 界面「{addon->NameString}」AtkValues={addon->AtkValuesCount}");
            for (var i = 0; i < addon->AtkValuesCount && i < 80; i++)
            {
                var value = addon->AtkValues[i];
                var s = value.Type == AtkValueType.String ? (value.String.ToString() ?? string.Empty) : string.Empty;
                DalamudServices.PluginLog.Information($"[DIAG]  val[{i}] type={value.Type} int={value.Int} str='{s}'");
            }
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 节点转储失败");
        }
    }

    /// <summary>
    /// 点训练窗口里的第 (int)kind 个课程格。
    /// 实机网格（3 列）：体能 / 心智 / 战术 → 体+心 / 体+战 / 心+战 → 综合（+ 本日次数面板 + 关闭）。
    /// 关闭按钮与下方队员卡在最后一行的更下方，排序后不会占用 0–5。
    /// </summary>
    private unsafe bool ClickTrainingCourse(AtkUnitBase* addon, CourseKind kind)
    {
        var hits = this.CollectTrainingButtons(addon);

        if (hits.Count == 0)
        {
            if (!this.autoTrainDiagDumped)
            {
                this.autoTrainDiagDumped = true;
                this.DumpAddonNodes(addon);
                this.DumpAutomationSnapshot("自动训练：训练窗口里没有任何可点按钮");
            }

            return false;
        }

        // 先按行（24px 为一档，网格行距约 70px）、再按列排序
        hits.Sort((a, b) =>
        {
            var rowA = (int)MathF.Round(a.Y / 24f);
            var rowB = (int)MathF.Round(b.Y / 24f);
            if (rowA != rowB) return rowA.CompareTo(rowB);
            return a.X.CompareTo(b.X);
        });

        if (!this.trainingGridLogged)
        {
            this.trainingGridLogged = true;
            DalamudServices.PluginLog.Information($"[LKami9SquadronHelper] 训练窗口可点目标 {hits.Count} 个（按屏幕位置排序）：");
            for (var i = 0; i < hits.Count; i++)
            {
                DalamudServices.PluginLog.Information(
                    $"[DIAG]   #{i} id={hits[i].NodeId} pos=({hits[i].X:0},{hits[i].Y:0}) " +
                    $"viaCallback={hits[i].ViaCallback} text='{hits[i].Text}'");
            }
        }

        var index = (int)kind;
        if (index < 0 || index >= hits.Count) return false;

        var hit = hits[index];
        if (hit.ViaCallback)
        {
            // 没有 Button 组件时，按节点 id 发回调（很多 ULD 用 nodeId 当 callback id）
            addon->FireCallbackInt((int)hit.NodeId);
            return true;
        }

        return this.DoClick(addon, hit.Button, this.courseClickVariant);
    }

    /// <summary>
    /// 确认 SelectYesno：按 DalamudMCP 的 request_addon_button 做法，找到 YesButton 的
    /// ButtonClick 事件并派发给 addon listener（和点课程格同一套机制）；拿不到按钮才退回 FireCallbackInt(0)。
    /// </summary>
    private unsafe bool ConfirmSelectYesno(AtkUnitBase* yesno)
    {
        if (yesno == null) return false;

        var typed = (AddonSelectYesno*)yesno;
        if (typed->YesButton != null && this.DispatchButtonClickEvent(yesno, typed->YesButton))
        {
            DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 确认框：已派发 YesButton 的 ButtonClick");
            return true;
        }

        var fired = yesno->FireCallbackInt(0);
        DalamudServices.PluginLog.Information($"[LKami9SquadronHelper] 确认框：退回 FireCallbackInt(0)（=> {fired}）");
        return true;
    }

    /// <summary>
    /// 点掉训练确认框（SelectYesno）。实机确认：确认框就是标准 SelectYesno，
    /// 所以直接点它的 YesButton（结构定位，不依赖按钮文本）；拿不到按钮时退回 Callback(0)。
    /// </summary>
    private unsafe bool TryConfirmYesNo()
    {
        var yesno = this.FindAddon("SelectYesno");
        if (yesno == null || !yesno->IsVisible)
        {
            this.autoTrainYesnoPending = false;
            return false;
        }

        if (this.autoTrainYesnoPending) return false;

        this.autoTrainYesnoPending = true;
        return this.ConfirmSelectYesno(yesno);
    }

    /// <summary>
    /// 点掉训练确认框。确认框不一定在 GcArmyTraining 里（实机：点完课程后该 addon 仍是 40 个节点），
    /// 所以依次尝试 SelectYesno → GcArmyTraining 内部按钮 → 所有可见界面里的「确定 / 确认」。
    /// </summary>
    private unsafe bool TryConfirmTrainingCourse()
    {
        var yesno = this.FindAddon("SelectYesno");
        if (yesno != null && yesno->IsVisible)
        {
            if (this.autoTrainYesnoPending)
            {
                this.autoTrainNextStep = DateTime.UtcNow.AddMilliseconds(300);
                return false;
            }

            this.autoTrainYesnoPending = true;
            yesno->Callback(0);
            return true;
        }

        this.autoTrainYesnoPending = false;

        var training = this.FindAddon("GcArmyTraining");
        if (training != null && training->IsVisible && this.TryClickTrainingStart(training))
        {
            return true;
        }

        return this.TryClickConfirmAnywhere();
    }

    /// <summary>在所有可见界面里找「确定 / 确认」按钮并点击（确认框是独立 addon 时的兜底）。</summary>
    private unsafe bool TryClickConfirmAnywhere()
    {
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null) return false;

        foreach (var entry in manager->AllLoadedUnitsList.Entries)
        {
            var unit = entry.Value;
            if (unit == null || !unit->IsVisible) continue;

            var name = unit->NameString.ToString();
            if (string.IsNullOrEmpty(name)) continue;
            if (name == "GcArmyTraining" || name == "SelectYesno") continue;

            // 只扫 GcArmy* 界面，不做全量扫描，避免碰到不认识的界面
            if (!name.StartsWith("GcArmy", StringComparison.Ordinal)) continue;

            foreach (var keyword in new[] { "确定", "确认", "开始训练" })
            {
                if (!this.TryClickButtonByText(unit, keyword)) continue;

                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动训练：在界面「{name}」里点了「{keyword}」");
                return true;
            }
        }

        return false;
    }

    /// <summary>训练窗口里「开始训练 / 确定」一类的按钮（排除关闭 / 取消）。</summary>
    private unsafe bool TryClickTrainingStart(AtkUnitBase* addon)
    {
        foreach (var keyword in new[] { "开始训练", "开始", "确定", "确认", "决定" })
        {
            if (this.TryClickButtonByText(addon, keyword)) return true;
        }

        return false;
    }

    /// <summary>训练已经开始（1 小时内开不了下一门）就停下。</summary>
    private void StopIfTrainingStarted()
    {
        var started = this.ActiveTrainingCourse();
        if (started == 0 || started == this.activeTrainingBefore) return;
        if (this.autoTrainCourseIndex >= this.plan.Courses.Count) return;

        this.autoTraining = false;
        this.autoTrainStatusKey = "AutoTrain.State.Started";
        DalamudServices.PluginLog.Information(
            $"[LKami9SquadronHelper] 自动训练：训练已开始（course={started}），剩余 {this.plan.Courses.Count - this.autoTrainCourseIndex} 门等本次结束");
    }

    /// <summary>当前进行中的训练课程 id（0 = 没有）。</summary>
    private unsafe ushort ActiveTrainingCourse()
    {
        try
        {
            var state = PlayerState.Instance();
            return state == null ? (ushort)0 : state->ActiveGcArmyTraining;
        }
        catch
        {
            return 0;
        }
    }

    private void TouchAutoTrain(int delayMs)
    {
        this.autoTrainDeadline = DateTime.UtcNow.AddSeconds(90);
        this.autoTrainNextStep = DateTime.UtcNow.AddMilliseconds(delayMs);
    }

    /// <summary>会议板主菜单里「打开训练菜单」的索引；排除「中止 / 查看 / 取消」。</summary>
    private int FindTrainingEntry(List<string> entries)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            var text = NormalizeText(entries[i]);
            if (text.Length == 0) continue;
            if (!text.Contains("训练")) continue;
            if (text.Contains("中止") || text.Contains("查看") || text.Contains("取消")) continue;

            // 课程条目形如「基础训练体能」也含「训练」，只认「打开…」「…菜单」或极短文案
            if (text.Contains("打开") || text.Contains("菜单") || text.Length <= 2) return i;
        }

        return -1;
    }

    /// <summary>课程 → 匹配菜单项用的关键词（「基础 / 组合」的区分由 FindCourseInEntries 处理）。</summary>
    private static string[] CourseTokens(CourseKind kind) => kind switch
    {
        CourseKind.Phys => new[] { "体能" },
        CourseKind.Ment => new[] { "心智" },
        CourseKind.Tact => new[] { "战术" },
        CourseKind.PhysMent => new[] { "体能", "心智" },
        CourseKind.PhysTact => new[] { "体能", "战术" },
        CourseKind.MentTact => new[] { "心智", "战术" },
        _ => new[] { "体能" },
    };

    private static bool IsCombinedCourse(CourseKind kind) =>
        kind is CourseKind.PhysMent or CourseKind.PhysTact or CourseKind.MentTact;

    private int FindCourseInEntries(List<string> entries, CourseKind kind)
    {
        var tokens = CourseTokens(kind);
        var combined = IsCombinedCourse(kind);

        for (var i = 0; i < entries.Count; i++)
        {
            var text = NormalizeText(entries[i]);
            if (text.Length == 0) continue;
            if (text.Contains("中止") || text.Contains("取消") || text.Contains("查看") || text.Contains("打开")) continue;
            if (text.Contains("组合") != combined) continue;

            var all = true;
            foreach (var token in tokens)
            {
                if (!text.Contains(token))
                {
                    all = false;
                    break;
                }
            }

            if (all) return i;
        }

        return -1;
    }


    /// <summary>自动面试：对建议录取的候选点「录取」，建议放行的点「拒绝」。</summary>
    private void StartAutoRecruit()
    {
        this.autoRecruiting = true;
        this.autoRecruitNextStep = DateTime.MinValue;
        this.autoRecruitStatusKey = "AutoRecruit.State.WaitProfile";
        this.autoRecruitFailCount = 0;
        this.nextRecruitOpen = DateTime.MinValue;
        this.autoRecruitDeadline = DateTime.UtcNow.AddSeconds(60);
        DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 自动面试开始（全自动，将自动打开志愿书面板）");
    }

    private void StopAutoRecruit()
    {
        this.autoRecruiting = false;
        this.autoRecruitStatusKey = "AutoRecruit.State.Idle";
        DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 自动面试已停止");
    }

    /// <summary>
    /// 自动面试状态机：按当前志愿书候选的评估结果（含用户勾选目标），
    /// 通过志愿书面板的确认框（SelectYesno）执行录取/拒绝。
    /// 全自动：打开志愿书面板（GcArmyMenberProfile）→ 点「面试」触发确认框 → 按评估点录取/拒绝。
    /// </summary>
    private unsafe void StepAutoRecruit()
    {
        if (DateTime.UtcNow < this.autoRecruitNextStep) return;

        if (DateTime.UtcNow > this.autoRecruitDeadline)
        {
            this.autoRecruiting = false;
            this.autoRecruitStatusKey = "AutoRecruit.State.Done";
            DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] 自动面试超时（60 秒没有进展），已停止");
            this.DumpAutomationSnapshot("自动面试超时");
            return;
        }

        // ① 确认框：0 = 是（录取），1 = 否（拒绝）
        var yesno = this.FindAddon("SelectYesno");
        if (yesno != null && yesno->IsVisible)
        {
            this.EvaluateRecruit(out var take);
            yesno->FireCallbackInt(take ? 0 : 1);
            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 自动面试：对「{this.recruitName}」{(take ? "录取" : "拒绝")}");
            this.autoRecruitStatusKey = "AutoRecruit.State.Done";
            this.autoRecruiting = false;
            this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(800);
            return;
        }

        this.EvaluateRecruit(out var recommend);

        // ② 满员录取：游戏弹出「选择要替换的队员」菜单（SelectString）
        if (recommend && this.members.Count >= 8 && this.config.AutoReplace)
        {
            var replaceMenu = this.FindAddon("SelectString");
            if (replaceMenu != null && replaceMenu->IsVisible)
            {
                var victimIndex = this.FindReplaceableMemberIndex(replaceMenu);
                if (victimIndex >= 0)
                {
                    replaceMenu->FireCallbackInt(victimIndex);
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 自动面试：替换选择第 {victimIndex} 项（未锁定成员）");
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(900);
                    return;
                }

                this.DumpMenuEntries(replaceMenu);
                this.autoRecruitStatusKey = "AutoRecruit.State.Done";
                this.autoRecruiting = false;
                DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] 自动面试：满员且没有可替换的未锁定成员，已中止");
                return;
            }
        }

        // ③ 志愿书面板没开就提示玩家自己打开。
        //    注意：不要用 AgentId.GcArmyMenberProfile 的 Show() 硬开——实机验证会直接把游戏打崩
        //    （这个面板是数据驱动的，必须走正常流程打开）。
        if (!this.recruitPresent)
        {
            this.autoRecruitStatusKey = "AutoRecruit.State.WaitProfileManual";
            this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(800);
            return;
        }

        var addon = this.FindAddon("GcArmyMenberProfile", "GcArmyMemberProfile");
        if (addon == null || !addon->IsVisible)
        {
            this.autoRecruitStatusKey = "AutoRecruit.State.WaitProfile";
            this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(800);
            return;
        }

        // ④ 面板按钮文本来自 AtkValues[15]（实机日志：15='面试' 16='不采用' 17='稍后再定'）。
        //    节点树里的按钮文本有时读不到，这里先按 AtkValues 的文本匹配，失败则转储结构。
        var interview = AtkStr(addon, 15);
        if (string.IsNullOrWhiteSpace(interview)) interview = this.T("AutoRecruit.Action.Interview");

        if (this.TryClickButtonByText(addon, interview.Trim()))
        {
            this.autoRecruitStatusKey = "AutoRecruit.State.Decide";
            this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(900);
            this.autoRecruitFailCount = 0;
            this.autoRecruitDeadline = DateTime.UtcNow.AddSeconds(60);
            return;
        }

        if (this.autoRecruitFailCount++ == 0)
        {
            this.DumpAddonButtons(addon);
            this.DumpAutomationSnapshot("自动面试：面板里找不到「面试」按钮");
            this.autoRecruitStatusKey = "AutoRecruit.CannotClick";
        }

        this.autoRecruitNextStep = DateTime.UtcNow.AddSeconds(2);
    }

    /// <summary>
    /// 在「选择要替换的队员」菜单里，找到第一个未锁定成员的索引。
    /// 菜单条目是成员名（或「成员名　职业」），按名字匹配未锁定成员。
    /// </summary>
    private unsafe int FindReplaceableMemberIndex(AtkUnitBase* menu)
    {
        try
        {
            var name = menu->NameString.ToString();
            var entryNames = name == "SelectString"
                ? ((AddonSelectString*)menu)->PopupMenu.EntryNames
                : ((AddonSelectIconString*)menu)->PopupMenu.EntryNames;
            var count = name == "SelectString"
                ? ((AddonSelectString*)menu)->PopupMenu.EntryCount
                : ((AddonSelectIconString*)menu)->PopupMenu.EntryCount;

            if (entryNames == null || count <= 0) return -1;

            for (var i = 0; i < count; i++)
            {
                var text = entryNames[i].ToString() ?? string.Empty;
                if (string.IsNullOrEmpty(text)) continue;

                // 匹配未锁定的成员：菜单项包含该成员名
                foreach (var member in this.members)
                {
                    if (this.config.LockedMembers.Contains(member.EnpcId)) continue;
                    if (text.Contains(member.Name, StringComparison.Ordinal))
                        return i;
                }
            }
        }
        catch { }

        return -1;
    }

    /// <summary>把界面里所有可见按钮的文本写到日志，辅助实机定位「面试/录取/拒绝」按钮。</summary>
    private unsafe void DumpAddonButtons(AtkUnitBase* addon)
    {
        if (addon == null) return;
        try
        {
            var root = addon->RootNode != null ? addon->RootNode : addon->UldManager.RootNode;

            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 界面「{addon->NameString}」的可见按钮（RootNode={(addon->RootNode != null)} nodes={addon->UldManager.NodeListCount}）：");

            var nodes = addon->UldManager.NodeList;
            if (nodes != null)
            {
                for (var i = 0; i < addon->UldManager.NodeListCount; i++)
                {
                    var node = nodes[i];
                    if (node == null) continue;
                    var componentNode = node->GetAsAtkComponentNode();
                    if (componentNode == null || componentNode->Component == null) continue;
                    if (componentNode->Component->GetComponentType() != ComponentType.Button) continue;
                    var button = (AtkComponentButton*)componentNode->Component;
                    if (button->OwnerNode == null || !button->OwnerNode->IsVisible()) continue;
                    DalamudServices.PluginLog.Information(
                        $"[DIAG]   按钮 id={button->OwnerNode->AtkResNode.NodeId} " +
                        $"pos=({button->OwnerNode->AtkResNode.ScreenX:0},{button->OwnerNode->AtkResNode.ScreenY:0}) " +
                        $"enabled={button->IsEnabled} text='{this.ReadButtonText(button)}'");
                }
            }

            // 树遍历留给 DumpAddonNodes，这里不重复输出
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 按钮枚举失败");
        }
    }

    private unsafe void DumpButtonsInTree(AtkResNode* node)
    {
        if (node == null) return;

        var componentNode = node->GetAsAtkComponentNode();
        if (componentNode != null)
        {
            var component = componentNode->Component;
            if (component != null && component->GetComponentType() == ComponentType.Button)
            {
                var button = (AtkComponentButton*)component;
                if (button->OwnerNode != null && button->OwnerNode->IsVisible())
                {
                    var text = this.ReadButtonText(button);
                    DalamudServices.PluginLog.Information(
                        $"[DIAG]   按钮 id={button->OwnerNode->AtkResNode.NodeId} " +
                        $"pos=({button->OwnerNode->AtkResNode.ScreenX:0},{button->OwnerNode->AtkResNode.ScreenY:0}) " +
                        $"enabled={button->IsEnabled} text='{text}'");
                }
            }
        }

        var child = node->ChildNode;
        while (child != null)
        {
            this.DumpButtonsInTree(child);
            child = child->NextSiblingNode;
        }
    }

    /// <summary>
    /// 遍历 Addon 的 ULD 节点树，找到文本匹配 targetText 的按钮并点击。
    /// 返回是否成功点击。这是自动训练/面试的通用交互原语，避免硬编码 nodeId。
    /// </summary>
    private unsafe bool TryClickButtonByText(AtkUnitBase* addon, string targetText)
    {
        if (addon == null || string.IsNullOrEmpty(targetText)) return false;

        try
        {
            var match = new Func<string, bool>(text => text.Contains(targetText, StringComparison.Ordinal));

            // 1) 常规节点树（RootNode 可能为空，动态窗口要走 UldManager）
            var root = addon->RootNode != null ? addon->RootNode : addon->UldManager.RootNode;
            if (root != null && this.ClickButtonMatching(addon, root, match)) return true;

            // 2) 退回节点数组，逐个节点单独判断（不递归，避免重复）
            var nodes = addon->UldManager.NodeList;
            if (nodes == null) return false;

            var count = addon->UldManager.NodeListCount;
            for (var i = 0; i < count; i++)
            {
                if (this.TryClickButtonNode(addon, nodes[i], match)) return true;
            }
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 按钮文本匹配点击失败");
        }

        return false;
    }

    /// <summary>只判断这一个节点是不是「文本匹配且可点」的按钮。</summary>
    private unsafe bool TryClickButtonNode(AtkUnitBase* addon, AtkResNode* node, Func<string, bool> match)
    {
        if (node == null || match == null) return false;

        var componentNode = node->GetAsAtkComponentNode();
        if (componentNode == null || componentNode->Component == null) return false;
        if (componentNode->Component->GetComponentType() != ComponentType.Button) return false;

        var button = (AtkComponentButton*)componentNode->Component;
        if (!button->IsEnabled || button->OwnerNode == null || !button->OwnerNode->IsVisible()) return false;

        var text = this.ReadButtonText(button);
        if (string.IsNullOrEmpty(text) || !match(text)) return false;

        return this.DoClick(addon, button);
    }

    /// <summary>
    /// 真正点一下按钮。必须用 addon->ClickComponent(node, evt.Param, evt.State.EventType)，
    /// 直接调用 button->Click() 对这些界面只会产生悬停、不会触发点击（Omni 的 AutoIshgardRestoration 同款写法）。
    /// </summary>
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);

    /// <summary>
    /// 按 DalamudMCP 的 DispatchRegisteredButton 做法派发一次 ButtonClick：
    /// 节点的 AtkEventManager.Event 是条链（MouseOver / MouseOut / ButtonClick…），
    /// 要沿 NextEvent 找到 EventType == ButtonClick 的那一个，复制它、清掉 NextEvent，
    /// 再带一个栈上的 AtkEventData 调 listener->ReceiveEvent。只取链头只会触发悬停。
    /// </summary>
    private unsafe bool DispatchButtonClickEvent(AtkUnitBase* addon, AtkComponentButton* button)
    {
        try
        {
            var node = button->OwnerNode;
            if (node == null || addon == null) return false;

            AtkEvent* target = null;
            var count = 0;
            for (var item = node->AtkResNode.AtkEventManager.Event; item != null; item = item->NextEvent)
            {
                if (++count > 64) return false;
                if (item->State.EventType != AtkEventType.ButtonClick) continue;
                if (item->Listener == null) continue;
                if (item->Listener != (AtkEventListener*)addon) continue;
                target = item;
                break;
            }

            if (target == null || target->Listener == null || target->Listener->VirtualTable == null)
            {
                DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] 按钮事件链里没有 ButtonClick 事件（该节点只有悬停事件）");
                return false;
            }

            var notification = *target;
            notification.NextEvent = null;

            var eventData = new AtkEventData();
            target->Listener->ReceiveEvent(
                AtkEventType.ButtonClick,
                unchecked((int)notification.Param),
                &notification,
                &eventData);

            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 已派发 ButtonClick：node={node->AtkResNode.NodeId} param={notification.Param}");
            return true;
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 派发 ButtonClick 异常");
            return false;
        }
    }

    /// <summary>
    /// 真实鼠标左键点击节点中心。
    /// 节点 ScreenX/Y 是渲染分辨率（如 2560x1494）空间的，而窗口客户区可能更小（如 1706x996），
    /// 必须按 SwapChain 尺寸换算；点击后把光标移回原处。
    /// </summary>
    private unsafe bool RealMouseClick(AtkResNode* node)
    {
        try
        {
            if (node == null) return false;

            var hwnd = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
            if (hwnd == IntPtr.Zero) return false;

            if (GetForegroundWindow() != hwnd)
            {
                DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] 真实点击跳过：游戏窗口不在前台");
                return false;
            }

            var device = Device.Instance();
            if (device == null || device->SwapChain == null) return false;

            var renderWidth = device->SwapChain->Width;
            var renderHeight = device->SwapChain->Height;
            if (renderWidth == 0 || renderHeight == 0) return false;

            if (!GetClientRect(hwnd, out var rect)) return false;
            var clientWidth = rect.Right - rect.Left;
            var clientHeight = rect.Bottom - rect.Top;
            if (clientWidth <= 0 || clientHeight <= 0) return false;

            var scaleX = clientWidth / (float)renderWidth;
            var scaleY = clientHeight / (float)renderHeight;

            var clientX = (int)((node->ScreenX + node->Width / 2f) * scaleX);
            var clientY = (int)((node->ScreenY + node->Height / 2f) * scaleY);

            var point = new POINT { X = clientX, Y = clientY };
            if (!ClientToScreen(hwnd, ref point)) return false;

            GetCursorPos(out var previous);
            SetCursorPos(point.X, point.Y);
            mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); // LEFTDOWN
            mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); // LEFTUP
            SetCursorPos(previous.X, previous.Y);

            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 真实点击：render=({node->ScreenX:0},{node->ScreenY:0}) 尺寸={renderWidth}x{renderHeight} " +
                $"客户区={clientWidth}x{clientHeight} → 屏幕=({point.X},{point.Y})");

            return true;
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 真实点击异常");
            return false;
        }
    }

    private unsafe bool DoClick(AtkUnitBase* addon, AtkComponentButton* button, int variant = 0)
    {
        if (addon == null || button == null) return false;

        var node = button->OwnerNode;
        if (node == null) return false;

        var registered = node->AtkResNode.AtkEventManager.Event;
        var param = registered != null ? (int)registered->Param : 0;
        var eventType = registered != null ? registered->State.EventType : AtkEventType.ButtonClick;
        var nodeId = (int)node->AtkResNode.NodeId;

        // 实机：训练格子的 AtkEvent.Param 才是 dataid（课程 id 2..8），nodeId 只是界面编号。
        // 玩家左键最终也是把 dataid 交给 addon，所以这里优先按 dataid 走回调 / 事件派发。
        var dataId = registered != null ? (int)registered->Param : nodeId;

        switch (variant)
        {
            case 5:
            {
                // 双值回调 (dataid, 0)
                var values = stackalloc AtkValue[2];
                values[0].Type = AtkValueType.Int;
                values[0].Int = dataId;
                values[1].Type = AtkValueType.Int;
                values[1].Int = 0;
                addon->FireCallback(2, values, true);
                return true;
            }

            case 6:
            {
                // 双值回调 (0, dataid)
                var values = stackalloc AtkValue[2];
                values[0].Type = AtkValueType.Int;
                values[0].Int = 0;
                values[1].Type = AtkValueType.Int;
                values[1].Int = dataId;
                addon->FireCallback(2, values, true);
                return true;
            }

            case 9:
            {
                // DalamudMCP 同款：沿事件链找 ButtonClick 并派发
                return this.DispatchButtonClickEvent(addon, button);
            }

            case 8:
            {
                // 真实 Win32 左键点击（会短暂移动光标）。图标格子只认真实点击。
                return this.RealMouseClick((AtkResNode*)node);
            }

            case 7:
            {
                // 直接把事件派发给注册的 listener（游戏内部点击走的也是这条路）
                if (registered == null || registered->Listener == null) return false;

                var eventData = stackalloc AtkEventData[1];
                registered->Listener->ReceiveEvent(AtkEventType.MouseClick, dataId, registered, eventData);
                return true;
            }

            case 1:
                addon->ClickComponent(node, param, AtkEventType.MouseClick);
                return true;

            case 2:
                addon->ClickComponent(node, nodeId, AtkEventType.MouseClick);
                return true;

            case 3:
                addon->ClickComponent(node, param, AtkEventType.ButtonRelease);
                return true;

            case 4:
                addon->ClickComponent(node, param, AtkEventType.MouseDown);
                addon->ClickComponent(node, param, AtkEventType.MouseUp);
                return true;

            default:
                if (registered != null)
                {
                    addon->ClickComponent(node, param, eventType);
                    return true;
                }

                button->Click();
                return true;
        }
    }

    /// <summary>递归遍历节点树，找到文本包含 targetText 的按钮并点击。</summary>
    private unsafe bool ClickButtonInTree(AtkUnitBase* addon, AtkResNode* node, string targetText) =>
        this.ClickButtonMatching(addon, node, text => text.Contains(targetText, StringComparison.Ordinal));

    /// <summary>递归遍历节点树，点击第一个「文本满足谓词」的可见按钮。</summary>
    private unsafe bool ClickButtonMatching(AtkUnitBase* addon, AtkResNode* node, Func<string, bool> match)
    {
        if (node == null || match == null) return false;

        if (this.TryClickButtonNode(addon, node, match)) return true;

        var child = node->ChildNode;
        while (child != null)
        {
            if (this.ClickButtonMatching(addon, child, match)) return true;
            child = child->NextSiblingNode;
        }

        return false;
    }

    /// <summary>
    /// 读按钮文本：优先 ButtonTextNode；读不到再递归找按钮内部的文本节点。
    /// 志愿书面板的按钮文字挂在子节点上，直接读 ButtonTextNode 会拿到空串。
    /// </summary>
    private unsafe string ReadButtonText(AtkComponentButton* button)
    {
        if (button == null) return string.Empty;

        var textNode = button->ButtonTextNode;
        if (textNode != null)
        {
            var text = textNode->NodeText.ToString();
            if (!string.IsNullOrWhiteSpace(text)) return text;
        }

        return button->OwnerNode == null
            ? string.Empty
            : this.ReadNodeText(&button->OwnerNode->AtkResNode);
    }

    private unsafe string ReadNodeText(AtkResNode* node)
    {
        if (node == null) return string.Empty;

        if (node->Type == NodeType.Text)
        {
            var textNode = (AtkTextNode*)node;
            return textNode->NodeText.ToString() ?? string.Empty;
        }

        var builder = new System.Text.StringBuilder();
        var child = node->ChildNode;
        while (child != null)
        {
            var text = this.ReadNodeText(child);
            if (!string.IsNullOrEmpty(text)) builder.Append(text);
            child = child->NextSiblingNode;
        }

        return builder.ToString();
    }

    /// <summary>
    /// 在 SelectString / SelectIconString 菜单里，按一组关键词找到匹配项的索引。
    /// 要求每个关键词都出现在菜单项文本里（用于区分「基础训练：体能」和「组合训练：体能＆心智」）。
    /// </summary>
    private unsafe int FindMenuEntry(AtkUnitBase* menu, string[] keywords)
    {
        if (menu == null || keywords == null || keywords.Length == 0) return -1;

        try
        {
            var name = menu->NameString.ToString();
            if (name == "SelectString")
            {
                var select = (AddonSelectString*)menu;
                var entryNames = select->PopupMenu.EntryNames;
                var count = select->PopupMenu.EntryCount;
                if (entryNames == null || count <= 0) return -1;

                for (var i = 0; i < count; i++)
                {
                    var text = entryNames[i].ToString() ?? string.Empty;
                    if (string.IsNullOrEmpty(text)) continue;
                    if (keywords.All(kw => text.Contains(kw, StringComparison.Ordinal))) return i;
                }
            }
            else if (name == "SelectIconString")
            {
                var selectIcon = (AddonSelectIconString*)menu;
                var entryNames = selectIcon->PopupMenu.EntryNames;
                var count = selectIcon->PopupMenu.EntryCount;
                if (entryNames == null || count <= 0) return -1;

                for (var i = 0; i < count; i++)
                {
                    var text = entryNames[i].ToString() ?? string.Empty;
                    if (string.IsNullOrEmpty(text)) continue;
                    if (keywords.All(kw => text.Contains(kw, StringComparison.Ordinal))) return i;
                }
            }
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 菜单项匹配失败");
        }

        return -1;
    }

    /// <summary>把 SelectString / SelectIconString 菜单的所有条目写到日志，辅助实机校准关键词。</summary>
    private unsafe void DumpMenuEntries(AtkUnitBase* menu)
    {
        if (menu == null) return;

        try
        {
            var name = menu->NameString.ToString();

            if (name == "SelectString")
            {
                var select = (AddonSelectString*)menu;
                var entryNames = select->PopupMenu.EntryNames;
                var count = select->PopupMenu.EntryCount;
                if (entryNames == null) return;

                DalamudServices.PluginLog.Information($"[LKami9SquadronHelper] 菜单「{name}」共 {count} 项：");
                for (var i = 0; i < count; i++)
                {
                    var text = entryNames[i].ToString() ?? string.Empty;
                    DalamudServices.PluginLog.Information($"[DIAG]   [{i}] '{text}'");
                }
            }
            else if (name == "SelectIconString")
            {
                var selectIcon = (AddonSelectIconString*)menu;
                var entryNames = selectIcon->PopupMenu.EntryNames;
                var count = selectIcon->PopupMenu.EntryCount;
                if (entryNames == null) return;

                DalamudServices.PluginLog.Information($"[LKami9SquadronHelper] 菜单「{name}」共 {count} 项：");
                for (var i = 0; i < count; i++)
                {
                    var text = entryNames[i].ToString() ?? string.Empty;
                    DalamudServices.PluginLog.Information($"[DIAG]   [{i}] '{text}'");
                }
            }
        }
        catch { }
    }

    #endregion

    #region 自动派遣 / 结算

    private enum DispatchPhase
    {
        OpenBoard,
        SelectMission,
        VerifySelection,
        Dispatch,
        Confirm,
    }

    private void StartAutoDispatch()
    {
        var mission = this.TargetMission();
        if (mission is null)
        {
            this.autoDispatchStatusKey = "AutoDispatch.State.NoTarget";
            return;
        }

        this.autoDispatching = true;
        this.dispatchPhase = DispatchPhase.OpenBoard;
        this.dispatchMissionName = mission.Name;
        this.autoDispatchStatusKey = "AutoDispatch.State.OpenBoard";
        this.autoDispatchNextStep = DateTime.MinValue;
        this.autoDispatchDeadline = DateTime.UtcNow.AddSeconds(120);
        this.autoDispatchDiagDumped = false;
        this.autoDispatchOpenAttempts = 0;
        this.autoDispatchAttempts = 0;
        this.dispatchYesnoPending = false;

        DalamudServices.PluginLog.Information(
            $"[LKami9SquadronHelper] 自动派遣开始：目标「{mission.Name}」");
    }

    private void StopAutoDispatch(bool done = false)
    {
        this.autoDispatching = false;
        this.autoDispatchStatusKey = done ? "AutoDispatch.State.Done" : "AutoDispatch.State.Idle";
        DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 自动派遣已停止");
    }

    /// <summary>
    /// 自动派遣状态机：打开 GcArmyExpedition → 按 MissionInfo 找到目标行 → 选中并点「出发」→ 确认。
    /// 任务板的按钮布局没有实机校准过，每一步都有诊断日志兜底。
    /// </summary>
    private unsafe void StepAutoDispatch()
    {
        if (!this.autoDispatching) return;
        if (DateTime.UtcNow < this.autoDispatchNextStep) return;

        if (DateTime.UtcNow > this.autoDispatchDeadline)
        {
            this.autoDispatchStatusKey = "AutoDispatch.State.Stuck";
            this.DumpAutomationSnapshot("自动派遣超时");
            this.StopAutoDispatch();
            return;
        }

        // 确认框：0 = 是。同一帧连点会重复提交，用 pending 去重
        var yesno = this.FindAddon("SelectYesno");
        if (yesno != null && yesno->IsVisible)
        {
            if (this.dispatchYesnoPending)
            {
                this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(400);
                return;
            }

            this.dispatchYesnoPending = true;
            yesno->FireCallbackInt(0);
            this.autoDispatchStatusKey = "AutoDispatch.State.Confirm";
            this.dispatchPhase = DispatchPhase.Confirm;
            this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(900);
            return;
        }

        this.dispatchYesnoPending = false;

        if (this.autoDispatchAttempts > 15)
        {
            this.autoDispatchStatusKey = "AutoDispatch.State.Stuck";
            this.DumpAutomationSnapshot("自动派遣：连续 15 次操作没有进展");
            this.StopAutoDispatch();
            return;
        }

        // 分队任务板：和「打开游戏任务窗口」完全一样，直接 Show(AgentId.GcArmyExpedition)，
        // addon 名就是 GcArmyExpedition。（GcArmyCapture 是分队攻略任务板，不能用）
        var addon = this.FindAddon("GcArmyExpedition");
        if (addon == null || !addon->IsVisible)
        {
            if (DateTime.UtcNow >= this.nextDispatchOpen)
            {
                this.nextDispatchOpen = DateTime.UtcNow.AddSeconds(2);
                this.autoDispatchOpenAttempts++;
                this.OpenArmyAgent(AgentId.GcArmyExpedition, "分队任务板");

                if (this.autoDispatchOpenAttempts == 4 && !this.autoDispatchDiagDumped)
                {
                    this.autoDispatchDiagDumped = true;
                    this.DumpAutomationSnapshot("自动派遣：分队任务板没有出现");
                }
            }

            this.autoDispatchStatusKey = "AutoDispatch.State.OpenBoard";
            this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(800);
            return;
        }

        switch (this.dispatchPhase)
        {
            case DispatchPhase.OpenBoard:
                this.dispatchPhase = DispatchPhase.SelectMission;
                this.autoDispatchStatusKey = "AutoDispatch.State.SelectMission";
                this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(600);
                return;

            case DispatchPhase.SelectMission:
            {
                var row = this.FindMissionRowIndex();
                if (row == -2)
                {
                    this.autoDispatchStatusKey = "AutoDispatch.State.Ambiguous";
                    DalamudServices.PluginLog.Warning(
                        "[LKami9SquadronHelper] 自动派遣：任务板上有多个同等级任务，无法区分，已停止");
                    this.StopAutoDispatch();
                    return;
                }

                if (row < 0)
                {
                    this.autoDispatchStatusKey = "AutoDispatch.State.NotOnBoard";
                    DalamudServices.PluginLog.Warning(
                        "[LKami9SquadronHelper] 自动派遣：目标任务不在当前任务板可选列表里，已停止");
                    this.StopAutoDispatch();
                    return;
                }

                var agent = AgentGcArmyExpedition.Instance();
                if (agent != null) agent->SelectedRow = row;

                var typedAddon = (AddonGcArmyExpedition*)addon;
                if (typedAddon->MissionList != null) typedAddon->MissionList->SelectedItemIndex = row;

                this.autoDispatchAttempts++;
                addon->FireCallbackInt(row);

                var boardTeam = this.ReadBoardMemberSelection();
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动派遣：选中任务行 {row}「{this.dispatchMissionName}」，任务板上场 {(boardTeam.Count == 0 ? "（未读取）" : string.Join("、", boardTeam))}");
                this.dispatchPhase = DispatchPhase.VerifySelection;
                this.autoDispatchStatusKey = "AutoDispatch.State.Verify";
                this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(800);
                return;
            }

            case DispatchPhase.VerifySelection:
            {
                // 只有确认「当前选中的就是目标任务」才点开始，避免误开别的本（消耗军票）
                var target = this.TargetMission();
                var board = this.FindAddon("GcArmyExpedition");
                var selectedRow = board != null && ((AddonGcArmyExpedition*)board)->MissionList != null
                    ? ((AddonGcArmyExpedition*)board)->MissionList->SelectedItemIndex
                    : -1;
                var selectedName = board != null && selectedRow >= 0 ? MissionAtkValue(board, selectedRow, 1).Trim() : string.Empty;
                var selectedLevel = this.CurrentSelectedMissionLevel();
                var targetLevel = target?.RequiredLevel ?? -1;
                if (target is null || selectedRow < 0)
                {
                    this.autoDispatchStatusKey = "AutoDispatch.State.NotSelected";
                    DalamudServices.PluginLog.Warning(
                        "[LKami9SquadronHelper] 自动派遣：读不到当前选中的任务，未点击「任务开始」");
                    this.DumpAutomationSnapshot("自动派遣：选中任务无法确认");
                    this.StopAutoDispatch();
                    return;
                }

                var rowId = this.SelectedMissionRowId();
                var rowIdMatched = target is not null && rowId != 0 && rowId == (int)target.RowId;
                if (rowId != 0)
                {
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 自动派遣：当前选中 RowId={rowId}，目标 RowId={(target is null ? 0 : (int)target.RowId)}");
                }

                var nameMatched = selectedName.Length > 0
                                  && (selectedName.Contains(target.Name, StringComparison.Ordinal)
                                      || target.Name.Contains(selectedName, StringComparison.Ordinal));

                if (!rowIdMatched && !nameMatched && selectedLevel != targetLevel)
                {
                    this.autoDispatchAttempts++;
                    this.autoDispatchStatusKey = "AutoDispatch.State.Verify";
                    this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(800);
                    return;
                }

                this.dispatchPhase = DispatchPhase.Dispatch;
                this.autoDispatchStatusKey = "AutoDispatch.State.Dispatch";
                this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(400);
                return;
            }

            case DispatchPhase.Dispatch:
            {
                var typedBoard = (AddonGcArmyExpedition*)addon;
                var clicked = typedBoard->DeployButton != null && this.DoClick(addon, typedBoard->DeployButton);
                if (!clicked) clicked = this.TryClickButtonByText(addon, "任务开始");
                if (!clicked) clicked = this.TryClickButtonByText(addon, this.T("AutoDispatch.Action.Dispatch2"))
                              || this.TryClickButtonByText(addon, this.T("AutoDispatch.Action.Dispatch"))
                              || this.TryClickButtonByText(addon, this.T("AutoDispatch.Action.Start"))
                              || this.TryClickButtonByText(addon, "派遣任务")
                              || this.TryClickButtonByText(addon, "开始");

                if (clicked)
                {
                    this.autoDispatchAttempts++;
                    this.autoDispatchStatusKey = "AutoDispatch.State.Dispatch";
                    this.dispatchPhase = DispatchPhase.Confirm;
                    this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(1000);
                    return;
                }

                if (!this.autoDispatchDiagDumped)
                {
                    this.autoDispatchDiagDumped = true;
                    this.DumpAutomationSnapshot("自动派遣：找不到「出发」按钮");
                }

                this.autoDispatchStatusKey = "AutoDispatch.State.Dispatch";
                this.autoDispatchNextStep = DateTime.UtcNow.AddSeconds(1);
                return;
            }

            case DispatchPhase.Confirm:
            {
                var data = GcArmyManager.Instance()->Data;
                if (data != null && data->CurrentExpedition != 0)
                {
                    this.autoDispatchStatusKey = "AutoDispatch.State.Done";
                    DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 自动派遣：任务已开始");
                    this.StopAutoDispatch(done: true);
                    return;
                }

                this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(800);
                return;
            }
        }
    }

    /// <summary>
    /// 任务板当前选中任务的 RowId。Squadronista 发现它在 GcArmyExpeditionData + 6536
    /// （ClientStructs 里没有命名这个字段），比按名字/等级猜可靠得多。
    /// </summary>
    private unsafe int SelectedMissionRowId()
    {
        try
        {
            var agent = AgentGcArmyExpedition.Instance();
            if (agent == null || agent->ExpeditionData == null) return 0;

            return *(int*)((byte*)agent->ExpeditionData + 6536);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>任务板当前选中任务的等级（读不到返回 -1）。</summary>
    private unsafe int CurrentSelectedMissionLevel()
    {
        try
        {
            var agent = AgentGcArmyExpedition.Instance();
            if (agent == null || agent->ExpeditionData == null) return -1;

            var data = agent->ExpeditionData;
            var row = agent->SelectedRow;
            var count = Math.Clamp(data->NumEntries, 0, 50);
            if (row < 0 || row >= count) return -1;

            var infos = data->MissionInfo;
            if (row >= infos.Length) return -1;

            return infos[row].Level;
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>
    /// 读任务板某一行的某个 AtkValue。
    /// 参考 SquadronSolver：任务信息从索引 10 开始，每行 4 个值，名字在 +1、等级文本在 +2。
    /// </summary>
    private static unsafe string MissionAtkValue(AtkUnitBase* addon, int row, int offset)
        => AtkStr(addon, 10 + row * 4 + offset);

    /// <summary>在任务板上按名字找目标任务的列表行号（读不到名字时退化为等级文本匹配）。</summary>
    private unsafe int FindMissionRowIndex()
    {
        try
        {
            var addon = this.FindAddon("GcArmyExpedition");
            if (addon == null) return -1;

            var target = this.TargetMission();
            if (target is null) return -1;

            var typed = (AddonGcArmyExpedition*)addon;
            var list = typed->MissionList;
            if (list == null) return -1;

            var count = Math.Clamp(list->ListLength, 0, 20);
            var names = new List<string>();
            var hit = -1;

            for (var i = 0; i < count; i++)
            {
                var name = MissionAtkValue(addon, i, 1).Trim();
                names.Add($"{i}:{name}");

                if (hit >= 0 || name.Length == 0) continue;
                if (name.Contains(target.Name, StringComparison.Ordinal)
                    || target.Name.Contains(name, StringComparison.Ordinal))
                {
                    hit = i;
                }
            }

            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 自动派遣：任务板 {count} 行（{string.Join(" | ", names)}），目标「{target.Name}」→ 行 {hit}");

            return hit;
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 读取任务板列表失败");
            return -1;
        }
    }

    /// <summary>结算界面出现时自动确认领取。</summary>
    private unsafe void TryClaimExpeditionResult(bool force = false)
    {
        if (!force && DateTime.UtcNow < this.nextResultScan) return;
        this.nextResultScan = DateTime.UtcNow.AddSeconds(1);

        var addon = this.FindAddon("GcArmyExpeditionResult");
        if (addon == null || !addon->IsVisible) return;

        if (this.TryClickButtonByText(addon, "确认") || this.TryClickButtonByText(addon, "确定"))
        {
            DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 已点击任务结算的确认按钮");
            this.nextResultScan = DateTime.UtcNow.AddSeconds(3);
            return;
        }

        addon->FireCallbackInt(0);
        DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 任务结算界面：已发送默认确认（0）");
        this.nextResultScan = DateTime.UtcNow.AddSeconds(3);
    }

    /// <summary>当前进行中的任务名（没有则返回 null）。</summary>
    private unsafe string? CurrentExpeditionName()
    {
        try
        {
            var data = GcArmyManager.Instance()->Data;
            if (data == null || data->CurrentExpedition == 0) return null;

            var sheet = DalamudServices.DataManager.GetExcelSheet<GcArmyExpedition>();
            var row = sheet.GetRowOrDefault(data->CurrentExpedition);
            if (row is null) return null;

            var name = row.Value.Name.ToString();
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch
        {
            return null;
        }
    }

    #endregion


    #region 任务板实时读取（参考 SquadronPlanner / SquadronSolver）

    private static unsafe AtkResNode* FindNodeInUld(ref AtkUldManager uld, uint nodeId)
    {
        if (uld.NodeList == null) return null;

        for (var i = 0; i < uld.NodeListCount; i++)
        {
            var node = uld.NodeList[i];
            if (node != null && node->NodeId == nodeId) return node;
        }

        return null;
    }

    private static unsafe AtkComponentBase* ComponentOf(AtkResNode* node)
    {
        if (node == null) return null;
        if ((ushort)node->Type < 1000) return null;
        return ((AtkComponentNode*)node)->Component;
    }

    /// <summary>组件里第一个能解析成数字的文本节点。</summary>
    private static unsafe int? FirstNumberIn(AtkComponentBase* component)
    {
        if (component == null || component->UldManager.NodeList == null) return null;

        ref var uld = ref component->UldManager;
        for (var i = 0; i < uld.NodeListCount; i++)
        {
            var node = uld.NodeList[i];
            if (node == null || node->Type != NodeType.Text) continue;
            if (TryParseLeadingInt(((AtkTextNode*)node)->NodeText.ToString() ?? string.Empty, out var value))
                return value;
        }

        return null;
    }

    /// <summary>
    /// 读任务板上的一块三项数值。容器节点 40 = 任务需求，43 = 当前战力；
    /// 容器内组件 NodeId 2 / 4 / 6 分别是体 / 心 / 战（SquadronPlanner 实测）。
    /// </summary>
    private static unsafe SquadStats? ReadBoardStats(AtkUnitBase* addon, uint containerNodeId)
    {
        if (addon == null || !addon->IsVisible) return null;

        var container = ComponentOf(FindNodeInUld(ref addon->UldManager, containerNodeId));
        if (container == null) return null;

        int? Shown(uint nodeId) => FirstNumberIn(ComponentOf(FindNodeInUld(ref container->UldManager, nodeId)));

        if (Shown(2) is not { } physical || Shown(4) is not { } mental || Shown(6) is not { } tactical)
            return null;

        return new SquadStats(physical, mental, tactical);
    }

    /// <summary>任务板当前选中的任务需求（读不到返回 null）。</summary>
    private unsafe SquadStats? ReadBoardRequirement()
    {
        var addon = this.FindAddon("GcArmyExpedition");
        return addon == null ? null : ReadBoardStats(addon, 40);
    }

    /// <summary>任务板当前队伍战力（读不到返回 null）。</summary>
    private unsafe SquadStats? ReadBoardCurrent()
    {
        var addon = this.FindAddon("GcArmyExpedition");
        return addon == null ? null : ReadBoardStats(addon, 43);
    }

    /// <summary>
    /// 用任务板上的真实需求反推「任务参数索引」：
    /// 任务板上显示的需求必然等于某一个 ExpeditionParams 档位，比对成功就写回配置。
    /// </summary>
    private unsafe void CalibrateParamIndexFromBoard()
    {
        try
        {
            var requirement = this.ReadBoardRequirement();
            if (requirement is null)
            {
                DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] 校准失败：读不到任务板需求");
                return;
            }

            var rowId = this.SelectedMissionRowId();
            if (rowId <= 0)
            {
                DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] 校准失败：读不到任务板选中任务 RowId");
                return;
            }

            var sheet = DalamudServices.DataManager.GetExcelSheet<GcArmyExpedition>();
            var row = sheet.GetRowOrDefault((uint)rowId);
            if (row is null)
            {
                DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] 校准失败：表里没有 RowId " + rowId);
                return;
            }

            for (var index = 0; index < 6; index++)
            {
                var pick = this.ReadRequirementAt(row.Value, index);
                if (pick is null) continue;
                if (pick.Value.Stats.Physical != requirement.Value.Physical) continue;
                if (pick.Value.Stats.Mental != requirement.Value.Mental) continue;
                if (pick.Value.Stats.Tactical != requirement.Value.Tactical) continue;

                this.config.ParamIndex = index;
                this.RebuildMissionCache();
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 任务参数索引校准为 {index}（RowId={rowId}，需求 {requirement.Value.Physical}/{requirement.Value.Mental}/{requirement.Value.Tactical}）");
                this.boardCalibrateMessage = string.Format(this.T("Board.Calibrated"), index);
                return;
            }

            DalamudServices.PluginLog.Warning(
                $"[LKami9SquadronHelper] 校准失败：RowId={rowId} 的六组需求都对不上任务板 {requirement.Value.Physical}/{requirement.Value.Mental}/{requirement.Value.Tactical}");
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 校准异常");
        }
    }

    /// <summary>任务板上已勾选上场的队员（GcArmyMemberList 的 AtkValues：状态 5+15i、名字 6+15i）。</summary>
    private unsafe List<string> ReadBoardMemberSelection()
    {
        var names = new List<string>();

        var addon = this.FindAddon("GcArmyMemberList");
        if (addon == null || !addon->IsVisible) return names;

        for (var i = 0; i < 8; i++)
        {
            var nameIndex = 6 + 15 * i;
            var stateIndex = 5 + 15 * i;
            if (nameIndex >= addon->AtkValuesCount) break;

            var name = AtkStr(addon, nameIndex).Trim();
            if (name.Length == 0) continue;
            if ((AtkInt(addon, stateIndex) & 2) != 0) names.Add(name);
        }

        return names;
    }

    private string boardCalibrateMessage = string.Empty;

    #endregion

    #region 通用工具（AtkValues / 菜单 / 诊断）

    private static unsafe string AtkStr(AtkUnitBase* unit, int index)
    {
        if (unit == null || index < 0 || index >= unit->AtkValuesCount) return string.Empty;
        var value = unit->AtkValues[index];
        return value.Type == AtkValueType.String ? value.String.ToString() ?? string.Empty : string.Empty;
    }

    private static unsafe int AtkInt(AtkUnitBase* unit, int index)
    {
        if (unit == null || index < 0 || index >= unit->AtkValuesCount) return 0;
        var value = unit->AtkValues[index];
        return value.Type == AtkValueType.Int ? value.Int : 0;
    }

    private static bool TryParseLeadingInt(string text, out int value)
    {
        value = 0;
        if (string.IsNullOrEmpty(text)) return false;

        var digits = new System.Text.StringBuilder();
        foreach (var c in text)
        {
            if (char.IsDigit(c)) digits.Append(c);
            else if (digits.Length > 0) break;
        }

        return digits.Length > 0 && int.TryParse(digits.ToString(), out value);
    }

    /// <summary>去掉空格与常见标点，便于菜单文本匹配（「组合训练：体能＆心智」→「组合训练体能心智」）。</summary>
    private static string NormalizeText(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c)) continue;
            if (c is '：' or ':' or '＆' or '&' or '·' or '/' or '（' or '）' or '(' or ')' or '・') continue;
            builder.Append(c);
        }

        return builder.ToString();
    }

    /// <summary>把 SelectString / SelectIconString 的条目读成字符串列表。</summary>
    private unsafe List<string> ReadMenuEntries(AtkUnitBase* menu)
    {
        var entries = new List<string>();
        if (menu == null) return entries;

        try
        {
            var name = menu->NameString.ToString();

            if (name == "SelectString")
            {
                var names = ((AddonSelectString*)menu)->PopupMenu.EntryNames;
                var count = ((AddonSelectString*)menu)->PopupMenu.EntryCount;
                if (names == null || count <= 0) return entries;
                for (var i = 0; i < count; i++) entries.Add(names[i].ToString() ?? string.Empty);
            }
            else if (name == "SelectIconString")
            {
                var names = ((AddonSelectIconString*)menu)->PopupMenu.EntryNames;
                var count = ((AddonSelectIconString*)menu)->PopupMenu.EntryCount;
                if (names == null || count <= 0) return entries;
                for (var i = 0; i < count; i++) entries.Add(names[i].ToString() ?? string.Empty);
            }
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 读取菜单条目失败");
        }

        return entries;
    }

    private static RecruitEntry? LookupRecruitByName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;

        foreach (var entry in RecruitCatalog)
        {
            if (string.Equals(entry.Name, name, StringComparison.Ordinal)) return entry;
        }

        return null;
    }

    /// <summary>按职业中文名反查 ClassJob RowId（志愿书面板只给名字，GcArmyData 给的是 id）。</summary>
    private byte ResolveJobIdByName(string jobName)
    {
        if (string.IsNullOrWhiteSpace(jobName)) return 0;

        try
        {
            var sheet = DalamudServices.DataManager.GetExcelSheet<ClassJob>();
            foreach (var row in sheet)
            {
                if (row.RowId == 0) continue;
                if (string.Equals(row.Name.ToString(), jobName, StringComparison.Ordinal)) return (byte)row.RowId;
            }
        }
        catch { }

        return 0;
    }

    /// <summary>把所有可见界面、GcArmy 相关按钮与菜单条目写进日志，用于实机校准自动化流程。</summary>
    private unsafe void DumpAutomationSnapshot(string label)
    {
        try
        {
            DalamudServices.PluginLog.Information($"[LKami9SquadronHelper] === 自动化诊断：{label} ===");

            var manager = RaptureAtkUnitManager.Instance();
            if (manager == null)
            {
                DalamudServices.PluginLog.Information("[DIAG] RaptureAtkUnitManager 为 null");
                return;
            }

            foreach (var entry in manager->AllLoadedUnitsList.Entries)
            {
                var unit = entry.Value;
                if (unit == null) continue;

                var name = unit->NameString.ToString();
                if (string.IsNullOrEmpty(name) || !unit->IsVisible) continue;

                DalamudServices.PluginLog.Information($"[DIAG] 可见界面 '{name}' values={unit->AtkValuesCount}");

                // HUD 类（_ActionBar、_Status 等）没有可点按钮，跳过以免刷屏；其余界面都列按钮
                if (!name.StartsWith("_", StringComparison.Ordinal)) this.DumpAddonButtons(unit);
            }

            var current = this.FindAddon("SelectString", "SelectIconString");
            if (current != null && current->IsVisible) this.DumpMenuEntries(current);
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 诊断转储失败");
        }
    }

    #endregion

    private void DrawTraitTab()
    {
        var tokens = OmniTheme.Tokens;

        ImGui.Spacing();
        ImGui.TextWrapped(this.T("Hint.TraitNote"));
        ImGui.Spacing();

        // ── 目标吉兆（监控）──
        ImGui.TextColored(tokens.Accent, this.T("Trait.Target.Title"));
        ImGui.Spacing();
        ImGui.TextDisabled(this.T("Trait.Target.Hint"));
        ImGui.Spacing();

        var targetId = this.config.TargetTraitId;
        this.DrawTraitSelector(ref targetId);
        if (targetId != this.config.TargetTraitId)
        {
            this.config.TargetTraitId = targetId;
            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 目标吉兆设为 {targetId}（{(targetId == 0 ? "不监控" : this.TraitEffectText(targetId))}）");
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (!ImGui.BeginTable("###SquadronTraits", 5,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;

        ImGui.TableSetupColumn(this.T("Col.Name"));
        ImGui.TableSetupColumn(this.T("Col.ActiveTrait"));
        ImGui.TableSetupColumn(this.T("Col.InactiveTrait"));
        ImGui.TableSetupColumn(this.T("Col.Level"), ImGuiTableColumnFlags.WidthFixed, 50f);
        ImGui.TableSetupColumn(this.T("Col.Status"), ImGuiTableColumnFlags.WidthFixed, 110f);
        ImGui.TableHeadersRow();

        foreach (var member in this.members)
        {
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(member.Name);

            ImGui.TableNextColumn();
            if (string.IsNullOrEmpty(member.TraitActive)) ImGui.TextDisabled("—");
            else ImGui.TextColored(tokens.Success, member.TraitActive);

            ImGui.TableNextColumn();
            if (string.IsNullOrEmpty(member.TraitInactive)) ImGui.TextDisabled("—");
            else ImGui.TextColored(tokens.Warning, member.TraitInactive);

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(member.Level.ToString());

            ImGui.TableNextColumn();
            var locked = this.config.LockedMembers.Contains(member.EnpcId);
            var matchesTrait = targetId != 0 && member.TraitActiveId == targetId;
            if (matchesTrait)
                ImGui.TextColored(tokens.Success, this.T("Trait.Matches"));
            else if (locked)
                ImGui.TextColored(tokens.Warning, this.T("Trait.Target.Locked"));
            else
                ImGui.TextDisabled("—");
        }

        ImGui.EndTable();
    }

    /// <summary>目标吉兆下拉选择：从 GcArmyExpeditionTrait 表列出全部吉兆。</summary>
    private void DrawTraitSelector(ref uint targetId)
    {
        var noneLabel = this.T("Trait.TargetNone");
        var recommended = this.RecommendedTraitId();

        var preview = noneLabel;
        if (targetId != 0)
        {
            var label = this.TraitLabel(targetId);
            preview = targetId == recommended ? "★ " + label : label;
        }

        ImGui.SetNextItemWidth(OmniTheme.Scale(360f));
        if (!ImGui.BeginCombo("###TargetTrait", preview)) return;

        if (ImGui.Selectable(noneLabel, targetId == 0))
            targetId = 0;

        try
        {
            var sheet = DalamudServices.DataManager.GetExcelSheet<GcArmyExpeditionTrait>();
            // 属性类吉兆（体/心/战）排前面，其它（经验、教材、金币…）排后面并注明不加战力
            var rows = sheet.Where(x => !string.IsNullOrWhiteSpace(x.Unknown0.ToString()))
                            .OrderBy(x => TraitStatIndex((byte)x.RowId) < 0 ? 1 : 0)
                            .ThenBy(x => x.RowId);

            foreach (var row in rows)
            {
                var label = this.TraitLabel(row.RowId);
                if (row.RowId == recommended) label = "★ " + label + "〔推荐〕";

                if (ImGui.Selectable(label, targetId == row.RowId))
                    targetId = row.RowId;
            }
        }
        catch { }

        ImGui.EndCombo();

        var mission = this.TargetMission();
        if (recommended == 0 || mission is null)
        {
            ImGui.TextDisabled(this.T("Trait.RecommendNone"));
        }
        else
        {
            var statName = TraitStatIndex((byte)recommended) switch
            {
                0 => "体能",
                1 => "心智",
                _ => "战术",
            };
            ImGui.TextDisabled(string.Format(
                this.T("Trait.Recommend"), this.TraitEffectText((uint)recommended), mission.Name, statName));
        }
    }

    /// <summary>带数值档位的吉兆标签，例如「心智＋%（10/10/15/15/20）〔心〕」。</summary>
    private string TraitLabel(uint traitId)
    {
        try
        {
            var sheet = DalamudServices.DataManager.GetExcelSheet<GcArmyExpeditionTrait>();
            var row = sheet.GetRowOrDefault(traitId);
            if (row is null) return $"#{traitId}";

            var name = row.Value.Unknown0.ToString();
            var stat = TraitStatIndex((byte)traitId);
            var tiers = $"{row.Value.Unknown1}/{row.Value.Unknown2}/{row.Value.Unknown3}/{row.Value.Unknown4}/{row.Value.Unknown5}";

            if (stat < 0)
                return $"{name}（{this.T("Trait.NoStat")}，{tiers}）";

            var tag = stat switch { 0 => "体", 1 => "心", _ => "战" };
            return $"{name}（{tiers}%）〔{tag}〕";
        }
        catch
        {
            return $"#{traitId}";
        }
    }

    /// <summary>
    /// 按目标任务推荐要监控的吉兆：取需求最高的那一项（体/心/战对应 1/2/3）。
    /// 这是「理论上最该刷的」——百分比在 10~20% 之间，档位越高越好。
    /// </summary>
    private uint RecommendedTraitId()
    {
        var mission = this.TargetMission();
        if (mission is null) return 0;

        var need = mission.Requirement;
        if (need.Physical >= need.Mental && need.Physical >= need.Tactical) return 1;
        if (need.Mental >= need.Tactical) return 2;
        return 3;
    }

    /// <summary>
    /// 后台监控目标吉兆：当某个队员的生效吉兆命中目标吉兆时，自动加入锁定名单。
    /// 每 2 秒检查一次，避免高频轮询。
    /// </summary>
    private void MonitorTargetTrait()
    {
        var targetId = this.config.TargetTraitId;
        if (targetId == 0) return;
        if (this.members.Count == 0) return;

        var locked = this.config.LockedMembers;
        var changed = false;
        foreach (var member in this.members)
        {
            if (member.TraitActiveId != targetId) continue;
            if (locked.Contains(member.EnpcId)) continue;

            locked.Add(member.EnpcId);
            changed = true;
            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 目标吉兆命中：自动锁定「{member.Name}」");
        }

        if (changed) this.config.LockedMembers = locked;
    }

    /// <summary>判断某个成就是否已完成（通过 Achievement 单例的 IsComplete）。</summary>
    private static unsafe bool IsAchievementComplete(uint achievementId)
    {
        try
        {
            var achievement = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement.Instance();
            if (achievement == null) return false;
            return achievement->IsComplete((int)achievementId);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>读取某个成就的实时进度（当前次数 / 目标次数）。未回传时返回 null。</summary>
    private (uint Current, uint Max)? GetAchievementProgress(uint achievementId)
    {
        if (this.achieveProgressCache.TryGetValue(achievementId, out var cached) && cached.Max > 0)
            return cached;
        return null;
    }

    private unsafe void DrawAchievementsTab()
    {
        var tokens = OmniTheme.Tokens;

        ImGui.Spacing();
        ImGui.TextColored(tokens.Accent, this.T("Achievements.Title"));
        ImGui.Spacing();

        var done = 0;
        foreach (var achievement in SquadronAchievements)
        {
            if (IsAchievementComplete(achievement.RowId)) done++;
        }

        ImGui.TextDisabled(string.Format(this.T("Achievements.Progress"), done, SquadronAchievements.Length));
        ImGui.SameLine();
        ImGui.TextDisabled(this.T("Achievements.ProgressHint"));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (!ImGui.BeginTable("###SquadronAchievements", 4,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;

        ImGui.TableSetupColumn(this.T("Col.Name"));
        ImGui.TableSetupColumn(this.T("Col.Mission"), ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn(this.T("Achievements.Col.Progress"), ImGuiTableColumnFlags.WidthFixed, 110f);
        ImGui.TableSetupColumn(this.T("Col.Status"), ImGuiTableColumnFlags.WidthFixed, 70f);
        ImGui.TableHeadersRow();

        // 按分组聚合展示：任务派遣 / 分队攻略任务
        var groups = SquadronAchievements
            .GroupBy(x => x.Group)
            .OrderBy(g => g.Key);

        foreach (var group in groups)
        {
            var groupName = this.T(group.Key);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(tokens.Accent, groupName);
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.Separator();

            foreach (var achievement in group)
            {
                var complete = IsAchievementComplete(achievement.RowId);
                var progress = this.GetAchievementProgress(achievement.RowId);

                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(achievement.Name);

                ImGui.TableNextColumn();
                ImGui.TextDisabled(string.Format(this.T("Achievements.Target"), achievement.Target));

                ImGui.TableNextColumn();
                // 实时进度：当前次数 / 目标次数
                if (complete)
                {
                    ImGui.TextColored(tokens.Success, string.Format(this.T("Achievements.ProgressValue"),
                        achievement.Target, achievement.Target));
                }
                else if (progress is not null)
                {
                    var current = progress.Value.Current;
                    var max = progress.Value.Max;
                    var pct = max > 0 ? Math.Clamp(current / (float)max, 0f, 1f) : 0f;
                    ImGui.ProgressBar(pct, new Vector2(OmniTheme.Scale(90f), OmniTheme.Scale(14f)), string.Empty);
                    ImGui.SameLine();
                    ImGui.TextUnformatted(string.Format(this.T("Achievements.ProgressValue"), current, max));
                }
                else
                {
                    ImGui.TextDisabled("…");
                }

                ImGui.TableNextColumn();
                if (complete) ImGui.TextColored(tokens.Success, this.T("Achievements.Done"));
                else ImGui.TextDisabled(this.T("Achievements.Undone"));
            }
        }

        ImGui.EndTable();
    }

    #region IModuleAutomation（卡片按钮）

    // 词条未注册时退回稳定标识，避免宿主在登记阶段读取时报错
    public IReadOnlyList<string> AutomationActions
    {
        get
        {
            try { return new[] { this.T("Btn.OpenUi"), this.T("Automation.Reload") }; }
            catch { return new[] { "Open", "Reload" }; }
        }
    }

    public bool IsAutomationBusy => false;

    public string AutomationState
    {
        get
        {
            try
            {
                return this.loaded
                    ? string.Format(this.T("Automation.Ready"), this.members.Count)
                    : this.T("Automation.NotLoaded");
            }
            catch { return string.Empty; }
        }
    }

    public bool TryRunAutomation(string action, string arguments, out string error)
    {
        error = string.Empty;

        if (string.Equals(action, this.T("Btn.OpenUi"), StringComparison.Ordinal) || action == "Open")
        {
            this.ToggleWindow(true);
            return true;
        }

        if (string.Equals(action, this.T("Automation.Reload"), StringComparison.Ordinal) || action == "Reload")
        {
            this.Reload();
            return true;
        }

        error = string.Format(this.T("Automation.UnknownAction"), action ?? string.Empty);
        return false;
    }

    public bool StopAutomation() => false;

    #endregion

    private void DrawSettingsTab()
    {
        var tokens = OmniTheme.Tokens;

        ImGui.Spacing();
        if (ImGui.Button(this.T("Btn.Reload"))) this.Reload();

        ImGui.SameLine();
        ImGui.TextDisabled(this.T("Settings.OpenHint"));

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // 贴靠开关
        var dock = this.config.DockToOmni;
        if (OmniControls.Checkbox(this.T("Settings.Dock"), ref dock))
            this.config.DockToOmni = dock;

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(tokens.Accent, this.T("Settings.Calibration"));
        ImGui.Spacing();

        // 任务参数索引：滑条 + 右侧实时数值
        var paramIndex = this.config.ParamIndex;
        this.DrawIntSlider(this.T("Settings.ParamIndex"), ref paramIndex, 0, 5, this.T("Settings.ParamIndexNote"));
        this.config.ParamIndex = paramIndex;

        ImGui.Spacing();

        // 能力上限覆盖
        var cap = this.config.CapOverride;
        this.DrawIntSlider(this.T("Settings.CapOverride"), ref cap, 0, 400, this.T("Settings.CapOverrideNote"));
        this.config.CapOverride = cap;

        ImGui.Spacing();

        // 基础值校正
        var calibration = this.config.BaseCalibration;
        this.DrawIntSlider(this.T("Settings.BaseCalibration"), ref calibration, -20, 20, this.T("Settings.BaseCalibrationNote"));
        this.config.BaseCalibration = calibration;

        ImGui.Spacing();

        var ignoreCooldown = this.config.IgnoreTrainCooldown;
        if (OmniControls.Checkbox(this.T("Btn.IgnoreCooldown"), ref ignoreCooldown))
            this.config.IgnoreTrainCooldown = ignoreCooldown;

        ImGui.SameLine();
        if (OmniControls.SmallButton(this.T("Btn.ClearTrainRecord"), false))
        {
            this.ClearTrainProgress();
        }

        ImGui.SameLine();
        ImGui.TextDisabled(this.T("Btn.ClearTrainRecordNote"));

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // 自动化诊断
        ImGui.TextColored(tokens.Accent, this.T("Diag.Title"));
        ImGui.Spacing();
        if (OmniControls.SmallButton(this.T("Diag.DumpAll"), false)) this.DumpAutomationSnapshot("手动转储");
        ImGui.SameLine();
        ImGui.TextDisabled(this.T("Diag.DumpAllNote"));

    }

    /// <summary>统一的滑条控件：左侧标签 + 中间滑条 + 右侧数值，下方灰字说明。</summary>
    private void DrawIntSlider(string label, ref int value, int min, int max, string note)
    {
        ImGui.SetNextItemWidth(OmniTheme.Scale(220f));
        ImGui.SliderInt("##" + label, ref value, min, max, "%d");
        ImGui.SameLine();
        ImGui.TextDisabled($"{label}：{value}");
        ImGui.TextWrapped(note);
    }

    public override bool DrawSettings()
    {
        var changed = false;

        if (ImGui.Button(this.config.WindowOpen ? this.T("Btn.Close") : this.T("Btn.OpenUi")))
        {
            this.ToggleWindow(!this.config.WindowOpen);
            changed = true;
        }

        ImGui.TextDisabled(this.T("Settings.OpenHint"));
        return changed;
    }

    public override bool ResetSettings()
    {
        if (!this.config.WindowOpen
            && this.config.DockToOmni
            && this.config.TargetMissionRowId == 0
            && this.config.CapOverride == 0
            && this.config.ParamIndex == 3
            && this.config.BaseCalibration == 0
            && this.config.TargetRecruits.Count == 0
            && this.config.LockedMembers.Count == 0
            && this.config.AutoReplace
            && this.config.TargetTraitId == 0
            && this.config.AutoClaimResult
            && this.config.TrainTargetPhysical == 0
            && this.config.TrainTargetMental == 0
            && this.config.TrainTargetTactical == 0
            && this.config.TrainSessionsDone == 0
            && this.config.TrainStartedAtUtcTicks == 0
            && !this.config.IgnoreTrainCooldown)
            return false;

        this.config.WindowOpen = false;
        this.config.DockToOmni = true;
        this.config.TargetMissionRowId = 0;
        this.config.CapOverride = 0;
        this.config.ParamIndex = 3;
        this.config.BaseCalibration = 0;
        this.config.TargetRecruits = new List<uint>();
        this.config.LockedMembers = new List<uint>();
        this.config.AutoReplace = true;
        this.config.TargetTraitId = 0;
        this.config.AutoClaimResult = true;
        this.config.TrainTargetPhysical = 0;
        this.config.TrainTargetMental = 0;
        this.config.TrainTargetTactical = 0;
        this.config.TrainSessionsDone = 0;
        this.config.TrainStartedAtUtcTicks = 0;
        this.config.IgnoreTrainCooldown = false;
        this.collapsed = false;
        this.resizePending = true;
        return true;
    }

    #endregion
}
