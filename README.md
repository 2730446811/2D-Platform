# 2D 横板平台跳跃 · 合作任务 Demo（Unity 6）

一个用 Unity 6 制作的 2D 合作动作作品展示项目：在原有单人平台跳跃玩法之上，补齐了大厅、邀请终端、房主权威联机、任务关卡、战斗、结算、设置、成就与 Windows 独立构建。

当前主流程从 `MainMenu` 开始，支持单人或 **Host + Client** 联机。联机底层使用 Netcode for GameObjects 2.14 + Unity Transport，重点是展示一局完整游戏的联机流程，而不是堆关卡数量。

## 直接运行

- 已构建版本：`Build/Windows/CoopDemo.exe`
- 启动后从主菜单选择 **开始游戏** 进入实体大厅。
- 也可把整个 `Build/Windows` 文件夹发给别人；发布时不要包含 `CoopDemo_BackUpThisFolder_ButDontShipItWithYourGame`。

用 Unity 打开工程（Unity **6000.6.8f1**）后，打开 `Assets/Scenes/MainMenu.unity` 再点 Play 即可。

> **2026-12-29 源码清理（尚未重新打包）**：已按交接与确认移除 Water 2D 交互水/镜面水（资源、脚本、Shader、菜单与落水音效；任务瀑布环境音保留）、Steamworks.NET 集成与两套自动导入后处理/重导入菜单。四项成就全部改为本地 `achievements_v2.txt`；既有 `.meta` 导入设置、Fusion Pixel 字体、UI/NPC 资源与站位保留。Runtime 与 Editor `dotnet build` 均为 0 警告 0 错误，待 Unity Ctrl+R 实测。下文涉及 Water 2D、Steam、自动导入的旧条目是当时记录，以本条为准。`Build/Windows` 及旧交付压缩包未重建，仍可能包含已删除内容。

## 操作

| 操作 | 键盘 / 鼠标 |
| --- | --- |
| 左右移动 | `A` / `D` 或 `←` / `→` |
| 跳跃 | `Space` |
| 攻击 | 鼠标左键 |
| 冲刺（可八方向） | 左 `Shift` 或右 `Shift`；配合 `WASD` 定方向 |
| 下穿单向平台 | `S` / `↓` + `Space` |
| 交互（邀请终端等） / 按住救人 | `F` |
| 使用生命药水 / 法力药水 | `H` / `G` |
| 游戏内菜单（背包/商店 · 地图 · 设置） | `Esc` 或 `B` 打开/关闭（不暂停、不锁移动） |

联机模式还支持手柄（摇杆移动、A 跳跃、X 攻击、RB 冲刺、Y 交互）。

> 任务一 P1 已通过 Unity 实测：`1` 近战 / `2` 狙击枪（先获得）、`1`/`2` 切枪、共享经验、升级三选一、A 区三波、相机锁定和清场后的通行门均正常。P2 已实测通过：`B` 商店/背包、`H` 生命药水、`G` 法力药水，血/蓝药水与个人金币由服务器维护。P3 已实测通过：长按 `V` 技能轮盘固定屏幕中央、任务台技能页（离线大厅也可打开）、金币即时持久化、史莱姆可踩同伴头顶。P4 任务一完整流程也已通过实测。升级数值可在 `Player_Network` 预制体的 `NetworkPlayer → Progression Tuning` 手调。**单人 Host 自动检查点初版已在 Unity 实测通过（当时入口为“继续游戏”）；P5 音频第一批也已实测通过（“音效没问题”）。当前已按用户最新要求改成：游戏内不再提供手动存档，自动档只在六个波次触发前后写入；主菜单提供始终可见的“存档”按钮，面板只做 Load 读取最近一次自动档。主菜单设置层被覆盖的问题已把 sortingOrder 改为 32000。新入口/规则与设置层级均待 Unity Ctrl+R 复测。P5 战斗反馈（受击/低血红边、震屏）已写入并通过 dotnet 编译，待 Unity Ctrl+R 实测。2026-12-28 12:42 已修复史莱姆骑在蝙蝠上却保持未落地判定的问题（忽略二者实体互撞，保留史莱姆互踩）；用户 m15294 确认“1号没问题”，该修复已通过实测。2026-12-28 12:50 已为所有波次生成敌人加入全局强行锁敌（`Enemy.SetGlobalAggroLock(true)`，由 `NetworkWaveDirector.forceGlobalAggro` 默认开启），Runtime/Editor dotnet 编译 0 警告 0 错误，待 Ctrl+R 实测。**

