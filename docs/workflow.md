# 维护工作流程与参考资料

维护者用。前半是「怎么干活」，后半是「干活时要查的东西」。
待修的已知问题不在这里，见 [`maintenance.md`](./maintenance.md)。

---

# 第一部分 · 工作流程

## 0. 前置约定

| 项 | 约定 |
|---|---|
| 分支 | 只有 `main`，直接在 `main` 上工作 |
| 提交身份 | `LKami9 <61573959+LKami9@users.noreply.github.com>`（仓库级已配好） |
| 换行符 | **只用 LF**。CRLF 会让下载后的哈希对不上，宿主直接拒载 |
| 编码 | UTF-8，无 BOM |
| 本地输出 | `local/`，已进 `.gitignore`，绝不提交 |

身份用错会导致提交算到别人名下（本项目出过一次，见 §5）。提交前可自查：

```bash
git config user.email   # 应输出 61573959+LKami9@users.noreply.github.com
```

## 1. 日常改动循环

```
① 生成本地版  →  ② 手工部署  →  ③ 实机实测  →  ④ 用户确认「可以了」
                                                        ↓
⑧ Omni 刷新验证  ←  ⑦ 推送 + CI  ←  ⑥ 抬版本 + 重算哈希  ←  ⑤ 同步回 Modules/
```

**硬规则：没到第 ④ 步，绝不碰 `Modules/`。**

原因：`Modules/` 里的文件直接对应线上清单的哈希，一旦 commit 并推送，所有已安装用户会在下次检查更新时拿到它。本地版是唯一的缓冲。

### ① 生成本地版

```bash
python tools/make_local.py LKami9TitleHelper
# 或一次全部
python tools/make_local.py --all
```

输出到 `local/LKami9TitleHelperLocal.cs`。改名规则见 §2。

### ② 手工部署

把 `local/<Name>Local.cs` 复制到 Omni 的本地模块目录，在「树树妙妙屋」里启用。

脚本支持自动复制，指定路径即可：

```bash
python tools/make_local.py LKami9TitleHelper --deploy "D:/路径/到/Omni本地模块目录"
```

### ③ 实机实测

重点是这几类问题，只有装上才看得见：

- 类型/命名空间写错 → 编译失败，模块装不上
- 主题是否跟随宿主明暗切换
- 停用再启用是否正常（资源有没有残留）
- 短命令是否和别的插件撞
- 涉及 IPC 的功能在缺少接口时是否优雅降级，而不是报错或静默失效

### ④ 等确认

拿到明确的「可以了」才进入下一步。

### ⑤ 同步回 Modules/

把本地版的改动**反向合并**回原文件。注意本地版是生成物，不要直接改名覆盖——`local/` 里的文件带着 `Local` 后缀和「（本地）」标题，必须手工剔除这些痕迹。

### ⑥ 抬版本 + 重算哈希

```bash
python tools/verify_manifest.py
```

哈希不一致时脚本会打印正确的值：

```
错误：[3] LKami9FolkloreBooks: Sha256 不一致 —— 清单 XXXX，实际 YYYY
      修复：把清单里的 Sha256 改成 YYYY，并递增 Version
```

两件事**必须都做**：改 `Sha256`，并且抬 `Version`。只改哈希不抬版本，已装用户永远收不到更新，而 CI 是绿的。

### ⑦ 推送

```bash
git add -A && git commit -m "fix(秘录助手): 2.2.1 — 修正某某"
git push
```

CI 会跑 `tools/verify_manifest.py`，应全绿。

### ⑧ 回到 Omni 验证

刷新在线仓库，装/更新一次。涉及 Hook、IPC、反射改动的模块建议实际跑一遍功能，别只看能装上。

## 2. 本地版命名与隔离原理

Omni 用**类型名**（`InternalName`）作为模块身份。同名就是同一个模块：抢同一份配置、同一个启用状态，装上直接冲突。所以**类名必须改**。

其余不必改。`tools/make_local.py` 默认只动两处：

| 改什么 | 在线版 | 本地版 | 必须吗 |
|---|---|---|---|
| 类名 / InternalName | `LKami9TitleHelper` | `LKami9TitleHelperLocal` | **必须**，否则宿主视为同一模块 |
| 标题词条 | `LKami9称号助手` | `LKami9称号助手（本地）` | 不必，但模块列表里能一眼分辨 |
| 短命令 | `/L9CHH` | `/L9CHH`（不变） | 不必，且**不该改** |

**短命令为什么保持原样**：命令只是运行时注册的入口，和模块身份无关。保持一致才能测到真命令——否则测的是 `/L9CHHLocal`，和用户实际敲的不是同一个东西。

