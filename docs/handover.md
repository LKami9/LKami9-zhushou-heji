# 工作交接文档 · LKami9 分队助手

> 生成时间：2026-12-06（末次更新）
> 范围：`LKami9SquadronHelper`（冒险者分队助手）从立项到 1.2.0 的全部过程、结论、资料与遗留事项。
> 阅读顺序建议：一（结论速览）→ 三（技术结论，踩坑换来的）→ 五（资料清单）→ 七（遗留事项）。

---

## 一、结论速览

| 项 | 现状 |
|---|---|
| 模块 | `LKami9SquadronHelper` / `LKami9分队助手` |
| 当前版本 | **1.3.73**（`489AAE1D…72A0DC`） |
| 代码规模 | `Modules/LKami9SquadronHelper.cs`，单文件（5701 行） |
| API | Omni 模块接口 **API 1**，最低宿主 1.1.8.2（实测运行在 1.2.1.6） |
| 编译 | 对 1.2.1.6 实际程序集编译 **0 错误 0 警告** |
| 清单校验 | `python tools/verify_manifest.py` → 8/8 通过 |
| 数据来源 | **全自动**。代点菜单/按钮 + 自动打开界面（`AgentModule.GetAgentByInternalId(...)->Show()`）；自动面试/训练/派遣/结算/替换/吉兆锁定全托管 |
| 仓库状态 | 已提交并推送 `c59555b`（origin/main），在线清单 8 个模块，模块文件哈希 `B1964FB1` 校验一致 |

已完成：队员总览（含特殊外观标注）、训练分配求解、任务达成与缺口、吉兆显示、志愿书面试、成就实时进度、目标队伍构筑+锁定+自动替换、目标吉兆监控、全自动训练/面试、自动派遣/自动领取结算、一键诊断转储。
未闭环：课程列表与任务板的按钮文案实机校准；满员替换条目与成就进度字段的实机复核。

---

## 二、仓库与环境

### 2.1 路径

| 用途 | 路径 |
|---|---|
| 模块仓库 | `D:\zhuomian\_gh_modules\LKami9-zhushou-heji` |
| 线上仓库 | https://github.com/LKami9/LKami9-zhushou-heji |
| 本地测试版输出 | `<仓库>\local\LKami9SquadronHelperLocal.cs` |
| 游戏数据 | `D:\FF14\最终幻想XIV\game\sqpack` |
| Dalamud 引用库 | `C:\Users\An\AppData\Roaming\XIVLauncherCN\addon\Hooks\dev\` |
| 实际运行的 Omni | `…\installedPlugins\OmniToolbox\1.2.1.6\` |
| 本地模块注册表 | `…\pluginConfigs\OmniToolbox\TreeHouseLocal\LocalTreeModules.json` |
| 本地模块编译缓存 | `…\pluginConfigs\OmniToolbox\TreeHouseLocal\Cache\*.bin` |
| Omni 日志 | `C:\Users\An\AppData\Roaming\XIVLauncherCN\dalamud.log` |

### 2.2 关键工具

```bash
# 生成本地测试版（类名/标题改名，命令保留）
python tools/make_local.py LKami9SquadronHelper

# 清单校验（哈希一致性），每次改模块必跑
python tools/verify_manifest.py

