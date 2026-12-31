# 维护清单

面向维护者的清单，不面向终端用户。每条都带「证据（文件:行）→ 影响 → 验收标准」，做完勾掉即可。

**当前状态**：7 个模块 / 22,828 行 / 清单哈希全部一致 / CI 通过 / 无 TODO 残留。

---

## A. 清单契约与版本

### [x] A1. 秘录助手 `MinimumOmniVersion` 低于实际接口需求

> **已修复（2026-12-17）**：物品信息 IPC 要求 Omni 1.1.9+；2.2.1 起字体入口改为 `TreeTools.UI.Fonts`（Omni 1.2.2.x 起在线模块不再提供 `TreeToolKit` 程序集），`MinimumOmniVersion` 随之定为 `1.2.2.0`。

- **证据**：`Modules/LKami9FolkloreBooks.cs:45` 注释自述「物品信息窗走官方 IPC `OmniToolbox.UI.OpenItemInformation`（Omni 1.1.9+）」；接口常量见 `:275`，调用见 `:1259`、`:1570`。清单里该模块 `MinimumOmniVersion` 仍为 `1.1.8.2`。
- **影响**：1.1.8.2–1.1.8.x 宿主上模块照常装、照常启用，但「点击材料名打开物品信息」和「一键取回」两个功能静默失效（`:1265` 有 `HasFunction` 探测，探测不到只写 Debug 日志 + 退回复制名称）。用户看到的是「按钮点了没反应」，不是「需要升级 Omni」。
- **验收**：二选一。
  - 方案一（推荐）：`MinimumOmniVersion` 抬到 `1.1.9.0`，让老宿主在清单阶段就被拦住，提示语更明确。
  - 方案二：保持 `1.1.8.2`，但在 `Localization.Source.Description` 里写明「物品信息窗与一键取回需 Omni 1.1.9+」，并在 `DrawSettings` 里对 `openItemInfoAvailable == false` 显示一行可见提示。

> 顺带核对：全仓库只用到 4 个 Omni 接口——`UI.OpenItemInformation`、`Inventory.GetItem`、`AutoStore.StartRetrieve`（均在秘录助手）、以及幻化助手反射读的嵌入资源 `Data.WikiItemSources.json`。其余模块没有跨版本接口依赖，`1.1.8.2` 是准确的。

### [ ] A2. 其余 7 个模块的 `MinimumOmniVersion` 复核

- **证据**：全部写死 `1.1.8.2`。
- **影响**：若某模块实际只用到 1.1.8.2 的基础 API，写 1.1.8.2 是正确的；但若用了更高版本的 `OmniControls` / `ThemeTokens` 成员，会在老宿主上编译期或运行期失败。
- **验收**：逐个确认用到的 `OmniControls.*`、`OmniToolbox.UI.Theme.*` 成员在该版本已存在，把结论记在本文件里。

---

## B. 发布可靠性（最高优先级）

### [ ] B1. CI 不编译代码，只校验文本

- **证据**：`tools/verify_manifest.py` 的断言全部是文本层——必填字段、`SchemaVersion == 1`、`ApiVersion == 1`、`Localization.Source` 非空、`InternalName`/`File` 去重、SHA256、LF 换行、文件里存在 `[ModuleApiVersion(1)]` 与 `: OmniModuleBase`、类名等于 `InternalName`。**没有任何编译步骤。**
- **已发生的事故**：`git log` 显示 2026-11-21 一天内两次推送了编译不过的模块——
  - `fix(本地好友列表) PushColorType 属 Lumina 的 SeStringBuilder，编译失败导致装不上`
  - `fix(本地好友列表) Prefix 类型写错导致编译失败、模块装不上`
- **影响**：`.cs` 在线模块由宿主内存现场编译。推一个编译不过的文件上去，已安装用户会直接装不上/加载失败，而你这边 CI 是绿的。
- **验收**：推送前能捕获类型错误。落地路径见 B1a / B1b，二选一。

#### [ ] B1a. 本地预编译脚本（推荐先做）

