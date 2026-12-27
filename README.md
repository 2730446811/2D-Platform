# 2D 横板平台跳跃 · 合作任务 Demo（Unity 6）

一个用 Unity 6 制作的 2D 合作动作作品展示项目：在原有单人平台跳跃玩法之上，补齐了大厅、邀请终端、房主权威联机、任务关卡、战斗、结算、设置、成就与 Windows 独立构建。

当前主流程从 `MainMenu` 开始，支持单人或 **Host + Client** 联机。联机底层使用 Netcode for GameObjects 2.14 + Unity Transport，重点是展示一局完整游戏的联机流程，而不是堆关卡数量。

## 直接运行

- 已构建版本：`Build/Windows/CoopDemo.exe`
- 启动后从主菜单选择 **开始游戏** 进入实体大厅。
- 也可把整个 `Build/Windows` 文件夹发给别人；发布时不要包含 `CoopDemo_BackUpThisFolder_ButDontShipItWithYourGame`。

用 Unity 打开工程（Unity **6000.6.8f1**）后，打开 `Assets/Scenes/MainMenu.unity` 再点 Play 即可。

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
| 商店 / 背包 | `B`（打开时不暂停、不锁移动） |
| 会话菜单 | `Esc` |

联机模式还支持手柄（摇杆移动、A 跳跃、X 攻击、RB 冲刺、Y 交互）。

> 任务一 P1 已通过 Unity 实测：`1` 近战 / `2` 狙击枪（先获得）、`1`/`2` 切枪、共享经验、升级三选一、A 区三波、相机锁定和清场后的通行门均正常。升级数值可在 `Player_Network` 预制体的 `NetworkPlayer → Progression Tuning` 手调。P2 已接入当前工程但尚未验收：`B` 商店/背包、`H` 生命药水、`G` 法力药水，血/蓝药水与个人金币由服务器维护；长按 `V` 技能轮盘仍是 P3 预留，原交互键 `E` 已取消。

## 游戏流程

1. **主菜单**：`开始游戏` 进入大厅，`设置` 打开音量、全屏、垂直同步选项。
2. **大厅**：走到邀请终端按 `F`，在“多人”页联网预检后选择“当房主”或“加入”。同一台电脑验证时，客户端保持默认 `Join Address = 127.0.0.1`；两个实例一先一后连接。
3. **出发**：所有玩家进入 DropPodGate 区域并保持 3 秒，房主加载 `Mission` 场景；所有人离开则取消读秒。
4. **任务**：从 A 区推进到 C 区，跨区域需要全员到齐；沿途有蝙蝠、史莱姆、金币和机关。玩家生命值、敌人伤害与掉落由房主裁决，再同步到各自客户端。
5. **结算**：全员存活进入撤离区 3 秒并读秒成功 → 任务成功；全员倒下 → 任务失败读秒。结算面板显示用时、击杀和金币。
6. **回到大厅**：队伍满血复活，可以重新开一局；按 `Esc` 可返回主菜单或退出。

`Esc` 会话菜单在单机时会暂停，在联机时只弹出菜单而不暂停世界；房主关闭后，客户端会自动回到主菜单。房主返回主菜单时会清除本局状态，不会把上一局的结算带到下一局。

## 已实现内容

