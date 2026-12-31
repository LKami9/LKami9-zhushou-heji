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

            ["Label.GrandCompany"] = "所属军队：{0}",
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
            ["Col.Type"] = "分类",
            ["Col.Reward"] = "额外奖励",
            ["Mission.Type.Simple"] = "简单",
            ["Mission.Type.Normal"] = "普通",
            ["Mission.Type.Special"] = "特殊",
            ["Mission.Filter.All"] = "全部",
            ["Mission.TargetTitle"] = "自动派遣目标：",
            ["Mission.TargetAuto"] = "（未指定 → 按优先级自动挑选）",
            ["Mission.ClearTarget"] = "清除目标",
            ["Mission.ClearedNotice"] = "已清除派遣目标，改为自动挑选",
            ["Mission.Chosen"] = "已设为目标「{0}」（{1}）：自动派遣会优先执行它",
            ["Mission.ChosenGoTrain"] = "→ 训练页可点「求解最佳分配」",
            ["Mission.DoneThisWeek"] = "[本周已完成]",
            ["Mission.SpecialWeekUsed"] = "[本周特殊已做]",
            ["Mission.Unavailable"] = "[当前不可执行]",
            ["Mission.Filter.Count"] = "{0} 个",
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
            ["Recruit.CatalogForeignGc"] = "提示：内置志愿兵名单只收录了双蛇党。当前分队不是双蛇党，本页名单不适用；自动面试仍会按面板读取的名字/职业/等级工作，但种族与吉兆评分会降级。",
            ["Recruit.Build.Title"] = "目标队伍（勾选想要招募的志愿兵，遇目标即录取）",
            ["Recruit.Build.Filter"] = "筛选：",
            ["Recruit.Build.RaceAll"] = "全部种族",
            ["Recruit.Build.GenderAll"] = "全部",
            ["Recruit.Build.Male"] = "男",
            ["Recruit.Build.Female"] = "女",
            ["Recruit.Build.SpecialOnly"] = "只看特殊外观",
            ["Recruit.Build.SpecialCat"] = "特殊外观",
            ["Recruit.Build.Count"] = "已选 {0} 名目标",
            ["Recruit.Build.SelectFiltered"] = "全选当前筛选",
            ["Recruit.Build.ClearFiltered"] = "清空当前筛选",
            ["Recruit.Build.ClearAll"] = "清空全部目标",
            ["Recruit.Build.Joined"] = "（已入队）",
            ["Trait.RecommendTag"] = "〔推荐〕",
            ["Trait.TierSuffix"] = "（本档 {0}%）",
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
            ["Achievements.Col.Name"] = "成就",
            ["Achievements.Col.Target"] = "目标",
            ["Achievements.Col.Progress"] = "进度",
            ["Achievements.ProgressValue"] = "{0} / {1} 次",
            ["Achievements.Target"] = "完成 {0} 次",
            ["Achievements.ProgressHint"] = "进度需登录后由服务器回传，刚进入游戏时可能显示为 0。",

            ["AutoTrain.Hint"] = "自动打开训练窗口、选中课程并点掉确认框；万一确认框点不到，会停下来等你手动点「确定」。",
            ["Generic.Title"] = "通用配队（不看种族 / 具体队员）",
            ["Generic.Note"] = "按全部 34 个任务 × 6 组需求变体计算（不计随机奖励）。「设为训练目标」只写训练目标分配；职业槽位需用战斗技巧教材自行转职。",
            ["Generic.PlanA"] = "无吉兆：弓箭手×2、斧术师×3、幻术师、咒术师、双剑师　|　分配 120/180/100　|　每变体覆盖 22/34",
            ["Generic.PlanB"] = "带吉兆（满档）：弓箭手×2、斧术师×2、剑术师、秘术师、枪术师、幻术师　|　分配 80/240/80　|　每变体覆盖 25/34",
            ["Generic.PlanBTrait"] = "吉兆槽位（对照上面职业顺序）：自身体能+20%、自身战术+20%、自身体能+20%、自身心智+20%、全队心智+5%、全队体能+5%、自身体能+20%、自身心智+20%；条件都可用「执行任务」这类无条件吉兆。",
            ["Btn.GenericA"] = "无吉兆通用配队",
            ["Btn.GenericB"] = "带吉兆通用配队",
            ["Generic.Apply"] = "设为训练目标",
            ["Generic.Applied"] = "已把「{0}」的分配设为训练目标",
            ["AutoTrain.State.Idle"] = "空闲",
            ["AutoTrain.State.WaitAddon"] = "等待训练界面…",
            ["AutoTrain.State.OpenFailed"] = "打不开训练窗口（不在军营/会议板旁）",
            ["AutoTrain.State.SelectCourse"] = "选择课程…",
            ["AutoTrain.State.Confirm"] = "等待确认…",
            ["AutoTrain.State.Done"] = "训练已全部执行",
            ["AutoTrain.State.NoPlan"] = "请先求解出训练课程",
            ["AutoTrain.Progress"] = "进度 {0}/{1}",
            ["AutoTrain.NeedAddon"] = "未找到训练界面，请在军营会议板打开训练页。",
            ["AutoRecruit.Hint"] = "全自动：和军营桌上的「志愿书」交互打开面板；不采用直接点「不采用」；采用则点「面试」→ 过场动画 → 点「采用」录用（满员时在「分队员一览」里选一位未锁定成员替换）。",
            ["AutoRecruit.State.Idle"] = "空闲",
            ["AutoRecruit.State.OpenBook"] = "寻找并打开桌上的志愿书…",
            ["AutoRecruit.State.Evaluate"] = "评估候选…",
            ["AutoRecruit.State.Declining"] = "不采用…",
            ["AutoRecruit.State.Interview"] = "面试中（等待过场动画）…",
            ["AutoRecruit.State.ClickAccept"] = "点击「采用」…",
            ["AutoRecruit.State.Accept"] = "录用确认…",
            ["AutoRecruit.State.FullNoReplace"] = "分队满员且未开启「自动替换」，已停止",
            ["AutoRecruit.State.Replace"] = "选择要替换的队员…",
            ["AutoRecruit.State.Next"] = "等待下一位候选…",
            ["AutoRecruit.State.AllDone"] = "全部志愿书已处理完，自动面试已停止",
            ["AutoRecruit.State.NoBook"] = "附近没有志愿书（需在军营且桌上有待处理的志愿书）",
            ["AutoRecruit.State.WaitPanel"] = "等待志愿书面板…",
            ["AutoRecruit.State.Timeout"] = "等不到志愿书面板/数据，已停止",
            ["AutoRecruit.State.Done"] = "面试完成",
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
            ["Btn.AutoFormation"] = "自动编队",
            ["Btn.LevelingMode"] = "练级模式（优先未满级）",
            ["Dispatch.LevelingTag"] = "练级：{0} 人未满级",
            ["Btn.AutoFormationRun"] = "自动编队",
            ["Formation.Running"] = "自动编队中：{0}",
            ["Formation.NoMission"] = "请先在任务表里「选用」一个任务（或打开任务板选中一行）",
            ["Formation.NoTeam"] = "算不出可用阵容（队员数据未加载？）",
            ["Formation.Result"] = "已自动编队「{0}」：{1}｜合计 {2}/{3}/{4}｜需求 {5}/{6}/{7}｜达成 {8}/3",
            ["Btn.AutoConfirmDialog"] = "自动点训练确认框",
            ["Btn.ClearTrainRecordNote"] = "清掉记录的目标与已训练次数，下次「求解」会重新生成",
            ["AutoTrain.State.Started"] = "已开始训练，剩余课程等本次结束再跑",
            ["AutoTrain.State.WaitManual"] = "请手动点「确定」…",

            ["Btn.AutoDispatch"] = "自动派遣",
            ["Btn.AutoDispatchStop"] = "停止自动派遣",
            ["Btn.ClaimResult"] = "领取结算",
            ["Btn.ClearWeekRecord"] = "清除本周记录",
            ["Week.Cleared"] = "已清除本周派遣记录（含「本周特殊已完成」标记）",
            ["AutoDispatch.Hint"] = "自动打开分队任务板（与「打开游戏任务窗口」同一个）→ 选中目标任务 → 任务开始并确认。",
            ["AutoDispatch.DiagNote"] = "自动派遣依赖任务板的具体按钮，卡住时日志里会写出全部可见界面与按钮，把 [DIAG] 段发我即可校准。",
            ["AutoDispatch.State.Idle"] = "空闲",
            ["AutoDispatch.State.OpenMenu"] = "打开分队会议板…",
            ["AutoDispatch.State.PickTaskMenu"] = "选「确认分队任务」…",
            ["AutoDispatch.State.OpenBoard"] = "打开任务板…",
            ["AutoDispatch.State.OpenFailed"] = "打不开任务板（不在军营/副牙士旁）",
            ["AutoDispatch.State.SelectMission"] = "选择任务…",
            ["AutoDispatch.State.Dispatch"] = "点击出发…",
            ["AutoDispatch.State.Confirm"] = "等待确认…",
            ["AutoDispatch.State.Done"] = "已派遣",
            ["AutoDispatch.State.Stuck"] = "卡住，详见日志",
            ["AutoDispatch.State.NoTarget"] = "先在下面的任务列表里选一个目标任务",
            ["AutoDispatch.State.Verify"] = "确认选中任务…",
            ["AutoDispatch.State.NotSelected"] = "读不到当前选中任务，未点击开始（详见日志）",
            ["AutoDispatch.State.NotOnBoard"] = "目标任务不在当前任务板可选列表里（任务板只列当前可接的任务）",
            ["AutoDispatch.State.TabFailed"] = "切不到任务板的分类页签",
            ["AutoDispatch.State.NotAvailable"] = "目标任务当前不可执行（任务板显示浅色）",
            ["AutoDispatch.State.AllDone"] = "本周任务已全部完成（特殊 / 普通 / 简单 都没有可接任务）",
            ["AutoDispatch.State.Ambiguous"] = "任务板上有多个同等级任务，无法可靠区分，已停止",
            ["AutoDispatch.Action.Start"] = "任务开始",
            ["AutoDispatch.Action.Dispatch"] = "出发",
            ["AutoDispatch.Action.Dispatch2"] = "派遣",
            ["Dispatch.SquadTitle"] = "建议上场（自动编队算法，未自动点击编队界面）：",
            ["Dispatch.SquadStats"] = "合计 {0}/{1}/{2}｜需求 {3}/{4}/{5}",
            ["AutoDispatch.Status"] = "任务状态",
            ["AutoDispatch.Current"] = "进行中的任务：{0}",
            ["AutoDispatch.None"] = "当前没有进行中的任务",
            ["Board.Title"] = "任务板（游戏内实时）",
            ["Board.Requirement"] = "需求：{0} / {1} / {2}",
            ["Board.Current"] = "当前战力：{0} / {1} / {2}",
            ["Board.ReadFail"] = "读取失败（先打开任务板）",
            ["Board.Availability"] = "任务板可执行状态（浅色=不可执行）：",
            ["Board.Enabled"] = "可执行",
            ["Board.Disabled"] = "不可执行",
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

    /// <summary>任务分类筛选：0=全部 1=简单 2=普通 3=特殊。</summary>
    private int missionTypeFilter;

    /// <summary>本次自动派遣是否需要在任务板打开后自动挑选任务。</summary>
    private bool dispatchAutoSelect;

    /// <summary>「选用」后的提示文字 + 时间，用来给玩家可见反馈。</summary>
    private string missionChosenNotice = string.Empty;
    private DateTime missionChosenNoticeAt = DateTime.MinValue;
    private readonly List<SquadStats> allocations = new();
    private readonly Dictionary<uint, (List<string> Team, int Met, SquadStats Stats)> missionCache = new();

    private SquadStats bonus = new(0, 0, 0);
    private int squadCap = 400;

    // 官方成长表：jobId → 等级(1..60) → 基础三维（GcArmyMemberGrow；60 级在 Unknown1..3）
    private readonly Dictionary<byte, Dictionary<int, SquadStats>> growTable = new();

    // 吉兆效果表：traitId → 档位 0..4 的百分比 / 触发率（GcArmyExpeditionTrait Unknown1-5 / Unknown6-10）
    private readonly Dictionary<byte, (int[] Percent, int[] Rate)> traitEffectTable = new();

    // 成员列表窗口（GcArmyMemberList）打开时读到的真实基础值校正时间
    private DateTime nextLiveBaseScan = DateTime.MinValue;

    // 任务板打开时自动同步周完成记录的时间节流
    private DateTime nextBoardWeekSync = DateTime.MinValue;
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
    private DateTime autoRecruitDeadline = DateTime.MinValue;

    // ── 自动面试（新版）：自动找桌上的志愿书打开面板 → 不采用直接点「不采用」 / 采用点「面试」→ 过场动画 → 录用 ──
    private enum RecruitPhase
    {
        OpenPanel,
        Evaluate,
        ClickDecline,
        ConfirmDecline,
        ClickInterview,
        ConfirmInterview,
        ClickAccept,
        ConfirmAccept,
        Cutscene,
        AcceptConfirm,
        ReplaceMember,
        WaitingNext,
    }

    private RecruitPhase autoRecruitPhase = RecruitPhase.OpenPanel;
    private DateTime recruitPhaseAt = DateTime.MinValue;
    private string recruitActionName = string.Empty;
    private int recruitClickAttempts;
    private int recruitHandledCount;
    private int recruitOpenAttempts;
    private DateTime nextRecruitBookInteract = DateTime.MinValue;
    private DateTime recruitReplaceClickAt = DateTime.MinValue;

    /// <summary>军营里桌上「志愿书」世界对象的 BaseId（双蛇党 2007153；其它军队按名字「志愿书」兜底匹配）。</summary>
    private const uint RecruitBookBaseId = 2007153;
    private const string RecruitBookNameKeyword = "志愿书";

    /// <summary>面试时等志愿书面板出现的次数（防止靠续 deadline 变成永不超时）。</summary>
    private int autoRecruitWaitCount;

    /// <summary>志愿书面板最后一次可见的时间：确认框弹出时面板可能已隐藏，用它判断归属。</summary>
    private DateTime recruitLastSeenAt = DateTime.MinValue;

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

    // 确认框闸门：训练/面试/派遣三个状态机都只判「SelectYesno 可见」，
    // 同一 tick 内可能对同一个对话框各发一次回调（面试点拒绝、派遣又补确定）。
    // 这里保证 600ms 内只有一个状态机能回答一次。
    private DateTime yesnoAnsweredAt = DateTime.MinValue;
    private string yesnoAnsweredBy = string.Empty;

    /// <summary>确认框回答闸门：通过返回 true 并记录，重复调用返回 false。</summary>
    private bool TryClaimYesno(string owner)
    {
        if (DateTime.UtcNow - this.yesnoAnsweredAt < TimeSpan.FromMilliseconds(600)) return false;
        this.yesnoAnsweredAt = DateTime.UtcNow;
        this.yesnoAnsweredBy = owner;
        return true;
    }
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

    /// <summary>
    /// 内置的志愿兵名单是否跟当前分队对得上。
    /// RecruitCatalog 里是双蛇党那 60 个志愿兵的 ENpcResidentId，另外两个军队的 id 段完全不同，
    /// 所以只能靠「现有队员里有没有命中名单」来判断。
    /// </summary>
    private bool RecruitCatalogMatchesSquad()
    {
        if (this.members.Count == 0) return true;
        return this.members.Any(m => RecruitCatalog.Any(x => x.EnpcId == m.EnpcId));
    }

    /// <summary>拥有特殊时装外观的志愿兵 ENpcResidentId 集合（从 RecruitCatalog 派生）。</summary>
    private static readonly HashSet<uint> SpecialAppearanceNpcs =
        new(RecruitCatalog.Where(x => x.IsSpecial).Select(x => x.EnpcId));

    /// <summary>冒险者分队相关的成就（Achievement 表 RowId + 分类 + 目标次数）。</summary>
    private sealed record SquadronAchievement(uint RowId, string Group, string Name, uint Target);

    /// <summary>分队队员等级上限。</summary>
    private const int SquadronMaxLevel = 60;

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

        /// <summary>任务分类（GcArmyExpeditionType）：1=简单 2=普通 3=特殊。</summary>
        public byte TypeId;
        public string TypeName = string.Empty;

        /// <summary>额外奖励（物品），来自内置表；没有则为空。</summary>
        public string Reward = string.Empty;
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

        // 训练确认框守卫开关。关掉后模块不再自动点「确定」，便于手动对照测试。
        public bool AutoConfirmTrainingDialog { get; set; } = true;

        // 自动编队：派遣前按最优 4 人自动勾选编队界面
        public bool AutoFormation { get; set; } = true;

        // 练级模式：同分情况下优先把未满级队员编入队伍（不影响达成数优先）
        public bool LevelingMode { get; set; }

        // 周常特殊任务：已完成的周编号（GameWeekKey），用于「本周还没做特殊任务就优先特殊任务」
        public int LastSpecialMissionWeek { get; set; }

        // 本周已完成的任务行 id（每个任务每周只能完成一次），用于自动挑选时跳过
        public int CompletedMissionsWeek { get; set; }
        public List<int> CompletedMissionRowIds { get; set; } = new();
    }

    #endregion

    #region 生命周期

    protected override void OnStart(FeatureLifetime activation)
    {
        this.MigrateConfig();
        this.ResetAutomationState();

        try
        {
            DalamudServices.PluginInterface.UiBuilder.Draw += this.DrawWindow;
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 订阅 Draw 失败");
        }

        activation.OnStopping(() =>
        {
            try
            {
                DalamudServices.PluginInterface.UiBuilder.Draw -= this.DrawWindow;
            }
            catch (Exception ex)
            {
                DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 取消订阅 Draw 异常（已忽略）");
            }
        });

        // 后台循环：让面试读取、训练/面试自动化和数据刷新与窗口开合无关。
        // 窗口关闭时 DrawWindow 直接返回，不订阅 framework 就会完全读不到志愿书。
        // ⚠ 取消订阅可能发生在宿主异步拆解阶段（服务可能已先被拆掉），
        //   这里必须自己兜住异常：OnStopping 回调抛出的未处理异常会在线程池上把整个游戏进程带走。
        activation.OnStopping(() =>
        {
            try
            {
                FrameworkManager.Instance()?.Unreg(this.OnFrameworkUpdate);
            }
            catch (Exception ex)
            {
                DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 取消 framework 订阅异常（已忽略）");
            }
        });

        try
        {
            if (!FrameworkManager.Instance().Reg(this.OnFrameworkUpdate, 500))
                DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] framework 注册失败");
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 注册 framework 订阅异常");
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
        // 卸载流程里抛异常会被宿主当成未处理异常，直接把游戏进程带下去，所以整体兜住
        try
        {
            this.ResetAutomationState();
            this.collapsed = false;
            this.loaded = false;
        }
        catch (Exception ex)
        {
            try
            {
                DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] OnStop 异常（已忽略）");
            }
            catch { }
        }
    }

    /// <summary>
    /// 把所有自动化运行态复位。模块实例会跨「禁用/启用」复用（同仓库其它模块一致），
    /// 如果不在 OnStop/OnStart 清掉，重新启用后状态机会带着旧标志继续代点游戏界面。
    /// </summary>
    private void ResetAutomationState()
    {
        this.autoTraining = false;
        this.autoTrainStatusKey = "AutoTrain.State.Idle";
        this.autoTrainDeadline = DateTime.MinValue;
        this.autoTrainVerifyAt = DateTime.MinValue;
        this.courseConfirmPending = false;

        this.autoRecruiting = false;
        this.autoRecruitStatusKey = "AutoRecruit.State.Idle";
        this.autoRecruitDeadline = DateTime.MinValue;
        this.autoRecruitWaitCount = 0;
        this.recruitLastSeenAt = DateTime.MinValue;

        this.autoDispatching = false;
        this.autoDispatchStatusKey = "AutoDispatch.State.Idle";
        this.dispatchYesnoPending = false;
        this.dispatchTargetTab = -1;
        this.dispatchTabTries = 0;
        this.dispatchAutoPickedRowId = 0;
        this.dispatchAutoSelect = false;
        this.dispatchGraceUntil = DateTime.MinValue;
        this.dispatchPhase = DispatchPhase.OpenBoard;

        this.autoFormationActive = false;
        this.autoFormationDone = false;
        this.autoFormationSucceeded = false;
        this.formationWaitList = false;
        this.formationOpenAttempts = 0;
        this.formationDeadline = DateTime.MinValue;
        this.formationMission = null;
        this.formationQueue.Clear();
        this.formationTargets = new List<string>();
        this.autoFormationMessage = string.Empty;
        this.yesnoAnsweredAt = DateTime.MinValue;
        this.yesnoAnsweredBy = string.Empty;

        this.weekClearedMessage = string.Empty;
        this.drawErrorLogged = false;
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

        // 成员列表窗口开着时：每 2 秒用窗口里的真实三维校正一次成员基础值
        if (this.loaded && DateTime.UtcNow >= this.nextLiveBaseScan)
        {
            this.nextLiveBaseScan = DateTime.UtcNow.AddSeconds(2);
            this.ApplyLiveMemberBases();
        }

        // 任务板开着时：自动把游戏自己的 Available 同步进「本周已完成 / 本周特殊已做」记录
        this.TrySyncWeekFromBoard();

        // 训练确认框守卫：不管自动训练在不在跑，只要「训练项」窗口在、又弹出了 SelectYesno，就自动点确定
        this.WatchTrainingConfirmDialog();

        // 自动编队 / 自动训练 / 自动面试 / 自动派遣状态机
        if (this.autoFormationActive) this.TickAutoFormation();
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
        // 列表字段一律归一化：旧配置 / 手改配置里可能是 null，后面直接 .Count/.Contains 会 NRE
        this.config.TargetRecruits ??= new List<uint>();
        this.config.LockedMembers ??= new List<uint>();
        this.config.CompletedMissionRowIds ??= new List<int>();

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
        this.drawErrorLogged = false;
        this.members.Clear();
        this.missions.Clear();
        this.plan = new PlanResult();

        this.LoadGameTables();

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

        var gc = PlayerGrandCompany();
        DalamudServices.PluginLog.Information(
            $"[LKami9SquadronHelper] reload: members={this.members.Count}, bonus={this.bonus.Physical}/{this.bonus.Mental}/{this.bonus.Tactical}, cap={this.squadCap}, missions={this.missions.Count}, 军队={GrandCompanyName(gc)}({gc})");
    }

    private unsafe bool ReadSquadron()
    {
        // 三个军队的军营（TerritoryIntendedUse == 30）里 GcArmyManager->Data 才有效；
        // 军营外直接返回，避免读到空指针或陈旧快照。
        if (!this.InGrandCompanyBarracks())
        {
            DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 读取分队失败：当前不在军营");
            return false;
        }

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

        // 成员列表窗口开着的话，用窗口里的真实三维覆盖表格值（再校验一遍）
        this.ApplyLiveMemberBases();

        return this.members.Count > 0;
    }

    /// <summary>当前是否在任意军队的军营里（三个军营 TerritoryType.TerritoryIntendedUse == 30）。</summary>
    private bool InGrandCompanyBarracks()
    {
        try
        {
            var territory = DalamudServices.ClientState.TerritoryType;
            if (territory == 0) return false;

            var sheet = DalamudServices.DataManager.GetExcelSheet<TerritoryType>();
            var row = sheet.GetRowOrDefault(territory);
            return row is not null && row.Value.TerritoryIntendedUse.RowId == 30;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 读官方数据表：队员成长表（9 职业 × 60 级基础三维）与吉兆百分比/触发率表。
    /// 每次 Reload 重新读，游戏更新后自动跟上；读不到时保留空表，由旧估算公式兜底。
    /// </summary>
    private void LoadGameTables()
    {
        this.growTable.Clear();
        try
        {
            var sheet = DalamudServices.DataManager.GetExcelSheet<GcArmyMemberGrow>();
            foreach (var row in sheet)
            {
                var job = row.ClassJob.RowId;
                if (job == 0) continue;

                var byLevel = new Dictionary<int, SquadStats>(60);
                try
                {
                    for (var lv = 1; lv <= 59; lv++)
                    {
                        var e = row.MemberParams[lv];
                        byLevel[lv] = new SquadStats(e.Physical, e.Mental, e.Tactical);
                    }
                }
                catch (Exception ex)
                {
                    DalamudServices.PluginLog.Debug(ex, "[LKami9SquadronHelper] 读取 GcArmyMemberGrow 等级行失败");
                }

                byLevel[60] = new SquadStats(row.Unknown1, row.Unknown2, row.Unknown3);
                this.growTable[(byte)job] = byLevel;
            }
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 读取队员成长表失败，使用估算公式兜底");
        }

        this.traitEffectTable.Clear();
        try
        {
            var sheet = DalamudServices.DataManager.GetExcelSheet<GcArmyExpeditionTrait>();
            for (byte id = 1; id <= 6; id++)
            {
                var row = sheet.GetRowOrDefault(id);
                if (row is null) continue;
                var v = row.Value;
                this.traitEffectTable[id] = (
                    new[] { (int)v.Unknown1, (int)v.Unknown2, (int)v.Unknown3, (int)v.Unknown4, (int)v.Unknown5 },
                    new[] { (int)v.Unknown6, (int)v.Unknown7, (int)v.Unknown8, (int)v.Unknown9, (int)v.Unknown10 });
            }
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Debug(ex, "[LKami9SquadronHelper] 读取吉兆效果表失败，使用内置默认值");
        }
    }

    /// <summary>
    /// 分队成员列表（GcArmyMemberList）窗口的 AtkValues 里带着每名队员的三维（游戏算好的基础值，不含吉兆）。
    /// 布局（epinephren/SquadronSolver 实测）：头部 6 项；之后每名队员 15 项——名字 +0、体能 +7、心智 +8、战术 +9。
    /// 只在窗口可见时用；与成长表总和差超过 4 视为结构变动而忽略，保留表值。
    /// </summary>
    /// <summary>只重新读取分队成员（自动面试录用/替换后名单会变，用它刷新 members 与锁定匹配）。</summary>
    private void RefreshSquadronMembers()
    {
        try
        {
            this.members.Clear();
            this.ReadSquadron();
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Debug(ex, "[LKami9SquadronHelper] 刷新成员列表失败");
        }
    }

    private unsafe void ApplyLiveMemberBases()
    {
        try
        {
            var addon = this.FindAddon("GcArmyMemberList");
            if (addon == null || !addon->IsVisible || addon->AtkValues == null) return;

            var count = (int)addon->AtkValuesCount;
            for (var i = 0; i < 8; i++)
            {
                var off = 6 + i * 15;
                if (off + 9 >= count) break;

                var name = this.ReadAtkStringAny(addon, off).Trim();
                if (name.Length == 0) continue;

                var p = AtkInt(addon, off + 7);
                var m = AtkInt(addon, off + 8);
                var t = AtkInt(addon, off + 9);
                if (p <= 0 && m <= 0 && t <= 0) continue;

                var member = this.members.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.Ordinal));
                if (member == null) continue;

                var expected = member.Base.Total;
                if (expected > 0 && Math.Abs(p + m + t - expected) > 4)
                {
                    DalamudServices.PluginLog.Debug(
                        $"[LKami9SquadronHelper] 成员列表基础值与表值差异过大，忽略：{name} 列表={p}/{m}/{t} 表={member.Base.Physical}/{member.Base.Mental}/{member.Base.Tactical}");
                    continue;
                }

                if (member.Base.Physical == p && member.Base.Mental == m && member.Base.Tactical == t) continue;

                member.Base = new SquadStats(p, m, t);
                DalamudServices.PluginLog.Debug(
                    $"[LKami9SquadronHelper] 成员列表校正基础值：{name} → {p}/{m}/{t}");
            }
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Debug(ex, "[LKami9SquadronHelper] 读取成员列表基础值失败");
        }
    }

    private unsafe string ReadAtkStringAny(AtkUnitBase* unit, int index)
    {
        if (unit == null || index < 0 || index >= unit->AtkValuesCount) return string.Empty;
        var value = unit->AtkValues[index];
        try
        {
            return value.Type switch
            {
                AtkValueType.String => value.String.ToString() ?? string.Empty,
                AtkValueType.ConstString => value.String.ToString() ?? string.Empty,
                AtkValueType.ManagedString => value.String.ToString() ?? string.Empty,
                _ => string.Empty,
            };
        }
        catch
        {
            return string.Empty;
        }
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
                    TypeId = (byte)row.GcArmyExpeditionType.RowId,
                    TypeName = this.MissionTypeName(row.GcArmyExpeditionType.RowId),
                    Reward = MissionRewards.TryGetValue(row.RowId, out var reward) ? reward : string.Empty,
                });
            }
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] read missions failed");
        }
    }

    /// <summary>任务分类名（简单任务 / 普通任务 / 特殊任务），来自 GcArmyExpeditionType 表。</summary>
    private string MissionTypeName(uint typeId)
    {
        try
        {
            var sheet = DalamudServices.DataManager.GetExcelSheet<GcArmyExpeditionType>();
            var row = sheet.GetRowOrDefault(typeId);
            if (row is not null)
            {
                var name = row.Value.Name.ToString();
                if (!string.IsNullOrWhiteSpace(name)) return name;
            }
        }
        catch { }

        return string.Empty;
    }

    /// <summary>分类短标签：简单 / 普通 / 特殊。</summary>
    private string MissionTypeShort(byte typeId) => typeId switch
    {
        1 => this.T("Mission.Type.Simple"),
        2 => this.T("Mission.Type.Normal"),
        3 => this.T("Mission.Type.Special"),
        _ => "—",
    };

    /// <summary>FF14 周常重置的周编号（周二 16:00 国服）用于判断「本周特殊任务是否已做」。</summary>
    private static int GameWeekKey()
    {
        var cst = DateTime.UtcNow.AddHours(8);
        var anchor = new DateTime(2024, 1, 2, 16, 0, 0); // 周二 16:00 CST
        return (int)Math.Floor((cst - anchor).TotalDays / 7);
    }

    /// <summary>
    /// 任务板某一行是否「不可执行」。
    /// 实机：界面上不可执行的任务显示为浅色，游戏用 AtkComponentList.GetItemDisabledState 标记，
    /// 也就是 MCP get_addon_nodes 里读的「启用状态」。
    /// </summary>
    private unsafe bool BoardRowDisabled(AtkUnitBase* board, int row)
    {
        try
        {
            // 首选 agent 数据里的 MissionInfo.Available（实机验证过：终止的任务仍然是 1）
            var agent = AgentGcArmyExpedition.Instance();
            if (agent != null)
            {
                var data = agent->ExpeditionData;
                if (data != null)
                {
                    var infos = data->MissionInfo;
                    var total = Math.Clamp(data->NumEntries, 0, infos.Length);
                    if (row >= 0 && row < total)
                        return infos[row].Available == 0;
                }
            }

            // 兜底：MCP request_addon_list_row 同款 AtkComponentList.GetItemDisabledState(index)
            var list = ((AddonGcArmyExpedition*)board)->MissionList;
            if (list == null || row < 0 || row >= list->ListLength) return true;
            return list->GetItemDisabledState(row);
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// 读任务板某一行的文本（MCP request_addon_list_row 同款：走 AtkComponentListItemRenderer 的 Text 节点）。
    /// 比按 AtkValue 下标猜更稳——MCP 文档里 inspect_addon_list_row 就是这么读的。
    /// </summary>
    private unsafe List<string> BoardRowTexts(AtkUnitBase* board, int row)
    {
        var texts = new List<string>();
        try
        {
            var list = ((AddonGcArmyExpedition*)board)->MissionList;
            if (list == null || row < 0 || row >= list->ListLength) return texts;

            var renderer = list->GetItemRenderer(row);
            if (renderer != null && renderer->UldManager.NodeList != null && renderer->UldManager.NodeListCount <= 256)
            {
                foreach (var entry in renderer->UldManager.Nodes)
                {
                    var node = entry.Value;
                    if (node == null || node->Type != NodeType.Text) continue;

                    var text = ((AtkTextNode*)node)->NodeText;
                    if (text.BufUsed <= 1 || !text.StringPtr.HasValue) continue;

                    var value = text.ToString().Trim();
                    if (value.Length > 0 && !texts.Contains(value)) texts.Add(value);
                }
            }
        }
        catch { }

        // 渲染器文本之外再补 AtkValue 里的名字 / 等级，双保险
        var name = MissionAtkValue(board, row, 1).Trim();
        if (name.Length > 0 && !texts.Contains(name)) texts.Add(name);
        var level = MissionAtkValue(board, row, 2).Trim();
        if (level.Length > 0 && !texts.Contains(level)) texts.Add(level);

        return texts;
    }

    /// <summary>行文本里是否有任意一条能对上任务名（等级「20级」这类短文本不会误匹配）。</summary>
    private static bool RowTextsMatch(IReadOnlyList<string> texts, string missionName)
    {
        if (texts == null || string.IsNullOrWhiteSpace(missionName)) return false;

        foreach (var text in texts)
        {
            if (text.Length < 2) continue;
            if (string.Equals(text, missionName, StringComparison.Ordinal)) return true;
            if (text.Contains(missionName, StringComparison.Ordinal)) return true;
            if (missionName.Contains(text, StringComparison.Ordinal)) return true;
        }

        return false;
    }

    /// <summary>递归收集界面里的所有 RadioButton（分类页签）。</summary>
    private unsafe void CollectRadioButtons(AtkResNode* node, List<(nint Button, float X, string Text)> found, int depth = 0)
    {
        if (node == null || depth > 12 || found.Count > 16) return;

        var componentNode = node->GetAsAtkComponentNode();
        if (componentNode != null && componentNode->Component != null
            && componentNode->Component->GetComponentType() == ComponentType.RadioButton)
        {
            var button = (AtkComponentButton*)componentNode->Component;
            if (button->OwnerNode != null && button->OwnerNode->IsVisible())
                found.Add(((nint)button, button->OwnerNode->AtkResNode.ScreenX, this.ReadButtonText(button).Trim()));
        }

        var child = node->ChildNode;
        while (child != null)
        {
            this.CollectRadioButtons(child, found, depth + 1);
            child = child->NextSiblingNode;
        }
    }

    /// <summary>
    /// 点任务板的分类页签。页签是 RadioButton（简单/普通/特殊），文字不在 ButtonTextNode 里，
    /// 所以按屏幕 X 从左到右排序后取第 N 个，而不是靠文字匹配。
    /// </summary>
    private unsafe bool ClickBoardTab(AtkUnitBase* board, int tabIndex)
    {
        try
        {
            if (board == null || tabIndex < 0 || tabIndex > 2) return false;

            var manager = &board->UldManager;
            if (manager->NodeList == null) return false;

            var found = new List<(nint Button, float X, string Text)>();
            var nodeCount = Math.Clamp((int)manager->NodeListCount, 0, 512);
            for (var i = 0; i < nodeCount; i++)
                this.CollectRadioButtons(manager->NodeList[i], found);

            if (found.Count < 3)
            {
                DalamudServices.PluginLog.Warning(
                    $"[LKami9SquadronHelper] 自动派遣：只找到 {found.Count} 个页签按钮，无法切页签");
                return false;
            }

            var ordered = found.OrderBy(x => x.X).ToList();
            var target = ordered[Math.Min(tabIndex, ordered.Count - 1)];

            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 自动派遣：页签共 {ordered.Count} 个（{string.Join(" | ", ordered.Select(x => $"x={x.X}:{(x.Text.Length == 0 ? "?" : x.Text)}"))}）→ 点第 {tabIndex} 个");

            return this.DoClick(board, (AtkComponentButton*)target.Button);
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 切页签异常");
            return false;
        }
    }

    /// <summary>选中任务板某一行（MCP request_addon_list_row：SelectItem + DispatchItemEvent）。</summary>
    private unsafe bool SelectBoardMission(AtkUnitBase* board, int row)
    {
        try
        {
            var list = ((AddonGcArmyExpedition*)board)->MissionList;
            if (list == null || row < 0 || row >= list->ListLength) return false;

            if (list->SelectedItemIndex != row) list->SelectItem(row, false);
            list->DispatchItemEvent(row, AtkEventType.ListItemClick);

            var agent = AgentGcArmyExpedition.Instance();
            if (agent != null) agent->SelectedRow = row;

            return true;
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 选中任务行异常");
            return false;
        }
    }

    /// <summary>本周已完成的任务行 id 集合（跨周自动清空）。</summary>
    private HashSet<int> CompletedThisWeek()
    {
        var week = GameWeekKey();
        if (this.config.CompletedMissionsWeek != week)
        {
            this.config.CompletedMissionsWeek = week;
            this.config.CompletedMissionRowIds = new List<int>();
        }

        return new HashSet<int>(this.config.CompletedMissionRowIds);
    }

    /// <summary>记录一个任务本周已完成。</summary>
    private void MarkMissionDoneThisWeek(uint rowId)
    {
        var done = this.CompletedThisWeek();
        done.Add((int)rowId);
        this.config.CompletedMissionRowIds = done.ToList();
    }

    /// <summary>
    /// 按模块的周记录，该任务本周是否已确定不可执行：
    /// 特殊任务看「本周特殊已做」（整类每周只能做一个）；普通 / 简单看「本周已完成」清单。
    /// 只用于开局时提前跳过明显不可做的选用任务，任务板上的真实 Available 仍是最终依据。
    /// </summary>
    private bool IsMissionKnownUnavailableThisWeek(MissionView mission)
    {
        if (mission.TypeId == 3)
            return this.config.LastSpecialMissionWeek == GameWeekKey();

        return this.CompletedThisWeek().Contains((int)mission.RowId);
    }

    /// <summary>
    /// 自动挑选派遣任务（用户未「选用」任务，或选用的任务本周不可执行时）。
    /// 用户约定的优先级：
    ///   1) 页签顺序：特殊 → 普通 → 简单（调用方逐页签尝试，这里只挑当前页签内的任务）；
    ///   2) 特殊任务：优先「市民救出作战」（奖励军用战斗指南）；它不可做时再选其他可做的特殊任务；
    ///   3) 普通 / 简单任务：在可做的任务里按「当前战力最高达成项数 → 军票+经验 → 等级」排序取第一；
    ///      每本每周各一次，做过的已被游戏标成不可执行（浅色）自动跳过。
    /// 只认非 disabled 且分类等于当前页签的任务。
    /// </summary>
    private unsafe MissionView? ResolveAutoDispatchMission()
    {
        try
        {
            var board = this.FindAddon("GcArmyExpedition");
            if (board == null || !board->IsVisible) return null;

            var list = ((AddonGcArmyExpedition*)board)->MissionList;
            if (list == null) return null;

            var count = Math.Clamp(list->ListLength, 0, 20);
            var tabCategory = this.dispatchTargetTab >= 0 ? (byte)(this.dispatchTargetTab + 1) : (byte)0;
            var candidates = new List<(MissionView Mission, int Met)>();
            var boardRows = new List<string>();

            for (var i = 0; i < count; i++)
            {
                var texts = this.BoardRowTexts(board, i);
                if (texts.Count == 0) continue;

                // 浅色（Disabled）= 游戏判定当前无法执行（本周已完成 / 未解锁 / 战力不足），直接跳过
                var disabled = this.BoardRowDisabled(board, i);
                boardRows.Add($"{i}:{string.Join("/", texts)}{(disabled ? "(不可做)" : "(可做)")}");
                if (disabled) continue;

                var match = this.missions.FirstOrDefault(x => RowTextsMatch(texts, x.Name));
                if (match == null) continue;

                // 只认当前页签分类的任务：页签刚切时列表可能还混着上一页的行，挑错会一直核对失败
                if (tabCategory != 0 && match.TypeId != tabCategory) continue;
                if (candidates.Any(c => c.Mission.RowId == match.RowId)) continue;

                candidates.Add((match, this.BestAchievable(match).Met));
            }

            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 自动派遣：任务板 {count} 行（{string.Join(" | ", boardRows)}）");

            if (candidates.Count == 0) return null;

            MissionView? preferred = null;
            if (tabCategory == 3)
            {
                // 特殊任务：优先「市民救出作战」（奖励军用战斗指南）
                foreach (var c in candidates)
                {
                    if (c.Mission.RowId == PreferredSpecialMissionRowId
                        || c.Mission.Name.Contains(PreferredSpecialMissionKeyword, StringComparison.Ordinal))
                    {
                        preferred = c.Mission;
                        break;
                    }
                }
            }

            var chosen = preferred ?? candidates
                .OrderByDescending(c => c.Met)
                .ThenByDescending(c => c.Mission.Seals + (int)(c.Mission.Exp / 200))
                .ThenByDescending(c => c.Mission.RequiredLevel)
                .First().Mission;

            var chosenMet = candidates.First(c => c.Mission.RowId == chosen.RowId).Met;
            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 自动派遣：自动选择「{chosen.Name}」" +
                $"（分类 {this.MissionTypeShort(chosen.TypeId)}，最高达成 {chosenMet}/3，" +
                $"{(preferred is not null ? "命中默认特殊任务" : "按达成/收益排序")}，候选 {candidates.Count} 个）");

            return chosen;
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 自动挑选派遣任务失败");
            return null;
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

        // 官方成长表（GcArmyMemberGrow）优先；表里没有才退回旧估算公式
        level = Math.Clamp(level, 1, 60);
        if (this.growTable.TryGetValue(jobId, out var byLevel) && byLevel.TryGetValue(level, out var exact))
            return exact;

        var total = 96 + (level - 1) * 2;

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
        // ① 用户显式选用的任务（本次自动派遣中若该任务在任务板上不可执行，会临时忽略它改走自动挑选）
        if (this.config.TargetMissionRowId != 0 && !(this.autoDispatching && this.dispatchIgnoreExplicitTarget))
        {
            foreach (var mission in this.missions)
            {
                if (mission.RowId == this.config.TargetMissionRowId) return mission;
            }
        }

        // ② 本次自动派遣在任务板上自动挑出来的任务（只存在于运行期，不写 config，
        //    否则一次自动挑选会永久覆盖用户的「未指定 = 自动挑选」状态）
        if (this.dispatchAutoPickedRowId != 0)
        {
            foreach (var mission in this.missions)
            {
                if (mission.RowId == this.dispatchAutoPickedRowId) return mission;
            }
        }

        // ③ 兜底：需求最高的可做任务（仅用于界面展示，不参与派遣决策）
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
            var teamList = team.ToList();
            var stats = this.EffectiveTeamStats(teamList, mission.RequiredLevel) + allocation;

            // 练级模式：同样达成数的前提下，优先塞未满级队员（每多一个 +10 万，
            // 仍远小于「多达成一项」的 100 万，所以不会为了练级牺牲任务成功率）
            var levelBonus = this.config.LevelingMode
                ? team.Count(m => m.Level < SquadronMaxLevel) * 100000
                : 0;

            var score = MetCountOf(mission, stats) * 1000000 + levelBonus
                        + Math.Clamp(BestMargin(mission, stats), -9999, 9999) * 10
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
            var teamBase = this.EffectiveTeamStats(teamList, mission.RequiredLevel);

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

    private string TraitTierSuffix(byte traitId, byte tier)
    {
        if (traitId == 0 || !TryGetTraitStat(traitId, out _, out _)) return string.Empty;
        var (percent, _) = this.TraitEffect(traitId, tier);
        return percent > 0 ? string.Format(this.T("Trait.TierSuffix"), percent) : string.Empty;
    }

    /// <summary>吉兆效果行是否加属性：1-3 = 自身 体/心/战 +%，4-6 = 全队 体/心/战 +%。</summary>
    private static bool TryGetTraitStat(byte traitId, out int stat, out bool wholeTeam)
    {
        switch (traitId)
        {
            case 1: case 4: stat = 0; break;
            case 2: case 5: stat = 1; break;
            case 3: case 6: stat = 2; break;
            default: stat = -1; wholeTeam = false; return false;
        }

        wholeTeam = traitId >= 4;
        return true;
    }

    /// <summary>吉兆的百分比与触发率（档位 0..4，取表 Unknown1-5 / Unknown6-10）；表没读到时用当前版本默认值。</summary>
    private (int Percent, int Rate) TraitEffect(byte traitId, byte tier)
    {
        var idx = Math.Clamp((int)tier, 0, 4);
        if (this.traitEffectTable.TryGetValue(traitId, out var table))
        {
            var pct = idx < table.Percent.Length ? table.Percent[idx] : 0;
            var rate = idx < table.Rate.Length ? table.Rate[idx] : 100;
            return (pct, rate);
        }

        int[] fallback = traitId <= 3 ? new[] { 10, 10, 15, 15, 20 } : new[] { 3, 3, 3, 3, 5 };
        return (fallback[idx], 100);
    }

    // 吉兆条件行 → 目标种族/职业（GcArmyExpeditionTraitCond 4-9 依次为 人族/精灵族/猫魅族/拉拉菲尔族/鲁加族/敖龙族）
    private static readonly Dictionary<byte, byte> TraitCondRace = new()
    {
        [4] = 1, [5] = 2, [6] = 4, [7] = 3, [8] = 5, [9] = 6,
    };

    private static readonly Dictionary<byte, byte> TraitCondJob = new()
    {
        [10] = 1, [11] = 3, [12] = 5, [13] = 4, [14] = 29, [15] = 2, [16] = 6, [17] = 7, [18] = 26,
    };

    /// <summary>
    /// 吉兆条件是否在给定的 4 人队伍里成立（与 SquadronPlanner 实测/对照口径一致）：
    /// 1 执行任务恒成立；2 达到任务所需等级（随任务变）；3 等级 ≥ 50；4-9 与某族同行；10-18 与某职业同行；
    /// 19/21 有同族/同职队友；20/22 其余三人全都与自己种族/职业不同；23/24 四人种族/职业均不同；25/26 同族/同职 ≥ 3 人。
    /// </summary>
    private static bool TraitConditionMet(MemberView member, IReadOnlyList<MemberView> team, int missionLevel)
    {
        var cond = member.TraitActiveCond;
        switch (cond)
        {
            case 0:
            case 1:
                return true;
            case 2:
                return member.Level >= missionLevel;
            case 3:
                return member.Level >= 50;
        }

        if (TraitCondRace.TryGetValue(cond, out var wantRace))
            return team.Any(x => !ReferenceEquals(x, member) && x.RaceId == wantRace);
        if (TraitCondJob.TryGetValue(cond, out var wantJob))
            return team.Any(x => !ReferenceEquals(x, member) && x.JobId == wantJob);

        var race = member.RaceId;
        var job = member.JobId;
        switch (cond)
        {
            case 19: return team.Any(x => !ReferenceEquals(x, member) && x.RaceId == race);
            case 20: return team.All(x => ReferenceEquals(x, member) || x.RaceId != race);
            case 21: return team.Any(x => !ReferenceEquals(x, member) && x.JobId == job);
            case 22: return team.All(x => ReferenceEquals(x, member) || x.JobId != job);
            case 23: return team.Select(x => x.RaceId).Distinct().Count() == team.Count;
            case 24: return team.Select(x => x.JobId).Distinct().Count() == team.Count;
            case 25: return team.Count(x => x.RaceId == race) >= 3;
            case 26: return team.Count(x => x.JobId == job) >= 3;
            default: return false;
        }
    }

    /// <summary>
    /// 队伍实际总能力（含吉兆）：自身吉兆加到本人；全队吉兆（效果行 4-6）给每个队员各加一份
    /// 「本人基础值 × 百分比 / 100」（向下取整）。条件按整支 4 人队判断；missionLevel 用于条件 2。
    /// 任务「随机奖励」(亲和) 的翻倍属 wiki 口径且依赖任务板随机项，这里保守不计。
    /// </summary>
    private SquadStats EffectiveTeamStats(IReadOnlyList<MemberView> team, int missionLevel)
    {
        var n = team.Count;
        var bases = new int[n * 3];
        var add = new int[n * 3];

        for (var i = 0; i < n; i++)
        {
            var b = team[i].Base;
            bases[i * 3] = b.Physical;
            bases[i * 3 + 1] = b.Mental;
            bases[i * 3 + 2] = b.Tactical;
        }

        for (var i = 0; i < n; i++)
        {
            var m = team[i];
            if (!TryGetTraitStat(m.TraitActiveId, out var stat, out var whole)) continue;
            if (!TraitConditionMet(m, team, missionLevel)) continue;

            var (percent, rate) = this.TraitEffect(m.TraitActiveId, m.TraitTier);
            if (rate < 100 || percent <= 0) continue;

            if (whole)
            {
                for (var j = 0; j < n; j++)
                    add[j * 3 + stat] += bases[j * 3 + stat] * percent / 100;
            }
            else
            {
                add[i * 3 + stat] += bases[i * 3 + stat] * percent / 100;
            }
        }

        var p = 0;
        var mm = 0;
        var t = 0;
        for (var i = 0; i < n; i++)
        {
            p += bases[i * 3] + add[i * 3];
            mm += bases[i * 3 + 1] + add[i * 3 + 1];
            t += bases[i * 3 + 2] + add[i * 3 + 2];
        }

        return new SquadStats(p, mm, t);
    }

    /// <summary>4 人基础值之和 + 分配上限 = 队伍总能力的硬上限。</summary>
    private int MaxTeamTotal()
    {
        var best = 0;
        foreach (var team in Combinations(this.members, Math.Min(4, this.members.Count)))
        {
            var list = team.ToList();
            best = Math.Max(best, this.EffectiveTeamStats(list, 0).Total + this.squadCap);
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
                var stats = this.EffectiveTeamStats(teamList, mission.RequiredLevel) + allocation;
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

        var finalStats = this.EffectiveTeamStats(bestTeam, mission.RequiredLevel) + bestAllocation;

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
    /// 走游戏自己的路径打开训练菜单：交互身边的「会议板」世界对象，
    /// 游戏会弹出 SelectString（打开训练菜单 / 中止训练 / 查看分队情报 / 取消），
    /// 之后由 StepAutoTrain ② 选中「打开训练菜单」。
    /// 这是「会议板 → 打开训练菜单」同一条路，和 Agent.Show() 开的窗口状态不同。
    /// </summary>
    /// <summary>
    /// 分队任务的额外奖励（物品），来源：灰机wiki「冒险者分队 / 分队任务」奖励列。
    /// 游戏数据表 GcArmyExpedition 里没有物品奖励字段，只能按行 id 内置。
    /// </summary>
    private static readonly Dictionary<uint, string> MissionRewards = new()
    {
        [1] = "开启「简单任务」",
        [6] = "军用征兵指南",
        [7] = "开启「普通任务」",
        [13] = "军用征兵指南",
        [14] = "开启「特殊任务」",
        [15] = "开启「特殊任务」",
        [16] = "军票预支单 ×5",
        [17] = "金碟优待券 ×5",
        [18] = "军用战斗指南 ×5",
        [19] = "军用生存学指南第三卷 ×5",
        [20] = "军用工程学指南第三卷 ×5",
        [21] = "军用精神学指南 ×5",
        [22] = "军用营养学指南 ×5",
        [23] = "军用工具指南 ×5",
        [24] = "传送网使用优惠券 ×5",
        [25] = "军票预支单 ×10",
        [26] = "金碟优待券 ×10",
        [27] = "军用战斗指南 ×10",
        [28] = "军用生存学指南第三卷 ×10",
        [29] = "军用工程学指南第三卷 ×10",
        [30] = "军用精神学指南 ×10",
        [31] = "军用营养学指南 ×10",
        [32] = "军用工具指南 ×10",
        [33] = "传送网使用优惠券 ×10",
        [34] = "军衔升至正X尉",
    };

    /// <summary>
    /// 会议板（分队营房里的世界对象）BaseId：三种军队各一个（数据表 EObjName 2007150/2007151/2007152 都叫「会议板」）。
    /// 双蛇党 2007150 / 黑涡团 2007151 / 恒辉队 2007152。
    /// </summary>
    private static readonly uint[] SquadronBoardBaseIds = { 2007150, 2007151, 2007152 };

    /// <summary>会议板名字关键词（BaseId 对不上时按名字兜底）。</summary>
    private const string SquadronBoardNameKeyword = "会议板";

    /// <summary>
    /// 分队副X士（军营内开分队任务板的 NPC）BaseId，按军队区分：
    /// 牙士=双蛇党 1016924 / 漩士=黑涡团 1016986 / 耀士=恒辉队 1016987，
    /// 另有同名第二组 1018164 / 1018170 / 1018176。
    /// </summary>
    private static readonly uint[] SquadronOfficerBaseIds =
    {
        1016924, 1016986, 1016987, 1018164, 1018170, 1018176,
    };

    /// <summary>分队副X士名字关键词：牙士/漩士/耀士 的公共前缀。</summary>
    private const string SquadronOfficerNameKeyword = "分队副";

    /// <summary>
    /// 读玩家所属军队。PlayerState.GrandCompany：0=未加入 1=黑涡团 2=双蛇党 3=恒辉队。
    /// </summary>
    private static unsafe byte PlayerGrandCompany()
    {
        try
        {
            var state = PlayerState.Instance();
            return state == null ? (byte)0 : state->GrandCompany;
        }
        catch
        {
            return 0;
        }
    }

    private static string GrandCompanyName(byte gc) => gc switch
    {
        1 => "黑涡团",
        2 => "双蛇党",
        3 => "恒辉队",
        _ => "未加入",
    };

    /// <summary>
    /// 按玩家军队给出会议板 BaseId 的优先顺序：军队专属的排第一，其余作为兜底。
    /// 双蛇党 2007150 / 黑涡团 2007151 / 恒辉队 2007152。
    /// </summary>
    private uint[] BoardIdsForPlayer()
    {
        var preferred = PlayerGrandCompany() switch
        {
            2 => 2007150u,
            1 => 2007151u,
            3 => 2007152u,
            _ => 0u,
        };

        if (preferred == 0) return SquadronBoardBaseIds;
        return new[] { preferred }.Concat(SquadronBoardBaseIds.Where(x => x != preferred)).ToArray();
    }

    /// <summary>
    /// 按玩家军队给出分队副X士 BaseId 的优先顺序。
    /// 双蛇党副牙士 1016924 / 黑涡团副漩士 1016986 / 恒辉队副耀士 1016987。
    /// </summary>
    private uint[] OfficerIdsForPlayer()
    {
        var preferred = PlayerGrandCompany() switch
        {
            2 => 1016924u,
            1 => 1016986u,
            3 => 1016987u,
            _ => 0u,
        };

        if (preferred == 0) return SquadronOfficerBaseIds;
        return new[] { preferred }.Concat(SquadronOfficerBaseIds.Where(x => x != preferred)).ToArray();
    }

    /// <summary>
    /// 按 BaseId 找附近的世界对象并交互。会议板/分队副牙士都走这条：
    /// 游戏对世界对象只认「交互」，Agent.Show() 打开的窗口状态不对（训练确认会失效）。
    /// </summary>
    /// <summary>
    /// 找世界对象并交互。三种军队的对象 BaseId 各不相同，所以：
    /// ① 先按 BaseId 列表精确匹配（快且不会误认）；
    /// ② 一个都没命中时按名字关键词兜底（名字各军队共通）。
    /// </summary>
    private unsafe bool InteractWorldObject(uint[] baseIds, string nameKeyword, string label)
    {
        try
        {
            var manager = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectManager.Instance();
            if (manager == null) return false;

            FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject* found = null;
            uint foundBaseId = 0;

            foreach (var entry in manager->Objects.IndexSorted)
            {
                var go = entry.Value;
                if (go == null || go->BaseId == 0) continue;

                foreach (var id in baseIds)
                {
                    if (go->BaseId != id) continue;
                    found = go;
                    foundBaseId = go->BaseId;
                    break;
                }

                if (found != null) break;
            }

            // 兜底：按名字找（不同军队 BaseId 不同，名字共通）
            if (found == null && nameKeyword.Length > 0)
            {
                foreach (var entry in manager->Objects.IndexSorted)
                {
                    var go = entry.Value;
                    if (go == null) continue;

                    var name = go->NameString;
                    if (string.IsNullOrEmpty(name)) continue;
                    if (!name.Contains(nameKeyword, StringComparison.Ordinal)) continue;

                    found = go;
                    foundBaseId = go->BaseId;
                    break;
                }
            }

            if (found == null)
            {
                DalamudServices.PluginLog.Warning(
                    $"[LKami9SquadronHelper] 附近找不到 {label}（军队={GrandCompanyName(PlayerGrandCompany())}，BaseId={string.Join("/", baseIds)} 或名字含「{nameKeyword}」）");
                return false;
            }

            var targetSystem = FFXIVClientStructs.FFXIV.Client.Game.Control.TargetSystem.Instance();
            if (targetSystem == null) return false;

            targetSystem->InteractWithObject(found, false);
            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 已交互 {label}（BaseId={foundBaseId}，name='{found->NameString}'）");
            return true;
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, $"[LKami9SquadronHelper] 交互 {label} 异常");
            return false;
        }
    }

    private unsafe bool InteractSquadronBoard()
    {
        try
        {
            return this.InteractWorldObject(this.BoardIdsForPlayer(), SquadronBoardNameKeyword, "会议板");
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 交互会议板异常");
            return false;
        }
    }

    /// <summary>
    /// 打开一个 GcArmy 相关的游戏界面（全自动：不依赖玩家手动点击）。
    ///
    /// 只用 Show()。ShowFromLua 虽然能打开窗口，但它对参数要求严格，
    /// 从插件里调用会导致游戏崩溃（实机确认），禁止使用。
    /// </summary>
    private unsafe bool OpenArmyAgent(AgentId agentId, string label)
    {
        try
        {
            var module = AgentModule.Instance();
            if (module == null) return false;

            var agent = module->GetAgentByInternalId(agentId);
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
        this.recruitLastSeenAt = DateTime.UtcNow;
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

        this.omniFont ??= TreeTools.UI.Fonts.GetUIFont();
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
        if (OmniControls.SmallButton(this.T("Btn.Reload"), false)) this.Reload();

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(this.T("Hint.InBarracks"));
    }

    /// <summary>主操作按钮：沿用 Omni 的描边按钮（运行中高亮），尺寸统一，不再用裸 ImGui.Button。</summary>
    private static bool PrimaryButton(string label, bool active, float width = 180f)
        => OmniControls.SmallButton(label, active, new Vector2(OmniTheme.Scale(width), OmniTheme.Scale(30f)));

    /// <summary>小节标题 + 间距。</summary>
    private static void SectionTitle(string text)
    {
        OmniControls.SectionLabel(text);
        ImGui.Spacing();
    }

    private void DrawOverviewTab()
    {
        var tokens = OmniTheme.Tokens;

        ImGui.Spacing();

        // 顶部摘要：所属军队 + 分队能力总量（原来拆成四行，合并成一行更紧凑）
        var playerGc = PlayerGrandCompany();
        var total = this.bonus.Total;
        var totalText = string.Format(this.T("Label.CapabilityTotal"), total, this.squadCap);
        ImGui.TextDisabled(string.Format(this.T("Label.GrandCompany"), GrandCompanyName(playerGc)));
        ImGui.SameLine();
        ImGui.TextDisabled("·");
        ImGui.SameLine();
        ImGui.TextDisabled(this.capDetected ? totalText : totalText + "（" + this.T("Hint.CapUnknown") + "）");

        SectionTitle(this.T("Label.Capability"));
        ImGui.Text(string.Format(this.T("Label.CapabilityLine"),
            this.bonus.Physical, this.bonus.Mental, this.bonus.Tactical));

        var ratio = this.squadCap > 0 ? Math.Clamp(total / (float)this.squadCap, 0f, 1f) : 0f;
        ImGui.ProgressBar(ratio, new Vector2(-1, OmniTheme.Scale(12f)), string.Empty);

        OmniControls.SectionDivider(4f);

        SectionTitle(this.T("Label.Members"));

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

        if (PrimaryButton(this.T("Btn.Solve"), false))
        {
            if (!this.loaded) this.Reload();
            this.Solve();
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(this.T("Hint.SolveStep"));

        OmniControls.SectionDivider(4f);

        // 自动训练：主操作放在方案之前，状态行紧随其后（原来藏在页面最底部，要滚动才看得到）
        if (this.autoTraining)
        {
            if (PrimaryButton(this.T("Btn.AutoTrainStop"), true)) this.StopAutoTrain();
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(this.T(this.autoTrainStatusKey));
            ImGui.SameLine();
            ImGui.TextDisabled(string.Format(this.T("AutoTrain.Progress"),
                Math.Min(this.autoTrainCourseIndex, this.plan.Courses.Count), this.plan.Courses.Count));
        }
        else
        {
            if (PrimaryButton(this.T("Btn.AutoTrain"), false)) this.StartAutoTrain();
            ImGui.SameLine();
            if (OmniControls.SmallButton(this.T("Btn.ClearTrainRecord"), false)) this.ClearTrainProgress();
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled(this.T("AutoTrain.Hint"));
        }

        // 停止后的结果 / 失败原因永远可见（被冷却挡住、被游戏拒绝、目标达成等）
        if (!this.autoTraining && this.autoTrainStatusKey != "AutoTrain.State.Idle")
        {
            ImGui.Spacing();
            ImGui.TextColored(tokens.Text with { W = 0.85f }, this.T(this.autoTrainStatusKey));
        }

        if (!this.plan.Ok)
        {
            ImGui.Spacing();
            ImGui.TextWrapped(this.plan.Message.Length > 0 ? this.plan.Message : this.T("Status.NotSolved"));
            ImGui.Spacing();
            ImGui.TextDisabled(this.T("Hint.TrainingTotal"));
            return;
        }

        OmniControls.SectionDivider(4f);

        ImGui.TextWrapped(this.plan.Message);
        ImGui.Spacing();

        SectionTitle(this.T("Label.Target"));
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
        SectionTitle(this.T("Label.Team"));
        ImGui.TextUnformatted(string.Join("　", this.plan.Team));
        ImGui.TextDisabled(string.Format(this.T("Label.TeamTotal"),
            this.plan.TeamFinal.Physical, this.plan.TeamFinal.Mental, this.plan.TeamFinal.Tactical,
            this.plan.MetCount));

        ImGui.Spacing();
        SectionTitle(this.T("Label.TodayCourses"));
        ImGui.TextDisabled(string.Format(this.T("Hint.DailyLimit"), this.plan.SessionsNeeded));

        for (var i = 0; i < this.plan.Courses.Count; i++)
        {
            var prefix = i < 3
                ? string.Format(this.T("Label.Session"), i + 1)
                : string.Format(this.T("Label.SessionNext"), i + 1);
            ImGui.BulletText(prefix + "：" + this.CourseName(this.plan.Courses[i]));
        }

        OmniControls.SectionDivider(4f);

        // 训练进度（记录在配置里，跨会话保留）
        SectionTitle(this.T("Train.Progress"));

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

        OmniControls.SectionDivider(4f);
        this.DrawGenericPlans();

        ImGui.Spacing();
        ImGui.TextDisabled(this.T("Hint.CourseNote"));
    }

    /// <summary>通用配队（不看种族）：两套离线算好的方案，可一键把分配写进训练目标。</summary>
    private void DrawGenericPlans()
    {
        SectionTitle(this.T("Generic.Title"));
        ImGui.TextWrapped(this.T("Generic.Note"));
        ImGui.Spacing();

        ImGui.TextWrapped(this.T("Generic.PlanA"));
        if (OmniControls.SmallButton(this.T("Generic.Apply") + "##genA", false))
        {
            this.config.TrainTargetPhysical = 120;
            this.config.TrainTargetMental = 180;
            this.config.TrainTargetTactical = 100;
            this.genericPlanMessage = string.Format(this.T("Generic.Applied"), this.T("Btn.GenericA"));
            DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 已采用通用配队（无吉兆）分配：120/180/100");
            if (this.loaded) this.Solve();
        }

        ImGui.Spacing();
        ImGui.TextWrapped(this.T("Generic.PlanB"));
        ImGui.TextWrapped(this.T("Generic.PlanBTrait"));
        if (OmniControls.SmallButton(this.T("Generic.Apply") + "##genB", false))
        {
            this.config.TrainTargetPhysical = 80;
            this.config.TrainTargetMental = 240;
            this.config.TrainTargetTactical = 80;
            this.genericPlanMessage = string.Format(this.T("Generic.Applied"), this.T("Btn.GenericB"));
            DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 已采用通用配队（带吉兆）分配：80/240/80");
            if (this.loaded) this.Solve();
        }

        if (!string.IsNullOrEmpty(this.genericPlanMessage))
        {
            ImGui.Spacing();
            ImGui.TextColored(OmniTheme.Tokens.Success, this.genericPlanMessage);
        }
    }

    private void DrawMissionSelector()
    {
        var current = this.TargetMission();
        var label = current is null
            ? this.T("Status.NoMission")
            : $"[{current.RequiredLevel}][{this.MissionTypeShort(current.TypeId)}] {current.Name}";

        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("###TargetMission", label))
        {
            foreach (var mission in this.missions.OrderBy(x => x.TypeId).ThenBy(x => x.RequiredLevel))
            {
                var text = $"[{mission.RequiredLevel}][{this.MissionTypeShort(mission.TypeId)}] {mission.Name}　" +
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

        // 任务板可执行映射（rowId → 是否可执行），用于把「当前不可执行」的任务显示成暗色
        var boardAvailability = new Dictionary<uint, bool>();
        var boardForState = this.FindAddon("GcArmyExpedition");
        if (boardForState != null && boardForState->IsVisible)
        {
            var stateList = ((AddonGcArmyExpedition*)boardForState)->MissionList;
            if (stateList != null)
            {
                var stateRows = Math.Clamp(stateList->ListLength, 0, 20);
                for (var i = 0; i < stateRows; i++)
                {
                    var texts = this.BoardRowTexts(boardForState, i);
                    if (texts.Count == 0) continue;

                    var match = this.missions.FirstOrDefault(x => RowTextsMatch(texts, x.Name));
                    if (match == null) continue;

                    boardAvailability[match.RowId] = !this.BoardRowDisabled(boardForState, i);
                }
            }
        }

        if (!string.IsNullOrEmpty(this.missionChosenNotice)
            && DateTime.UtcNow - this.missionChosenNoticeAt < TimeSpan.FromSeconds(8))
        {
            ImGui.TextColored(tokens.Success, this.missionChosenNotice);
            ImGui.SameLine();
            ImGui.TextDisabled(this.T("Mission.ChosenGoTrain"));
            ImGui.Spacing();
        }

        ImGui.Spacing();
        ImGui.TextDisabled(this.T("Hint.SuccessModel"));
        ImGui.Spacing();

        // 自动派遣目标（选用 = 设为目标，自动派遣会优先执行；未指定则自动挑选）
        var dispatchTarget = this.TargetMission();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(tokens.Text with { W = 0.75f }, this.T("Mission.TargetTitle"));

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        if (dispatchTarget is null)
        {
            ImGui.TextDisabled(this.T("Mission.TargetAuto"));
        }
        else
        {
            ImGui.TextUnformatted($"{dispatchTarget.Name}（{this.MissionTypeShort(dispatchTarget.TypeId)}）");

            ImGui.SameLine();
            if (OmniControls.SmallButton(this.T("Mission.ClearTarget"), false))
            {
                this.config.TargetMissionRowId = 0;
                this.missionChosenNotice = this.T("Mission.ClearedNotice");
                this.missionChosenNoticeAt = DateTime.UtcNow;
                DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 已清除派遣目标，改为自动挑选");
            }
        }

        ImGui.Spacing();

        // 分类筛选：全部 / 简单 / 普通 / 特殊
        var filterLabels = new[]
        {
            this.T("Mission.Filter.All"),
            this.T("Mission.Type.Simple"),
            this.T("Mission.Type.Normal"),
            this.T("Mission.Type.Special"),
        };
        for (var i = 0; i < filterLabels.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            if (OmniControls.SmallButton(filterLabels[i], this.missionTypeFilter == i)) this.missionTypeFilter = i;
        }

        var filtered = this.missions
            .Where(x => this.missionTypeFilter == 0 || x.TypeId == this.missionTypeFilter)
            .OrderBy(x => x.TypeId)
            .ThenByDescending(x => x.LevelOk)
            .ThenBy(x => x.RequiredLevel)
            .ToList();

        ImGui.SameLine();
        ImGui.TextDisabled(string.Format(this.T("Mission.Filter.Count"), filtered.Count));
        ImGui.Spacing();

        // 表格高度跟着窗口走：给下面的任务板状态 / 自动派遣留出约 300px，避免整页只能靠滚动
        var missionTableHeight = Math.Clamp(
            ImGui.GetContentRegionAvail().Y - OmniTheme.Scale(300f),
            OmniTheme.Scale(180f),
            OmniTheme.Scale(420f));
        if (ImGui.BeginTable("###SquadronMissions", 9,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp,
                new Vector2(0f, missionTableHeight)))
        {
            ImGui.TableSetupColumn(this.T("Col.Level"), ImGuiTableColumnFlags.WidthFixed, 46f);
            ImGui.TableSetupColumn(this.T("Col.Type"), ImGuiTableColumnFlags.WidthFixed, 54f);
            ImGui.TableSetupColumn(this.T("Col.Mission"));
            ImGui.TableSetupColumn(this.T("Col.Requirement"));
            ImGui.TableSetupColumn(this.T("Col.Reward"));
            ImGui.TableSetupColumn(this.T("Col.Seals"), ImGuiTableColumnFlags.WidthFixed, 60f);
            ImGui.TableSetupColumn(this.T("Col.Exp"), ImGuiTableColumnFlags.WidthFixed, 70f);
            ImGui.TableSetupColumn(this.T("Col.Success"));
            ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 56f);
            ImGui.TableHeadersRow();

            foreach (var mission in filtered)
            {
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(mission.RequiredLevel.ToString());

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(this.MissionTypeShort(mission.TypeId));

                ImGui.TableNextColumn();
                // 游戏侧权威状态：MissionInfo.Available == 0 表示本周已完成（实机验证：
                // 做完的「搜索失踪人员」「与同盟军的联合演习」都是 0，没做的都是 1）。
                // 任务板没开时才退回模块自己的记录。
                var isDone = boardAvailability.TryGetValue(mission.RowId, out var boardAvailable)
                    ? !boardAvailable
                    : this.CompletedThisWeek().Contains((int)mission.RowId);
                var isSpecialUsed = mission.TypeId == 3 && this.config.LastSpecialMissionWeek == GameWeekKey();
                var dimmed = isDone || isSpecialUsed;

                if (isDone)
                {
                    ImGui.TextDisabled(this.T("Mission.DoneThisWeek"));
                    ImGui.SameLine();
                }
                else if (isSpecialUsed)
                {
                    ImGui.TextDisabled(this.T("Mission.SpecialWeekUsed"));
                    ImGui.SameLine();
                }

                var nameText = (mission.RequiredFlag != 0 ? "★ " : string.Empty) + mission.Name;
                if (dimmed) ImGui.TextDisabled(nameText);
                else ImGui.TextUnformatted(nameText);

                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{mission.Requirement.Physical} / {mission.Requirement.Mental} / {mission.Requirement.Tactical}");

                ImGui.TableNextColumn();
                if (mission.Reward.Length > 0)
                    ImGui.TextColored(tokens.Warning, mission.Reward);
                else
                    ImGui.TextDisabled("—");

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
                    this.missionChosenNotice = string.Format(
                        this.T("Mission.Chosen"), mission.Name, this.MissionTypeShort(mission.TypeId));
                    this.missionChosenNoticeAt = DateTime.UtcNow;
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 已选用任务「{mission.Name}」（{this.MissionTypeShort(mission.TypeId)}，行 {mission.RowId}）");
                    this.Solve();
                }
            }

            ImGui.EndTable();
        }

        OmniControls.SectionDivider(4f);

        // 任务板实时信息（游戏内真实需求 / 当前战力 / 上场队员）
        var boardAddon = this.FindAddon("GcArmyExpedition");
        if (boardAddon != null && boardAddon->IsVisible)
        {
            var boardRequirement = this.ReadBoardRequirement();
            var boardCurrent = this.ReadBoardCurrent();

            SectionTitle(this.T("Board.Title"));

            if (boardRequirement is { } need)
                ImGui.TextUnformatted(string.Format(this.T("Board.Requirement"), need.Physical, need.Mental, need.Tactical));
            else
                ImGui.TextDisabled(this.T("Board.ReadFail"));

            if (boardCurrent is { } have)
                ImGui.TextUnformatted(string.Format(this.T("Board.Current"), have.Physical, have.Mental, have.Tactical));

            var team = this.ReadBoardMemberSelection();
            if (team.Count > 0)
                ImGui.TextDisabled(string.Format(this.T("Board.Team"), string.Join("、", team)));

            // 任务板每行的可执行状态：浅色 = GetItemDisabledState == true
            var boardList = ((AddonGcArmyExpedition*)boardAddon)->MissionList;
            if (boardList != null && boardList->ListLength > 0)
            {
                ImGui.TextDisabled(this.T("Board.Availability"));
                var rows = Math.Clamp(boardList->ListLength, 0, 20);
                for (var i = 0; i < rows; i++)
                {
                    var rowTexts = this.BoardRowTexts(boardAddon, i);
                    if (rowTexts.Count == 0) continue;
                    var name = rowTexts.OrderByDescending(x => x.Length).First();

                    var disabled = this.BoardRowDisabled(boardAddon, i);
                    ImGui.BulletText(name);
                    ImGui.SameLine();
                    if (disabled)
                        ImGui.TextDisabled(this.T("Board.Disabled"));
                    else
                        ImGui.TextColored(tokens.Success, this.T("Board.Enabled"));
                }
            }

            if (OmniControls.SmallButton(this.T("Board.Calibrate"), false)) this.CalibrateParamIndexFromBoard();
            if (!string.IsNullOrEmpty(this.boardCalibrateMessage))
            {
                ImGui.SameLine();
                ImGui.TextDisabled(this.boardCalibrateMessage);
            }

            ImGui.Spacing();
        }

        // 建议上场阵容（不同任务数值要求不同，8 名队员按职业/种族/吉兆算最优 4 人）
        if (dispatchTarget is not null)
        {
            var squad = this.BestTeam(this.bonus, dispatchTarget);
            if (squad.Count > 0)
            {
                var squadStats = this.EffectiveTeamStats(squad, dispatchTarget.RequiredLevel) + this.bonus;
                var met = squadStats.MetCount(dispatchTarget.Requirement);
                var color = met >= 3 ? tokens.Success : met == 2 ? tokens.Warning : tokens.Error;

                SectionTitle(this.T("Dispatch.SquadTitle"));

                if (this.config.LevelingMode)
                {
                    var underLeveled = squad.Count(x => x.Level < SquadronMaxLevel);
                    ImGui.SameLine();
                    ImGui.TextColored(tokens.Success, string.Format(this.T("Dispatch.LevelingTag"), underLeveled));
                }

                ImGui.TextUnformatted(string.Join("、", squad.Select(x => x.Name)));
                ImGui.TextDisabled(string.Format(
                    this.T("Dispatch.SquadStats"),
                    squadStats.Physical, squadStats.Mental, squadStats.Tactical,
                    dispatchTarget.Requirement.Physical, dispatchTarget.Requirement.Mental, dispatchTarget.Requirement.Tactical));
                ImGui.SameLine();
                ImGui.TextColored(color, $"{met}/3");

                ImGui.Spacing();
            }
        }

        var inProgress = this.CurrentExpeditionName();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(tokens.Text with { W = 0.85f }, this.T("AutoDispatch.Status"));
        ImGui.SameLine();
        ImGui.TextUnformatted(inProgress is null
            ? this.T("AutoDispatch.None")
            : string.Format(this.T("AutoDispatch.Current"), inProgress));

        ImGui.Spacing();

        if (this.autoDispatching)
        {
            if (PrimaryButton(this.T("Btn.AutoDispatchStop"), true))
                this.StopAutoDispatch();
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(this.T(this.autoDispatchStatusKey));
        }
        else
        {
            if (PrimaryButton(this.T("Btn.AutoDispatch"), false))
                this.StartAutoDispatch();
            ImGui.SameLine();
            if (OmniControls.SmallButton(this.T("Btn.AutoFormationRun"), false)) this.StartAutoFormation();
            ImGui.SameLine();
            if (OmniControls.SmallButton(this.T("Btn.ClaimResult"), false)) this.TryClaimExpeditionResult(true);

            ImGui.SameLine();
            if (OmniControls.SmallButton(this.T("Btn.ClearWeekRecord"), false)) this.ClearWeekRecord();

            // 停止后把上一次的结果/失败原因显示出来（派遣失败时这是唯一线索）
            if (!string.IsNullOrEmpty(this.autoDispatchStatusKey)
                && this.autoDispatchStatusKey != "AutoDispatch.State.Idle")
            {
                ImGui.Spacing();
                ImGui.TextDisabled(this.T(this.autoDispatchStatusKey));
            }
        }

        if (!string.IsNullOrEmpty(this.weekClearedMessage)
            && DateTime.UtcNow - this.weekClearedAt < TimeSpan.FromSeconds(6))
        {
            ImGui.TextColored(tokens.Success, this.weekClearedMessage);
            ImGui.Spacing();
        }

        if (!string.IsNullOrEmpty(this.autoFormationMessage))
        {
            ImGui.TextColored(OmniTheme.Tokens.Accent, this.autoFormationMessage);
            ImGui.Spacing();
        }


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
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(this.T("Hint.RecruitSource"));

        OmniControls.SectionDivider(4f);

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

        OmniControls.SectionDivider(4f);

        // ── 目标队伍构筑 ──
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(this.T("Recruit.Build.Title"));
        ImGui.SameLine();
        ImGui.TextDisabled(string.Format(this.T("Recruit.Build.Count"),
            this.config.TargetRecruits?.Count ?? 0));
        ImGui.Spacing();

        // 内置志愿兵名单只收录了双蛇党（ENpcResidentId 各军队不同），
        // 其它军队时这里要明确提示，否则用户会以为名单是空的/出 bug 了。
        if (!this.RecruitCatalogMatchesSquad())
        {
            ImGui.TextColored(tokens.Warning, this.T("Recruit.CatalogForeignGc"));
            ImGui.Spacing();
        }

        this.DrawRecruitBuilder();

        OmniControls.SectionDivider(4f);

        // ── 锁定保留 ──
        SectionTitle(this.T("Recruit.Lock.Title"));
        ImGui.TextDisabled(this.T("Recruit.Lock.Hint"));

        var locked = this.config.LockedMembers ?? new List<uint>();
        var lockChanged = false;
        foreach (var member in this.members)
        {
            var on = locked.Contains(member.EnpcId);
            var label = $"{member.Name}（{member.JobName}·{member.Level}级）";
            if (OmniControls.Checkbox(label, ref on))
            {
                if (on) { if (!locked.Contains(member.EnpcId)) locked.Add(member.EnpcId); }
                else locked.Remove(member.EnpcId);
                lockChanged = true;
            }
        }
        if (this.members.Count == 0)
            ImGui.TextDisabled(this.T("Status.NotReady"));

        var autoReplace = this.config.AutoReplace;
        if (OmniControls.Checkbox(this.T("Recruit.AutoReplace"), ref autoReplace))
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

        OmniControls.SectionDivider(4f);

        // 自动面试入口
        if (this.autoRecruiting)
        {
            if (PrimaryButton(this.T("Btn.AutoRecruitStop"), true))
                this.StopAutoRecruit();
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(this.T(this.autoRecruitStatusKey));
        }
        else
        {
            if (PrimaryButton(this.T("Btn.AutoRecruit"), false))
                this.StartAutoRecruit();
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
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
        if (OmniControls.Checkbox(this.T("Recruit.Build.SpecialOnly"), ref spOnly))
            this.recruitFilterSpecialOnly = spOnly;

        ImGui.Spacing();

        // 全选 / 清空
        if (OmniControls.SmallButton(this.T("Recruit.Build.SelectFiltered"), false))
        {
            foreach (var entry in this.FilteredCatalog())
                if (!this.config.TargetRecruits.Contains(entry.EnpcId)) this.config.TargetRecruits.Add(entry.EnpcId);
        }
        ImGui.SameLine();
        if (OmniControls.SmallButton(this.T("Recruit.Build.ClearFiltered"), false))
        {
            foreach (var entry in this.FilteredCatalog())
                this.config.TargetRecruits.Remove(entry.EnpcId);
        }
        ImGui.SameLine();
        if (OmniControls.SmallButton(this.T("Recruit.Build.ClearAll"), false))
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
            ImGui.TextColored(tokens.Text with { W = 0.85f }, this.T(RaceKey(group.Key)));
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
                if (inSquad) label += this.T("Recruit.Build.Joined");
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
                if (OmniControls.Checkbox($"###tgt{entry.EnpcId}", ref target))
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

        // 一次只能训一门（1 小时）。以 SquadronTrainingCompletionTimestamp 为准（权威信号），
        // ActiveGcArmyTraining 在训练中恒为 0 不可靠。
        if (this.IsTrainingInProgress() && !this.config.IgnoreTrainCooldown)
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
        if (!this.config.AutoConfirmTrainingDialog) return;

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
        if (!this.TryClaimYesno("train")) return;

        this.confirmDialogFiredAt = DateTime.UtcNow;
        this.confirmDialogAttempts++;

        DalamudServices.PluginLog.Information(
            $"[LKami9SquadronHelper] 训练确认框守卫：自动点「确定」第 {this.confirmDialogAttempts} 次");
        this.ConfirmSelectYesno(yesno);

        // 如果这一下正好是自动训练在等的那次确认，接管记账：计数 + 1、1.5 秒后回查
        if (this.autoTraining && this.courseConfirmPending)
        {
            this.courseConfirmPending = false;
            this.autoTrainCourseIndex++;
            this.autoTrainClicksWithoutProgress = 0;
            this.autoTrainStatusKey = "AutoTrain.State.Confirm";
            this.autoTrainVerifyAt = DateTime.UtcNow.AddMilliseconds(1500);
            this.autoTrainNextStep = DateTime.UtcNow.AddMilliseconds(300);
        }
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
            var trainingNow = this.IsTrainingInProgress();

            if (trainingNow)
            {
                this.config.TrainSessionsDone++;
                this.config.TrainStartedAtUtcTicks = DateTime.UtcNow.Ticks;
                this.autoTraining = false;
                this.autoTrainStatusKey = "AutoTrain.State.Started";
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动训练：本轮训练已开始（{this.autoTrainCourseIndex}/{this.plan.Courses.Count}），" +
                    $"1 小时内不能开下一门，剩余 {Math.Max(0, this.plan.Courses.Count - this.autoTrainCourseIndex)} 门下次再跑");
            }
            else if (leftover != null && leftover->IsVisible)
            {
                this.config.TrainStartedAtUtcTicks = 0;
                this.autoTrainStatusKey = "AutoTrain.State.Refused";
                DalamudServices.PluginLog.Warning(
                    "[LKami9SquadronHelper] 自动训练：确认框未关闭、完成时间戳未出现，可能被游戏拒绝");
            }
            else
            {
                this.config.TrainSessionsDone++;
                this.config.TrainStartedAtUtcTicks = DateTime.UtcNow.Ticks;
                this.autoTraining = false;
                this.autoTrainStatusKey = "AutoTrain.State.Started";
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动训练：本轮训练已开始（{this.autoTrainCourseIndex}/{this.plan.Courses.Count}），" +
                    $"剩余 {Math.Max(0, this.plan.Courses.Count - this.autoTrainCourseIndex)} 门下次再跑");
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
        // ⓪ 兜底：正常情况下确认框由 WatchTrainingConfirmDialog 处理（它也会接管记账），
        //    这里只处理守卫被跳过的情况（例如守卫的 3 次上限已经用完）。
        if (this.courseConfirmPending && this.autoTrainVerifyAt == DateTime.MinValue && this.TryConfirmYesNo())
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

            // A2) 没等到确认框：换点击方式再试。合成点击(0) → 事件派发(9) → 组件 listener(10) → 真实鼠标点击(8)。
            // 三条合成路径都打不开确认框时，最后用真实鼠标点击兜底；仍不行才退回等待手动确认。
            if (this.courseClickVariant < 11
                && DateTime.UtcNow > this.courseClickAt.AddMilliseconds(700))
            {
                var trainingAddon = this.FindAddon("GcArmyTraining");
                if (trainingAddon != null && trainingAddon->IsVisible)
                {
                    var nextVariant = this.courseClickVariant switch
                    {
                        0 => 9,
                        9 => 10,
                        10 => 8,
                        _ => -1,
                    };

                    if (nextVariant < 0)
                    {
                        this.courseClickVariant = 11;
                    }
                    else
                    {
                        this.courseClickVariant = nextVariant;
                        this.courseClickAt = DateTime.UtcNow;
                        var clicked = this.ClickTrainingCourse(trainingAddon, course);

                        DalamudServices.PluginLog.Information(
                            $"[LKami9SquadronHelper] 自动训练：换点击变体 {this.courseClickVariant} 重试课程格（结果 {clicked}）");

                        this.autoTrainStatusKey = "AutoTrain.State.Confirm";
                        this.autoTrainNextStep = DateTime.UtcNow.AddMilliseconds(500);
                        return;
                    }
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

        // ④ 训练窗口没开：优先走「会议板 → 打开训练菜单」这条游戏自己的路（世界对象交互 + SelectString），
        //    Agent.Show() 打开的窗口能显示课程、也能弹确认框，但确认后游戏不会真正开始训练。
        if (DateTime.UtcNow >= this.nextTrainOpen)
        {
            this.nextTrainOpen = DateTime.UtcNow.AddSeconds(2);
            this.autoTrainOpenAttempts++;

            this.InteractSquadronBoard();

            // 兜底：会议板交互没有弹出菜单时（实机：它其实是右键上下文菜单，不响应「使用」交互），
            // 仍然用 Show() 打开窗口。历史崩溃是 ShowFromLua，Show() 本身安全，但也不能无限重试，
            // 所以只在第 3、6 次尝试各补一次（共 2 次），之后只靠交互并把原因写清楚。
            if (this.autoTrainOpenAttempts is 3 or 6)
                this.OpenArmyAgent(AgentId.GcArmyTraining, "训练界面");

            if (this.autoTrainOpenAttempts == 4 && !this.autoTrainDiagDumped)
            {
                this.autoTrainDiagDumped = true;
                this.DumpAutomationSnapshot("自动训练：训练窗口没有出现");
            }

            if (this.autoTrainOpenAttempts >= 12 && !this.IsTrainingInProgress())
            {
                this.autoTraining = false;
                this.autoTrainStatusKey = "AutoTrain.State.OpenFailed";
                DalamudServices.PluginLog.Warning(
                    "[LKami9SquadronHelper] 自动训练：约 24 秒都没打开训练窗口（不在军营/不在会议板旁？），已停止");
                return;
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

    private unsafe void CollectVisibleButtons(AtkResNode* node, List<TrainingButtonHit> hits, int depth = 0)
    {
        // 深度上限：节点树成环时栈溢出无法被 catch 兜住
        if (node == null || depth > 32 || hits.Count > 256) return;

        this.TryAddButton(node, hits);

        var child = node->ChildNode;
        while (child != null)
        {
            this.CollectVisibleButtons(child, hits, depth + 1);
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
    /// OmenTools 同款按钮点击：派发给「组件自己的 listener」，带 64 字节输入数据。
    /// 这是 Omni 真正在用的路径——之前派发到 addon listener 只会开关对话框、不会触发实际动作。
    /// </summary>
    private unsafe bool OmenClickButton(AtkComponentButton* button, int which)
    {
        try
        {
            var node = button->OwnerNode;
            if (node == null) return false;

            ((AtkComponentBase*)button)->Click(node, which, AtkEventType.ButtonClick);
            return true;
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] OmenClickButton 异常");
            return false;
        }
    }

    /// <summary>
    /// 确认 SelectYesno：按 DalamudMCP 的 request_addon_button 做法，找到 YesButton 的
    /// ButtonClick 事件并派发给 addon listener（和点课程格同一套机制）；拿不到按钮才退回 FireCallbackInt(0)。
    /// </summary>
    private unsafe bool ConfirmSelectYesno(AtkUnitBase* yesno)
    {
        if (yesno == null) return false;

        // SelectYesno 的标准确认：FireCallback(1, [Int 0], close=true)，0 = 是。
        // 之前试过派发 YesButton 的 ButtonClick，能关框但不触发实际动作，所以改回标准回调。
        var fired = yesno->FireCallbackInt(0);
        DalamudServices.PluginLog.Information($"[LKami9SquadronHelper] 确认框：FireCallbackInt(0) => {fired}");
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
        if (!this.TryClaimYesno("train")) return false;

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

            if (!this.TryClaimYesno("train")) return false;

            this.autoTrainYesnoPending = true;
            return this.ConfirmSelectYesno(yesno);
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

    /// <summary>
    /// 是否有训练正在进行。以 PlayerState.SquadronTrainingCompletionTimestamp（训练完成时间戳）为准：
    /// 它 > 0 且 > 当前时间表示训练在跑。ActiveGcArmyTraining 在训练中读出来恒为 0，不可靠。
    /// </summary>
    private unsafe bool IsTrainingInProgress()
    {
        try
        {
            var state = PlayerState.Instance();
            if (state == null) return false;

            var end = state->SquadronTrainingCompletionTimestamp;
            return end > 0 && end > DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }
        catch
        {
            return false;
        }
    }

    private void TouchAutoTrain(int delayMs)
    {
        this.autoTrainDeadline = DateTime.UtcNow.AddSeconds(90);
        this.autoTrainNextStep = DateTime.UtcNow.AddMilliseconds(delayMs);
    }

    /// <summary>会议板主菜单里「打开训练菜单」的索引；排除「中止 / 查看 / 取消」。</summary>
    /// <summary>
    /// 副牙士对话菜单里「确认分队任务」（进任务板）的索引。
    /// 菜单项：确认分队攻略任务 / 确认分队任务 / 中止执行中的分队任务 / 阅读指南 / 取消。
    /// 必须排除「攻略」那一项，否则会进成攻略任务板。
    /// </summary>
    private int FindDispatchBoardEntry(List<string> entries)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            var text = NormalizeText(entries[i]);
            if (text.Length == 0) continue;
            if (text.Contains("攻略")) continue;
            if (text.Contains("中止") || text.Contains("取消") || text.Contains("指南")) continue;
            if (text.Contains("确认分队任务") || (text.Contains("分队任务") && text.Contains("确认"))) return i;
        }

        return -1;
    }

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


    /// <summary>
    /// 自动面试（新版）：自动和军营桌上的「志愿书」交互打开面板（和会议板同一套正常交互，不用 Show()，不会崩），
    /// 按评估结果处理：不采用 → 直接点面板上的「不采用」；采用 → 点「面试」→ 过场动画 → 录用（满员时替换未锁定成员）。
    /// 处理完一个候选自动接着处理下一位，桌上没有志愿书后结束。
    /// </summary>
    private void StartAutoRecruit()
    {
        if (!this.loaded) this.Reload();
        if (!this.loaded)
        {
            this.autoRecruitStatusKey = "Status.NotReady";
            return;
        }

        this.autoRecruiting = true;
        this.autoRecruitNextStep = DateTime.MinValue;
        this.autoRecruitStatusKey = "AutoRecruit.State.OpenBook";
        this.autoRecruitWaitCount = 0;
        this.nextRecruitBookInteract = DateTime.MinValue;
        this.autoRecruitDeadline = DateTime.UtcNow.AddSeconds(120);
        this.autoRecruitPhase = RecruitPhase.OpenPanel;
        this.recruitPhaseAt = DateTime.UtcNow;
        this.recruitActionName = string.Empty;
        this.recruitClickAttempts = 0;
        this.recruitHandledCount = 0;
        this.recruitOpenAttempts = 0;
        DalamudServices.PluginLog.Information(
            "[LKami9SquadronHelper] 自动面试开始（自动寻找桌上的志愿书打开面板；不采用直接拒绝，采用走面试→录用）");
    }

    private void StopAutoRecruit()
    {
        this.autoRecruiting = false;
        this.autoRecruitStatusKey = "AutoRecruit.State.Idle";
        DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 自动面试已停止");
    }

    /// <summary>
    /// 没有新的待处理志愿书（桌上无志愿书对象，或交互后 1.5 秒面板不再出现）时自动收尾停止。
    /// 处理过候选 → 显示「全部志愿书已处理完」；一个都没处理 → 显示「附近没有志愿书」。
    /// </summary>
    private void FinishAutoRecruitNoMore()
    {
        this.autoRecruiting = false;
        this.autoRecruitStatusKey = this.recruitHandledCount > 0
            ? "AutoRecruit.State.AllDone"
            : "AutoRecruit.State.NoBook";
        DalamudServices.PluginLog.Information(
            $"[LKami9SquadronHelper] 自动面试：没有新的待处理志愿书，自动停止（本次处理 {this.recruitHandledCount} 人，交互志愿书 {this.recruitOpenAttempts} 次后未再打开面板）");
    }

    private void EnterRecruitPhase(RecruitPhase phase)
    {
        this.autoRecruitPhase = phase;
        this.recruitPhaseAt = DateTime.UtcNow;
    }

    /// <summary>附近有没有「志愿书」世界对象（桌上待处理的志愿书）。有就说明还能打开面板继续处理。</summary>
    private unsafe bool HasRecruitBookObject()
    {
        try
        {
            var manager = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectManager.Instance();
            if (manager == null) return false;

            foreach (var entry in manager->Objects.IndexSorted)
            {
                var go = entry.Value;
                if (go == null || go->BaseId == 0) continue;
                if (go->BaseId == RecruitBookBaseId) return true;

                var name = go->NameString;
                if (!string.IsNullOrEmpty(name) && name.Contains(RecruitBookNameKeyword, StringComparison.Ordinal))
                    return true;
            }
        }
        catch { }

        return false;
    }

    private unsafe bool InteractRecruitBook()
        => this.InteractWorldObject(new[] { RecruitBookBaseId }, RecruitBookNameKeyword, "志愿书");

    /// <summary>
    /// 自动面试状态机（新版）：
    ///   OpenPanel（找/交互「志愿书」打开 GcArmyMenberProfile）→ Evaluate（评估当前候选）
    ///   → 不采用：ClickDecline 点「不采用」→ ConfirmDecline（若有确认框点「是」）→ WaitingNext 等下一位
    ///   → 采用：ClickInterview 点「面试」→ ConfirmInterview（确认框点「是」）→ Cutscene 等过场动画
    ///           → 录用确认（SelectYesno 点「是」）→ AcceptConfirm → 满员时 ReplaceMember 选替换成员 → 等下一位
    /// 所有确认框统一选「是」(0)；确认框只在本流程阶段或面板刚在场时处理，避免误点无关弹窗。
    /// </summary>
    private unsafe void StepAutoRecruit()
    {
        if (DateTime.UtcNow < this.autoRecruitNextStep) return;

        if (DateTime.UtcNow > this.autoRecruitDeadline)
        {
            this.autoRecruiting = false;
            this.autoRecruitStatusKey = "AutoRecruit.State.Timeout";
            DalamudServices.PluginLog.Warning(
                $"[LKami9SquadronHelper] 自动面试超时（阶段 {this.autoRecruitPhase}），已停止");
            this.DumpAutomationSnapshot("自动面试超时");
            return;
        }

        var panel = this.FindAddon("GcArmyMenberProfile", "GcArmyMemberProfile");
        var panelVisible = panel != null && panel->IsVisible;

        // 面板可见时先刷一次数据，后面用 recruitName 判断候选是否切换
        if (panelVisible) this.RefreshRecruit();

        var yesno = this.FindAddon("SelectYesno");
        var yesnoVisible = yesno != null && yesno->IsVisible;
        var menu = this.FindAddon("SelectString", "SelectIconString");
        var menuVisible = menu != null && menu->IsVisible;
        var memberList = this.FindAddon("GcArmyMemberList");
        var memberListVisible = memberList != null && memberList->IsVisible;

        // ① 确认框：面试流程里遇到的确认框一律选「是」(0)
        //    （不采用确认 / 面试确认 / 过场动画后的录用确认，0=是 都是继续方向）
        if (yesnoVisible && yesno != null)
        {
            if (!this.loaded)
            {
                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(500);
                return;
            }

            var phaseRelevant = this.autoRecruitPhase is RecruitPhase.ConfirmDecline
                or RecruitPhase.ConfirmInterview or RecruitPhase.ConfirmAccept
                or RecruitPhase.Cutscene or RecruitPhase.AcceptConfirm or RecruitPhase.ReplaceMember;
            var panelRecentlySeen = DateTime.UtcNow - this.recruitLastSeenAt < TimeSpan.FromSeconds(8);

            if (!phaseRelevant && !panelRecentlySeen)
            {
                // 不是面试流程触发的确认框（或面板根本不在了）：不动它，等它消失或超时
                this.autoRecruitWaitCount++;
                this.autoRecruitStatusKey = "AutoRecruit.State.WaitPanel";
                if (this.autoRecruitWaitCount > 20)
                {
                    this.autoRecruiting = false;
                    this.autoRecruitStatusKey = "AutoRecruit.State.Timeout";
                    DalamudServices.PluginLog.Warning(
                        "[LKami9SquadronHelper] 自动面试：出现无关确认框且志愿书面板不在场，已停止（未点任何确认框）");
                    this.DumpAutomationSnapshot("自动面试：确认框来源无法确认");
                    return;
                }

                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(700);
                return;
            }

            if (!this.TryClaimYesno("recruit"))
            {
                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(250);
                return;
            }

            yesno->FireCallbackInt(0);
            var meaning = this.autoRecruitPhase switch
            {
                RecruitPhase.ConfirmDecline => "确认不采用",
                RecruitPhase.ConfirmInterview => "确认面试",
                RecruitPhase.ConfirmAccept => "确认采用",
                RecruitPhase.Cutscene or RecruitPhase.AcceptConfirm => "确认录用",
                _ => "面试流程确认",
            };
            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 自动面试：确认框（{meaning}）→ 是（0）");

            switch (this.autoRecruitPhase)
            {
                case RecruitPhase.ConfirmDecline:
                    this.EnterRecruitPhase(RecruitPhase.WaitingNext);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(900);
                    break;

                case RecruitPhase.ConfirmInterview:
                    // 确认面试 → 游戏播过场动画，时间放宽
                    this.EnterRecruitPhase(RecruitPhase.Cutscene);
                    this.autoRecruitDeadline = DateTime.UtcNow.AddSeconds(240);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(1500);
                    break;

                case RecruitPhase.ConfirmAccept:
                    // 点「采用」后的确认框：选了「是」；满员 → 下一步在「分队员一览」里选要替换的成员
                    if (this.members.Count >= 8)
                    {
                        this.EnterRecruitPhase(RecruitPhase.ReplaceMember);
                        this.recruitClickAttempts = 0;
                        this.recruitReplaceClickAt = DateTime.MinValue;
                    }
                    else
                    {
                        this.EnterRecruitPhase(RecruitPhase.AcceptConfirm);
                    }
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(1000);
                    break;

                default:
                    // 过场动画后的录用确认（或录用后的二次确认）
                    this.EnterRecruitPhase(RecruitPhase.AcceptConfirm);
                    this.autoRecruitDeadline = DateTime.UtcNow.AddSeconds(120);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(1200);
                    break;
            }

            return;
        }

        this.autoRecruitWaitCount = 0;

        // ②a 满员替换：面试后点「采用」且分队已满时，游戏弹出「分队员一览」(GcArmyMemberList)，
        //     左侧志愿书显示「分队已满员，请选择要替换的分队员」；在列表里点选一位未锁定的成员（回调 11, 行号）。
        if (memberListVisible && memberList != null
            && this.autoRecruitPhase is RecruitPhase.ConfirmAccept or RecruitPhase.AcceptConfirm or RecruitPhase.ReplaceMember)
        {
            if (!this.loaded)
            {
                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(500);
                return;
            }

            if (!this.config.AutoReplace)
            {
                this.autoRecruiting = false;
                this.autoRecruitStatusKey = "AutoRecruit.State.FullNoReplace";
                DalamudServices.PluginLog.Warning(
                    "[LKami9SquadronHelper] 自动面试：满员需要选择替换队员，但未开启「自动替换」，已停止（请手动处理或开启自动替换）");
                return;
            }

            this.autoRecruitStatusKey = "AutoRecruit.State.Replace";
            if (this.autoRecruitPhase != RecruitPhase.ReplaceMember)
            {
                var cameFromConfirmAccept = this.autoRecruitPhase == RecruitPhase.ConfirmAccept;
                this.EnterRecruitPhase(RecruitPhase.ReplaceMember);
                if (cameFromConfirmAccept)
                {
                    this.recruitClickAttempts = 0;
                    this.recruitReplaceClickAt = DateTime.MinValue;
                }
                else
                {
                    // 确认框之后成员一览还在：等 1.2 秒再考虑点行，避免确认后立刻重复点选
                    this.recruitReplaceClickAt = DateTime.UtcNow;
                }
            }

            // 刚点过一行：等游戏弹确认框 / 换人 / 关窗，别连点
            if (DateTime.UtcNow - this.recruitReplaceClickAt < TimeSpan.FromSeconds(1.2))
            {
                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(300);
                return;
            }

            var row = this.FindReplaceableMemberRow(memberList);
            if (row >= 0)
            {
                if (this.recruitClickAttempts >= 4)
                {
                    this.autoRecruiting = false;
                    this.autoRecruitStatusKey = "AutoRecruit.State.Timeout";
                    DalamudServices.PluginLog.Warning(
                        "[LKami9SquadronHelper] 自动面试：多次点选替换成员都没有生效，已停止");
                    this.DumpAutomationSnapshot("自动面试：选择替换成员未生效");
                    return;
                }

                this.recruitClickAttempts++;
                this.recruitReplaceClickAt = DateTime.UtcNow;
                var rowName = AtkStr(memberList, 6 + 15 * row).Trim();
                this.FireCallbackValues(memberList, 11, row);
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动面试：满员选择替换第 {row} 行「{rowName}」（未锁定成员，第 {this.recruitClickAttempts} 次）");
                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(900);
                return;
            }

            this.DumpAddonNodes(memberList);
            this.autoRecruiting = false;
            this.autoRecruitStatusKey = "AutoRecruit.State.Done";
            DalamudServices.PluginLog.Warning(
                "[LKami9SquadronHelper] 自动面试：成员一览里没有可替换的未锁定成员，已中止");
            return;
        }

        // ②b 满员替换菜单（SelectString / SelectIconString）：部分版本/场景可能用菜单，保留兼容
        if (menuVisible && menu != null
            && this.autoRecruitPhase is RecruitPhase.Cutscene or RecruitPhase.AcceptConfirm or RecruitPhase.ReplaceMember)
        {
            if (!this.loaded)
            {
                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(500);
                return;
            }

            if (!this.config.AutoReplace)
            {
                this.autoRecruiting = false;
                this.autoRecruitStatusKey = "AutoRecruit.State.Done";
                DalamudServices.PluginLog.Warning(
                    "[LKami9SquadronHelper] 自动面试：满员需要选择替换队员，但未开启「自动替换」，已停止（请手动处理或开启自动替换）");
                return;
            }

            if (this.autoRecruitPhase != RecruitPhase.ReplaceMember)
                this.EnterRecruitPhase(RecruitPhase.ReplaceMember);

            this.autoRecruitStatusKey = "AutoRecruit.State.Replace";
            var victimIndex = this.FindReplaceableMemberIndex(menu);
            if (victimIndex >= 0)
            {
                menu->FireCallbackInt(victimIndex);
                this.recruitHandledCount++;
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动面试：满员，选择替换第 {victimIndex} 项（未锁定成员），已处理 {this.recruitHandledCount} 人");
                this.EnterRecruitPhase(RecruitPhase.AcceptConfirm);
                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(1200);
                return;
            }

            this.DumpMenuEntries(menu);
            this.autoRecruiting = false;
            this.autoRecruitStatusKey = "AutoRecruit.State.Done";
            DalamudServices.PluginLog.Warning(
                "[LKami9SquadronHelper] 自动面试：满员且没有可替换的未锁定成员，已中止");
            return;
        }

        // ③ 各阶段推进
        switch (this.autoRecruitPhase)
        {
            case RecruitPhase.OpenPanel:
            {
                this.autoRecruitStatusKey = "AutoRecruit.State.OpenBook";

                // 面板已经开着（玩家自己开的也算）：直接进入评估
                if (panelVisible)
                {
                    this.recruitOpenAttempts = 0;
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(250);
                    return;
                }

                // 附近连「志愿书」对象都没有：桌上没有待处理的志愿书，结束
                if (!this.HasRecruitBookObject())
                {
                    this.FinishAutoRecruitNoMore();
                    return;
                }

                // 桌上的「志愿书」对象会一直摆在原地（不代表还有申请书）：
                // 和它交互后给它 2 秒开面板，开不出来就视为没有新的待处理志愿书，直接收尾停止。
                // 已经处理过候选的：只补交互 1 次；刚开始一次都没处理过的：最多 2 次。
                var maxOpenAttempts = this.recruitHandledCount > 0 ? 1 : 2;

                if (this.recruitOpenAttempts >= maxOpenAttempts
                    && DateTime.UtcNow >= this.nextRecruitBookInteract)
                {
                    this.FinishAutoRecruitNoMore();
                    return;
                }

                if (DateTime.UtcNow >= this.nextRecruitBookInteract)
                {
                    this.nextRecruitBookInteract = DateTime.UtcNow.AddMilliseconds(2000);
                    this.recruitOpenAttempts++;
                    this.InteractRecruitBook();
                }

                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(250);
                return;
            }

            case RecruitPhase.Evaluate:
            {
                this.autoRecruitStatusKey = "AutoRecruit.State.Evaluate";
                if (!panelVisible)
                {
                    this.EnterRecruitPhase(RecruitPhase.OpenPanel);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(400);
                    return;
                }

                if (!this.recruitPresent || string.IsNullOrWhiteSpace(this.recruitName))
                {
                    // 面板刚出现/刚切换，AtkValue 可能还没填好
                    if (DateTime.UtcNow - this.recruitPhaseAt > TimeSpan.FromSeconds(6))
                    {
                        this.autoRecruiting = false;
                        this.autoRecruitStatusKey = "AutoRecruit.State.Timeout";
                        DalamudServices.PluginLog.Warning(
                            "[LKami9SquadronHelper] 自动面试：面板打开但读不到候选数据，已停止");
                        this.DumpAutomationSnapshot("自动面试：读不到候选");
                        return;
                    }

                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(400);
                    return;
                }

                if (this.recruitHandledCount >= 12)
                {
                    this.autoRecruiting = false;
                    this.autoRecruitStatusKey = "AutoRecruit.State.AllDone";
                    DalamudServices.PluginLog.Information(
                        "[LKami9SquadronHelper] 自动面试：已达到单次处理上限（12 人），停止");
                    return;
                }

                if (!string.Equals(this.recruitName, this.recruitActionName, StringComparison.Ordinal))
                {
                    // 新候选：重置点击重试计数；上一位若有录用/替换，成员名单已经变化，重新读一次
                    this.recruitClickAttempts = 0;
                    this.RefreshSquadronMembers();
                }
                else if (this.recruitClickAttempts >= 4)
                {
                    // 同一位候选反复处理都没推进（按钮点了没效果）：停止，避免死循环
                    this.autoRecruiting = false;
                    this.autoRecruitStatusKey = "AutoRecruit.State.Timeout";
                    DalamudServices.PluginLog.Warning(
                        $"[LKami9SquadronHelper] 自动面试：候选「{this.recruitName}」反复处理没有进展，已停止");
                    this.DumpAutomationSnapshot("自动面试：候选处理无进展");
                    return;
                }

                var verdict = this.EvaluateRecruit(out var take);
                this.recruitActionName = this.recruitName;

                if (take && this.members.Count >= 8 && !this.config.AutoReplace)
                {
                    this.autoRecruiting = false;
                    this.autoRecruitStatusKey = "AutoRecruit.State.FullNoReplace";
                    DalamudServices.PluginLog.Warning(
                        $"[LKami9SquadronHelper] 自动面试：评估「{this.recruitName}」为采用，但分队已满员且未开启「自动替换」，已停止");
                    return;
                }

                // 面板有两种样子：面试前按钮是「面试 / 稍后再定 / 不采用」；
                // 面试完回到面板，按钮变成「采用 / 稍后再定 / 不采用」。
                var postInterview = PanelHasAtkText(panel, "采用");
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动面试：评估「{this.recruitName}」→ {(take ? (postInterview ? "采用（点「采用」录用）" : "采用（点「面试」→ 过场动画 → 录用）") : "不采用（直接拒绝）")}：{verdict}");

                if (!take)
                    this.EnterRecruitPhase(RecruitPhase.ClickDecline);
                else
                    this.EnterRecruitPhase(postInterview ? RecruitPhase.ClickAccept : RecruitPhase.ClickInterview);

                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(350);
                return;
            }

            case RecruitPhase.ClickDecline:
            {
                this.autoRecruitStatusKey = "AutoRecruit.State.Declining";

                if (!panelVisible)
                {
                    // 面板没了：这个候选处理完了，回去看还有没有下一份志愿书
                    this.recruitHandledCount++;
                    this.EnterRecruitPhase(RecruitPhase.OpenPanel);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(600);
                    return;
                }

                if (!string.Equals(this.recruitName, this.recruitActionName, StringComparison.Ordinal))
                {
                    // 面板已经切到下一位候选
                    this.recruitHandledCount++;
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(400);
                    return;
                }

                const string declineText = "不采用";
                if (this.TryClickButtonByExactText(panel, declineText))
                {
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 自动面试：对「{this.recruitName}」点击「{declineText}」");
                    this.EnterRecruitPhase(RecruitPhase.ConfirmDecline);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(1200);
                    return;
                }

                if (this.recruitClickAttempts++ == 0)
                {
                    this.DumpAddonButtons(panel);
                    this.DumpAutomationSnapshot("自动面试：面板里找不到「不采用」按钮");
                }

                if (this.recruitClickAttempts >= 4)
                {
                    this.autoRecruiting = false;
                    this.autoRecruitStatusKey = "AutoRecruit.CannotClick";
                    return;
                }

                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(1500);
                return;
            }

            case RecruitPhase.ConfirmDecline:
            {
                this.autoRecruitStatusKey = "AutoRecruit.State.Declining";

                if (!panelVisible)
                {
                    this.recruitHandledCount++;
                    this.EnterRecruitPhase(RecruitPhase.OpenPanel);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(700);
                    return;
                }

                if (!string.Equals(this.recruitName, this.recruitActionName, StringComparison.Ordinal))
                {
                    this.recruitHandledCount++;
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(400);
                    return;
                }

                // 点了「不采用」后既没有确认框（上面已处理）也没换候选：等 3 秒后重试点击（计数见上）
                if (DateTime.UtcNow - this.recruitPhaseAt > TimeSpan.FromSeconds(3))
                {
                    this.recruitClickAttempts++;
                    if (this.recruitClickAttempts >= 4)
                    {
                        this.autoRecruiting = false;
                        this.autoRecruitStatusKey = "AutoRecruit.State.Timeout";
                        DalamudServices.PluginLog.Warning(
                            "[LKami9SquadronHelper] 自动面试：点「不采用」后面板/候选没有变化，已停止");
                        this.DumpAutomationSnapshot("自动面试：不采用未生效");
                        return;
                    }

                    this.EnterRecruitPhase(RecruitPhase.ClickDecline);
                }

                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(500);
                return;
            }

            case RecruitPhase.ClickInterview:
            {
                this.autoRecruitStatusKey = "AutoRecruit.State.Interview";

                if (!panelVisible)
                {
                    this.EnterRecruitPhase(RecruitPhase.OpenPanel);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(600);
                    return;
                }

                if (!string.Equals(this.recruitName, this.recruitActionName, StringComparison.Ordinal))
                {
                    this.recruitHandledCount++;
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(400);
                    return;
                }

                const string interviewText = "面试";
                if (this.TryClickButtonByExactText(panel, interviewText))
                {
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 自动面试：对「{this.recruitName}」点击「{interviewText}」");
                    this.EnterRecruitPhase(RecruitPhase.ConfirmInterview);
                    this.autoRecruitDeadline = DateTime.UtcNow.AddSeconds(240);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(1200);
                    return;
                }

                if (this.recruitClickAttempts++ == 0)
                {
                    this.DumpAddonButtons(panel);
                    this.DumpAutomationSnapshot("自动面试：面板里找不到「面试」按钮");
                }

                if (this.recruitClickAttempts >= 4)
                {
                    this.autoRecruiting = false;
                    this.autoRecruitStatusKey = "AutoRecruit.CannotClick";
                    return;
                }

                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(1500);
                return;
            }

            case RecruitPhase.ConfirmInterview:
            {
                this.autoRecruitStatusKey = "AutoRecruit.State.Interview";

                if (!panelVisible)
                {
                    // 没有确认框、面板直接消失 → 游戏自己进入过场
                    this.EnterRecruitPhase(RecruitPhase.Cutscene);
                    this.autoRecruitDeadline = DateTime.UtcNow.AddSeconds(240);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(1200);
                    return;
                }

                if (!string.Equals(this.recruitName, this.recruitActionName, StringComparison.Ordinal))
                {
                    this.recruitHandledCount++;
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(400);
                    return;
                }

                // 面板还在同一位候选、也没确认框：点击可能没生效，超时后补点
                if (DateTime.UtcNow - this.recruitPhaseAt > TimeSpan.FromSeconds(3.5))
                {
                    this.recruitClickAttempts++;
                    if (this.recruitClickAttempts >= 4)
                    {
                        this.autoRecruiting = false;
                        this.autoRecruitStatusKey = "AutoRecruit.State.Timeout";
                        DalamudServices.PluginLog.Warning(
                            "[LKami9SquadronHelper] 自动面试：点「面试」后没有确认框也没进入过场，已停止");
                        this.DumpAutomationSnapshot("自动面试：面试未生效");
                        return;
                    }

                    this.EnterRecruitPhase(RecruitPhase.ClickInterview);
                }

                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(500);
                return;
            }

            case RecruitPhase.ClickAccept:
            {
                this.autoRecruitStatusKey = "AutoRecruit.State.ClickAccept";

                if (!panelVisible)
                {
                    this.EnterRecruitPhase(RecruitPhase.OpenPanel);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(600);
                    return;
                }

                if (!string.Equals(this.recruitName, this.recruitActionName, StringComparison.Ordinal))
                {
                    this.recruitHandledCount++;
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(400);
                    return;
                }

                if (!PanelHasAtkText(panel, "采用"))
                {
                    // 面板不是「面试后」状态（按钮变了）：回评估按当前按钮重新决定
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(400);
                    return;
                }

                const string acceptText = "采用";
                if (this.TryClickButtonByExactText(panel, acceptText))
                {
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 自动面试：对「{this.recruitName}」点击「{acceptText}」");
                    this.EnterRecruitPhase(RecruitPhase.ConfirmAccept);
                    this.autoRecruitDeadline = DateTime.UtcNow.AddSeconds(120);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(1200);
                    return;
                }

                if (this.recruitClickAttempts++ == 0)
                {
                    this.DumpAddonButtons(panel);
                    this.DumpAutomationSnapshot("自动面试：面板里找不到「采用」按钮");
                }

                if (this.recruitClickAttempts >= 4)
                {
                    this.autoRecruiting = false;
                    this.autoRecruitStatusKey = "AutoRecruit.CannotClick";
                    return;
                }

                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(1500);
                return;
            }

            case RecruitPhase.ConfirmAccept:
            {
                this.autoRecruitStatusKey = "AutoRecruit.State.Accept";

                if (!panelVisible)
                {
                    // 没有确认框、面板直接消失 → 采用完成（回到打开面板流程看还有没有下一份）
                    this.EnterRecruitPhase(RecruitPhase.OpenPanel);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(700);
                    return;
                }

                if (this.recruitPresent && !string.IsNullOrWhiteSpace(this.recruitName)
                    && !string.Equals(this.recruitName, this.recruitActionName, StringComparison.Ordinal))
                {
                    this.recruitHandledCount++;
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 自动面试：「{this.recruitActionName}」采用完成，面板已切到「{this.recruitName}」");
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(400);
                    return;
                }

                // 点了「采用」之后：确认框 / 成员一览（都在顶部统一处理）还没出现，超时补点
                if (DateTime.UtcNow - this.recruitPhaseAt > TimeSpan.FromSeconds(3.5))
                {
                    this.recruitClickAttempts++;
                    if (this.recruitClickAttempts >= 4)
                    {
                        this.autoRecruiting = false;
                        this.autoRecruitStatusKey = "AutoRecruit.State.Timeout";
                        DalamudServices.PluginLog.Warning(
                            "[LKami9SquadronHelper] 自动面试：点「采用」后没有确认框/成员一览/候选切换，已停止");
                        this.DumpAutomationSnapshot("自动面试：采用未生效");
                        return;
                    }

                    this.EnterRecruitPhase(RecruitPhase.ClickAccept);
                }

                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(500);
                return;
            }

            case RecruitPhase.Cutscene:
            {
                this.autoRecruitStatusKey = "AutoRecruit.State.Interview";

                // 过场动画结束：面板回到同一位候选、按钮变成「采用 / 稍后再定 / 不采用」→ 立刻回评估去点「采用」
                if (panelVisible && PanelHasAtkText(panel, "采用"))
                {
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(300);
                    return;
                }

                // 过场动画期间不乱点；确认框/替换菜单在上面的统一分支处理。
                // 动画结束后面板重新可见且已切换到下一位候选 → 这个候选处理完了。
                if (panelVisible && this.recruitPresent && !string.IsNullOrWhiteSpace(this.recruitName)
                    && !string.Equals(this.recruitName, this.recruitActionName, StringComparison.Ordinal))
                {
                    this.recruitHandledCount++;
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 自动面试：「{this.recruitActionName}」面试流程结束，面板已切到「{this.recruitName}」");
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(400);
                    return;
                }

                // 面板回到同一位候选上、也没有任何确认框：面试流程已结束，回到评估
                if (panelVisible && DateTime.UtcNow - this.recruitPhaseAt > TimeSpan.FromSeconds(6))
                {
                    this.recruitHandledCount++;
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 自动面试：「{this.recruitActionName}」面试流程结束，回到面板重新评估");
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(400);
                    return;
                }

                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(700);
                return;
            }

            case RecruitPhase.AcceptConfirm:
            {
                this.autoRecruitStatusKey = "AutoRecruit.State.Accept";

                if (!panelVisible)
                {
                    this.EnterRecruitPhase(RecruitPhase.OpenPanel);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(800);
                    return;
                }

                if (this.recruitPresent && !string.IsNullOrWhiteSpace(this.recruitName)
                    && !string.Equals(this.recruitName, this.recruitActionName, StringComparison.Ordinal))
                {
                    this.recruitHandledCount++;
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 自动面试：「{this.recruitActionName}」处理完成，面板已切到「{this.recruitName}」");
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(400);
                    return;
                }

                // 录用确认点了「是」之后面板一直没变：等够时间重新评估（避免卡在同一位）
                if (DateTime.UtcNow - this.recruitPhaseAt > TimeSpan.FromSeconds(8))
                {
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 自动面试：「{this.recruitActionName}」录用后没有看到候选切换，回到评估");
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                }

                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(600);
                return;
            }

            case RecruitPhase.ReplaceMember:
            {
                this.autoRecruitStatusKey = "AutoRecruit.State.Replace";

                // 成员一览此时不在（顶部 ②a 只在它可见时处理）：检查是否已完成替换
                if (!panelVisible)
                {
                    this.EnterRecruitPhase(RecruitPhase.OpenPanel);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(700);
                    return;
                }

                if (this.recruitPresent && !string.IsNullOrWhiteSpace(this.recruitName)
                    && !string.Equals(this.recruitName, this.recruitActionName, StringComparison.Ordinal))
                {
                    this.recruitHandledCount++;
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 自动面试：「{this.recruitActionName}」替换完成，面板已切到「{this.recruitName}」");
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(400);
                    return;
                }

                // 成员一览已消失、面板还停在同一人：等够时间回评估（重试受上方点击计数限制）
                if (DateTime.UtcNow - this.recruitPhaseAt > TimeSpan.FromSeconds(6))
                {
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                }

                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(500);
                return;
            }

            case RecruitPhase.WaitingNext:
            {
                this.autoRecruitStatusKey = "AutoRecruit.State.Next";

                if (!panelVisible)
                {
                    this.recruitHandledCount++;
                    this.EnterRecruitPhase(RecruitPhase.OpenPanel);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(600);
                    return;
                }

                if (this.recruitPresent && !string.IsNullOrWhiteSpace(this.recruitName)
                    && !string.Equals(this.recruitName, this.recruitActionName, StringComparison.Ordinal))
                {
                    this.recruitHandledCount++;
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                    this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(400);
                    return;
                }

                // 拒绝后面板还停在同一人：等 5 秒后回到评估（带点击重试上限）
                if (DateTime.UtcNow - this.recruitPhaseAt > TimeSpan.FromSeconds(5))
                {
                    this.EnterRecruitPhase(RecruitPhase.Evaluate);
                }

                this.autoRecruitNextStep = DateTime.UtcNow.AddMilliseconds(500);
                return;
            }
        }
    }

    /// <summary>用精确文本（去首尾空白）点面板按钮；不能用包含匹配——「不采用」包含「采用」。</summary>
    private unsafe bool TryClickButtonByExactText(AtkUnitBase* addon, string exactText)
    {
        if (addon == null || string.IsNullOrEmpty(exactText)) return false;

        try
        {
            var match = new Func<string, bool>(text => string.Equals(text.Trim(), exactText, StringComparison.Ordinal));

            var root = addon->RootNode != null ? addon->RootNode : addon->UldManager.RootNode;
            if (root != null && this.ClickButtonMatching(addon, root, match)) return true;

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
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 精确文本点击按钮失败");
        }

        return false;
    }

    /// <summary>面板 AtkValues 里是否出现了某个精确文本（区分「面试前」与「面试后」按钮布局：前者有「面试」，后者有「采用」）。</summary>
    private static unsafe bool PanelHasAtkText(AtkUnitBase* panel, string exactText)
    {
        if (panel == null || string.IsNullOrEmpty(exactText)) return false;

        var count = panel->AtkValuesCount;
        for (var i = 0; i < count; i++)
        {
            var s = AtkStr(panel, i).Trim();
            if (s.Length > 0 && string.Equals(s, exactText, StringComparison.Ordinal)) return true;
        }

        return false;
    }

    /// <summary>
    /// 满员时「分队员一览」(GcArmyMemberList) 里找第一个未锁定成员的行号（回调 11, 行号）。
    /// 列表行布局与自动编队一致：名字在 AtkValue 6+15i。
    /// </summary>
    private unsafe int FindReplaceableMemberRow(AtkUnitBase* memberList)
    {
        if (memberList == null) return -1;

        for (var i = 0; i < 8; i++)
        {
            var nameIndex = 6 + 15 * i;
            if (nameIndex >= memberList->AtkValuesCount) break;

            var name = AtkStr(memberList, nameIndex).Trim();
            if (name.Length == 0) continue;

            var member = this.members.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.Ordinal));
            if (member != null)
            {
                if (this.config.LockedMembers.Contains(member.EnpcId)) continue;
                return i;
            }

            // 名字对不上（本地化差异等）：按行号对应成员兜底
            if (i < this.members.Count && !this.config.LockedMembers.Contains(this.members[i].EnpcId))
                return i;
        }

        return -1;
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

        // 任务板的分类页签（简单/普通/特殊）是 RadioButton，不是普通 Button
        var componentType = componentNode->Component->GetComponentType();
        if (componentType is not (ComponentType.Button or ComponentType.RadioButton or ComponentType.CheckBox))
            return false;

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

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint message, UIntPtr wParam, IntPtr lParam);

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

            // 关键：投递 WM_LBUTTONDOWN/UP 到游戏窗口的消息队列（MCP 的 input 同款），
            // 而不是 SetCursorPos + mouse_event（全局输入队列，游戏会忽略）。
            var lParam = (IntPtr)(uint)((ushort)clientX | (uint)(ushort)clientY << 16);
            PostMessageW(hwnd, 0x0201, (UIntPtr)1, lParam); // WM_LBUTTONDOWN, MK_LBUTTON
            PostMessageW(hwnd, 0x0202, UIntPtr.Zero, lParam); // WM_LBUTTONUP

            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 真实点击：render=({node->ScreenX:0},{node->ScreenY:0}) 尺寸={renderWidth}x{renderHeight} " +
                $"客户区={clientWidth}x{clientHeight} → 客户坐标=({clientX},{clientY})");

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

            case 10:
            {
                // OmenTools 同款：组件 listener + 64 字节输入数据（真正触发动作的路径）
                return this.OmenClickButton(button, dataId);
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
    private unsafe bool ClickButtonMatching(AtkUnitBase* addon, AtkResNode* node, Func<string, bool> match, int depth = 0)
    {
        if (node == null || match == null || depth > 32) return false;

        if (this.TryClickButtonNode(addon, node, match)) return true;

        var child = node->ChildNode;
        while (child != null)
        {
            if (this.ClickButtonMatching(addon, child, match, depth + 1)) return true;
            child = child->NextSiblingNode;
        }

        return false;
    }

    /// <summary>安全读文本节点：先判 BufUsed / StringPtr，避免在空指针上取字符串（AV 不可捕获）。</summary>
    private static unsafe string ReadTextNodeSafe(AtkTextNode* node)
    {
        if (node == null) return string.Empty;

        var text = node->NodeText;
        if (text.BufUsed <= 1 || !text.StringPtr.HasValue) return string.Empty;
        return text.ToString() ?? string.Empty;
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
            var text = ReadTextNodeSafe(textNode);
            if (!string.IsNullOrWhiteSpace(text)) return text;
        }

        return button->OwnerNode == null
            ? string.Empty
            : this.ReadNodeText(&button->OwnerNode->AtkResNode);
    }

    private unsafe string ReadNodeText(AtkResNode* node, int depth = 0)
    {
        // 递归必须有上限：节点树是游戏内存，成环时栈溢出会直接终止进程（catch 兜不住）
        if (node == null || depth > 32) return string.Empty;

        if (node->Type == NodeType.Text)
            return ReadTextNodeSafe((AtkTextNode*)node);

        var builder = new System.Text.StringBuilder();
        var child = node->ChildNode;
        while (child != null)
        {
            var text = this.ReadNodeText(child, depth + 1);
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

    // ── 自动编队 ──
    // 做法沿用 SquadronPlanner（TeamAssigner）：GcArmyExpedition 回调 13 打开名单，
    // GcArmyMemberList 回调 (11, 行号) 切换一行，AtkValue state=5+15i 的 bit1 是选中、名字在 6+15i。
    // 一行一个 tick，切换后等界面刷新，避免连点被吞。

    private readonly List<(int Row, bool Select)> formationQueue = new();
    private List<string> formationTargets = new();
    private MissionView? formationMission;
    private DateTime formationNextAt = DateTime.MinValue;
    private DateTime formationDeadline = DateTime.MinValue;
    private int formationOpenAttempts;
    private bool formationWaitList;
    private bool autoFormationSucceeded;
    /// <summary>
    /// 点完「任务开始」后的宽限截止时间。游戏会立刻关掉任务板，但 GcArmyData.CurrentExpedition
    /// 是服务器同步的、可能滞后十几秒。这段窗口里不能因为「板没了」就判失败。
    /// </summary>
    private DateTime dispatchGraceUntil = DateTime.MinValue;

    /// <summary>本次自动派遣在任务板上自动挑出来的任务 RowId（0 = 没有）。运行期字段，不写 config。</summary>
    private int dispatchAutoPickedRowId;

    /// <summary>
    /// 本次自动派遣中，用户「选用」的任务在任务板上不可执行（本周已完成 / 未解锁）时，
    /// 临时忽略 config.TargetMissionRowId、改为自动挑选。运行期字段，不改用户配置。
    /// </summary>
    private bool dispatchIgnoreExplicitTarget;

    /// <summary>本次自动派遣因「选用任务不可执行」改为自动挑选的次数（最多 2 次，防止反复回退）。</summary>
    private int dispatchExplicitFallbackCount;

    /// <summary>特殊任务页签默认优先做的任务：市民救出作战（奖励军用战斗指南，GcArmyExpedition RowId 27）。</summary>
    private const uint PreferredSpecialMissionRowId = 27;
    private const string PreferredSpecialMissionKeyword = "市民救出";

    /// <summary>本次派遣要切到的页签（-1 未定）。</summary>
    private int dispatchTargetTab = -1;

    /// <summary>自动挑选时换页签的次数（最多换两次）。</summary>
    private int dispatchTabTries;

    /// <summary>刚点过页签 / 刚打开任务板后，等任务列表刷新成目标分类的截止时间（MinValue = 当前没在等）。</summary>
    private DateTime dispatchTabSettleDeadline = DateTime.MinValue;

    /// <summary>本次等待列表就绪是否已写过日志（只在进入等待时写一次，避免每 tick 刷屏）。</summary>
    private bool dispatchSettleLogged;

    /// <summary>选中核对失败后，允许重新自动挑选的次数（最多 2 次）。</summary>
    private int dispatchRepickCount;

    /// <summary>选中行读不到 / 与目标对不上的连续次数；核对成功时清零。</summary>
    private int dispatchVerifyFailures;

    private bool autoFormationActive;
    private bool autoFormationDone;
    private string autoFormationMessage = string.Empty;

    /// <summary>「清除本周记录」的提示。</summary>
    private string weekClearedMessage = string.Empty;
    private DateTime weekClearedAt = DateTime.MinValue;

    private unsafe MissionView? CurrentFormationMission()
    {
        var mission = this.TargetMission();
        if (mission is not null) return mission;

        var board = this.FindAddon("GcArmyExpedition");
        if (board == null || !board->IsVisible) return null;

        var list = ((AddonGcArmyExpedition*)board)->MissionList;
        var selected = list != null ? list->SelectedItemIndex : -1;
        if (selected < 0) return null;

        var texts = this.BoardRowTexts(board, selected);
        return this.missions.FirstOrDefault(x => RowTextsMatch(texts, x.Name));
    }

    /// <summary>发一个纯整数回调（SquadronPlanner 的 FireCallback）。</summary>
    private unsafe void FireCallbackValues(AtkUnitBase* addon, params int[] values)
    {
        if (addon == null || values.Length == 0) return;

        var atk = stackalloc AtkValue[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            atk[i].Type = AtkValueType.Int;
            atk[i].Int = values[i];
        }

        addon->FireCallback((uint)values.Length, atk, true);
    }

    /// <summary>读名单的 8 行：(行号, 名字, 是否已选)。</summary>
    private unsafe List<(int Index, string Name, bool Selected)> ReadMemberRows(AtkUnitBase* addon)
    {
        var rows = new List<(int, string, bool)>();
        if (addon == null) return rows;

        for (var i = 0; i < 8; i++)
        {
            var nameIndex = 6 + 15 * i;
            if (nameIndex >= addon->AtkValuesCount) break;

            var name = AtkStr(addon, nameIndex).Trim();
            if (name.Length == 0) continue;

            var state = AtkInt(addon, 5 + 15 * i);
            rows.Add((i, name, (state & 2) != 0));
        }

        return rows;
    }

    /// <summary>名单已打开就按目标阵容算出「要切换哪些行」：先取消多余的人，再勾上缺的人。</summary>
    private unsafe bool BuildFormationQueue()
    {
        var addon = this.FindAddon("GcArmyMemberList");
        if (addon == null || !addon->IsVisible) return false;

        var rows = this.ReadMemberRows(addon);
        if (rows.Count == 0) return false;

        this.formationQueue.Clear();
        this.formationQueue.AddRange(
            rows.Where(r => r.Item3 && !this.formationTargets.Contains(r.Item2)).Select(r => (r.Item1, false)));
        this.formationQueue.AddRange(
            rows.Where(r => !r.Item3 && this.formationTargets.Contains(r.Item2)).Select(r => (r.Item1, true)));
        return true;
    }

    /// <summary>启动自动编队（手动按钮 / 自动派遣共用）。</summary>
    private unsafe void StartAutoFormation(MissionView? missionOverride = null)
    {
        try
        {
            var mission = missionOverride ?? this.CurrentFormationMission();
            if (mission is null)
            {
                this.autoFormationMessage = this.T("Formation.NoMission");
                return;
            }

            var squad = this.BestTeam(this.bonus, mission);
            if (squad.Count == 0)
            {
                this.autoFormationMessage = this.T("Formation.NoTeam");
                return;
            }

            this.formationMission = mission;
            this.formationTargets = squad.Select(x => x.Name).ToList();
            this.formationQueue.Clear();
            this.formationNextAt = DateTime.MinValue;
            this.formationDeadline = DateTime.UtcNow.AddSeconds(25);
            this.formationOpenAttempts = 0;
            this.formationWaitList = false;
            this.autoFormationActive = true;
            this.autoFormationDone = false;
            this.autoFormationSucceeded = false;

            if (this.BuildFormationQueue())
            {
                // 名单已开：直接切
            }
            else
            {
                // 名单没开：用 GcArmyExpedition 回调 13 打开
                this.formationWaitList = true;
                var board = this.FindAddon("GcArmyExpedition");
                if (board != null)
                {
                    this.FireCallbackValues(board, 13);
                    DalamudServices.PluginLog.Information(
                        "[LKami9SquadronHelper] 自动编队：名单没开，已发 GcArmyExpedition 回调 13 打开");
                }
            }

            this.autoFormationMessage = string.Format(this.T("Formation.Running"), string.Join("、", this.formationTargets));
            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 自动编队开始：任务「{mission.Name}」，目标 {string.Join("、", this.formationTargets)}，待切换 {this.formationQueue.Count} 行");
        }
        catch (Exception ex)
        {
            this.autoFormationActive = false;
            DalamudServices.PluginLog.Warning(ex, "[LKami9SquadronHelper] 自动编队启动异常");
        }
    }

    /// <summary>每 tick 切换一行，切换完再点开始。手动按钮和自动派遣都靠这个推进。</summary>
    private unsafe void TickAutoFormation()
    {
        if (!this.autoFormationActive || this.formationMission is null) return;
        if (DateTime.UtcNow < this.formationNextAt) return;

        if (DateTime.UtcNow > this.formationDeadline)
        {
            DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] 自动编队超时（25 秒），放弃本次编队");
            this.FinishAutoFormation(false);
            return;
        }

        var addon = this.FindAddon("GcArmyMemberList");
        if (addon == null || !addon->IsVisible)
        {
            if (this.formationWaitList)
            {
                // 等名单弹出来；最多再补发 3 次「打开名单」回调
                this.formationNextAt = DateTime.UtcNow.AddMilliseconds(600);
                if (this.formationOpenAttempts < 3)
                {
                    this.formationOpenAttempts++;
                    var boardForOpen = this.FindAddon("GcArmyExpedition");
                    if (boardForOpen != null) this.FireCallbackValues(boardForOpen, 13);
                }

                if (this.BuildFormationQueue())
                {
                    this.formationWaitList = false;
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 自动编队：名单已打开，待切换 {this.formationQueue.Count} 行");
                    if (this.formationQueue.Count == 0) this.FinishAutoFormation(true);
                }
                return;
            }

            this.FinishAutoFormation(false);
            return;
        }

        if (this.formationWaitList)
        {
            this.formationWaitList = false;
            if (this.BuildFormationQueue() && this.formationQueue.Count == 0)
            {
                this.FinishAutoFormation(true);
                return;
            }
        }

        if (this.formationQueue.Count == 0)
        {
            this.FinishAutoFormation(true);
            return;
        }

        var (row, select) = this.formationQueue[0];
        this.formationQueue.RemoveAt(0);

        this.FireCallbackValues(addon, 11, row);
        DalamudServices.PluginLog.Information(
            $"[LKami9SquadronHelper] 自动编队：切换第 {row} 行（{(select ? "勾选" : "取消")}）");

        this.formationNextAt = DateTime.UtcNow.AddMilliseconds(350);
    }

    /// <summary>收尾：读一次最终状态，写结果与日志。</summary>
    private unsafe void FinishAutoFormation(bool ok)
    {
        var addon = this.FindAddon("GcArmyMemberList");
        var rows = this.ReadMemberRows(addon);
        var picked = rows.Where(r => r.Item3).Select(r => r.Item2).ToList();

        var mission = this.formationMission;
        var matched = mission is null
            ? ok
            : this.formationTargets.All(x => picked.Contains(x, StringComparer.Ordinal));

        if (mission is not null)
        {
            var squad = this.BestTeam(this.bonus, mission);
            var stats = this.EffectiveTeamStats(squad, mission.RequiredLevel) + this.bonus;
            var met = stats.MetCount(mission.Requirement);
            this.autoFormationMessage = string.Format(
                this.T("Formation.Result"), mission.Name, string.Join("、", picked.Count > 0 ? picked : this.formationTargets),
                stats.Physical, stats.Mental, stats.Tactical,
                mission.Requirement.Physical, mission.Requirement.Mental, mission.Requirement.Tactical,
                met);
        }

        DalamudServices.PluginLog.Information(
            $"[LKami9SquadronHelper] 自动编队结束：名单上已选 {(picked.Count == 0 ? "（未读到）" : string.Join("、", picked))}，" +
            $"目标 {string.Join("、", this.formationTargets)}，{(matched ? "一致" : "不一致")}");

        this.autoFormationActive = false;
        this.autoFormationDone = true;
        this.autoFormationSucceeded = matched;
        this.formationMission = null;
        this.formationQueue.Clear();
    }

    /// <summary>
    /// 清除本周派遣记录（每个任务每周一次 + 特殊任务每周一个）。
    /// 游戏里手动做过 / 手动终止过时模块不知道，用它纠正。
    /// </summary>
    private void ClearWeekRecord()
    {
        this.config.LastSpecialMissionWeek = -1;
        this.config.CompletedMissionsWeek = 0;
        this.config.CompletedMissionRowIds = new List<int>();
        this.weekClearedMessage = this.T("Week.Cleared");
        this.weekClearedAt = DateTime.UtcNow;
        DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 已清除本周派遣记录（含特殊任务标记）");
    }

    /// <summary>派遣成功收尾：记录本周已完成、写日志、停状态机。</summary>
    private unsafe void CompleteDispatch()
    {
        this.autoDispatchStatusKey = "AutoDispatch.State.Done";

        var dispatched = this.TargetMission();
        if (dispatched != null)
        {
            this.MarkMissionDoneThisWeek(dispatched.RowId);

            if (dispatched.TypeId == 3)
                this.config.LastSpecialMissionWeek = GameWeekKey();

            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 自动派遣：「{dispatched.Name}」本周已完成" +
                $"（分类 {this.MissionTypeShort(dispatched.TypeId)}，本周累计 {this.config.CompletedMissionRowIds.Count} 个）");
        }

        DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 自动派遣：任务已开始");
        this.StopAutoDispatch(done: true);
    }

    private void StartAutoDispatch()
    {
        if (!this.loaded) this.Reload();
        if (!this.loaded)
        {
            this.autoDispatchStatusKey = "Status.NotReady";
            return;
        }

        // 玩家显式「选用」了任务就用它；只用兜底任务不算指定 → 走任务板自动挑选
        var explicitTarget = this.config.TargetMissionRowId != 0;
        this.dispatchAutoSelect = !explicitTarget;
        this.dispatchAutoPickedRowId = 0;
        this.dispatchIgnoreExplicitTarget = false;
        this.dispatchExplicitFallbackCount = 0;

        var mission = explicitTarget ? this.TargetMission() : null;

        // 选用任务按周记录已知本周不可做（已完成 / 特殊任务本周已做）：一开始就改走自动挑选，
        // 避免每次点自动派遣都先切到它的页签再回退。任务板上的真实状态仍是最终依据。
        if (mission is not null && this.IsMissionKnownUnavailableThisWeek(mission))
        {
            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 自动派遣：选用的任务「{mission.Name}」按记录本周已不可执行，本次改为自动挑选（特殊 → 普通 → 简单）");
            this.dispatchIgnoreExplicitTarget = true;
            this.dispatchAutoSelect = true;
            this.dispatchExplicitFallbackCount = 1;
            mission = null;
        }

        if (mission is null && !explicitTarget)
        {
            DalamudServices.PluginLog.Information(
                "[LKami9SquadronHelper] 自动派遣：未指定任务，打开任务板后自动挑选（特殊任务优先「市民救出作战」，再到普通、简单）");
        }

        this.autoDispatching = true;
        this.dispatchPhase = DispatchPhase.OpenBoard;
        this.dispatchMissionName = mission?.Name ?? string.Empty;
        this.autoDispatchStatusKey = "AutoDispatch.State.OpenBoard";
        this.autoDispatchNextStep = DateTime.MinValue;
        this.autoDispatchDeadline = DateTime.UtcNow.AddSeconds(120);
        this.autoDispatchDiagDumped = false;
        this.autoDispatchOpenAttempts = 0;
        this.autoDispatchAttempts = 0;
        this.dispatchYesnoPending = false;

        this.dispatchTargetTab = -1;
        this.dispatchTabTries = 0;
        this.dispatchTabSettleDeadline = DateTime.MinValue;
        this.dispatchSettleLogged = false;
        this.dispatchRepickCount = 0;
        this.dispatchVerifyFailures = 0;
        this.dispatchGraceUntil = DateTime.MinValue;
        this.autoFormationActive = false;
        this.autoFormationDone = false;
        this.formationMission = null;
        this.formationQueue.Clear();

        DalamudServices.PluginLog.Information(
            $"[LKami9SquadronHelper] 自动派遣开始：目标「{mission?.Name ?? "（自动挑选）"}」");
    }

    private void StopAutoDispatch(bool done = false)
    {
        this.autoDispatching = false;

        // 失败分支先写了具体原因（Stuck/TabFailed/Ambiguous/NotAvailable…），
        // 这里不能无脑覆盖成 Idle，否则界面上永远只看到「空闲」，看不到为什么停。
        var transient = this.autoDispatchStatusKey is
            "AutoDispatch.State.OpenBoard" or "AutoDispatch.State.SelectMission" or
            "AutoDispatch.State.Verify" or "AutoDispatch.State.Dispatch" or
            "AutoDispatch.State.Confirm" or "AutoDispatch.State.OpenMenu" or
            "AutoDispatch.State.PickTaskMenu";

        if (done) this.autoDispatchStatusKey = "AutoDispatch.State.Done";
        else if (transient) this.autoDispatchStatusKey = "AutoDispatch.State.Idle";

        // 编队状态必须一起清，否则 TickAutoFormation 会在派遣结束后继续代点队员
        this.autoFormationActive = false;
        this.formationWaitList = false;
        this.formationMission = null;
        this.formationQueue.Clear();
        this.autoFormationMessage = string.Empty;
        this.dispatchYesnoPending = false;

        DalamudServices.PluginLog.Information("[LKami9SquadronHelper] 自动派遣已停止");
    }

    /// <summary>
    /// 任务板打开时，把游戏自己的 MissionInfo.Available 同步成「本周已完成 / 本周特殊已做」记录。
    /// 只在当前页签列表完整时同步（简单 7 / 普通 9 / 特殊 18 行且全部能对上任务表、分类一致），
    /// 避免读到半截列表或切页签瞬间把别的分类写错。特殊任务：整类 18 行全不可接 = 本周已做。
    /// </summary>
    private unsafe void TrySyncWeekFromBoard()
    {
        if (!this.loaded) return;
        if (DateTime.UtcNow < this.nextBoardWeekSync) return;
        this.nextBoardWeekSync = DateTime.UtcNow.AddSeconds(1);

        try
        {
            var board = this.FindAddon("GcArmyExpedition");
            if (board == null || !board->IsVisible) return;

            var list = ((AddonGcArmyExpedition*)board)->MissionList;
            if (list == null) return;

            var count = list->ListLength;
            var expectedType = count switch { 7 => (byte)1, 9 => (byte)2, 18 => (byte)3, _ => (byte)0 };
            if (expectedType == 0) return;

            var rows = new List<(MissionView Mission, bool Disabled)>(count);
            for (var i = 0; i < count; i++)
            {
                var texts = this.BoardRowTexts(board, i);
                if (texts.Count == 0) return;

                var match = this.missions.FirstOrDefault(x => RowTextsMatch(texts, x.Name));
                if (match == null || match.TypeId != expectedType) return;

                rows.Add((match, this.BoardRowDisabled(board, i)));
            }

            if (rows.Count != count) return;

            var week = GameWeekKey();

            if (expectedType == 3)
            {
                var allLocked = rows.All(r => r.Disabled);
                var changed = false;
                if (allLocked && this.config.LastSpecialMissionWeek != week)
                {
                    this.config.LastSpecialMissionWeek = week;
                    changed = true;
                }
                else if (!allLocked && this.config.LastSpecialMissionWeek == week)
                {
                    this.config.LastSpecialMissionWeek = -1;
                    changed = true;
                }

                if (changed)
                {
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 周记录同步（特殊任务）：本周特殊{(allLocked ? "已做" : "未做")}（{count} 行全不可接={allLocked}）");
                }

                return;
            }

            var completed = this.CompletedThisWeek();
            var modified = false;
            foreach (var row in rows)
            {
                var id = (int)row.Mission.RowId;
                if (row.Disabled)
                {
                    if (completed.Add(id)) modified = true;
                }
                else if (completed.Remove(id))
                {
                    modified = true;
                }
            }

            if (modified)
            {
                this.config.CompletedMissionRowIds = completed.OrderBy(x => x).ToList();
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 周记录同步（{this.MissionTypeShort(expectedType)}任务）：已完成 {completed.Count} 个 [{string.Join(",", completed.OrderBy(x => x))}]");
            }
        }
        catch (Exception ex)
        {
            DalamudServices.PluginLog.Debug(ex, "[LKami9SquadronHelper] 同步任务板周记录失败");
        }
    }

    /// <summary>读任务板当前列表：行号、匹配到的任务表行、是否不可执行、行文本。只读，不点。</summary>
    private unsafe List<(int Row, MissionView? Mission, bool Disabled, List<string> Texts)> ReadBoardMissionRows(AtkUnitBase* board)
    {
        var rows = new List<(int Row, MissionView? Mission, bool Disabled, List<string> Texts)>();
        if (board == null) return rows;

        var list = ((AddonGcArmyExpedition*)board)->MissionList;
        if (list == null) return rows;

        var count = Math.Clamp(list->ListLength, 0, 20);
        for (var i = 0; i < count; i++)
        {
            var texts = this.BoardRowTexts(board, i);
            MissionView? match = null;
            if (texts.Count > 0)
            {
                foreach (var mission in this.missions)
                {
                    if (RowTextsMatch(texts, mission.Name))
                    {
                        match = mission;
                        break;
                    }
                }
            }

            rows.Add((i, match, this.BoardRowDisabled(board, i), texts));
        }

        return rows;
    }

    /// <summary>
    /// 任务板列表是否已经刷新成当前页签的内容：至少一行能对上该分类的任务，且没有一行属于别的分类。
    /// 页签切换 / 刚开板时列表可能是空的或还留着上一页的行，必须等它就绪再挑任务。
    /// </summary>
    private unsafe bool BoardListSettled(AtkUnitBase* board, int tabIndex)
    {
        if (tabIndex < 0) return true;

        var category = (byte)(tabIndex + 1);
        var rows = this.ReadBoardMissionRows(board);
        if (rows.Count == 0) return false;

        var matched = 0;
        foreach (var row in rows)
        {
            if (row.Mission is null) continue;
            if (row.Mission.TypeId != category) return false;
            matched++;
        }

        return matched > 0;
    }

    private unsafe string DescribeBoardRows(AtkUnitBase* board)
    {
        var rows = this.ReadBoardMissionRows(board);
        if (rows.Count == 0) return "列表为空";

        return string.Join(" | ", rows.Select(r =>
            $"{r.Row}:{(r.Mission is null ? string.Join("/", r.Texts) : r.Mission.Name + "[" + this.MissionTypeShort(r.Mission.TypeId) + "]")}"));
    }

    /// <summary>
    /// 自动派遣状态机：打开 GcArmyExpedition → 等任务列表刷新成目标页签 → 按 MissionInfo 找到目标行 → 选中并点「出发」→ 确认。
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

            if (!this.TryClaimYesno("dispatch"))
            {
                this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(300);
                return;
            }

            this.dispatchYesnoPending = true;
            this.dispatchGraceUntil = DateTime.UtcNow.AddSeconds(15);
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

        // 副牙士是多级菜单：必须先选「确认分队任务」（第 2 项）才会弹任务板
        var officerMenu = this.FindAddon("SelectString", "SelectIconString");
        if (officerMenu != null && officerMenu->IsVisible)
        {
            var menuEntries = this.ReadMenuEntries(officerMenu);
            var boardIndex = this.FindDispatchBoardEntry(menuEntries);

            if (boardIndex >= 0)
            {
                this.autoDispatchAttempts++;
                officerMenu->FireCallbackInt(boardIndex);
                this.autoDispatchStatusKey = "AutoDispatch.State.OpenBoard";
                DalamudServices.PluginLog.Information(
                    $"[LKami9SquadronHelper] 自动派遣：副牙士菜单选「{menuEntries[boardIndex].Trim()}」（第 {boardIndex} 项）");
                this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(800);
                return;
            }
        }

        // 任务已经开始就不用再管界面（点完「任务开始」游戏会自己关掉任务板）
        if (this.dispatchPhase is DispatchPhase.Dispatch or DispatchPhase.Confirm)
        {
            var expeditionData = GcArmyManager.Instance()->Data;
            if (expeditionData != null && expeditionData->CurrentExpedition != 0)
            {
                this.CompleteDispatch();
                return;
            }

            if (this.dispatchGraceUntil != DateTime.MinValue)
            {
                if (DateTime.UtcNow < this.dispatchGraceUntil)
                {
                    // 服务器回传还没到：继续等，别往下走（否则会命中「任务板不见了」）
                    this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(600);
                    return;
                }

                // 宽限期到了：任务板是关的，说明游戏已经接受了这次派遣（失败的话板不会关）
                var boardAfterDeploy = this.FindAddon("GcArmyExpedition");
                if (boardAfterDeploy == null || !boardAfterDeploy->IsVisible)
                {
                    DalamudServices.PluginLog.Information(
                        "[LKami9SquadronHelper] 自动派遣：任务板已关闭但 CurrentExpedition 尚未回传，按「已开始」处理");
                    this.CompleteDispatch();
                    return;
                }
            }
        }

        // 分队任务板：addon 名就是 GcArmyExpedition。（GcArmyCapture 是分队攻略任务板，不能用）
        var addon = this.FindAddon("GcArmyExpedition");

        // 只有「还没开过板」这一阶段才去开；开过之后即使被成员名单挡住/游戏关掉也不重开
        if (this.dispatchPhase == DispatchPhase.OpenBoard && (addon == null || !addon->IsVisible))
        {
            if (DateTime.UtcNow >= this.nextDispatchOpen)
            {
                this.nextDispatchOpen = DateTime.UtcNow.AddSeconds(2);
                this.autoDispatchOpenAttempts++;

                // 和会议板同一条路：与分队副牙士交互，游戏自己弹出分队任务板
                this.InteractWorldObject(this.OfficerIdsForPlayer(), SquadronOfficerNameKeyword, "分队副X士");

                // 兜底：交互没把任务板开出来时用 Show()，但只补两次（第 3、6 次），避免无限重试
                if (this.autoDispatchOpenAttempts is 3 or 6)
                    this.OpenArmyAgent(AgentId.GcArmyExpedition, "分队任务板");

                if (this.autoDispatchOpenAttempts >= 12)
                {
                    this.autoDispatchStatusKey = "AutoDispatch.State.OpenFailed";
                    DalamudServices.PluginLog.Warning(
                        "[LKami9SquadronHelper] 自动派遣：约 24 秒都没打开任务板（不在军营/不在副牙士旁？），已停止");
                    this.StopAutoDispatch();
                    return;
                }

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

        if (addon == null)
        {
            this.autoDispatchStatusKey = "AutoDispatch.State.Stuck";
            DalamudServices.PluginLog.Warning("[LKami9SquadronHelper] 自动派遣：任务板不见了，已停止");
            this.StopAutoDispatch();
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
                // ① 决定要看的页签：指定了任务就用它所在分类；自动挑选时本周特殊没做就先去「特殊任务」
                var agentExpedition = AgentGcArmyExpedition.Instance();
                var currentTab = agentExpedition != null ? agentExpedition->SelectedTab : 1;

                if (this.dispatchTargetTab == -1)
                {
                    // 自动挑选：本周特殊没做就先去「特殊任务」页，否则去「普通任务」页；
                    // 显式选用：直接去它所在的分类页。
                    if (this.dispatchAutoSelect)
                    {
                        this.dispatchTargetTab = this.config.LastSpecialMissionWeek == GameWeekKey() ? 1 : 2;
                    }
                    else
                    {
                        var wanted = this.TargetMission();
                        this.dispatchTargetTab = wanted is not null ? Math.Clamp(wanted.TypeId - 1, 0, 2) : 1;
                    }
                }

                // ② 页签不对就先点页签按钮（单整数回调切不动，必须点按钮）
                if (this.dispatchTargetTab >= 0 && currentTab != this.dispatchTargetTab)
                {
                    // 刚点过页签按钮、游戏还没切过去：等它切完，别连点
                    if (this.dispatchTabSettleDeadline != DateTime.MinValue && DateTime.UtcNow < this.dispatchTabSettleDeadline)
                    {
                        this.autoDispatchStatusKey = "AutoDispatch.State.SelectMission";
                        this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(300);
                        return;
                    }

                    var tabLabel = this.dispatchTargetTab switch { 0 => "简单任务", 1 => "普通任务", _ => "特殊任务" };
                    if (this.ClickBoardTab(addon, this.dispatchTargetTab))
                    {
                        this.autoDispatchAttempts++;
                        this.dispatchTabSettleDeadline = DateTime.UtcNow.AddMilliseconds(3000);
                        this.dispatchSettleLogged = false;
                        DalamudServices.PluginLog.Information(
                            $"[LKami9SquadronHelper] 自动派遣：切页签「{tabLabel}」（当前 tab={currentTab}，目标 tab={this.dispatchTargetTab}），等列表刷新");
                        this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(600);
                        return;
                    }

                    this.autoDispatchStatusKey = "AutoDispatch.State.TabFailed";
                    DalamudServices.PluginLog.Warning(
                        $"[LKami9SquadronHelper] 自动派遣：切不到页签「{tabLabel}」（当前 tab={currentTab}）");
                    this.StopAutoDispatch();
                    return;
                }

                // ②b 页签对了也别马上读列表：等它真正刷新成这个分类的任务，否则会挑到上一页的残留行
                if (!this.BoardListSettled(addon, this.dispatchTargetTab))
                {
                    if (this.dispatchTabSettleDeadline == DateTime.MinValue)
                        this.dispatchTabSettleDeadline = DateTime.UtcNow.AddMilliseconds(3000);

                    if (DateTime.UtcNow < this.dispatchTabSettleDeadline)
                    {
                        if (!this.dispatchSettleLogged)
                        {
                            this.dispatchSettleLogged = true;
                            DalamudServices.PluginLog.Information(
                                $"[LKami9SquadronHelper] 自动派遣：页签 tab={this.dispatchTargetTab} 已选中，等任务列表刷新完成");
                        }

                        this.autoDispatchStatusKey = "AutoDispatch.State.SelectMission";
                        this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(250);
                        return;
                    }

                    DalamudServices.PluginLog.Warning(
                        $"[LKami9SquadronHelper] 自动派遣：页签 tab={this.dispatchTargetTab} 的列表 3 秒内没有刷新到位（{this.DescribeBoardRows(addon)}）");

                    if (this.dispatchAutoSelect && this.dispatchTabTries < 2)
                    {
                        var fallbackTab = this.dispatchTargetTab switch { 2 => 1, 1 => 0, _ => -1 };
                        if (fallbackTab >= 0)
                        {
                            this.dispatchTabTries++;
                            this.dispatchTargetTab = fallbackTab;
                            this.dispatchTabSettleDeadline = DateTime.MinValue;
                            this.dispatchSettleLogged = false;
                            DalamudServices.PluginLog.Information(
                                $"[LKami9SquadronHelper] 自动派遣：当前页签列表没就绪，换到 tab={fallbackTab} 再试");
                            this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(300);
                            return;
                        }
                    }

                    this.autoDispatchStatusKey = "AutoDispatch.State.NotOnBoard";
                    this.DumpAutomationSnapshot("自动派遣：任务板列表与页签不一致");
                    this.StopAutoDispatch();
                    return;
                }

                this.dispatchSettleLogged = false;
                this.dispatchTabSettleDeadline = DateTime.MinValue;

                // ③ 自动挑选（只在当前页签里挑，挑不到就换下一个页签再试）
                if (this.dispatchAutoSelect)
                {
                    var picked = this.ResolveAutoDispatchMission();
                    if (picked is null)
                    {
                        var nextTab = this.dispatchTargetTab switch { 2 => 1, 1 => 0, _ => -1 };
                        if (nextTab >= 0 && this.dispatchTabTries < 2)
                        {
                            this.dispatchTabTries++;
                            var fromTab = this.dispatchTargetTab;
                            DalamudServices.PluginLog.Information(
                                $"[LKami9SquadronHelper] 自动派遣：页签 tab={fromTab} 没有可执行任务，换到 tab={nextTab} 再试");
                            this.dispatchTargetTab = nextTab;
                            this.dispatchTabSettleDeadline = DateTime.MinValue;
                            this.dispatchSettleLogged = false;
                            this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(500);
                            return;
                        }

                        // 特殊 → 普通 → 简单 都走完仍没有可执行任务
                        this.autoDispatchStatusKey = nextTab < 0 ? "AutoDispatch.State.AllDone" : "AutoDispatch.State.NotOnBoard";
                        DalamudServices.PluginLog.Warning(
                            $"[LKami9SquadronHelper] 自动派遣：任务板上没有可自动挑选的任务（当前 tab={currentTab}，nextTab={nextTab}），已停止");
                        this.StopAutoDispatch();
                        return;
                    }

                    this.dispatchAutoPickedRowId = (int)picked.RowId;
                    this.dispatchMissionName = picked.Name;
                    this.dispatchAutoSelect = false;
                    DalamudServices.PluginLog.Information(
                        $"[LKami9SquadronHelper] 自动派遣：已自动选定「{picked.Name}」（tab={currentTab}）");
                }

                var row = this.FindMissionRowIndex();
                if (row == -2)
                {
                    this.autoDispatchStatusKey = "AutoDispatch.State.Ambiguous";
                    DalamudServices.PluginLog.Warning(
                        "[LKami9SquadronHelper] 自动派遣：任务板上有多个同等级任务，无法区分，已停止");
                    this.StopAutoDispatch();
                    return;
                }

                if (row == -3)
                {
                    // 目标在任务板上不可执行（浅色：本周已完成 / 未解锁）。
                    // 用户「选用」的任务做完后不该把自动派遣卡死：改为自动挑选，按 特殊 → 普通 → 简单 继续找下一个可做任务。
                    var explicitTargetUnavailable = this.config.TargetMissionRowId != 0 && !this.dispatchIgnoreExplicitTarget;
                    if (explicitTargetUnavailable && this.dispatchExplicitFallbackCount < 2)
                    {
                        this.dispatchExplicitFallbackCount++;
                        this.dispatchIgnoreExplicitTarget = true;
                        this.dispatchAutoPickedRowId = 0;
                        this.dispatchMissionName = string.Empty;
                        this.dispatchAutoSelect = true;
                        this.dispatchTargetTab = -1;
                        this.dispatchTabTries = 0;
                        this.dispatchTabSettleDeadline = DateTime.MinValue;
                        this.dispatchSettleLogged = false;
                        this.dispatchVerifyFailures = 0;
                        this.dispatchPhase = DispatchPhase.SelectMission;
                        this.autoDispatchStatusKey = "AutoDispatch.State.SelectMission";
                        DalamudServices.PluginLog.Information(
                            "[LKami9SquadronHelper] 自动派遣：选用的任务本周不可执行（任务板浅色），本次改为自动挑选（特殊 → 普通 → 简单）");
                        this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(400);
                        return;
                    }

                    if (this.dispatchAutoPickedRowId != 0 && this.dispatchRepickCount < 3)
                    {
                        this.dispatchRepickCount++;
                        this.dispatchAutoPickedRowId = 0;
                        this.dispatchMissionName = string.Empty;
                        this.dispatchAutoSelect = true;
                        this.dispatchTargetTab = -1;
                        this.dispatchTabTries = 0;
                        this.dispatchTabSettleDeadline = DateTime.MinValue;
                        this.dispatchSettleLogged = false;
                        this.dispatchVerifyFailures = 0;
                        this.dispatchPhase = DispatchPhase.SelectMission;
                        this.autoDispatchStatusKey = "AutoDispatch.State.SelectMission";
                        DalamudServices.PluginLog.Information(
                            $"[LKami9SquadronHelper] 自动派遣：自动挑到的行不可执行，重新挑选（第 {this.dispatchRepickCount} 次）");
                        this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(500);
                        return;
                    }

                    this.autoDispatchStatusKey = "AutoDispatch.State.NotAvailable";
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
                this.SelectBoardMission(addon, row);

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
                var selectedTexts = board != null && selectedRow >= 0 ? this.BoardRowTexts(board, selectedRow) : new List<string>();
                var selectedName = board != null && selectedRow >= 0 ? MissionAtkValue(board, selectedRow, 1).Trim() : string.Empty;
                var selectedLevel = this.CurrentSelectedMissionLevel();
                var targetLevel = target?.RequiredLevel ?? -1;
                if (target is null || selectedRow < 0)
                {
                    this.autoDispatchAttempts++;
                    this.dispatchVerifyFailures++;
                    if (this.dispatchVerifyFailures <= 3)
                    {
                        DalamudServices.PluginLog.Warning(
                            $"[LKami9SquadronHelper] 自动派遣：读不到当前选中的任务（第 {this.dispatchVerifyFailures} 次），重新选中后再核对");
                        this.dispatchPhase = DispatchPhase.SelectMission;
                        this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(500);
                        return;
                    }

                    this.autoDispatchStatusKey = "AutoDispatch.State.NotSelected";
                    DalamudServices.PluginLog.Warning(
                        "[LKami9SquadronHelper] 自动派遣：连续 3 次读不到当前选中的任务，未点击「任务开始」");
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
                                      || target.Name.Contains(selectedName, StringComparison.Ordinal))
                                  || RowTextsMatch(selectedTexts, target.Name);

                // 只认「RowId 或任务名」对得上；等级相同不算（同等级任务很常见，
                // 光看等级会派错任务、还会把周记录记到没做的那个任务上）。
                if (!rowIdMatched && !nameMatched)
                {
                    this.autoDispatchAttempts++;
                    this.dispatchVerifyFailures++;
                    DalamudServices.PluginLog.Warning(
                        $"[LKami9SquadronHelper] 自动派遣：选中行对不上目标（RowId={rowId}，名字='{selectedName}'，等级={selectedLevel}），第 {this.dispatchVerifyFailures} 次");

                    // 先重选同一行；如果自动挑的任务连续核对失败，说明当时挑到的行与当前列表不是同一页，允许重新挑（最多 2 次）。
                    // 旧实现只会反复重选同一行，直到 attempts 超限报 Stuck。
                    if (this.dispatchAutoPickedRowId != 0 && this.dispatchVerifyFailures >= 2 && this.dispatchRepickCount < 2)
                    {
                        this.dispatchRepickCount++;
                        this.dispatchVerifyFailures = 0;
                        this.dispatchAutoPickedRowId = 0;
                        this.dispatchMissionName = string.Empty;
                        this.dispatchAutoSelect = true;
                        this.dispatchTargetTab = -1;
                        this.dispatchTabTries = 0;
                        this.dispatchTabSettleDeadline = DateTime.MinValue;
                        this.dispatchSettleLogged = false;
                        DalamudServices.PluginLog.Information(
                            $"[LKami9SquadronHelper] 自动派遣：自动挑选的任务连续核对失败，重新挑选（第 {this.dispatchRepickCount} 次）");
                    }

                    this.dispatchPhase = DispatchPhase.SelectMission;
                    this.autoDispatchStatusKey = "AutoDispatch.State.Verify";
                    this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(600);
                    return;
                }

                this.dispatchVerifyFailures = 0;

                // 自动编队：一个 tick 切换一行，等全部切完再点「任务开始」
                if (this.config.AutoFormation && !this.autoFormationDone)
                {
                    if (!this.autoFormationActive)
                    {
                        this.StartAutoFormation(target);
                        this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(400);
                        return;
                    }

                    this.autoDispatchNextStep = DateTime.UtcNow.AddMilliseconds(300);
                    return;
                }

                if (this.config.AutoFormation && this.autoFormationDone && !this.autoFormationSucceeded)
                {
                    DalamudServices.PluginLog.Warning(
                        "[LKami9SquadronHelper] 自动派遣：本次编队没成功，按任务板现有阵容继续派遣");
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
                    this.dispatchGraceUntil = DateTime.UtcNow.AddSeconds(12);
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
                    this.CompleteDispatch();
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

            // 硬编码偏移（Squadronista 来源，ClientStructs 未命名字段）。
            // 补丁漂移时可能读到无关字节，所以必须做 sanity 过滤：只接受能对上任务表 RowId 的值。
            var raw = *(int*)((byte*)agent->ExpeditionData + 6536);
            if (raw <= 0) return 0;

            // 只接受能对上任务表的 RowId（补丁漂移时该偏移可能读到无关字节）
            return this.missions.Any(x => (int)x.RowId == raw) ? raw : 0;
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
    /// <summary>
    /// 任务板每行 4 个 AtkValue：9+4i=行 id(int)、10+4i=任务名、11+4i=等级文本。
    /// offset=1 取任务名、offset=2 取等级文本。实机日志验证（之前多读了 1 位，读到「20级」）。
    /// </summary>
    private static unsafe string MissionAtkValue(AtkUnitBase* addon, int row, int offset)
        => AtkStr(addon, 9 + row * 4 + offset);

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
                var texts = this.BoardRowTexts(addon, i);
                names.Add($"{i}:{string.Join("/", texts)}");

                if (hit >= 0) continue;
                if (RowTextsMatch(texts, target.Name)) hit = i;
            }

            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 自动派遣：任务板 {count} 行（{string.Join(" | ", names)}），目标「{target.Name}」→ 行 {hit}");

            if (hit >= 0 && this.BoardRowDisabled(addon, hit))
            {
                DalamudServices.PluginLog.Warning(
                    $"[LKami9SquadronHelper] 自动派遣：任务板第 {hit} 行「{target.Name}」显示为不可执行（浅色），不派遣");
                return -3;
            }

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
            if (TryParseLeadingInt(ReadTextNodeSafe((AtkTextNode*)node), out var value))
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
    private string genericPlanMessage = string.Empty;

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
                if (names == null || count is <= 0 or > 20) return entries;
                for (var i = 0; i < count; i++) entries.Add(names[i].ToString() ?? string.Empty);
            }
            else if (name == "SelectIconString")
            {
                var names = ((AddonSelectIconString*)menu)->PopupMenu.EntryNames;
                var count = ((AddonSelectIconString*)menu)->PopupMenu.EntryCount;
                if (names == null || count is <= 0 or > 20) return entries;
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
        SectionTitle(this.T("Trait.Target.Title"));
        ImGui.TextWrapped(this.T("Trait.Target.Hint"));
        ImGui.Spacing();

        var targetId = this.config.TargetTraitId;
        this.DrawTraitSelector(ref targetId);
        if (targetId != this.config.TargetTraitId)
        {
            this.config.TargetTraitId = targetId;
            DalamudServices.PluginLog.Information(
                $"[LKami9SquadronHelper] 目标吉兆设为 {targetId}（{(targetId == 0 ? "不监控" : this.TraitEffectText(targetId))}）");
        }

        OmniControls.SectionDivider(4f);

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
                            .OrderBy(x => TryGetTraitStat((byte)x.RowId, out _, out _) ? 0 : 1)
                            .ThenBy(x => x.RowId);

            foreach (var row in rows)
            {
                var label = this.TraitLabel(row.RowId);
                if (row.RowId == recommended) label = "★ " + label + this.T("Trait.RecommendTag");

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
            TryGetTraitStat((byte)recommended, out var recStat, out _);
            var statName = recStat switch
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
            var tiers = $"{row.Value.Unknown1}/{row.Value.Unknown2}/{row.Value.Unknown3}/{row.Value.Unknown4}/{row.Value.Unknown5}";

            if (!TryGetTraitStat((byte)traitId, out var stat, out var wholeTeam))
                return $"{name}（{this.T("Trait.NoStat")}，{tiers}）";

            var tag = (wholeTeam ? "全体·" : string.Empty) + (stat switch { 0 => "体", 1 => "心", _ => "战" });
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
        SectionTitle(this.T("Achievements.Title"));

        var done = 0;
        foreach (var achievement in SquadronAchievements)
        {
            var progress = this.GetAchievementProgress(achievement.RowId);
            if (IsAchievementComplete(achievement.RowId) || (progress is not null && progress.Value.Current >= achievement.Target))
                done++;
        }

        ImGui.TextDisabled(string.Format(this.T("Achievements.Progress"), done, SquadronAchievements.Length));
        ImGui.SameLine();
        ImGui.TextDisabled(this.T("Achievements.ProgressHint"));
        ImGui.Spacing();

        if (!ImGui.BeginTable("###SquadronAchievements", 4,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;

        ImGui.TableSetupColumn(this.T("Achievements.Col.Name"), ImGuiTableColumnFlags.WidthFixed, OmniTheme.Scale(190f));
        ImGui.TableSetupColumn(this.T("Achievements.Col.Target"));
        ImGui.TableSetupColumn(this.T("Achievements.Col.Progress"), ImGuiTableColumnFlags.WidthFixed, OmniTheme.Scale(190f));
        ImGui.TableSetupColumn(this.T("Col.Status"), ImGuiTableColumnFlags.WidthFixed, OmniTheme.Scale(76f));
        ImGui.TableHeadersRow();

        // 按分组聚合展示：任务派遣 / 分队攻略任务
        var groups = SquadronAchievements
            .GroupBy(x => x.Group)
            .OrderBy(g => g.Key);

        foreach (var group in groups)
        {
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            ImGui.TextColored(tokens.Text with { W = 0.85f }, this.T(group.Key));

            foreach (var achievement in group)
            {
                var progress = this.GetAchievementProgress(achievement.RowId);
                var current = progress?.Current ?? 0;
                var target = achievement.Target;

                // 达成判定：游戏侧的 IsComplete 或「进度已达目标次数」都算完成。
                // 服务器回传有延迟/不完整，只信 IsComplete 会把已达标的显示成未完成。
                var complete = IsAchievementComplete(achievement.RowId) || (progress is not null && current >= target);

                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(achievement.Name);

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled(string.Format(this.T("Achievements.Target"), target));

                ImGui.TableNextColumn();
                var shown = complete ? target : current;
                var pct = target > 0 ? Math.Clamp(shown / (float)target, 0f, 1f) : 0f;
                ImGui.ProgressBar(pct, new Vector2(OmniTheme.Scale(110f), OmniTheme.Scale(14f)), string.Empty);
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                if (complete) ImGui.TextColored(tokens.Success, $"{shown} / {target}");
                else if (progress is not null) ImGui.TextUnformatted($"{shown} / {target}");
                else ImGui.TextDisabled($"… / {target}");

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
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
        if (OmniControls.SmallButton(this.T("Btn.Reload"), false)) this.Reload();

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(this.T("Settings.OpenHint"));

        OmniControls.SectionDivider(4f);

        // 贴靠开关
        var dock = this.config.DockToOmni;
        if (OmniControls.Checkbox(this.T("Settings.Dock"), ref dock))
            this.config.DockToOmni = dock;

        OmniControls.SectionDivider(4f);

        SectionTitle(this.T("Settings.Calibration"));

        // 任务参数索引：滑条 + 右侧实时数值
        var paramIndex = this.config.ParamIndex;
        this.DrawIntSlider(this.T("Settings.ParamIndex"), ref paramIndex, 0, 5, this.T("Settings.ParamIndexNote"));
        this.config.ParamIndex = paramIndex;

        ImGui.Spacing();

        // 能力上限覆盖
        // 只有 >=120 才生效，1..119 会被静默忽略，所以这里直接把无效区间夹到 0
        // 只有 >=120 才生效；1..119 是无效区间，但不要逐帧夹（会与拖动打架），只在松手时纠正
        var cap = this.config.CapOverride;
        this.DrawIntSlider(this.T("Settings.CapOverride"), ref cap, 0, 400, this.T("Settings.CapOverrideNote"));
        if (cap is > 0 and < 120) cap = 120;
        this.config.CapOverride = cap;

        ImGui.Spacing();

        var ignoreCooldown = this.config.IgnoreTrainCooldown;
        if (OmniControls.Checkbox(this.T("Btn.IgnoreCooldown"), ref ignoreCooldown))
            this.config.IgnoreTrainCooldown = ignoreCooldown;

        ImGui.SameLine();
        var autoFormation = this.config.AutoFormation;
        if (OmniControls.Checkbox(this.T("Btn.AutoFormation"), ref autoFormation))
            this.config.AutoFormation = autoFormation;

        ImGui.SameLine();
        var levelingMode = this.config.LevelingMode;
        if (OmniControls.Checkbox(this.T("Btn.LevelingMode"), ref levelingMode))
            this.config.LevelingMode = levelingMode;

        ImGui.SameLine();
        var autoConfirm = this.config.AutoConfirmTrainingDialog;
        if (OmniControls.Checkbox(this.T("Btn.AutoConfirmDialog"), ref autoConfirm))
            this.config.AutoConfirmTrainingDialog = autoConfirm;

        ImGui.SameLine();
        if (OmniControls.SmallButton(this.T("Btn.ClearTrainRecord"), false))
        {
            this.ClearTrainProgress();
        }

        ImGui.SameLine();
        ImGui.TextDisabled(this.T("Btn.ClearTrainRecordNote"));

        OmniControls.SectionDivider(4f);

        // 自动化诊断
        SectionTitle(this.T("Diag.Title"));
        if (OmniControls.SmallButton(this.T("Diag.DumpAll"), false)) this.DumpAutomationSnapshot("手动转储");
        ImGui.SameLine();
        ImGui.TextDisabled(this.T("Diag.DumpAllNote"));

    }

    /// <summary>统一的滑条控件：左侧标签 + 中间滑条 + 右侧数值，下方灰字说明。</summary>
    private void DrawIntSlider(string label, ref int value, int min, int max, string note)
    {
        OmniControls.SliderInt("##" + label, ref value, min, max, "%d", OmniTheme.Scale(220f));
        ImGui.SameLine();
        ImGui.TextDisabled($"{label}：{value}");
        ImGui.TextWrapped(note);
    }

    public override bool DrawSettings()
    {
        var changed = false;

        if (OmniControls.SmallButton(this.config.WindowOpen ? this.T("Btn.Close") : this.T("Btn.OpenUi"), this.config.WindowOpen))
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
            && (this.config.TargetRecruits?.Count ?? 0) == 0
            && (this.config.LockedMembers?.Count ?? 0) == 0
            && this.config.AutoReplace
            && this.config.AutoFormation
            && !this.config.LevelingMode
            && this.config.TargetTraitId == 0
            && this.config.AutoClaimResult
            && this.config.TrainTargetPhysical == 0
            && this.config.TrainTargetMental == 0
            && this.config.TrainTargetTactical == 0
            && this.config.TrainSessionsDone == 0
            && this.config.TrainStartedAtUtcTicks == 0
            && !this.config.IgnoreTrainCooldown
            && this.config.AutoConfirmTrainingDialog)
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
        this.config.AutoConfirmTrainingDialog = true;
        this.config.AutoFormation = true;
        this.config.LevelingMode = false;

        // 只清配置不清内存态会出现「上半屏还是旧计划、下半屏说没有目标」
        this.plan = new PlanResult();
        this.ResetAutomationState();
        this.boardCalibrateMessage = string.Empty;

        this.collapsed = false;
        this.resizePending = true;
        return true;
    }

    #endregion
}