代价是**两个版本不能同时启用**。都启用时两边都会 `AddHandler("/L9CHH", ...)`，后注册的失败，谁抢到不确定。如果线上版抢到了，敲 `/L9CHH` 跑的是线上代码，你会误以为本地改动没生效。所以测试前先停用线上版。

真要并行对比两个版本，生成时加 `--rename-commands`，给短命令也加后缀。

类名一改，`OmniCommandCatalog.FormatModule(nameof(...))` 生成的宿主路由会自动跟着变，不需要额外处理。

**已知副作用**：本地版有独立配置，所以你原来的收藏、预设、已记录的服务器都不会带过去，测试时要重新配。这既是代价也是保护——测坏了不污染线上配置。

**后缀选择**：默认 `Local`。它只影响类名和标题，不影响命令，所以选长一点没有副作用。

## 3. 发版 checklist

逐条过，别跳：

- [ ] 本地版实测通过，用户已确认
- [ ] 改动已同步回 `Modules/`（无 `Local` 后缀残留、无「（本地）」标题残留）
- [ ] `Version` 已递增
- [ ] `python tools/verify_manifest.py` 本地全绿
- [ ] 文件是 LF 换行
- [ ] `[ModuleApiVersion(1)]` 仍在，类名仍等于 `InternalName`
- [ ] 若改了对外的能力/命令，同步更新 `docs/<InternalName>.md`
- [ ] 若是新增模块：README 模块表、`docs/`、`TreeHouseModules.json` 三处一起加
- [ ] push 后 CI 绿
- [ ] Omni 里刷新仓库并实测

## 4. 提交信息规范

沿用现有风格，`type(模块中文名): 版本 — 说明`：

```
feat(幻卡包助手): 2.0.2 — 新增自动开包开关
fix(本地好友列表): 1.12.1 — 修正跨服同屏检测
style(本地好友列表): 菜单前缀改为单个 L
chore(本地好友列表): 去掉设置面板底部的版本号诊断文本
ci: 校验清单哈希与文件一致
docs: 补齐各模块说明文档
```

`type` 取值：`feat` / `fix` / `style` / `chore` / `docs` / `ci`。破坏性改动加 `!`（如 `feat!:`，历史上迁移到 API 1 时用过）。

## 5. 历史改写与回滚

本项目做过一次全量身份规范化（39 个提交的 author + committer 统一为 `LKami9`），用的是内置 `filter-branch`（本机没装 `git filter-repo`）。

**改之前必须打备份**：

```bash
git bundle create ../repo-before-rewrite.bundle --all
```

**回滚**：

```bash
git fetch ../repo-before-rewrite.bundle 'refs/heads/*:refs/heads/backup/*'
```

**其他机器上的 clone 会失联**，需要 `git fetch && git reset --hard origin/main`。

改写历史对已安装用户**无影响**：清单里的 `File` 是相对路径、`RepositoryURL` 指向仓库根，不 pin commit SHA。

## 6. 出问题时的止损顺序

1. 先判断是「装不上」还是「装上了但不对」
2. 装不上 → 大概率编译错误，本地预编译/实测能提前发现
3. 装上了但不对 → 看模块设置页的状态行、看 Dalamud 日志里的模块前缀（如 `[幻化助手]`）
4. 需要临时回退 → 把清单里对应模块的 `Version` 降回上一版**不会**触发降级安装，正确做法是修好再发一个更高版本
5. 紧急止血 → 从 `TreeHouseModules.json` 的 `Modules` 数组里移除该模块，用户下次刷新后不再看到它

---

# 第二部分 · 参考资料

## A. 模块契约（在线模块 API 1）

### 必备声明

```csharp
[ModuleApiVersion(1)]
public sealed class MyModule : OmniModuleBase
{
    public override ModuleInfo Info { get; } = new() { ... };
    public override ModuleLocalization Localization { get; } = ModuleLocalization.Create(source, translations);
    private Settings config = new();   // 成员名必须是 config
    private sealed class Settings { ... }
}
```

硬性要求：

| 要求 | 说明 |
|---|---|
| 类必须 `public` | `internal` 会导致宿主找不到（历史上踩过，见 `268b9de`） |
| 类型名 = `InternalName` = 文件名 | 三者必须完全一致 |
| 一个文件一个可实例化模块 | `.cs` 模式下按文件独立编译，helper 必须放同一文件 |
| 公共无参构造 | 外部模块需要 |
| `[ModuleApiVersion(1)]` | 与清单 `ApiVersion` 一致 |
| 配置成员名 `config` | 宿主按这个名绑定 |