- **角色**：水平移动、可变跳跃高度、土狼时间与输入缓冲、八方向冲刺、近战攻击、受击无敌帧与击退、死亡与复活。
- **战斗**：蝙蝠/史莱姆索敌、近身感知、追击保留、同类避让、服务器权威伤害、受击表现同步、击杀者独享金币掉落与冲刺残影表现。
- **合作流程**：大厅实体场景、邀请终端、单人/多人页、网络预检、Host/Client 直连、全员区域门前读秒、任务撤离/失败、任务结算。
- **玩家状态**：网络玩家生成、Owner 移动/动画同步、生命值服务器裁决、倒下玩家不再被敌人选为目标、队友靠近按住 F 3 秒救起、回大厅满血复活。
- **界面**：主菜单、设置面板、邀请终端、任务结算面板、会话菜单、成就提示 Toast（UGUI + TextMeshPro）。
- **设置**：主音量、全屏、垂直同步，写入 `persistentDataPath/settings.json`；启动时自动加载并应用。
- **成就**：首次击杀、2 人及以上完成、4 人完成、完成一次任务。Editor 或 Steam 不可用时写入本地 `achievements_v2.txt`。
- **Steamworks.NET**：已接入官方 Steamworks.NET 包与 `SteamManager`；独立构建在 Steam 可用时会打印 `[Achievements] 后端：Steamworks` 并通过 SteamUserStats 调用。当前测试使用 `Spacewar / 480`，自定义成就名会被 Steam 拒绝，正式解锁需换成真实 AppID 并在 Steamworks 后台配置四个成就 API 名（见下）。
- **构建**：`Tools ▸ Build Demo ▸ Windows x64` 或命令行 `BuildDemoWindows.Build`，会复制 `steam_appid.txt` 并校验 `steam_api64.dll` 进包。
- **任务一 P1（已验证）**：升级池与品质权重（`UpgradeCatalog`）、全队共享经验/等级（默认升级需求 `10 + (等级-1)×5`，可调）、每人独立三选一升级与狙击枪前三次保底、近战/最大生命/移速/狙击伤害/冷却/穿透升级、1/2 切枪、服务器权威狙击枪射线与默认 2 秒升级无敌、敌人可配置 `experienceReward`（默认 1）、服务器权威波次源 `NetworkWaveDirector`（3 波/限流生成/清波计数/NetworkVariable 状态）、`UpgradeChoicePanel` 三选一 UI、`ArenaCombatFlow` 的 A 区镜头锁定/清场提示/通行门。用户已实测通过；数值入口与验证边界见工作区 `P1_接入与测试清单.md`。
- **任务一 P2（已验证）**：`NetworkPlayerSupplies` 负责个人金币、两种药水（默认价格 20，可叠到 9）、法力池（默认 100）与服务端救援计时；`SupplyHud` 是 OnGUI 占位 HUD（B 开关商店/背包，H/G 用药，不暂停、不锁移动、不提供无敌）；联机金币改为拾取者 Owner 请求入账。倒地后队友靠近按住 F 约 3 秒可救起（30% 生命 + 1 秒无敌），全部倒地失败；单人玩家倒下也会在 3 秒后走失败结算。测试步骤见工作区 `P2_接入与测试清单.md`。
- **任务一 P3（实测修复中）**：`PlayerProfile` 在 `persistentDataPath/player_profile_v1.json` 存金币、基础属性等级（体魄/锋刃/灵泉/回响/疾步，各 5 级）与两个主动技能（裂风斩/星火坠，各 3 级）；金币在拾取/商店消费时即时入档，中途退出和直接停止 Play 都保留，任务结算不再重复发钱；局内经验/等级/三选一仍每局清零。`SkillWheelHud` 是 OnGUI 占位：Mission 中按住 V 显示四向轮盘（固定屏幕正中央），鼠标方向松 V 或点击图标释放；Lobby（包括未开房的离线大厅）靠近黄色任务板按 F 打开“任务｜技能”页购买升级，任务板物体本身不需要挂脚本。`NetworkPlayerSkills` 在服务器做蓝耗/冷却/伤害校验，开放给 Owner 档案的成长属性会立刻作用到角色。轮盘/技能页不暂停不锁移动，只拦左键攻击。史莱姆可以把另一只活史莱姆的头顶当作落脚点并继续正常跳跃移动。测试步骤见工作区 `P3_接入与测试清单.md`。

## 架构速览