用本机已有的 Omni/Dalamud 程序集，把 `Modules/*.cs` 逐个当独立编译单元编译一遍。

- 需要准备的引用：`OmniToolbox.Common.dll`、`TreeTools.dll`、`TreeToolKit.dll`、`Dalamud.dll`、`Lumina.dll`、`Lumina.Excel.dll`、`FFXIVClientStructs.dll`、`ImGui.NET.dll`、`ImGuiScene.dll` 等。
- 编译方式：`dotnet build` 一个临时 csproj，或直接用 `csc` / Roslyn `CSharpCompilation` 以 `LibraryImport` 方式加载引用。
- **注意**：`.cs` 模式下每个文件是独立的编译单元，必须**逐文件单独编译**，不能一次性全编（否则一个文件的 helper 名可能撞上另一个文件）。
- 验收：故意写错一个类型名，脚本报错并给出行号；改回来后通过。

#### [ ] B1b. CI 编译（后续）

CI 侧要拿到同一套引用比较麻烦。可选做法：

- 从公开的 `dalamud-distrib` 拉 Dalamud 引用包（`https://goatcorp.github.io/dalamud-distrib/latest.zip`）。
- `TreeTools` / `TreeToolKit` 是私有仓库，需确认能否公开引用；否则只能用本地的 DLL 缓存（不适合 CI，会失效）。
- 结论：**CI 编译的可行性取决于 TreeTools 能否公开引用**。在解决之前，B1a 是主力防线。

### [ ] B2. 「改了文件但没抬 Version」检测不出来

- **证据**：`tools/verify_manifest.py` 在哈希不一致时的提示是「把清单里的 Sha256 改成 ……，并递增 Version」——但它只**提示**，无法验证 Version 是否真的抬了。
- **影响**：只改哈希不抬版本，已安装用户永远收不到更新；而 CI 是绿的。
- **验收**：CI 里拿上一版清单做对比。逻辑：
  1. 取基线清单（push 用 `HEAD~1`，PR 用 `origin/${base_ref}`）；
  2. 对每个 `InternalName`，若模块文件字节变了、且 `Version` 没变 → 报错；
  3. 若模块是新增的，跳过；
  4. 若文件没变但 `Version` 抬了 → 只警告（可能是误操作）。
- **实现提示**：`git show <ref>:TreeHouseModules.json` 即可拿到历史清单，`git diff --name-only <ref> HEAD -- Modules/` 拿到变更文件。

### [ ] B3. 文档覆盖率检查

- **证据**：`docs/` 下 8 份文档与 8 个模块一一对应，但目前靠人工维护。`docs/LKami9TitleHelper.md` 仅 456 字节，明显比其他薄。
- **验收**：CI 中校验「每个清单项的 `InternalName` 都有 `docs/<InternalName>.md`」，缺失或小于 300 字节 → 警告。
- 同时补厚 `docs/LKami9TitleHelper.md`（对照同级的 `docs/LKami9SpotDiff.md` 3.7KB 的详细程度）。

### [ ] B4. README 模块表与清单一致性

- **证据**：README 手写了一张 8 模块的表，与 `TreeHouseModules.json` 是两份数据。
- **影响**：加模块时容易只改一处。
- **验收**：CI 校验 README 表格行数与清单 `Modules` 数组长度一致，且每个 `InternalName` 都出现在 README 里。

---

## C. 运行时稳健性

### [ ] C1. 私聊守卫反射失败时 fail-open（安全问题）

- **证据**：`Modules/LKami9ChannelWhisperGuard.cs` 通过深度反射接入 Omni 的国服频道私聊事件：
  - `:690` 反射 `GetNullable` 拿服务；
  - `:715-718` 反射 Dalamud 插件管理器的 **`installedPlugins` 私有字段**（含 `listField ??=` 的名称兜底）；
  - `:797` 遍历 `typeof(OmniModuleBase)` 的**非公开实例字段**找 `Delegate`；
  - `:891-906` 按属性名 `Text`/`SenderAliasID`/`SenderDisplayName`/`SenderHomeWorldName`/`SelfAliasID` 逐项探测，再 `Delegate.CreateDelegate` + `MakeGenericMethod` 挂上处理器。