# 临时编译校验（不改仓库，用于快速验证语法与 API）
# 工程位于 %TEMP%\omni-probe，引用 1.2.1.6 的
#   OmniToolbox.Common / TreeTools / TreeToolKit / OmenTools
```

### 2.3 硬性约定

- 模块文件 **UTF-8 无 BOM、纯 LF**（CRLF 会导致哈希不符、宿主拒载可查）
- `TreeHouseModules.json` 条目必须含 `ApiVersion: 1`、`RepositoryLocation`/`RepositoryURL`、`Localization.Source.Title/Description`
- 改完模块 → 重算 SHA256 → 写回清单 → 跑 `verify_manifest.py`
- 本地测试前清 `TreeHouseLocal\Cache` 的旧 `.bin`，否则可能跑旧编译结果

---

## 三、技术结论（踩坑换来的，务必沿用）

### 3.0 界面交互（本模块最关键的结论）

| 场景 | 正确做法 | 错误的做法（实测无效） |
|---|---|---|
| 点训练课程格 | 沿 `node->AtkEventManager.Event` 的 `NextEvent` 链找 `EventType == ButtonClick(25)` 且 `Listener == addon` 的事件，复制后 `NextEvent = null`，再 `listener->ReceiveEvent(ButtonClick, param, &copy, &data)`（`data` 为栈上 `AtkEventData`） | 只取链头（那是 `MouseOver(6)`，只会悬停）；`button->Click()`；`ClickComponent(node, param, MouseOver)`；`FireCallbackInt(nodeId)`；`FireCallback(2, [dataId, 0])`；真实 Win32 鼠标点击 |
| 确认 `SelectYesno` | 同上下发到 `((AddonSelectYesno*)addon)->YesButton` | `FireCallbackInt(0)` 返回 `true` 但对话框不关（游戏拒绝时同理，不能拿返回值当成功判据） |
| 判断训练是否已开始 | 自己记 `config.TrainStartedAtUtcTicks` + 58 分钟冷却 | `PlayerState.ActiveGcArmyTraining` 在训练进行中读出来恒为 `0`，不可靠 |
| 判断确认是否真的生效 | 1.5 秒后回查 `SelectYesno` 是否消失 | 只看 `FireCallbackInt` 返回值 |

参考实现：DalamudMCP `src/DalamudMCP.Plugin/Interface/Addon/AddonTools.ButtonWorkflow.cs::DispatchRegisteredButton`。

### 3.1 Omni 模块契约（API 1）

| 要求 | 说明 |
|---|---|
| `[ModuleApiVersion(1)]` | 类特性，缺失即拒载 |
| `: OmniModuleBase` | 旧 `ModuleBase` 在 1.2.1.6 **已不存在**（编译报 CS0246） |
| `Localization` | `ModuleLocalization.Create(简体字典)`，**必填**，`Title`/`Description` 必须非空 |
| **`HasSettings => true`** | **默认 false；不声明则宿主完全不渲染设置页，卡片展开是空的** |
| 生命周期 | `OnStart(FeatureLifetime)` / `OnStop()`；**不得**声明 `OnEnable` / `OnDisable` / `OnDispose` |
| 配置 | 内嵌 `private sealed class Settings` + 成员名 `config` |
| 文案 | 用户可见文字全部走 `OmniLoc.Get(this, key)`，禁止硬编码 |
| `Info` | 只有分类、作者、命令；标题与说明来自 `Localization` |

宿主校验逻辑在 `OmniToolbox.Common/Module/Runtime/ModuleContract.cs::ValidateType`，三种情况抛 `InvalidDataException`：缺版本特性、基类不正确、仍声明旧生命周期入口。

### 3.2 模块卡片上的入口

| 机制 | 实际效果 |
|---|---|
| `Info.Commands` | 渲染成「命令：`/omni X` → 说明」+ **复制**按钮，不是可点按钮 |
| `HasSettings => true` + `DrawSettings()` | 卡片展开时**内联渲染**，这是第三方模块出按钮的正路（与 `LKami9FolkloreBooks` 一致） |
| `ShowsAutoPathStatus` | 「寻路生效」状态行，**只给自动寻路类模块**，本模块必须 false |
| `IModuleAutomation` | 接口在 Common 中公开但**无任何使用处**，渲染在私有 `OmniToolbox.Tree.dll`；实测未产生按钮，保留未删除 |
| 内置模块的卡片大按钮 | 如「打开双色商店」= 内置命令 `gemshop` 绑定私有模块 `VoidBicolorShop`，**外部模块拿不到** |

### 3.3 分队数据模型（已用游戏 exd 逐表核对）

**吉兆**：队员结构里 `ActiveTrait` = 效果行，`ActiveTraitCond` = 条件行，**两张表缺一不可**。

- `GcArmyExpeditionTrait.Unknown0` 是带 `%` 占位的模板，数值在同行 10 个字节：前 5 个普通档、后 5 个强化档
  - 例：`体能＋%` → `10,10,15,15,20`（前 5）｜`100×5`（后 5）
  - 例：`有%几率获得"战斗技巧教材：攻势"` → 前 5 全 0，后 5 为 `10,20,30,40,50`
  - 规则：前 5 全 0 时改用后 5
- `GcArmyExpeditionTraitCond.Unknown0` = 条件名（与人族同行 / 等级达到 50 级或更高 / 同行者职业均不相同…）

**任务需求**：`GcArmyExpedition.ExpeditionParams` 是 **6 档（0–5）随机变体**，不是队伍人数。同一任务六组需求不同，每周取一组。模块设置页「任务参数索引」对应这里。

**成功率字段不可用**：`PercentBase` / `PercentPhysicalMet` 等除「巡逻城内」为 100 外，全部固定为 20，与难度无关。**不要拿它算百分比**。模块改为显示「达成 x/3 + 三项缺口」。

**分队等级与上限**：`GcArmyProgress`，`Unknown1` = 上限（120/200/280/400），`Unknown2` = 等级档。按 `GcArmyData.Progress` 查表，不要靠总量反推。

**训练课程**：`GcArmyTraining` 有 8 行，`PhysicalBonus/MentalBonus/TacticalBonus` + `Experience`，实测为 40 / 20+20 / 0（综合训练 3000 经验）。

**队员基础值**：`总量 = 96 + (等级-1)×2`，职业比例见模块内 `JobRatios`。已用实机数据验证 5 个职业完全吻合：

| 队员 | 实测 | 模块计算 |
|---|---|---|
| 幻术师 59 | 31/139/40 | 31/139/40 |
| 斧术师 60 | 128/32/53 | 128/32/53 |
| 双剑师 60 | 49/32/132 | 49/32/132 |
| 秘术师 60 | 32/121/59 | 32/121/59 |
| 幻术师 60 | 32/141/40 | 32/141/40 |

**志愿书候选**：

- `GcArmyData.RecruitMember` **有值**（`ClassJob`/`Level`/`Race`），但 `RecruitENpcResidentId` 为 0 —— **不能用它判空**
- 面板界面名是 `GcArmyMenberProfile`（**官方拼写就是 Menber**，不是 Member；ULD 文件名却是 `GcArmyMemberProfile.uld`，两者不一致）
- AtkValues 索引：`[1]` 姓名、`[5]` 职业名、`[6]` "54级"、`[8][9][10]` 体能/心智/战术

### 3.4 其他排查结论

- 启动日志 `ImageHelper 加载资源失败 … NightmareXIV/MyDalamudPlugins/main/icons/lifestream.png` 是**真实的 404**：NightmareXIV 已把插件拆到独立仓库，现地址为 `https://raw.githubusercontent.com/NightmareXIV/Lifestream/main/Lifestream/images/icon.png`。该 URL 不在本地任何配置或 DLL 中，来自宿主启动时下载的远程图标清单，**本地无法修，只影响日志与占位图**。
- `_gh_modules\OmniToolbox.Common` 曾被 **git 仓库落后 26 个提交**，且桌面 `D:\zhuomian\Omni Toolbox\`（1.1.7.5）是旧解包。判断 API 一律以 `installedPlugins\OmniToolbox\1.2.1.6` 为准。

### 3.5 全自动能力（1.2.0 起，方向从「只读」转为「全自动代点」）

**方向转折**：用户明确要求模块**往全自动方向发展，不再遵守「只读、不代点」的手册约定**。全自动 = 代点菜单/按钮 + 自动打开游戏界面，解雇替换、吉兆锁定也全托管。此前「只读」表述（`handover.md` 一/六节）已废弃。

**自动开界面的正路 —— `AgentModule` + `AgentId`**：

```csharp
// 通用：AgentModule.Instance()->GetAgentByInternalId((AgentId)n)->Show()
```

分队相关 `AgentId` 枚举（`FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentId`）：

| 值 | 名称 | 用途 |
|---|---|---|
| 235 | `GcArmyExpedition` | 任务派遣（有强类型 `AgentGcArmyExpedition`，可用 `Instance()`） |
| 236 | `GcArmyMemberList` | 成员列表（**无专门 Addon 类型**，解雇靠满员招募时的替换菜单） |
| 244 | `GcArmyTraining` | 训练界面（自动训练用） |
| 245 | `GcArmyMenberProfile` | 志愿书面板（自动面试用，官方拼写就是 Menber） |
| 246 | `GcArmyExpeditionResult` | 任务结算 |
| 247 | `GcArmyCapture` | 会议板 |
| 248 | `GcArmyOrder` | 命令/战术板 |

除 `GcArmyExpedition` 外，其余 Agent 无专属类型，统一用 `AgentInterface*` 的 `Show()`/`ShowAddon()`/`Hide()`。

**菜单/按钮代点的正确方式**：

- `SelectString`/`SelectIconString` 菜单：**`FireCallbackInt(index)`** 选中条目（不是 `button->Click()`，后者对菜单项无效，1.1.1 已踩过）。
- `SelectYesno` 确认框：`FireCallbackInt(0=是, 1=否)`。
- 界面内按钮：`AtkComponentButton` 的 `Click()` 或按文本匹配后 `FireCallbackInt`。
- 菜单条目文本读取：`select->PopupMenu.EntryNames` / `EntryCount`（继承自 `PopupMenuDerive`，直接访问字段即可，不要显式声明类型以免找不到 `CStringPointer`）。

**志愿兵全量档案（面试筛选的数据基础）**：

- 志愿兵职业**可后天变更**：用《战斗技巧教材：守势/攻势/魔法》（军票兑换）改。守势=坦克、攻势=物理 DPS、魔法=法系。**职业不是固定属性，不能作为筛选维度**。
- 真正固定属性只有：**种族（6 族）+ 性别 + 特殊外观（幻化）**。
- 60 名志愿兵全量数据从游戏 exd 读出并硬编码进 `RecruitCatalog`：
  - `ENpcResident` 表 RowId **1016926–1016985**（共 60 名；`Singular` 为姓名）。
  - `ENpcBase` 表（同 RowId）的 `Race.RowId`（1=人族 2=精灵 3=拉拉菲尔 4=猫魅 5=鲁加 6=敖龙）与 `Gender`（0=男 1=女）。
  - 特殊外观 12 名：多尔芬/西莉亚/默力艾尔/克利尔朵/克鲁莫莫/塞塞力库/艾·帕特尔密/凯达·托·莫伊/雷尔拖塔/瑞京·奥克斯/雷电/科尔琪。

**解雇/替换的真实机制（关键）**：

- 游戏**没有主动解雇操作**。满员（8 人）招募新兵时，游戏自动弹出「选择替换队员」菜单（`SelectString`，列出可替换的现有成员）。
- 全自动替换 = 匹配菜单项里**未锁定成员的名字** → `FireCallbackInt` 选中。模块用 `FindReplaceableMemberIndex`（按名字 Contains 匹配）实现。

**成就实时进度**：

- `Achievement.Instance()->RequestAchievementProgress(id)` 请求后，读 `ProgressAchievementId`/`ProgressCurrent`/`ProgressMax` 字段。
- 6 个分队成就：大家的队长 ×3（1556/1557/1558）+ 可靠的队长 ×3（1966/1967/1968）。

**后台 tick（不依赖窗口打开）**：

- `OmenTools.OmenService.FrameworkManager.Instance().Reg(OnUpdate, throttleMS)` / `Unreg()`，回调 `void OnUpdate(IFramework)`。用于面试读取、吉兆监控、成就轮询。

**面试/吉兆/训练的新配置模型（`Settings` 内嵌类）**：

- 旧字段 `WantedGroups`/`WantedSpecialOnly` 已废弃，替换为：`TargetRecruits`（List\<uint\> 目标志愿兵 ENpcResidentId）、`LockedMembers`（List\<uint\> 锁定保留成员）、`AutoReplace`（bool 满员自动替换）、`TargetTraitId`（uint 目标吉兆）。
- 志愿书面板的完整字段（实机 2026-12-06）：`[1]` 姓名、`[2]`「敖龙族 ♀」、`[5]` 职业名、`[6]`「54级」、`[7]`「0/60000」经验、`[8][9][10]` 三维、`[13]` 入队理由、`[15][16][17]`「面试 / 不采用 / 稍后再定」。`ENpcResidentId` 恒为 0，目标名单要按姓名反查。
- 自动派遣（1.3.0）：`AgentGcArmyExpedition.Instance()->ExpeditionData->MissionInfo[i].Name` 是任务板列表，`NumEntries` 行数，`SelectedRow` 可写；选中行仍靠 `addon->FireCallbackInt(row)`。任务开始后 `GcArmyData.CurrentExpedition != 0`，结算界面是 `GcArmyExpeditionResult`。
- **界面归属（2026-12-06 实机确认）**：`GcArmyCapture`（AgentId 247）= 分队攻略任务板（309 个 AtkValues，按钮「任务开始」），**不是**会议板；`GcArmyTraining`（244）= 训练项窗口（80 个 AtkValues，3×3 图标格 + 「关闭」）；`GcArmyMemberList` = 成员列表。会议板的 4 项 SelectString 是交互会议板物件时的通用菜单。
- **训练窗口的课程按钮没有文字**（纯图标），文本匹配一定失败，必须按 `AtkResNode.ScreenX/ScreenY` 先行后列排序后按下标点：0 体/1 心/2 战/3 体心/4 体战/5 心战/6 综合。
- **`GcArmyTraining` 的 `AtkUnitBase.RootNode` 是空的**（实机遍历到 0 个按钮），节点实际在 `UldManager.NodeList` 里；以后取节点一律先走 NodeList。

---

## 四、版本记录

| 版本 | 关键变化 | SHA256（前 8 位） |
|---|---|---|
| 1.0.0 | 首版：API 1 契约、队员总览、训练求解、任务表、吉兆、面试骨架 | `D3A4B196` |
| 1.0.1 | 吉兆改双表拼装；上限改查 `GcArmyProgress`；成功率改「达成 x/3」 | `91C6DC37` |
| 1.0.2 | 补 `Commands` 单条（当时误判为卡片按钮来源） | `D72B537D` |
| 1.0.3 | 按钮宽度改显式值；面试页加诊断导出 | `31343FC5` |
| 1.0.4 | 按日志真实字段重写面试读取（Menber 拼写 + AtkValues 索引） | `EC868B0E` |
| 1.0.5 | 移除 `Commands`（命令行会占位设置区） | `616ED44E` |
| 1.0.6 | 实现 `IModuleAutomation`（尝试卡片按钮） | `3ACD06AD` |
| 1.0.7 | 关闭 `ShowsAutoPathStatus`（误触发「寻路生效」） | `4183909A` |
| 1.0.8 | **补 `HasSettings => true`** —— 按钮不显示的真正原因 | `02DED698` |
| 1.0.9 | 卡片设置区只留开关窗；校准项移入窗口「设置」页签 | `02DED698` → 见清单 |
| 1.1.0 | 面试后台读取（`FrameworkManager.Reg` tick，不再依赖窗口打开）；职业显示改全名；特殊外观名单硬编码 | 见清单 |
| 1.1.1 | 自动训练/面试改用 `FireCallbackInt` 菜单交互（弃用 `button->Click()`）；成就统计（实时进度）；特殊外观标「★特殊」 | 见清单 |
| 1.2.0 | **全自动重构**：面试改「目标队伍构筑+锁定+自动替换」、吉兆改「目标吉兆监控」、全自动训练多级菜单 + 自动开界面（`AgentModule.GetAgentByInternalId`） | `801DCFBA` |
| 1.3.0 | 按实机日志修自动训练死循环（菜单按内容分类 + 轮换开界面 + 进度守卫）；面试改直读面板 AtkValues、目标名单按姓名反查；新增自动派遣、自动领取结算、一键诊断转储 | `C4A91035` |
| 1.3.1 | 实机截图确认训练窗口是 3×3 图标格（无文字）→ 改按屏幕位置排序点课；训练只开 `GcArmyTraining`（`GcArmyCapture` 是攻略任务板）；同一课程连点 3 次无确认框即停；派遣改 `GcArmyCapture` + 「任务开始」，点之前复核 `SelectedRow` | `53B344E2` |
| 1.3.2 | 训练窗口改从 `UldManager.NodeList` 取节点（`UldManager.RootNode` 为空、树里遍历不到按钮）；没有 Button 组件时按 NodeId 发回调兜底；诊断补全整张节点表 + AtkValues | `C306564E` |
| 1.3.3 | 确认框是 `GcArmyTraining` 内的「确定/取消」（不是 `SelectYesno`）→ 按文本点确定后再推进课程；`TryClickButtonByText` 改走 `UldManager.NodeList` | `DC276FBA` |
| 1.3.4 | 失败路径补 DumpAddonNodes：3 次点不到确认框时把 GcArmyTraining 整张节点表写进日志（含对话框节点） | `D0CA1E6D` |
| 1.3.5 | 确认框改为「点完课程后 4 秒等待窗」：期间不再点课程格（避免点掉模态框）、依次尝试 SelectYesno / 训练窗口 / 所有可见界面的「确定·确认」；超时转储全部界面按钮 | `5AD8449F` |
| 1.3.6 | 课程确认改为「自动尝试 3 秒 → 等待玩家手动点确定（最多 60 秒）」；训练一开始（ActiveGcArmyTraining 变化）就停止。因为实测 button->Click() 对该窗口只触发悬停，不弹确认框 | `C4FD0B96` |
| 1.3.7 | 新增「发包诊断」：hook send 函数（IC 的特征码），点「记录 30 秒」后手动确认一次训练，日志按 opcode 去重写出包体 hex，为后续发包重放做准备 | `DCAA790D` |
| 1.3.8 | 查 Omni 源码找到正确点击 API：改用 addon->ClickComponent(node, evt.Param, evt.State.EventType)（与 AutoIshgardRestoration / SelectYesnoConfirmation 同款），替换掉只会悬停的 button->Click()；确认框改用 Callback(0) | `D658474E` |
| 1.3.9 | 移除发包诊断（hook 签名用错，点「记录」会崩客户端）；模块不再做任何 hook / 内存写入，保留「自动选课 + 最多等 60 秒手动点确定」 | `34B2CA86` |
| 1.3.10 | 自动派遣改为：会议板菜单先选「确认分队任务」（原来直接开 GcArmyCapture，打开的是分队攻略任务板）；任务板改用 GcArmyExpedition，出发按钮关键词补「派遣任务」 | `A4DC568F` |
| 1.3.11 | 自动派遣改为与「打开游戏任务窗口」一致：直接 Show(AgentId.GcArmyExpedition) 并检测 addon GcArmyExpedition，去掉绕会议板菜单的那一步 | `DF0096B4` |
| 1.3.12 | 自动派遣：MissionInfo.Name 实机为空，改为按「等级唯一匹配」定位任务行；找不到或同等级多个时明确停止（不再空转），选中复核也改成比等级 | `49BC18F6` |
| 1.3.13 | 自动面试不再用 AgentId.GcArmyMenberProfile 的 Show() 硬开志愿书面板（实机会崩），改为提示先手动打开；确认框兜底扫描限制在 GcArmy* 界面 | `08908B59` |
| 1.3.14 | 自动派遣参考 SquadronSolver：用强类型 AddonGcArmyExpedition 的 MissionList + AtkValues(10+行*4+1=任务名) 定位并选中任务行，复核按名字，出发优先点 DeployButton | `31C01839` |
| 1.3.15 | 参考三份源码：派遣改用 GcArmyExpeditionData+6536 的选中 RowId 复核（Squadronista 发现）；训练改成 BFS + SquadronPlanner 的「超上限由本课未提升项按20补足」规则，取代原来的贪心+事后归一化 | `3BAF2941` |
| 1.3.16 | 任务页新增任务板实时信息：节点 40/43 读真实需求与当前战力、GcArmyMemberList 读上场队员，并支持「用任务板校准参数索引」（自动比对 6 档写回配置） | `8D9F9A30` |
| 1.3.17 | 实机确认训练确认框就是标准 SelectYesno：改为自动训练期间每帧检查，并用已验证的 FireCallbackInt(0) 确认（不再靠文本），确认后立即关闭对话框并开始训练 | `682844EF` |
| 1.3.18 | 修 1.3.17 的状态残留：StartAutoTrain/StopAutoTrain 重置 courseConfirmPending 等标志，否则上一次运行停在「等确认」后，再开自动训练会卡在该分支、不再打开训练窗口 | `7C8DA824` |
| 1.3.19 | 课程格点击改为多变体重试：ButtonClick / MouseClick(带 param 与 nodeId) / ButtonRelease / MouseDown+MouseUp，700ms 换一种；只为让图标格子真正弹出确认框 | `DF646B9B` |
| 1.3.20 | 按 Omni 作者提示改用 dataid/event：训练格子的 AtkEvent.Param 是课程 dataid（2-8），新增 FireCallback 双值 (id,0)/(0,id) 与 Listener->ReceiveEvent(MouseClick, id, event, eventData) 三种派发方式，按 700ms 逐个重试 | `20EE5323` |
| 1.3.21 | 合成事件全部无效 → 加真实 Win32 左键点击：用 Device.SwapChain 尺寸把节点坐标换算到客户区（2560x1494 → 1706x996），SetCursorPos + mouse_event，点完恢复光标；仅在游戏窗口前台时执行 | `629BFF38` |
| 1.3.22 | 按 DalamudMCP 的 DispatchRegisteredButton 修正：节点 AtkEventManager.Event 是事件链（MouseOver/MouseOut/ButtonClick），要沿 NextEvent 找 ButtonClick(25) 的事件，复制后清 NextEvent，再带栈上 AtkEventData 派发给 addon listener；不再只取链头 | `94C7C0DF` |
| 1.3.23 | 修训练流程：一轮只跑一门（训练 1 小时/每天 3 次，之前连跑 8 门是错的）；开始时按当前分配重新求解；已有训练在进行则拒绝启动 | `EEFA7315` |
| 1.3.24 | 训练进度持久化：目标分配 + 已训练次数存进配置，每次开始按「记录目标 vs 当前数据」算出下一门（不再每次重新求解导致目标漂移）；训练页显示进度，设置页可清除记录 | `74B781F8` |
| 1.3.25 | 训练页新增「该目标最高可达 x/3（需求合计 / 队伍上限）」：训练是上限内重分配，需求合计超过队伍硬上限就不可能 3/3 | `0C2A7CDE` |
| 1.3.26 | 求解/可达分析纳入吉兆：读成员吉兆档位(0x21)、按条件(同族/同职/等级≥50/种族不同…)给体能·心智·战术加成后，再算队伍上限与最高可达，不再只算裸基础值 | `88FCF232` |
| 1.3.27 | 吉兆显示优化：下拉项带档位数值（10/10/15/15/20）、按体/心/战分组排序、非属性吉兆标注「不加战力」；按目标任务最缺属性标出★推荐吉兆；队员吉兆后追加「本档 X%」 | `0DC6BE43` |
| 1.3.28 | 修训练重复启动与假成功：PlayerState.ActiveGcArmyTraining 在训练中读出来是 0，改为自己记录训练开始时间并做 58 分钟冷却；确认后 1.5 秒回查 SelectYesno 是否真的关闭，没关则判定「确认被拒绝」且不计次数、不留冷却 | `27BAED64` |
| 1.3.29 | 训练确认框全局守卫：每帧检测「GcArmyTraining 可见 + SelectYesno 可见」就自动 FireCallbackInt(0) 点确定，不再依赖自动训练状态机（手动点课程格也会被接住），同一对话框最多 3 次；自动训练被冷却挡住时界面显示提示而不是没反应 | `9F1F0D92` |
| 1.3.30 | 训练页加「清除训练记录」按钮、状态文字常驻显示（之前被冷却挡住时界面上看不出来）；设置页加「忽略 1 小时冷却」开关，记录不准时可强行重试 | `01F4F968` |
| 1.3.31 | 确认框改用 DalamudMCP 的 request_addon_button 做法：派发 AddonSelectYesno.YesButton 的 ButtonClick 事件给 addon listener（与点课程格同一套），拿不到按钮才退回 FireCallbackInt(0) | `B1964FB1` |
| 1.3.32 | 确认改由守卫接管记账：守卫点掉确认框后自动累加课程、1.5 秒回查并结束本轮（之前守卫点了框但流程还在等，导致卡住）；回查成功时把训练窗口的数值打进日志便于校准剩余次数 | `2AAEC6D6` |
| 1.3.33 | 选课改为真实鼠标点击优先（合成派发只会弹框不登记选课），派发降为兜底；成功判定改用训练窗口 AtkValue[48] 剩余次数是否下降，次数没降就判定未真正开始并撤销冷却 | `D92E37DB` |
| 1.3.34 | 点击改为 PostMessageW 投递 WM_LBUTTONDOWN/UP 到游戏窗口消息队列（MCP input 同款，之前 SetCursorPos+mouse_event 被游戏忽略）；确认框直接真实点击「确定」按钮中心，选课也优先真实点击 | `A508431C` |
| 1.3.35 | 修正成功判定：之前把 AtkValue[48] 当「本日可训练次数」是错的（那是课程值，且还剩次数训练完成才扣），导致把成功的确认误判为被拒；改为「确认框关闭=训练开始」。选课顺序回退到事件派发优先（PostMessageW 打不开确认框） | `53D04D3F` |
| 1.3.36 | 用 PlayerState.SquadronTrainingCompletionTimestamp（训练完成时间戳）做权威判断：IsTrainingInProgress 判断训练是否在进行、确认后验证是否真正开始；替代之前不可靠的 ActiveGcArmyTraining 和错误的剩余次数 | `8F2BADB3` |
| 1.3.37 | 确认框改回标准回调 FireCallbackInt(0)（0=是，close=true）；之前派发 YesButton 的 ButtonClick 只能关框、不触发实际训练 | `669DE359` |
| 1.3.38 | 设置页加「自动点训练确认框」开关：关掉后守卫不再自动确认，可手动对照测试；确认仍为 FireCallbackInt(0) | `DE6E6862` |
| 1.3.39 | 打开训练窗改用 AgentInterface.ShowFromLua(agentId, null, 0)——游戏 UI/Lua 用的通道，与「会议板→打开训练菜单」同路；Show() 打开的窗口能显示能弹框但确认后不会真正开始训练 | `E05015BF` |
| 1.3.40 | 回滚 ShowFromLua（从插件调用会让游戏崩溃），打开窗口恢复为 Show() | `A0D55D98` |
| 1.3.41 | 打开训练菜单改走会议板：枚举附近 EventObj → TargetSystem.InteractWithObject 交互 → 游戏弹出 SelectString → 由 StepAutoTrain ② 选「打开训练菜单」；同时打印附近 EventObj 诊断 | `DCA5FF60` |
| 1.3.42 | 会议板路线实测：InteractWithObject/OpenObjectInteraction 都不弹菜单（它是右键上下文菜单），改用 BaseId 2007150 精确定位会议板并加 Show() 兜底 | `B31D45BA` |
| 1.3.43 | 会议板按 BaseId=2007150 精确定位（实机确认），找不到才退化为最近的 EventObj；交互不弹菜单时仍有 Show() 兜底 | `B07BFAB5` |
| 1.3.44 | 任务分类按游戏 GcArmyExpeditionType 区分：简单/普通/特殊，任务页加分类列+筛选按钮（全部/简单/普通/特殊）并按分类分组排序；任务选择器也显示分类 | `BB092969` |
| 1.3.45 | 派遣开窗改走世界对象交互：与分队副牙士(BaseId 1016924)交互让游戏自己弹任务板，Show() 仅作兜底；会议板/副牙士共用 InteractWorldObject | `BED819CF` |
| 1.3.46 | 派遣任务自动挑选：未指定任务时按「本周特殊任务优先 → 达成数最高（3项>2项）→ 军票+经验」从任务板挑；特殊任务派成功记录周编号；选用按钮加可见提示 | `A3C4C0B3` |
| 1.3.47 | 任务表加「额外奖励」列（wiki 数据，24 个任务）；每个任务每周只能完成一次→记录本周已完成并跳过；副牙士多级菜单先选「确认分队任务」再进任务板 | `CAF2B5B7` |
| 1.3.48 | 特殊任务每周只能完成一个：做完后整个特殊分类都不再可选（自动挑选排除、任务表标[本周特殊已做]）；普通/简单仍按每个任务每周一次 | `779BEC8C` |
| 1.3.49 | 自动检测任务板可执行状态：用 AtkComponentList.GetItemDisabledState（游戏里浅色=不可执行）过滤自动挑选、禁止派遣不可执行任务；任务页任务板区域逐行显示可执行/不可执行 | `6BB6B153` |
| 1.3.50 | 修任务板行名读取（名字在 10+4i，之前多读1位读到等级）+ 严格按 MCP request_addon_list_row：用 renderer Text 节点读行文本、GetItemDisabledState 判可执行、SelectItem+DispatchItemEvent 选行；分类列颜色统一；选用=设为派遣目标并加清除；已完成/不可执行行显示为暗色加标记 | `A5ECC739` |
| 1.3.51 | 派遣页显示该任务建议上场的 4 人（职业/种族/吉兆最优解）+ 合计与需求 + 达成数 | `74EF4DAF` |
| 1.3.52 | 自动编队：派遣选中任务后按最优 4 人读写 GcArmyMemberList 队员列表的 IsChecked/SetChecked（Flags bit18）自动勾选，设置页可开关 | `A330CE37` |
| 1.3.53 | 派遣区加「自动编队」按钮：按选用任务（未选用则按任务板选中行）算最优 4 人并直接改选编队界面的勾选，显示合计/需求/达成 | `31C03FA2` |
| 1.3.54 | 修自动编队找不到队员列表：组件节点 Type 实机是 1002/1003/1004，不是枚举 NodeType.Component(10000)，改为按 >=1000 判断；失败时打印节点扫描结果 | `9162486B` |
| 1.3.55 | 自动编队改用 SquadronPlanner 同款做法：GcArmyExpedition 回调13开名单、GcArmyMemberList 回调(11,行号)逐行切换、读完 AtkValue state 位确认；一行一tick，派遣会等编队完成再点开始 | `A22E12A2` |
| 1.3.56 | 任务板行改成读整行所有文本再匹配任务名（之前只读第一个文本框，拿到的是等级）；派遣找行、自动挑选、选中核对、界面列表全部统一用新匹配 | `1FC0E718` |
| 1.3.57 | 派遣先切任务板分类页签（简单/普通/特殊）：读 AgentGcArmyExpedition.SelectedTab 判断、点页签按钮切换；自动挑选挑不到会换页签重试 | `1EC67A6F` |
| 1.3.58 | 修两处：①分类页签是 RadioButton，TryClickButtonByText 只认 Button 所以切不了页签；②任务开始后游戏会关任务板，模块误判「板没了」又去重开——现在只在 OpenBoard 阶段才开板，且 Dispatch/Confirm 阶段先查任务是否已开始 | `44DDE80E` |
| 1.3.59 | 界面整理：去掉顶部多余的「求解最佳分配」按钮和两段说明文字/打开游戏任务窗口按钮；所有小标题从暗色 Accent 改成亮色；自动派遣目标行加 AlignTextToFramePadding 修正偏移 | `704DD1F4` |
| 1.3.60 | 切页签改成按位置：收集所有 RadioButton 按屏幕X从左到右排序，第0/1/2个=简单/普通/特殊（RadioButton 的 ButtonTextNode 读不到文字，之前靠文字匹配永远失败） | `F134B411` |
| 1.3.61 | 派遣区新增「清除本周记录」按钮：清掉每个任务每周一次 + 特殊任务每周一个的模块侧记录（手动做过/手动终止后用它对账） | `572835B8` |
| 1.3.62 | 补齐派遣区「清除本周记录」按钮（上一版补丁中途失败没写进文件） | `CF595C30` |
| 1.3.63 | 自动挑选改为以游戏自己的可执行状态为准（MissionInfo.Available，实测终止的任务仍=1），模块的「本周已完成」只做界面标记不再参与过滤，避免手动终止的任务被永久排除 | `534DB6A3` |
| 1.3.64 | 任务「本周已完成」改为直接读游戏状态：MissionInfo.Available==0 就是本周已完成（实机验证：搜索失踪人员/与同盟军的联合演习都=0，没做的=1）；模块自己的记录只在任务板没开时兜底 | `AF6BDD24` |
| 1.3.65 | 成就页修复：①达成判定改为「游戏 IsComplete 或 进度已达目标次数」，不再把已达标的显示成未完成；②表格列宽与对齐重做（成就190/目标自适应/进度190/状态76），进度显示 current/target | `20821A32` |
| 1.3.66 | 全面审查后的修复：①确认框归属闸门（训练/面试/派遣不再抢同一个SelectYesno）②OnStart/OnStop复位所有自动化运行态 ③面试必须面板在场+数据就绪才回答，否则等 ④派遣校验只认RowId或任务名，等级相同不再放行 ⑤编队加25秒超时与重开名单上限，StopAutoDispatch清编队态并保留失败原因 ⑥节点树递归加深度上限、文本读取判空StringPtr（栈溢出/AV不可捕获）⑦ResetSettings补AutoFormation并清内存态 ⑧配置列表字段null归一化 ⑨能力上限滑条无效区间夹到120 ⑩三个自动化入口要求数据就绪 | `C9EE1F65` |
| 1.3.67 | 回归修复：①选拔校验去掉无依据的 RowId 上界（只保留能对上任务表）②停止后界面显示上次结果/失败原因 ③面试归属改用「最近5秒见过志愿书面板」（确认框弹出时面板可能已隐藏，硬要求可见会让面试失效）④训练自己两条确认路径也走闸门 ⑤停止时清编队提示 ⑥撤销上限滑条逐帧夹取（与拖动打架） | `9DBC232C` |
| 1.3.68 | 修两个遗留项并保护自动训练/派遣：①自动挑选不再写 config（TargetMission 支持运行期自动挑选任务），「清除目标→自动挑选」这条路径现在真的可达 ②Show() 兜底限次（训练/派遣各只在第3、6次补发，24秒打不开就以明确状态停止）③训练开始成功后收尾 autoTraining，避免继续跑又去重开窗口 ④硬失败判定加「确实没在训练」前置条件 | `E85F0004` |
| 1.3.69 | 修「派遣成功却显示卡住」：点完任务开始后 CurrentExpedition 是服务器同步的会滞后十几秒，模块等不到就判失败。新增 12~15 秒宽限期，宽限期内继续等；宽限到期后若任务板已关闭则按「已开始」收尾（失败时游戏不会关板） | `D265E8BE` |
| 1.3.70 | 自动派遣新增「练级模式」开关：开启后同等达成数的前提下优先把未满级（<60）队员编入队伍（每人 +10 万权重，仍远低于多达成一项的 100 万，不会为练级牺牲成功率）；派遣页建议阵容会标注「练级：N 人未满级」 | `E6D02ED0` |
| 1.3.71 | 兼容黑涡团/恒辉队：①分队副X士 NPC 按军队区分（牙士1016924/漩士1016986/耀士1016987 等 6 个），会议板 2007150/2007151/2007152 三个，都改成多 ID 匹配 + 名字兜底（会议板/分队副）②面试页在非双蛇党时提示内置志愿兵名单不适用（自动面试仍可用，种族/吉兆评分降级） | `A5713C7D` |
| 1.3.72 | 按玩家所属军队选对象，不再穷举：读 PlayerState.GrandCompany（1=黑涡团 2=双蛇党 3=恒辉队），军队专属的会议板/分队副X士 BaseId 排在最前，其余仍作兜底（名字匹配保留）；概览页显示所属军队，reload 日志带上军队 | `CD605A25` |
| 1.3.73 | 卸载路径加固：OnStopping 回调（取消 Draw / 取消 framework 订阅）和 OnStop 全部 try/catch + 空引用保护。排查发现一次 0x12345679 崩溃是「托管未处理异常跑在线程池后台任务上」，而模块本体没有任何 async 代码；唯一与卸载相关且只有本模块用到的入口是 OmenTools.FrameworkManager.Unreg，故在此兜住异常，避免卸载时把游戏进程带走 | `489AAE1D` |

> 具体哈希以 `TreeHouseModules.json` 为准。

---

## 五、资料清单（你提供 + 工作中确认需要）

### 5.1 你直接提供过的

| 类别 | 链接 | 用途 / 结论 |
|---|---|---|
| 参考插件 | https://github.com/KayrozDbs/KaySquadron | GC 分队优化器，909 行。借鉴思路，修正其 10 处问题（硬编码 400、成功率、内存偏移等） |
| 游戏机制 | https://ff14.huijiwiki.com/wiki/冒险者分队 | 训练课程数值、能力上限 200/280/400、吉兆、任务分类、攻略任务 |
| Omni 核心 | https://github.com/YouShux/OmniToolbox.Common | 模块基类、本地化、主题、控件、命令目录、契约校验 |
| Omni 在线模块 | https://github.com/YouShux/OmniToolbox.TreeHouseOnline | **模块契约权威文档**（API 1、接入流程、清单格式、生命周期） |
| Omni 公开模块 | https://github.com/YouShux/OmniToolbox.TreePublic | 真实模块写法参考（`DrawSettings`、`OnStart`、Hook 注册） |
| Omni MCP | https://github.com/YouShux/DalamudMCP | 与本次模块开发无关（工具链） |
| 结构体 | https://github.com/aers/FFXIVClientStructs | `GcArmyManager` / `GcArmyMember` / `AtkUnitBase` 等权威定义 |
| 插件框架 | https://github.com/goatcorp/Dalamud | `UiBuilder`、服务注入、Addon 生命周期、日志 |
| 工具库 | https://github.com/NightmareXIV/ECommons | `TaskManager`、`Splinter`、IPC 等高层封装（本模块未依赖） |
| EXD 浏览器 | https://github.com/AtmoOmen/EXDViewer | **Rust 工程**（`Cargo.toml`/`viewer`），与 Omni 模块无关；查表改用 Lumina 直读 |
| 本地目录 | `D:\Downloads\IC遗产` | 外挂源码。**仅参考其只读数据获取手法**（`AtkUnitBase` / `AtkValues` 读取、`ObjectTable` 遍历）；补丁、发包、雷达、伪造掉线提示等一律未采用 |

### 5.2 工作中确认需要补充的

| 链接 | 用途 |
|---|---|
| https://github.com/YouShux/TreeTools | `FeatureLifetime`（`OnStopping` / `Add` 登记释放） |
| https://github.com/YouShux/TreeToolKit | `Fonts.GetUIFont()`（旧 `OmniFonts` 已废） |
| https://github.com/YouShux/OmniToolbox.Localizations | 官方公共词条；UI 文案来源 |
| `D:\FF14\最终幻想XIV\game\sqpack` | 用 Lumina 直读 exd，核对吉兆/任务/训练/进度 |

### 5.3 读 exd 的最小示例

```csharp
// 临时工程引用 Lumina.dll + Lumina.Excel.dll
using var data = new Lumina.GameData(
    @"D:\FF14\最终幻想XIV\game\sqpack",
    new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });

var sheet = data.Excel.GetSheet<GcArmyExpeditionTrait>();
foreach (var row in sheet)
    Console.WriteLine($"[{row.RowId}] '{row.Unknown0}' {row.Unknown1},{row.Unknown2},…");
```

---

## 六、模块当前能力与已知取舍

| 页签 | 内容 | 取舍 |
|---|---|---|
| 概览 | 队员姓名/职业/等级/状态/基础值/吉兆、能力分配与上限、特殊外观「★特殊」标注 | 基础值为公式推算（已验证 5 例） |
| 训练 | 选任务 → 穷举 20 点步长分配 → 4 人组合 → 今日课程顺序 → **全自动训练**（自动开训练界面+选课程+确认） | 课程只给方向；达上限后的扣减由游戏决定 |
| 任务 | 需求、军票、经验、达成 x/3、缺口 | 不显示百分比（字段不可用）；需求受 6 变体影响 |
| 面试 | 按种族/性别/特殊外观筛选 + 60 名志愿兵网格勾选**构筑目标队伍**；现有成员锁定保留；**全自动面试**（自动开志愿书面板+按目标录取/拒绝+满员自动替换） | 职业可后天改，故不作筛选维度 |
| 吉兆 | 各队员已有吉兆 + 选「目标吉兆」，命中自动锁定 | 吉兆是队员属性，非候选属性 |
| 成就 | 分队相关成就实时进度（x/y 次数） | `RequestAchievementProgress` 读取 |
| 设置 | 重新读取、贴靠、任务参数索引、上限覆盖、基础值校正 | 从卡片移入，避免卡片臃肿 |

入口：卡片 `[打开界面]/[关闭窗口]`、启用时自动弹窗。

---

## 七、遗留事项

1. **训练格子顺序实机验证**（最高优先）
   训练窗口已确认是 `GcArmyTraining` 的 3×3 图标格；顺序按「体/心/战 → 体心/体战/心战 → 综合」推断，需要实机确认一次。日志会写出每个按钮的 id 与坐标（`[DIAG] #n id=… pos=(x,y)`），点错课程时发回来即可调整映射。