### 生命周期

```csharp
public override void OnStart(FeatureLifetime activation)   // 每次启用都调用，拿到新的 activation
protected override void OnStop()                            // 停用
protected override void OnDestroy()                         // 实例最终释放
```

**构造函数只准备元数据和普通状态**——不订阅事件、不建 Hook、不起后台任务、不保存配置引用。

接入资源与解绑：

| 资源 | 登记方式 |
|---|---|
| 事件 | `activation.OnStopping(() => x.Event -= handler)` |
| `IDisposable` | `activation.Add(resource)` |
| `IAsyncDisposable` | `activation.AddAsync(resource.DisposeAsync)` |
| 必须完成的异步初始化 | `activation.TrackStartup(task)` |
| 持续任务 | `Track` / `RunBackground`，并响应 `activation.CancellationToken` |
| 分步队列 `TaskHelper` | 创建后立即 `activation.Add(helper)` |

**停用顺序由宿主保证**：关入口 → 等任务退出 → `OnStop()` → 释放本次启用的资源。所以 `OnStop()` 里不要再等自己停用，也不要同步阻塞异步操作。

**普通启停复用同一个实例**，每次启用都是新的 `FeatureLifetime`，因此 `OnStart` 里必须重置本次启用的状态（挂起标记、计时器、动画帧等）。

主线程约束：游戏对象与原生 UI 操作必须在框架线程。大量初始化用 `FrameworkWorkScheduler.RunAsync(items, op, activation.CancellationToken)` 分帧；纯文件解析和计算可以丢后台。

## B. 清单 `TreeHouseModules.json`（Schema 1）

```jsonc
{
  "SchemaVersion": 1,
  "Modules": [
    {
      "InternalName": "LKami9TitleHelper",     // = 类型名 = 文件名
      "Author": "LKami9",                       // 必填非空
      "RepositoryURL": "https://github.com/LKami9/LKami9-zhushou-heji",
      "Version": "3.0.1",                       // 模块自身版本
      "ApiVersion": 1,                          // 契约版本，必须是 1
      "MinimumOmniVersion": "1.1.8.2",          // 最低宿主版本
      "File": "Modules/LKami9TitleHelper.cs",   // 相对仓库根
      "Sha256": "64351AC0F490DC0FF8FDE75C6FA50D0BFE6EE9F8164BF1D2FBE3C0B325B6B806",
      "Localization": {
        "Source": { "Title": "LKami9称号助手", "Description": "..." }
      }
    }
  ]
}
```

三个版本号不要混：

| 字段 | 含义 | 什么时候动 |
|---|---|---|
| `ApiVersion` | 模块契约版本 | 固定 `1` |
| `Version` | 模块自身版本 | **每次改文件都抬** |
| `MinimumOmniVersion` | 最低宿主版本 | 用到更高版本接口时抬 |

`Localization.Source` 的 `Title`、`Description` 必须非空。`Localization.Translations` 可省略，语言键限 `English` / `Japanese` / `German` / `French`。

`Sha256` 对应的是**最终文件字节**：换行、编码、甚至重新保存都可能变。改完一律重算，别手抄。

## C. 本地化

- `ModuleLocalization.Create(source, translations)`，`source` 用**简体中文**
- 模块内取词：`OmniLoc.Get(this, key)`；公共控件的固定文字：`OmniLoc.Get(key)`
- `Info.Commands` 里引用的说明键必须在模块词条中存在，否则报错
- **作者只维护简体**，繁体由宿主自动生成并校验完整
- 英文/日/德/法可缺省；未填写完整时该语言下模块入口不可用，显示「尚未翻译」，设置与命令入口暂停，切回支持的语言后按原启用意愿恢复
- 查询严格按所选语言，缺项或空译文会明确报错，**不会**回退到简体

用户可见文字一律不许硬编码。包括：窗口标题、按钮、提示、通知、命令说明、状态行。

## D. 配置

```csharp
private Settings config = new();

private sealed class Settings
{
    public int ConfigVersion { get; set; }   // 结构版本，用于一次性迁移
    public bool SomeFlag { get; set; } = true;
}
```

规则：

- `Settings` 必须是模块内的**嵌套类**（宿主靠 `FindConfigMember` 找 `config` 成员）
- 成员名必须是 `config`
- **已发布的 JSON 键不能改名**，用户配置是按属性名反序列化的
- **不能替换 `config` 对象**——宿主持有它的引用，换掉会导致设置存不上。重置要逐字段赋默认值
- `DrawSettings()` 仅在实际变更时返回 `true`，宿主据此保存
- `ResetSettings()` 无实际变更时必须返回 `false`
- `TryHandleCommand` 返回 `true` 只表示命令已处理，不会自动保存配置