- **影响**：这条链路任一环改名（Dalamud 更新、Omni 重构、字段改名）就断。断掉后守卫**静默失效**——用户以为自己在被保护，实际上没有。对一个「安全网」性质的模块来说，fail-open 比报错更危险。
- **验收**：
  1. `OnStart` 走完探测链后，若任一关键环节失败，必须落一个**用户可见**的状态（`SetStatus` 到设置页顶部，红色），文案明确写「守卫未生效，请检查 Omni/Dalamud 版本」；
  2. 每次启用时都重新探测一次（不要只在实例构造时探一次）；
  3. 在文档 `docs/LKami9ChannelWhisperGuard.md` 里写明「依赖非公开接口，Omni/Dalamud 大版本更新后需验证」。

### [ ] C2. 幻化助手读取 Omni 内部嵌入资源（非公开契约）

- **证据**：`Modules/LKami9GlamourHelper.cs:3047-3049`：
  ```csharp
  var asm = AppDomain.CurrentDomain.GetAssemblies()
      .FirstOrDefault(a => a.GetName().Name == "OmniToolbox.Common");
  using var st = asm?.GetManifestResourceStream("OmniToolbox.Data.WikiItemSources.json");
  ```
  随后 `:3058-3067` 解析其内部 JSON 结构（顶层 `sources`/`items`，元素键 `n`/`d` 短名）。
- **影响**：这是 Omni 的**内部实现细节**，不在 TreePublic 的 IPC 契约里。资源改名、结构改键、或 Omni 改为不嵌入，模块会静默丢掉「获取方式」展示（`:3052` 只写一行 Information 日志）。
- **验收**：向 Omni 作者确认是否愿意把「物品来源」纳入正式 IPC。在那之前：
  - 保持现有 null 兜底；
  - 把日志级别从 `Information` 提到 `Warning`，并在设置页加一行降级提示；
  - 在 `docs/LKami9GlamourHelper.md` 里记录这个耦合。

### [ ] C3. 部分模块缺配置迁移机制

- **已有 `ConfigVersion` + `MigrateConfig`**：`FolkloreBooks`（v1）、`SpotDiff`（v6）、`TitleHelper`（v5）。三者的 `MigrateConfig()` 都正确地在 `OnStart` 里调用（`FolkloreBooks:333`、`SpotDiff:298`、`TitleHelper:233`），符合「不在构造函数里做业务」的契约。
- **缺失**：
  - `LKami9GlamourHelper.cs:5526` 的 `Settings` 无 `ConfigVersion`，却含 `List<LKami9GlamourPreset> Presets` 这种会演进的结构（`LKami9GlamourPreset` 含 `Items`/`GlassesID`/`HairstyleID`）。
  - `LKami9TriadCardPacks.cs:1350` 的 `Settings` 无 `ConfigVersion`（字段全是标量、当前只增不改，风险低）。
- **影响**：一旦需要改预设结构（比如加染剂第三槽、改槽位编号），没有一次性迁移的落点，只能靠「反序列化成默认值」蒙混，老用户的幻化模板会悄悄坏掉。
- **验收**：幻化助手加 `ConfigVersion`（当前设为 1，不做任何改写，只占位），后续结构改动时按 case 递进。幻卡包同理，或明确记录「字段只增不改」的约定。

### [ ] C4. 找茬模块缺 `OnStop` / `OnDestroy`