- **Scenes**：`MainMenu`（入口）→ `LobbyRoom`（大厅）→ `Mission`（任务）；`Main` 是保留的原单人关卡。
- **网络**：`NetworkPlayer` 管理 Owner 控制、出生、朝向、相机、血条绑定与组队传送；`NetworkEnemy` 管理敌人的服务器权威受击、表现 RPC 和击杀者掉落；`LobbyNetworkCommands` 管理 Host/Client 启动与断线返回；场景切换统一走 `NetworkSceneManager.LoadScene`。
- **P1 成长（已验证）**：`Progression/UpgradeCatalog.cs` 是纯数据/纯随机升级池；`Progression/ProgressionTuning.cs` 是 `Player_Network` 预制体上可手调的数值表；`NetworkPlayerProgression.cs` 通过 NetworkVariable/NetworkList 同步共享等级经验、全队各自升级层数、升级候选与武器槽。`LobbyNetworkCommands` 在敌人死亡时发共享经验，在进 Mission 时重置本局进度。`NetworkWaveDirector.cs` 只在服务器生成带 `NetworkObject` 的敌人并同步波次计数/阶段，`ArenaCombatFlow` 读取其阶段控制 A 区镜头/门/提示。
- **场景流程**：`LobbyDropPodGate` 负责出发读秒，`MissionExtractGate` 负责撤离、失败倒计时与结算记录，`AreaExit` 负责分区切换。
- **状态/UI**：`MissionRunTracker` 统计用时、击杀、金币；`MissionResultPanel` 展示；`SessionMenuController` 处理 ESC；`SettingsPanelController` 处理设置；`AchievementTracker` 监听击杀/完成任务事件。

## 验证范围与已知边界

- 已验证：单人流程；同一台电脑双开 Host + Client 从大厅到任务、结算、复活、设置、成就 Toast 和会话菜单。
- P1、P2 已由用户在 Unity 实测通过（A 区三波、共享经验、三选一升级、狙击枪/切枪、相机锁定、清场提示与门；金币/药水/倒地救援/失败流程）；P3 已开始实测：V 轮盘有反应；任务台 F 与金币退出持久化于 23:11 修复（邀请面板成功开房/加入后自动关闭、任务台距离放宽并加诊断日志、`MissionRunTracker` 金币按 delta 即时入档），待 Ctrl+R 后复测。当前 `Build/Windows` 包仍是 P1 之前的旧构建，未包含 P1、P2、P3。
- 按 4 人设计，但实际手工验证是 2 人；跨机器联机需把客户端的 `LobbyInvitePanel.joinAddress` 改成房主局域网 IP 后重建（默认值是 `127.0.0.1`）。
- 当前不包含公网匹配、Relay/专用服务器、主机迁移或 Steam Lobby 邀请。
- Steam 接入已验证初始化与 API 调用路径；`steam_appid.txt` 当前为 480（Spacewar），自定义成就名会被拒绝，因此独立包在 480 下触发成就时日志会提示 `Steam 拒绝解锁`。正式发布需替换为真实 AppID，并在 Steamworks 后台配置 `ACH_FIRST_BLOOD`、`ACH_TEAM_PLAYER`、`ACH_FOUR_PLAYER_SQUAD`、`ACH_MISSION_COMPLETE`。
- 远端冲刺残影在延迟下可能不全，属于纯表现层的问题，不影响判定。
- 构建中 `System.Windows.Forms.dll` 警告来自 Unity 依赖链，未影响运行；Steamworks.NET 的 7 条 UAC 警告来自包本身源码，未改动第三方源码。

## 素材与字体说明

- `Assets/Art/Fonts/SimHei.ttf` 为开发期占位字体（来自系统字体），**公开分发或商用前请替换为可商用字体**。
- 部分像素素材来自第三方学习资源，仅用于个人学习与作品展示，版权归原作者所有；如用于商业发布请替换为自有或已授权素材。
- `ArtSource/` 为非运行时美术源文件，仅供查阅，不参与 Unity 导入。