### 迁移模式

结构要变时用 `ConfigVersion` 递进，**在 `OnStart` 里调用**（不是构造函数）：

```csharp
private void MigrateConfig()
{
    if (this.config.ConfigVersion >= 2) return;
    if (this.config.ConfigVersion < 1) { /* 补默认值 */ }
    if (this.config.ConfigVersion < 2) { /* 改语义 */ }
    this.config.ConfigVersion = 2;
}
```

本仓库现状：秘录助手 v1、找茬 v6、称号助手 v5 已实现；幻化助手与幻卡包尚未引入。

## E. 命令

### 声明

```csharp
Commands =
[
    new("CmdGo", OmniCommandCatalog.FormatModule(nameof(MyModule), "GO")),
]
```

`FormatModule` 生成宿主统一路由的 `/omni <模块> <子命令>`。键（如 `CmdGo`）只是词条索引。

**空命令列表用 `[]` 而不是 `null`**——宿主会遍历它（秘录助手注释里明确记了这条）。

### 短命令

```csharp
private const string ShortCommand = "/L9XX";
private ICommandManager shortCommandManager;

private void RegisterShortCommand()
{
    this.shortCommandManager =
        DalamudServices.PluginInterface.GetService(typeof(ICommandManager)) as ICommandManager;
    if (this.shortCommandManager == null) { /* 落可见状态 */ return; }

    this.shortCommandRegistered = this.shortCommandManager.AddHandler(
        ShortCommand, new CommandInfo(this.OnShortCommand) { HelpMessage = OmniLoc.Get(this, "CommandHelp") });
}
```

要点：

- 用 `GetService(typeof(ICommandManager))`，**不要**在 `OnStart` 里 `Create<T>`（会死锁，历史事故见 `b74e0dd`）
- 注册前检查是否已被占用，注册后必须能在停用时干净移除
- `OnShortCommand` 通常直接转给 `TryHandleCommand`，让 `/omni` 和短命令共用同一套解析
- 注意：`AddHandler` 成功后要记录一个 `bool`，避免重复注册和重复移除

## F. 公共界面组件

优先用 `OmniControls`，让配置界面跟随宿主主题：

```csharp
using OmniToolbox.UI.Controls;
using OmniToolbox.UI.Theme;

OmniControls.SmallButton(text, disabled);
OmniControls.Checkbox(text, ref value);
OmniControls.Combo(...)   // 配 using 管理作用域，或 BeginCombo 成功后手动 EndCombo
```

只有公共组件确实没有的能力，才用 `ThemeTokens` 手工取色做最小适配。**手工适配 ≠ 用公共组件**——前者不随主题切换自动更新圆角、边框、悬停等细节。

本仓库现状（`OmniControls.` 使用次数）：本地好友列表 57、称号助手 21、找茬 16、秘录 7，其余四个模块为 0。

## G. IPC 接口

### 通用约定

```csharp
var sub = DalamudServices.PluginInterface.GetIpcSubscriber<uint, Task<string>>("OmniToolbox.XXX");
if (!sub.HasFunction) { /* 降级 */ return; }
var json = await sub.InvokeFunc(arg).ConfigureAwait(false);
```

- 返回 `Task<string>`（JSON），用 `await`，**不要同步等待**——数据在 Framework 线程处理
- 调用前必须检查 `HasFunction`
- 返回字段：`schemaVersion`（当前 1）、`available`、`error`、`accepted`（仅操作类）、`operationID`（长流程）
- 长流程：`accepted=true` 后用 `GetOperation(operationID)` 查、`Cancel(operationID)` 取消。取消不能撤销已经发生的游戏操作
- 操作状态：`Running` / `Succeeded` / `Failed` / `Cancelled` / `Unconfirmed`。`Unconfirmed` 表示「结束了但结果不可知」
- 每个服务保留最近 128 次请求，插件重载后清空
- 通知（先订阅再查初始状态）：`OmniToolbox.Module.StateChanged`、`OmniToolbox.Inventory.Changed`、`OmniToolbox.Operation.Changed`

### 本项目实际用到的

| 接口 | 签名 | 用于 | 版本 |
|---|---|---|---|
| `OmniToolbox.UI.OpenItemInformation` | `uint -> Task<string>` | 秘录助手：点材料名打开物品信息窗 | **1.1.9+** |
| `OmniToolbox.Inventory.GetItem` | `uint, string, ulong, bool -> Task<string>` | 秘录助手：查持有量（含鞍囊/雇员/收藏柜/部队箱） | — |
| `OmniToolbox.AutoStore.StartRetrieve` | `uint, int, bool?, string, ulong -> Task<string>` | 秘录助手：一键取回书 | — |