> 2026-12-28 晚更新：游戏内 `Esc` / `B` 已合并为同一套三标签菜单（背包/商店、地图、设置），旧暂停菜单不再由按键打开；主菜单的开始/存档/设置改为靠左竖排，HRY 的右边缘贴住出发触发区左边界。当前状态以 `P5_统一菜单与主菜单左列_接入与测试清单.md` 为准。22:28 的像素字体、`【F】` 交互提示、2 秒复活无敌与四向框素材轮盘见 `P5_像素字体与交互轮盘_接入与测试清单.md`，待 Ctrl+R 实测。

## 游戏流程

1. **主菜单**：`开始游戏`、`存档`、`设置` 靠左竖排。`存档` 只提供 Load 的存档面板（显示最近一次自动档摘要；无档时 Load 禁用），Load 会自动 Host 并恢复到检查点阶段；`设置` 打开音量、全屏、垂直同步选项（运行时跨场景常驻）。游戏内按 `Esc` 或 `B` 打开三标签菜单后，在“设置”标签即可修改同一套设置。
2. **大厅**：走到邀请终端按 `F`，在“多人”页联网预检后选择“当房主”或“加入”。同一台电脑验证时，客户端保持默认 `Join Address = 127.0.0.1`；两个实例一先一后连接。
3. **出发**：所有玩家进入 DropPodGate 区域并保持 3 秒，房主加载 `Mission` 场景；所有人离开则取消读秒。
4. **任务（P4 新流程，已实测）**：A 左侧出生 → 清完 A 三波并进 B → B 右侧营地持续怪潮，按 F 找右侧 NPC 对话传送到 C 左端 → C 两波怪之间用 4 块跳跃平台通过 → C 最右洞穴持续出蝙蝠，在洞内长按 F 安放炸弹 → 全队跑到 C 最左并读秒 3 秒 → 传回 B 区 NPC 面前 → 结尾演出结束后任务成功。旧 C 右侧撤离门已禁用。数值与位置都可以在 `MissionOneFlow`、`NetworkWaveDirector` 和各 `BoundsBox` / Transform 上调。
5. **结算**：P4 结尾演出后成功回大厅；全员倒下仍会失败 3 秒回大厅。结算面板显示用时、击杀和金币。
6. **回到大厅**：队伍满血复活，可以重新开一局；按 `Esc` 可返回主菜单或退出。

`Esc` 或 `B` 打开统一菜单时不暂停世界、不锁移动（只挡攻击）；旧 `SessionMenuController` 的键盘暂停入口已停用。房主离开/返回主菜单的断线处理与清除局内状态逻辑仍保留。

## 已实现内容