- **证据**：`LKami9SpotDiff.cs:287` 有 `OnStart`，但全仓库 `grep` 不到该文件的 `OnStop` / `OnDestroy`。对比：`ChannelWhisperGuard:214`、`GlamourHelper:636`、`TriadCardPacks:256` 都有 `OnDestroy`。
- **现状评估**：`uiBuilder.Draw` 与 `framework.Update` 都通过 `activation.OnStopping` 解绑（`:292-297`），所以事件不会泄漏。`iconCache` 是 `Dictionary<uint, ISharedImmediateTexture>`（`:248`），`ISharedImmediateTexture` 由 `TextureProvider` 托管、不该自己 Dispose，所以也**不构成泄漏**。
- **真实问题**：`iconCache` 这个字典本身跨启用保留且只增不减；玩了很久的会话里会持续占用。加上没有 `OnStop`，无法在停用时清掉本次启用的运行态（`phase`/`level`/`paused` 等）。
- **验收**：加 `OnStop()`，清空本次启用的运行态（`phase = Phase.Idle`、`level = null`、`paused = false`），并按需裁剪 `iconCache`（例如超过 512 项时清空）。非阻塞项。

---

## D. 界面一致性

### [ ] D1. 四个模块完全不用 `OmniControls`，全裸 ImGui

统计 `OmniControls.` 的出现次数：

| 模块 | 次数 |
|---|---|
| `LKami9LocalFriendList` | 57 |
| `LKami9TitleHelper` | 21 |
| `LKami9SpotDiff` | 16 |
| `LKami9FolkloreBooks` | 7 |
| `LKami9GlamourHelper` | **0** |
| `LKami9TriadCardPacks` | **0** |
| `AutoLimsaOnArrival` | **0** |
| `LKami9ChannelWhisperGuard` | **0** |

- **依据**：TreeHouseOnline 文档要求「在线模块优先使用 Omni 公共组件，使配置界面跟随宿主主题……公共组件缺少所需能力时，使用宿主共享主题完成最小适配」。
- **影响**：宿主切主题时，这 4 个模块的按钮/复选框/折叠栏不会跟着变。幻化助手是界面最重的模块（5627 行、独立窗口 + 多页签 + 拖拽快捷栏），反而是 0 次——主题不一致最明显。
- **验收**：优先处理 `GlamourHelper` 和 `TriadCardPacks`（用户面积大，且 `TriadCardPacks` 只有 1365 行、改动成本低）。逐个把 `ImGui.Button` / `ImGui.Checkbox` / `ImGui.BeginCombo` 换成 `OmniControls.*`。`AutoLimsaOnArrival` 和 `ChannelWhisperGuard` 界面很简单，可放最后或明确豁免。
- **注意**：`GlamourHelper` 里已有 `BoardColor` / `PanelColor` 手动取 `ThemeTokens` 的做法（`:884`、`:890`），说明主题是「手工适配」而非「用公共组件」——这两者不等价。

### [ ] D2. 跨模块复制的主题 / UI helper 在漂移

`.cs` 单文件编译不允许跨文件共享，所以这些 helper 在每个模块里各有一份副本：

| helper | 出现在 |
|---|---|
| `PushOmniStyle` / `PushOmniWindowStyle` | FolkloreBooks、TitleHelper、GlamourHelper |
| `PanelColor` / `BoardColor`（取 `ThemeTokens`） | FolkloreBooks、TitleHelper、GlamourHelper |
| `FillCurrentWindow` | FolkloreBooks、TitleHelper、GlamourHelper |
| `Opaque` | FolkloreBooks、SpotDiff、TitleHelper |
| `RegisterShortCommand` / `UnregisterShortCommand` / `OnShortCommand` | GlamourHelper、TitleHelper、TriadCardPacks（另有 AutoLimsa 的 `RegisterSlashCommand`，命名+实现都不同） |
| `DrawThemedRule` | FolkloreBooks、TitleHelper |
| `MigrateConfig` | FolkloreBooks、SpotDiff、TitleHelper |
| 图标绘制（`DrawItemIcon` / `DrawGameIcon` / `DrawIcon` / `DrawCard`） | TriadCardPacks、GlamourHelper、SpotDiff |
| 文本换行（`DrawWrappedText` / `WrapByWidth` / `WrapFragments` / `WrappedTextColored`） | FolkloreBooks、TitleHelper |