调用示例：

```csharp
sub.InvokeFunc(itemId, "currentCharacter", 0UL, true)          // Inventory.GetItem：读缓存快照，可在后台线程
sub.InvokeFunc(itemId, 1, false, source, 0UL)                  // AutoStore.StartRetrieve
```

### 非 IPC 的耦合（尽量避免）

幻化助手通过反射读 `OmniToolbox.Common` 的嵌入资源 `OmniToolbox.Data.WikiItemSources.json` 拿物品来源。这是内部实现，不是公开契约，改动会静默失效。

### 降级写法

缺接口时不要报错、也不要静默什么都不做，正确姿势是落一个用户可见的状态：

```csharp
if (!sub.HasFunction) { this.SetStatus("StatusNoIpc", true); return; }   // 红色状态 + 明确文案
```

## H. 模块索引

| InternalName | 标题 | 类别 | 行数 | 短命令 | 设置页外入口 |
|---|---|---|---|---|---|
| `AutoLimsaOnArrival` | LKami9农村人助手 | Automation | 758 | `/L9HD` | `/omni ... GO`、`rset` |
| `LKami9ChannelWhisperGuard` | 国服频道私聊守卫 | Automation | 1802 | — | 无 |
| `LKami9FolkloreBooks` | LKami9秘录助手 | Item | 2665 | — | 无（走设置页按钮） |
| `LKami9GlamourHelper` | LKami9幻化助手 | Item | 5627 | `/L9HH` | `scan` / `open` / `window` / `close` |
| `LKami9LocalFriendList` | 本地好友列表 | Interface | 1878 | — | `open` |
| `LKami9SpotDiff` | FF14找茬 | Interface | 2102 | — | 无 |
| `LKami9TitleHelper` | LKami9称号助手 | Interface | 1554 | `/L9CHH` | `toggle` / `search` / `equip` / `random` / `detect` |
| `LKami9TriadCardPacks` | LKami9幻卡包助手 | Item | 1365 | `/L9KH` | `scan` |

合计 17,751 行。

## I. 工具

| 工具 | 用途 |
|---|---|
| `tools/verify_manifest.py` | 校验清单与文件一致：字段、`ApiVersion`、`Title`/`Description` 非空、重名、文件存在、SHA256、LF、`[ModuleApiVersion(1)]`、继承、类名匹配 |
| `tools/make_local.py` | 从 `Modules/` 生成本地测试版到 `local/`，改名隔离 |
| `.github/workflows/verify.yml` | push 与 PR 时跑 `verify_manifest.py` |

本地跑一遍就行，不必等 CI：

```bash
python tools/verify_manifest.py
```

注意：**校验脚本不编译代码**。它查的是文本层面的一致性，类型错误照样能推上去。

## J. 故障排查

| 症状 | 常见原因 | 处理 |
|---|---|---|
| 模块装不上 | 编译错误（类型、命名空间、`internal` 类） | 本地版先实测；检查 `using` 与实际类型是否匹配 |
| 装上了但界面没反应 | 模块未启用 / 语言词库不完整 / 命令入口被暂停 | 检查启用开关、语言设置 |
| 功能点了没反应 | IPC `HasFunction` 为 false（宿主版本过低） | 抬 `MinimumOmniVersion`，或加可见降级提示 |
| 已装用户收不到更新 | 改了文件但 `Version` 没抬 | 抬版本重发 |
| 提示哈希不一致、拒载 | 文件是 CRLF / 改了没重算 `Sha256` | 转 LF，重算哈希 |
| 界面不跟随主题 | 用了裸 `ImGui` 而非 `OmniControls` | 换公共组件 |
| 停用后仍有余温 | 事件没走 `activation.OnStopping`，或实例状态没在 `OnStart` 重置 | 补登解绑、补状态重置 |
| 设置存不上 | 替换了 `config` 对象，或改了已发布的 JSON 键名 | 逐字段赋值，键名只增不改 |
| `/omni` 子命令和本地版撞车 | 宿主截断了长模块名 | 换更短的后缀（`Local` → `L`） |

---

# 第三部分 · 待办

已知问题、优先级与验收标准见 [`maintenance.md`](./maintenance.md)。
其中最优先的两条：**秘录助手的 `MinimumOmniVersion` 低于实际接口需求**、**CI 不编译代码**。