2. **满员替换选择菜单的条目文案**：`FindReplaceableMemberIndex` 按未锁定成员名 Contains 匹配，条目是否带职业/等级后缀未确认。
3. **自动面试「面试」按钮**：已按实机 AtkValues[15]（「面试」）读取，文本匹配失败时会递归找按钮子节点文本。
4. **吉兆表 `GcArmyExpeditionTrait` 后 5 字节语义**未完全确定（假设为强化档），若游戏内显示与区间不符需回查。
5. **任务需求档位校准**：拿游戏内任务面板数值对照「任务参数索引」0–5，确定正确档位。
6. **成就进度读取实机复核**：`RequestAchievementProgress` 回传字段与游戏内显示是否一致待确认。
7. **自动派遣 / 结算实机校准**（1.3.0 新增）：任务行选中与「出发」按钮文案未实机核对，日志 `[DIAG]` 会写出任务板全部按钮与 AtkValues。
8. **发布**：按仓库 `docs/workflow.md` 流程，先本地实测 → 抬版本 → 提交推送；当前工作区改动未提交。

---

## 八、交接提醒

- 判断 Omni API 一律以 `installedPlugins\OmniToolbox\1.2.1.6` 的程序集为准，**不要**参考 `_gh_modules` 下的旧 clone 或桌面的旧解包。
- 模块属性自查清单：`[ModuleApiVersion(1)]` → `: OmniModuleBase` → `Localization`（含 Title/Description）→ **`HasSettings`** → `config` 字段 → 无 `OnEnable/OnDisable/OnDispose`。
- 排查"界面里什么都没有"时，先确认 `HasSettings`，再看日志有没有 `window draw failed`，最后才怀疑布局尺寸。
- 游戏侧数据优先直读 exd 核对，不要凭 wiki 数值反推结构体字段。
- **本模块现在是全自动方向**：可代点菜单/按钮、自动开界面、自动解雇替换。改自动流程时，菜单项一律用 `FireCallbackInt`，不要退回 `button->Click()`；新加的自动步骤记得接进 `FrameworkManager.Reg` 的后台 tick（`StepAutoTrain`/`StepAutoRecruit`/`MonitorTargetTrait`/`PollAchievementProgress`）。
- 自动流程的文案（课程关键词、替换条目、面试按钮）是**推断的**，卡住时日志会写 `[DIAG]`，优先拿日志校准而不是猜结构体偏移。