- **角色**：水平移动、可变跳跃高度、土狼时间与输入缓冲、八方向冲刺、近战攻击、受击无敌帧与击退、死亡与复活。
- **战斗**：蝙蝠/史莱姆索敌、近身感知、追击保留、同类避让、服务器权威伤害、受击表现同步、击杀者独享金币掉落与冲刺残影表现。
- **合作流程**：大厅实体场景、邀请终端、单人/多人页、网络预检、Host/Client 直连、全员区域门前读秒、任务撤离/失败、任务结算。
- **玩家状态**：网络玩家生成、Owner 移动/动画同步、生命值服务器裁决、倒下玩家不再被敌人选为目标、队友靠近按住 F 3 秒救起、回大厅满血复活。
- **界面**：主菜单、设置面板、邀请终端、任务结算面板、会话菜单、成就提示 Toast（UGUI + TextMeshPro）、任务中最底部居中的经验条（`SupplyHud` 运行时绘制，显示等级、当前/升级所需经验与金色进度），以及受击/低血量时屏幕边缘的红色提示。
- **设置**：主音量、音乐音量、音效音量、全屏、垂直同步，写入 `persistentDataPath/settings.json`；启动时自动加载并应用。音乐/音效两行在运行时从主音量行复制，不改 MainMenu 场景。`RuntimeSettingsOverlay` 复制主菜单设置面板到 DontDestroyOnLoad 的高层 Canvas（`sortingOrder=32000`，不超过 Canvas 的 16 位排序上限），主菜单重新进入后仍可设置；游戏内设置改由统一的 `Esc` / `B` 菜单“设置”页提供（旧会话暂停菜单入口已停用）。
- **成就**：首次击杀、2 人及以上完成、4 人完成、完成一次任务。四项成就全部写入本地 `achievements_v2.txt`，不依赖 Steam 或 Editor。
- **Steamworks.NET（已移除，2026-12-29）**：Steamworks.NET 后端、`SteamManager`、Steam 成就后端、`steam_appid.txt` 与 native DLL 已从工程移除；不再初始化 Steam，也不再调用 Steam Lobby 或 SteamUserStats。
- **构建**：`Tools ▸ Build Demo ▸ Windows x64` 或命令行 `BuildDemoWindows.Build`，按正常流程构建 Windows x64 包；不再复制 `steam_appid.txt` 或校验、打包 `steam_api64.dll`。
- **任务一 P1（已验证）**：升级池与品质权重（`UpgradeCatalog`）、全队共享经验/等级（默认升级需求 `10 + (等级-1)×5`，可调）、每人独立三选一升级与狙击枪前三次保底、近战/最大生命/移速/狙击伤害/冷却/穿透升级、1/2 切枪、服务器权威狙击枪射线与默认 2 秒升级无敌、敌人可配置 `experienceReward`（默认 1）、服务器权威波次源 `NetworkWaveDirector`（3 波/限流生成/清波计数/NetworkVariable 状态）、`UpgradeChoicePanel` 三选一 UI、`ArenaCombatFlow` 的 A 区镜头锁定/清场提示/通行门。用户已实测通过；数值入口与验证边界见工作区 `P1_接入与测试清单.md`。
- **任务一 P2（已验证）**：`NetworkPlayerSupplies` 负责个人金币、两种药水（默认价格 20，可叠到 9）、法力池（默认 100）与服务端救援计时；`SupplyHud` 是 OnGUI 占位 HUD（B 开关商店/背包，H/G 用药，不暂停、不锁移动、不提供无敌）；联机金币改为拾取者 Owner 请求入账。倒地后队友靠近按住 F 约 3 秒可救起（30% 生命 + 2 秒无敌（2026-12-28 22:28 按用户要求由 1 秒改为 2 秒）），全部倒地失败；单人玩家倒下也会在 3 秒后走失败结算。测试步骤见工作区 `P2_接入与测试清单.md`。
- **任务一 P3（已验证）**：`PlayerProfile` 在 `persistentDataPath/player_profile_v1.json` 存金币、基础属性等级（体魄/锋刃/灵泉/回响/疾步，各 5 级）与两个主动技能（裂风斩/星火坠，各 3 级）；金币在拾取/商店消费时即时入档，中途退出和直接停止 Play 都保留，任务结算不再重复发钱；局内经验/等级/三选一仍每局清零。`SkillWheelHud` 是 OnGUI 占位：Mission 中按住 V 显示四向轮盘（固定屏幕正中央），鼠标方向松 V 或点击图标释放；Lobby（包括未开房的离线大厅）靠近黄色任务板按 F 打开“任务｜技能”页购买升级，任务板物体本身不需要挂脚本。`NetworkPlayerSkills` 在服务器做蓝耗/冷却/伤害校验，开放给 Owner 档案的成长属性会立刻作用到角色。轮盘/技能页不暂停不锁移动，只拦左键攻击。史莱姆可以把另一只活史莱姆的头顶当作落脚点并继续正常跳跃移动。测试步骤见工作区 `P3_接入与测试清单.md`。
- **任务一 P4（已验证）**：`MissionOneFlow.cs` 管理 A→B→C 的完整服务器权威状态机（A 波次完成 → B 持续怪潮 → NPC 对话 → C 两波 → 平台走廊 → 洞穴持续蝙蝠 → 长按 F 放炸弹 → 全队左撤 3 秒 → 传回 B NPC 面前 → 结局演出 → 成功结算）；`NetworkWaveDirector` 扩展了持续循环刷怪、生成即索敌和可调蝙蝠追猎速度。`Tools ▸ 任务一 ▸ 搭建完整流程 (Mission 场景)` 一次性生成 A 出生点、B NPC 占位与怪潮、C 两波/平台/蝙蝠洞/左撤区，并关闭旧 C 右端撤离门、保留全灭失败。**白盒位置均为近似值，都可拖拽/Inspector 调整；调好后不要重跑菜单，否则会覆盖手动调整。** 步骤见工作区 `P4_任务一完整流程_接入与测试清单.md`。
- **单人检查点与主菜单“存档 → Load”（初版已验证；当前规则/入口改版后待复测）**：`MissionSaveSystem` 只在单人 Host 的波次触发前后写入 `persistentDataPath/mission_save_v1.json`：`EnteringA` 开场、`TravelToB`（A 清完去 B）、`EnteringB`（B 入口）、`EnteringC`（和 B NPC 对话后去 C）、`PlatformRun`（C 第一波清完）、`CaveApproach`（C 第二波清完）。保存本局时间/击杀/金币、共享等级经验、升级与候选、狙击枪/武器槽、个人金币、药水与法力。**游戏内不提供任何手动存档**（背包已移除存档区）；ESC 返回主菜单/退出不再补档，战斗或波次中退出会回到上一个自动检查点。主菜单始终显示运行时生成的“存档”按钮（旧“继续游戏”按钮已删除）；面板只展示最近一次自动档并提供 **Load**（无档时禁用），不提供手动存档、删除或覆盖。`MainMenuController.LoadSavedGame()` 直接 `StartHost` 并通过 `NetworkSceneManager.LoadScene` 进入 Mission（不在大厅停），`MissionOneFlow` 按存档阶段、坐标与 B/C 相机恢复；`EnteringA` 固定在 A 区出生点并沿用进入场景时的相机。联机不写不删旧单人档；成功/失败结算删档；旧档中的 `BHub`/`EscapeRun` 仍可读取（标为旧版检查点）。**只支持单人 Host；不保存战斗中间、倒计时/演出中间，也不保存敌人/掉落物/箱子状态。** 接入与测试步骤见工作区 `存档_自动检查点与继续游戏_接入与测试清单.md`。
- **P5 音频第一批（已验证）**：`GameAudioDirector` 由运行时自动创建并跨场景保留，自动加载 `Assets/Resources/Audio` 音频库（第一批 33 个 WAV：4 首 BGM、2 条环境音与 27 个短音效；第三批后曾为 48 个，移除落水音效后当前为 47 个），并有 12 路音效池与 6 个程序合成提示音（第三批后其中 5 个改为外部音频优先、合成兜底）。主菜单放菜单曲，大厅森林曲+环境，任务默认地底曲+瀑布环境、任一波次活动时切战斗曲并在清场约 2.2 秒后切回，进入结尾阶段切回结局用曲。当前已接：按钮确认、跳跃/二段跳、软/重落地、冲刺、普攻、狙击枪、玩家受伤/死亡、敌人受击/死亡、金币拾取、波次开始/清场、进 C 门、爆炸、倒计时滴答、结尾提示音。设置页运行时复制出音乐/音效音量两行并立即保存。`AudioImportPostprocessor` 及重导入菜单已于 2026-12-29 移除；已有 `.meta` 导入设置保留，后续由用户自行处理资源导入设置。资源、未接线清单与验收步骤见工作区 `P5_音频与音量设置_接入与测试清单.md`。用户已实测通过并反馈“音效没问题”，后续会自行增改音效。
- **P5 体验修补（已并入统一菜单）**：`RuntimeSettingsOverlay` 在首次进入主菜单后复制现有设置面板到 `DontDestroyOnLoad` 的高层 Canvas，所有场景共用；主菜单“设置”按钮每次场景加载后重新绑定，从任务返回主菜单后不再出现入口失效/被顶掉。首轮实测发现设置层还要低于主菜单（被覆盖）：`Canvas.sortingOrder` 是 16 位有符号整数，原值 60000 会回绕，已改为 32000。原“暂停菜单里补设置按钮”的入口已被现在的三标签统一菜单取代；`SessionMenuController` 的旧键盘暂停入口停用，只保留断线回主菜单、返回主菜单和退出能力。`SupplyHud` 在 `Mission` HUD 最底部居中显示共享经验条（等级、当前/所需经验、金色填充）。当前步骤见工作区 `P5_统一菜单与主菜单左列_接入与测试清单.md`，旧步骤保留于 `P5_设置入口与经验条_接入与测试清单.md`。
- **P5 战斗反馈（代码完成，待 Unity 实测）**：新增 `Effects/CombatFeedback.cs` 统一入口。`CameraFollow` 新增震屏（`Main Camera → CameraFollow → ⑦ 震屏 Shake`，`maxShakeOffset` 默认 0.45、设 0 可关闭）；`SupplyHud` 在 Mission 屏幕边缘绘制受击红闪、低血量（≤34%）脉动红边与炸弹暖色闪光。已接本地玩家受伤/死亡（强震）、重落地（按冲击速度）、近身击杀（按距离衰减）、本地射手狙击（短震）、C 区安包成功（强震）。红边与震屏都只影响本地显示，不改变玩法判定或网络同步；传送/读档切换相机时会清掉震屏。**未做全局顿帧，未改场景/预制体。** 验收步骤见工作区 `P5_战斗反馈_接入与测试清单.md`。
- **史莱姆/蝙蝠碰撞修复（已验证）**：史莱姆不再被蝙蝠的实体碰撞体托住。`Enemy.IgnoreSlimeBatPhysicalCollision()` 在任意一方生成时建立 `Physics2D.IgnoreCollision` 忽略对，只取消史莱姆×蝙蝠的实体互撞；史莱姆踩其他史莱姆头顶、玩家与地形的碰撞都不受影响。改的是 `Enemies/Enemy.cs`、`Enemies/EnemySlime.cs`、`Enemies/EnemyBat.cs`。用户 m15294 确认“1号没问题”，已通过实测。
- **P5 全局强行锁敌（代码完成，待 Unity 复测）**：`Enemy` 新增抽象 `SetGlobalAggroLock(bool)`；`EnemySlime` / `EnemyBat` 实现后，启用期间无视视野、距离、高度差、遮挡与脱战/放弃判定，始终追最近的存活玩家；史莱姆仍受地形限制，蝙蝠仍受墙体避障约束。`NetworkWaveDirector` 新增 `forceGlobalAggro`（默认 `true`），生成所有波次的敌人后立刻调用，覆盖 A 三波、B 持续怪潮、C 两波与 C 洞穴；洞穴蝙蝠的 `relentlessBatChaseSpeed`（5.6）和回弹逻辑保持不变。可在各波次 `NetworkWaveDirector` 的 Inspector 关闭“强制全局锁敌”恢复普通索敌。步骤见工作区 `P5_全局强索敌_接入与测试清单.md`。
- **P5 音频第二批（代码完成，待 Unity 实测）**：在已验收的第一批上继续接线——本地玩家脚步（按移动速度约 2.1 步/秒、普攻/冲刺/离地时停止）、蝙蝠振翅（近/远音量不同，联机由服务器广播到所有端）、史莱姆起跳（服务器广播）、刺命中玩家、波次敌人死亡掉金币、告示牌翻页、每页对话、ESC 关闭面板、商店开/关、暂停菜单开/关。原“玩家进入水体（0.25 秒限频）”的落水声已随 Water 2D 在 2026-12-29 移除。第一批未接的升级、购买、喝药、救起、火把、破砖仍留待后续；未改场景/预制体/音频文件。Runtime + Editor `dotnet build` 均为 0 警告 0 错误，步骤见工作区 `P5_音频第二批_接入与测试清单.md`。
- **P5 音频第三批（代码完成，待 Unity 实测）**：按用户 `素材对接\音效` 做素材替换/对接，复制 43 个 WAV 到 `Assets/Resources/Audio`（第三批后共 48 个 WAV）。同一批新增外部升级出现/选择提示、经验拾取双变体、四段受击变体、狙击双变体、C4 提示、C4 急促倒计时循环；波次开始/清场、爆炸、结尾提示音改为外部优先、程序合成兜底。C4 爆炸提示改在 `EndingTeleport` 播放（不再在长按 F 成功瞬间播），`EscapeRun` 改为 C4 提示，`EscapeCountdown` 用专用循环源播 3 秒急促滴答。未接：商店购买、喝药、救起、火把、破砖等。Runtime + Editor `dotnet build` 均 0 警告 0 错误；步骤与未导入的 7 个参考/长音频见工作区 `P5_音频第三批_素材对接与测试清单.md`。
- **素材对接入口**：工作区 `素材对接/README_素材对接说明.md` 按游戏实际用途分好了 65 个中文小文件夹（`音效 / ui / 特效 / 角色 / 场景`），之后你把新音效、图片、字体放进对应文件夹，我来接入并登记。当前资源库共 48 个 WAV（第三批对接后）；未导入的 7 个参考/长音频与用途见工作区 `P5_音频第三批_素材对接与测试清单.md`，程序合成提示音仅作兜底。
- **P5 美术第一批（已导入，待 Unity Ctrl+R 看画面）**：`UiAssetSkin` 运行时铺设主菜单滚动底图、主菜单/游戏内设置整屏底图、Mission 商店背包整屏底图；LobbyRoom 生成 1.5 玩家高的 HRY 纸片 NPC（靠近 F 显示占位台词）；Mission 的 B 区占位告示牌被替换为 NPC1 11 帧循环动画，任务交互锚点不变。UI 底图与角色图已复制到 `Assets/Resources/UI`、`Assets/Resources/Characters`。`UiAssetImportPostprocessor` 曾负责 Point/无压缩/ReadWrite/Repeat 导入设置；该后处理与重导入菜单已于 2026-12-29 移除，既有 `.meta` 导入设置保留，后续由用户自行设置导入选项。`map_ui_bg` 已在新统一菜单中挂接；`hud_tab_bg` 已在 22:28 技能轮盘中挂接；`hud_frame_bg` 与两张武器技能图标仍只导入备好、未挂接；设置/商店控件未按素材像素位置重排。像素字体、交互提示、伤害飘字与轮盘框已在 22:28 批次接入（见 `P5_像素字体与交互轮盘_接入与测试清单.md`）。细节与验收步骤见工作区 `P5_美术第一批_角色与UI素材对接_接入与测试清单.md`。
- **P5 统一菜单与主菜单左列（代码完成，待 Unity Ctrl+R 实测）**：`SupplyHud` 在 Mission 和 LobbyRoom 都响应 `Esc` / `B`，打开同一套三标签 IMGUI 菜单（左上页签“背包 / 商店”“地图”“设置”，分别铺 `shop_backpack_bg` / `map_ui_bg` / `ingame_settings_bg` 整屏底图并保留原有按钮/文本）。背包页复用原商店/背包；地图页显示任务阶段与 A→B→C 路线；设置页直接读写 `GameSettingsRuntime.Service`（主音量、音乐、音效、全屏、垂直同步、恢复默认）并提供关闭、返回主菜单、退出游戏。旧 `SessionMenuController` 的键盘/手柄暂停入口停用，仍负责断线和按钮返回；`SupplyHud` 的 B/ESC 输入覆盖原暂停键。主菜单 `MainMenuSaveButton` 把 `PlayButton` / `SaveMenuButton` / `SettingsButton` 锚点统一设为左侧并竖排。`UiAssetSkin` 生成 HRY 时把其右边缘贴在 `LobbyDropPodGate` 碰撞区左边界。Runtime + Editor `dotnet build` 0 警告 0 错误；本轮未改场景、预制体、Build/Windows，背景图/页签素材此前已导入。步骤见工作区 `P5_统一菜单与主菜单左列_接入与测试清单.md`。
- **P5 像素字体与交互轮盘（代码/字体完成，待 Unity Ctrl+R 实测）**：新增 `Assets/Scripts/UI/PixelFont.cs`，运行时把 Fusion Pixel 12px Proportional SC（OFL-1.1，`Assets/Resources/Fonts/FusionPixel12.otf`）接到 IMGUI 与 TMP；`SupplyHud` 全套文字、`SkillWheelHud` 轮盘文字、`InteractionManager` 提示和 `DamageNumber` 飘字已接像素字体。交互提示文案改为全角 `【F】`。四向轮盘中央底板与四个方向槽位使用 `Assets/Resources/UI/hud_tab_bg.png` 的 9-slice 框，槽内仍是文字（空槽写“空”），悬停有暖色 tint，原来松 `V` / 点击释放逻辑未改。伤害飘字继续用原有 `DamageNumber` + `DamageNumberSpawner`，不新增经验实体；`ProgressionTuning.reviveInvincibilitySeconds` 默认由 1 改为 2，救起后服务端与客户端共享 2 秒无敌。新增 `Assets/ThirdParty/FusionPixel/LICENSE.txt` 与 `NOTICE.txt`；未改场景、预制体、Build/Windows。Runtime + Editor `dotnet build` 0 警告 0 错误；验收步骤见工作区 `P5_像素字体与交互轮盘_接入与测试清单.md`。
- **UI 散件素材（已放进 Project，可从 Project 窗口取用）**：从 `素材对接\ui` 跳过 11 张项目中已有同名图，把剩余 18 张散件复制到 `Assets/Resources/UI/Kit/`（保留 `HUD-血条与状态`、`图标-升级与成就`、`图标-武器与技能`、`图标-道具与货币`、`小地图框，到时候直接把大地图的显示截一块放这里`、`按钮`、`面板与窗口` 等原分类子目录）。这批贴图曾由 `UiAssetImportPostprocessor` 设为 Sprite（Single、100 PPU、Point、无压缩、ReadWrite）；2026-12-29 后处理与重导入菜单已移除，既有 `.meta` 导入设置保留，今后新导入或需要调整时由用户在 Inspector 自行设置。原 `Assets/Resources/UI` 根目录的 9 个底图/图标保持不变。本次没有改场景、预制体、运行时布局或 Build/Windows；用户可直接在 Project 窗口展开 `Assets/Resources/UI/Kit` 选用。