- **影响**：Omni 改 `ThemeTokens` 的成员或命名，要改 3–4 处；漏一处就是「一个模块跟随主题、另一个不跟随」。现在 `PanelColor` 的实现已经有细微差异（`GlamourHelper:884` vs `TitleHelper:1332`），说明漂移已经开始。
- **验收**：
  - 短期：做一次「对齐巡检」——把同名 helper 逐对 diff，把差异解释清楚（是必要的模块特化，还是漏改），统一命名。
  - 长期：如果愿意上构建流程，改为源码级共享（同一份 helper `.cs` 编进各模块 DLL），见 E2。**注意**：TreeHouseOnline 文档要求 DLL 不打包宿主公共库，所以只能做「编译期源码共享」，不能发布共享运行时库。
- **另**：`AutoLimsaOnArrival` 的短命令注册逻辑（`RegisterSlashCommand`，含「命令已被占用」的检测与降级）比另外三个模块的 `RegisterShortCommand` 更完善。建议以它为准反推统一实现。

---

## E. 结构与体积

### [ ] E1. 幻化助手单文件 5627 行 / 248KB

- **证据**：`Modules/LKami9GlamourHelper.cs` = 248KB / 5627 行，是全仓库最大模块（第二是秘录助手 2665 行）。
- **构成**：内嵌 PowerShell OCR 脚本（调 Windows 自带 `Windows.Media.Ocr`，见 `:2201-2224`）、wiki 来源解析、Omni 预设同步、独立窗口多页签 UI、角色查看窗口快捷栏。
- **影响**：
  1. 宿主是**内存现场编译** `.cs`，这个体积会拖慢首次安装/启用；
  2. 改一行要动整个 248KB 文件，diff 噪音大；
  3. 单文件内区域混杂，新人（或半年后的你）上手成本高。
- **验收**（分两步，可只做第一步）：
  1. 不改结构，只把文件内的 `#region` 划清并补一段顶部导航注释（对照 `FolkloreBooks` 顶部已有的大段设计说明写法）；
  2. 若确实需要拆分，只能走 `.dll` 路线（`.cs` 模式必须单文件）。而 `.dll` 要自建构建流程，成本高，**建议暂不拆**。

### [ ] E2. 单文件模型的取舍需要写进文档

- **现状**：仓库选择 `.cs` 在线模式，8 个模块各自单文件、互相不可复用。这是为了「改完 push 就能装」的低摩擦。
- **代价**：D2 的复制粘贴、E1 的大文件。
- **验收**：在 `README.md` 或本文件里明确记录这个取舍，以及「什么时候该切 `.dll`」的判断标准（例如：单模块超 3000 行、或共享 helper 的副本超过 4 份）。

---

## F. 每次发版的固定流程

发版前逐条过一遍：

1. [ ] 改完代码，跑 `python tools/verify_manifest.py`（本地应全绿）
2. [ ] **抬 `Version`**（改文件必抬，这是 B2 要自动化掉的事）
3. [ ] 更新清单里的 `Sha256`（脚本会打印正确值）
4. [ ] 确认文件是 **LF** 换行（脚本会查；Windows 上注意 `.gitattributes`）
5. [ ] 确认 `[ModuleApiVersion(1)]` 还在、类名仍等于 `InternalName`
6. [ ] 若动到了对外能力，同步更新 `docs/<InternalName>.md`
7. [ ] push，等 CI 绿
8. [ ] 在 Omni 里刷新仓库、安装/更新一次，实机验证（尤其涉及 Hook、IPC、反射改动的模块）

---

## G. 待确认（需要你或 Omni 作者回答）

1. `TreeTools` / `TreeToolKit` 能否公开引用？决定 B1b 能否落地。
2. Omni 是否愿意把「物品来源」纳入正式 IPC？决定 C2 能否解除耦合。
3. 「国服频道私聊」事件是否可能开放公开事件或 IPC？决定 C1 的反射链条能否退休。
4. 幻化助手的预设结构近期是否还会改？决定 C3 的紧急程度。
