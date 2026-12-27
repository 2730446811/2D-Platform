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
| 交互（邀请终端等） | `E` |
| 会话菜单 | `Esc` |

联机模式还支持手柄（摇杆移动、A 跳跃、X 攻击、RB 冲刺、Y 交互）。

## 游戏流程

1. **主菜单**：`开始游戏` 进入大厅，`设置` 打开音量、全屏、垂直同步选项。
2. **大厅**：走到邀请终端按 `E`，在“多人”页联网预检后选择“当房主”或“加入”。同一台电脑验证时，客户端保持默认 `Join Address = 127.0.0.1`；两个实例一先一后连接。
3. **出发**：所有玩家进入 DropPodGate 区域并保持 3 秒，房主加载 `Mission` 场景；所有人离开则取消读秒。
4. **任务**：从 A 区推进到 C 区，跨区域需要全员到齐；沿途有蝙蝠、史莱姆、金币和机关。玩家生命值、敌人伤害与掉落由房主裁决，再同步到各自客户端。
5. **结算**：全员存活进入撤离区 3 秒并读秒成功 → 任务成功；全员倒下 → 任务失败读秒。结算面板显示用时、击杀和金币。
6. **回到大厅**：队伍满血复活，可以重新开一局；按 `Esc` 可返回主菜单或退出。

`Esc` 会话菜单在单机时会暂停，在联机时只弹出菜单而不暂停世界；房主关闭后，客户端会自动回到主菜单。房主返回主菜单时会清除本局状态，不会把上一局的结算带到下一局。

## 已实现内容

- **角色**：水平移动、可变跳跃高度、土狼时间与输入缓冲、八方向冲刺、近战攻击、受击无敌帧与击退、死亡与复活。
- **战斗**：蝙蝠/史莱姆索敌、近身感知、追击保留、同类避让、服务器权威伤害、受击表现同步、击杀者独享金币掉落与冲刺残影表现。
- **合作流程**：大厅实体场景、邀请终端、单人/多人页、网络预检、Host/Client 直连、全员区域门前读秒、任务撤离/失败、任务结算。
- **玩家状态**：网络玩家生成、Owner 移动/动画同步、生命值服务器裁决、倒下玩家不再被敌人选为目标、回大厅满血复活。
- **界面**：主菜单、设置面板、邀请终端、任务结算面板、会话菜单、成就提示 Toast（UGUI + TextMeshPro）。
- **设置**：主音量、全屏、垂直同步，写入 `persistentDataPath/settings.json`；启动时自动加载并应用。
- **成就**：首次击杀、2 人及以上完成、4 人完成、完成一次任务。Editor 或 Steam 不可用时写入本地 `achievements_v2.txt`。
- **Steamworks.NET**：已接入官方 Steamworks.NET 包与 `SteamManager`；独立构建在 Steam 可用时会打印 `[Achievements] 后端：Steamworks` 并通过 SteamUserStats 调用。当前测试使用 `Spacewar / 480`，自定义成就名会被 Steam 拒绝，正式解锁需换成真实 AppID 并在 Steamworks 后台配置四个成就 API 名（见下）。
- **构建**：`Tools ▸ Build Demo ▸ Windows x64` 或命令行 `BuildDemoWindows.Build`，会复制 `steam_appid.txt` 并校验 `steam_api64.dll` 进包。

## 架构速览

- **Scenes**：`MainMenu`（入口）→ `LobbyRoom`（大厅）→ `Mission`（任务）；`Main` 是保留的原单人关卡。
- **网络**：`NetworkPlayer` 管理 Owner 控制、出生、朝向、相机、血条绑定与组队传送；`NetworkEnemy` 管理敌人的服务器权威受击、表现 RPC 和击杀者掉落；`LobbyNetworkCommands` 管理 Host/Client 启动与断线返回；场景切换统一走 `NetworkSceneManager.LoadScene`。
- **场景流程**：`LobbyDropPodGate` 负责出发读秒，`MissionExtractGate` 负责撤离、失败倒计时与结算记录，`AreaExit` 负责分区切换。
- **状态/UI**：`MissionRunTracker` 统计用时、击杀、金币；`MissionResultPanel` 展示；`SessionMenuController` 处理 ESC；`SettingsPanelController` 处理设置；`AchievementTracker` 监听击杀/完成任务事件。

## 验证范围与已知边界

- 已验证：单人流程；同一台电脑双开 Host + Client 从大厅到任务、结算、复活、设置、成就 Toast 和会话菜单。
- 按 4 人设计，但实际手工验证是 2 人；跨机器联机需把客户端的 `LobbyInvitePanel.joinAddress` 改成房主局域网 IP 后重建（默认值是 `127.0.0.1`）。
- 当前不包含公网匹配、Relay/专用服务器、主机迁移或 Steam Lobby 邀请。
- Steam 接入已验证初始化与 API 调用路径；`steam_appid.txt` 当前为 480（Spacewar），自定义成就名会被拒绝，因此独立包在 480 下触发成就时日志会提示 `Steam 拒绝解锁`。正式发布需替换为真实 AppID，并在 Steamworks 后台配置 `ACH_FIRST_BLOOD`、`ACH_TEAM_PLAYER`、`ACH_FOUR_PLAYER_SQUAD`、`ACH_MISSION_COMPLETE`。
- 远端冲刺残影在延迟下可能不全，属于纯表现层的问题，不影响判定。
- 构建中 `System.Windows.Forms.dll` 警告来自 Unity 依赖链，未影响运行；Steamworks.NET 的 7 条 UAC 警告来自包本身源码，未改动第三方源码。

## 素材与字体说明

- `Assets/Art/Fonts/SimHei.ttf` 为开发期占位字体（来自系统字体），**公开分发或商用前请替换为可商用字体**。
- 部分像素素材来自第三方学习资源，仅用于个人学习与作品展示，版权归原作者所有；如用于商业发布请替换为自有或已授权素材。
- `ArtSource/` 为非运行时美术源文件，仅供查阅，不参与 Unity 导入。