## 架构速览

- **Scenes**：`MainMenu`（入口）→ `LobbyRoom`（大厅）→ `Mission`（任务）；`Main` 是保留的原单人关卡。
- **网络**：`NetworkPlayer` 管理 Owner 控制、出生、朝向、相机、血条绑定与组队传送；`NetworkEnemy` 管理敌人的服务器权威受击、表现 RPC 和击杀者掉落；`LobbyNetworkCommands` 管理 Host/Client 启动与断线返回；场景切换统一走 `NetworkSceneManager.LoadScene`。
- **P1 成长（已验证）**：`Progression/UpgradeCatalog.cs` 是纯数据/纯随机升级池；`Progression/ProgressionTuning.cs` 是 `Player_Network` 预制体上可手调的数值表；`NetworkPlayerProgression.cs` 通过 NetworkVariable/NetworkList 同步共享等级经验、全队各自升级层数、升级候选与武器槽。`LobbyNetworkCommands` 在敌人死亡时发共享经验，在进 Mission 时重置本局进度。`NetworkWaveDirector.cs` 只在服务器生成带 `NetworkObject` 的敌人并同步波次计数/阶段，`ArenaCombatFlow` 读取其阶段控制 A 区镜头/门/提示。
- **场景流程**：`LobbyDropPodGate` 负责出发读秒，`MissionOneFlow` 负责 P4 的完整任务一阶段机与结尾结算（`MissionOneSetup` 编辑器菜单生成白盒），`MissionExtractGate` 保留全灭失败判定并关闭旧 C 右端撤离，`AreaExit` 负责旧的 A→B 分区切换；B 之后改由 `MissionOneFlow` 的 NPC 对话与左撤传送推进。单人 Host 的检查点由 `MissionSaveSystem` / `NetworkPlayerRunSave` 保存和恢复，主菜单入口为运行时生成的 `MainMenuSaveButton`，只读面板为 `MainMenuSavePanel`。
- **状态/UI**：`MissionRunTracker` 统计用时、击杀、金币；`MissionResultPanel` 展示；`SupplyHud` 处理游戏内 `Esc` / `B` 三标签统一菜单（背包/商店、地图、设置）并绘制底部经验条与受击/低血红边；`SessionMenuController` 保留断线/返回主菜单/退出，旧键盘暂停入口已停用；`SettingsPanelController` 处理主菜单 UGUI 设置；`RuntimeSettingsOverlay` 是跨场景设置弹层；`Effects/CombatFeedback` 统一收集战斗反馈事件并驱动镜头震动；`AchievementTracker` 监听击杀/完成任务事件。
- **音频**：`Audio/GameAudio.cs` 是统一 `SfxId`/`GameAudio.PlaySfx` 入口；`Audio/GameAudioDirector.cs` 管理常驻音源、BGM/环境淡入淡出、Resources 加载、程序合成提示音和场景状态扫描。原 `Editor/AudioImportPostprocessor.cs` 已移除，代码不自动修改音频导入设置；音频播放不依赖场景里手动摆音频物体。

## 验证范围与已知边界

- 已验证：Host 单开流程与同一台电脑双开 Host + Client 从大厅到任务、结算、复活、设置、成就 Toast 和会话菜单；P1、P2、P3、P4 均已由用户在 Unity 实测通过（A 区三波、共享经验、三选一升级、狙击枪/切枪、相机锁定、清场提示与门；金币/药水/倒地救援/失败流程；P3 技能轮盘、离线任务台、金币持久化与史莱姆踩头；P4 A→B→C 完整任务一流程、NPC 对话、洞穴长追蝙蝠、安包、左撤倒计时、结尾演出与成功结算）。
- **单人自动检查点初版已由用户实测通过（“成功了，可以下一步”）**。只支持单人 Host；检查点写在 `persistentDataPath/mission_save_v1.json`，联机不会覆盖它。2026-12-28 已按用户反馈改为只针对波次触发前后的六个自动阶段；按用户 m14827 的最新更正，游戏内不再提供手动存档，主菜单改为始终可见的“存档”按钮和只做 Load 的存档面板。**当前改版待 Ctrl+R 复测**。**P5 音频第一批已由用户实测通过（“音效没问题”），后续会自行增改音效**；音频测试步骤见 `P5_音频与音量设置_接入与测试清单.md`。**游戏内设置入口、跨场景设置面板与最底部经验条已写入并首轮实测；设置层被主菜单覆盖的问题已修复（`sortingOrder 32000`），Runtime / Editor `dotnet build` 0 警告 0 错误，与存档改版一起待 Ctrl+R 复测**，步骤见 `P5_设置入口与经验条_接入与测试清单.md`。**P5 战斗反馈（镜头震动、受击/低血红边）已写入并通过 Runtime + Editor `dotnet build`（0 警告 0 错误），待 Ctrl+R 实测**，步骤见 `P5_战斗反馈_接入与测试清单.md`。**史莱姆/蝙蝠碰撞修复已由用户确认通过（“1号没问题”）；全局强行锁敌已写入并通过 Runtime + Editor `dotnet build`（0 警告 0 错误），待 Ctrl+R 实测**，步骤见 `P5_全局强索敌_接入与测试清单.md`。**P5 像素字体与交互轮盘（22:28）已写入并通过 Runtime + Editor `dotnet build`（0 警告 0 错误），待 Ctrl+R 实测**，步骤见 `P5_像素字体与交互轮盘_接入与测试清单.md`。当前 `Build/Windows` 仍是旧构建，未包含 P1–P5、检查点与本批反馈，也可能仍含已移除的 Water 2D/Steam 内容；需重新构建后才能作为最新交付。任务一完整流程需使用大厅的 Host（单人测试也用 Host）或 Host+Client；白盒位置均可调。
- 按 4 人设计，但实际手工验证是 2 人；跨机器联机需把客户端的 `LobbyInvitePanel.joinAddress` 改成房主局域网 IP 后重建（默认值是 `127.0.0.1`）。
- 当前不包含公网匹配、Relay/专用服务器或主机迁移；Steam 集成已整体移除。
- **Steam（已移除，2026-12-29）**：Steamworks.NET 后端、`SteamManager`、`steam_appid.txt` 与 native DLL 已移除；工程不再初始化 Steam，也不再提供 Steam Lobby 或 Steam 成就。需解锁成就时统一写入本地 `achievements_v2.txt`。
- 远端冲刺残影在延迟下可能不全，属于纯表现层的问题，不影响判定。
- 构建中 `System.Windows.Forms.dll` 警告来自 Unity 依赖链，未影响运行；Steamworks.NET 与相关 UAC 警告已随包移除。

## 素材与字体说明

- `Assets/Art/Fonts/SimHei.ttf` 为开发期占位字体（来自系统字体），**公开分发或商用前请替换为可商用字体**。本轮新增的像素字体 `Assets/Resources/Fonts/FusionPixel12.otf` 是 Fusion Pixel 12px Proportional SC（OFL-1.1），许可与来源见 `Assets/ThirdParty/FusionPixel/`；运行时只把它接到 `SupplyHud`、`SkillWheelHud`、交互提示与伤害飘字，其他 TMP 仍可能使用 SimHei。
- 部分像素素材来自第三方学习资源，仅用于个人学习与作品展示，版权归原作者所有；如用于商业发布请替换为自有或已授权素材。
- `ArtSource/` 为非运行时美术源文件，仅供查阅，不参与 Unity 导入。
- 音频来自工作区 `Unity音频包` 的随附素材并复制到 `Assets/Resources/Audio/`；本轮新增的 6 个提示音由 `GameAudioDirector` 代码合成。
