# CyberFish · 赛博养鱼 🐟

> **一个会游过你显示器、能穿透所有窗口、还会因为被摸而冒爱心的桌面水族箱。**
> 10 种赛博鱼、每屏 20 条、跨屏自由巡游——它们不占你一个像素的点击。

![CyberFish](docs/images/hero.png)

![Windows](https://img.shields.io/badge/Windows-7%20~%2011-0078D4?style=flat-square&logo=windows)
![.NET](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?style=flat-square&logo=dotnet)
![C%23](https://img.shields.io/badge/C%23-5.0%20compatible-239120?style=flat-square&logo=csharp)
![License](https://img.shields.io/badge/License-MIT-22d3ee?style=flat-square)

---

## 这是什么？

一台很安静的桌面宠物。启动后，鱼从屏幕边缘游进来，穿过你的壁纸、你的窗口、你的显示器，却**永远不会挡住你点按钮**——除了鱼本身，那一小块地方。

- 鼠标悬停：浮出名牌（名字 / 心情 / 亲密度）
- 单击：摸摸它，头顶冒爱心
- 双击：投喂，它真的会游过去吃掉
- 按住拖动：把鱼拎起来，周围鱼群会自动让开
- 右键：弹出一张**自绘的赛博菜单**（摸摸它 / 喂它 / 让它跟着我 / 编辑这只鱼…）
- 滚轮：把鱼食撒下去
- `Ctrl + Alt + F`：让整个鱼缸隐身 / 唤回（`Ctrl + Alt + D` 进入投喂模式）

![面板](docs/images/panel.png)

---

## 有什么好玩的

| 玩法 | 说明 |
|---|---|
| 🐠 **10 个鱼种** | 锦鲤、霓虹灯鱼、机械鱼、神仙鱼、金鱼、斗鱼、河豚、小鲨鱼、孔雀鱼、电鳗，各有体型、速度和"性格" |
| 🖥️ **跨屏巡游** | 多显示器时鱼会自己游过屏幕接缝，也会在配置的屏幕之间"串门" |
| 🌊 **混养模式** | 一个鱼缸里同时养 10 种鱼；或保持单鱼种，把整缸换成同一种 |
| 🎭 **每一条鱼都是独立的** | 名字、性格（好奇 / 活泼 / 胆小 / 傲娇 / 独行 / 慵懒）、游动风格、深度、区域偏好、群游倾向、颜色偏差都能单独调 |
| ⚙️ **统一设置** | 面板第三页「整体」：6 项偏好一次写到所有鱼，支持「全部随机」「恢复随种」 |
| 🖱️ **真的能点** | 自绘菜单直接画在叠加层上，不依赖系统菜单窗口，不会被"看不见的窗口"吃掉点击 |
| 🖼️ **壁纸友好** | 深色 / 浅色桌面上都做了对比度适配，电鳗在亮色壁纸上也看得见 |
| 🔋 **省电** | 脏矩形局部重绘 + 分层窗口，静止时只在鱼动的地方重绘；99 条鱼单帧局部重绘约 5 ms |
| 📦 **零安装** | 单个 exe，绿色运行；可选开机自启（HKCU） |

---

## 截图

### 十鱼种 · 三姿态总览

![十鱼种](docs/images/species.png)

### 面板（鱼群 / 鱼只 / 整体）

| 鱼群 | 鱼只 |
|---|---|
| ![鱼群页](docs/images/panel.png) | ![鱼只页](docs/images/panel_fish.png) |

| 整体 | 浅色桌面适配 |
|---|---|
| ![整体页](docs/images/panel_all.png) | ![浅色桌面](docs/images/light-bg.png) |

---

## 快速开始

### 直接玩

下载 Release 里的 `CyberFish.exe`，双击即可。鱼会从屏幕边缘游进来，托盘里有全部设置。

- 第一次运行会在 `%APPDATA%\CyberFish\` 生成 `settings.json` 与日志。
- 想卸载：退出程序（托盘 → 退出 CyberFish），删掉 exe 与该目录即可。

### 从源码构建

只需要 Windows 自带的 .NET Framework 4.x（`csc.exe`），无需 Visual Studio：

```bat
git clone https://github.com/Litchi01421/CyberFish.git
cd CyberFish
scripts\build.cmd
bin\CyberFish.exe
```

- 构建产物：`bin\CyberFish.exe`
- 构建脚本：`scripts\build.cmd`（`scripts\run.cmd` 构建并直接运行）
- 运行参数：`--autostart`（开机自启时使用）、`--icon-build`、`--bench` 等，见 [自检](#自检与回归)
- 默认使用 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`；老系统会自动回退到 32 位编译器

---

## 十鱼种花名册

| 鱼种 | 学名 | 人设 | 体型 / 巡航速度 |
|---|---|---|---|
| 锦鲤 | *Cyprinus rubrofuscus* | 缸里的老干部，慢悠悠巡视领地 | 96 / 40 |
| 霓虹灯鱼 | *Paracheirodon innesi* | 成群结队的小闪电，一惊一乍 | 58 / 86 |
| 机械鱼 | *Cyberneticus aureus* | 黄铜装甲 + 青色反应堆，尾喷口会闪 | 108 / 62 |
| 神仙鱼 | *Pterophyllum scalare* | 竖条纹晚礼服，鱼缸里的贵族 | 80 / 46 |
| 金鱼 | *Carassius auratus* | 圆滚滚，永远在找吃的 | 84 / 36 |
| 斗鱼 | *Betta splendens* | 紫红色芭蕉扇尾巴，脾气不小 | 74 / 42 |
| 河豚 | *Takifugu rubripes* | 一被吓到就鼓成球（真的会鼓） | 62 / 30 |
| 小鲨鱼 | *Scyliorhinus torazame* | 灰色流线型，偶尔搞个突然冲刺 | 118 / 68 |
| 孔雀鱼 | *Poecilia reticulata* | 最小的那个，跑得最快 | 46 / 94 |
| 电鳗 | *Electrophorus electricus* | 一条会发光的细长电弧，爱钻屏幕接缝 | 132 / 52 |

每种鱼都有自己的名字池（锦鲤：赤鳞 / 白鹭 / 丹枫…），面板里可改名或随机换名。

---

## 面板：三页搞定一切

打开方式：托盘菜单 → 快速面板，或右键任意一条鱼 → 快速面板…（`Tab` 可在鱼群 / 鱼只 / 整体三页间切换）

1. **鱼群** — 单/混养切换、10 鱼种卡片、鱼群数量（1–99，可直接输入）、游动速度（0.2×–4.0×）、整体不透明度、行为开关（显示鱼名 / 好奇 / 气泡 / 水光）、开机自启、游动范围（勾选参与游动的显示器）。
2. **鱼只** — 每一条鱼一行：名字、鱼种、性格、游动、深度、区域、群游状态；选中后展开编辑区，可改名、改偏好、调颜色偏差、随机改名、重新随机这批鱼。
3. **整体** — 把 6 项偏好一次性写给所有鱼：性格 / 游动 / 深度 / 区域 / 群游 / 颜色偏差，外带「全部随机」「恢复随种」。

> 数量上限跟"参与游动的屏幕数"联动：**每屏最多 20 条**。3 块屏最多 60 条，1 块屏最多 20 条；设置里写 99 也会被自动收紧。

---

## 多显示器怎么玩

- 鱼可以在勾选的屏幕之间自由游动，屏幕接缝不是墙。
- 取消勾选某块屏幕后，那块屏幕的鱼会游走、不会凭空消失；重新勾选会补鱼回去，并允许其它屏的鱼游进来。
- 每块屏幕最多 20 条，避免有人把 99 条全塞进一块屏。

---

## 常见问题

**右键鱼，菜单一闪就没 / 点不动？**
现在是自绘菜单（画在叠加层里，点击由叠加层自己接管），不存在"系统菜单窗口被抢焦点"的问题。如果仍异常，看 `%APPDATA%\CyberFish\cyberfish.log` 有无异常记录。

**鱼怎么不跨屏？**
先在面板「鱼群 → 游动范围」里确认两块以上的屏被勾选；只有勾选的屏之间才有水域。

**鱼在屏幕边缘卡住 / 穿模？**
反馈时附上显示器布局（主屏分辨率、缩放比例、屏幕相对位置），日志里有显示器签名。

**点了「隐身」找不回来？**
按 `Ctrl + Alt + F`，或托盘图标菜单里唤回。

**会不会占资源？**
静止时只有脏矩形在重绘；99 条鱼（3 屏）实测单帧局部重绘约 5 ms、内存约 110 MB。可在面板里关水光进一步降负载。

---

## 自检与回归

项目自带一组**无需真人操作**的自检（离屏渲染 + 进程内驱动），构建后可直接跑：

```bat
bin\CyberFish.exe --sim-test  .probe\sim\report.txt     :: 物理/碰撞/跨屏/混养/属性/任务栏缝/单双屏/漫游覆盖 14 项自检
bin\CyberFish.exe --tank-menu-test                      :: 自绘菜单 44 项交互链路自检
bin\CyberFish.exe --hit-audit  .probe\hit-audit.txt     :: 命中区域审计 17 项（任务栏/桌面不被鱼或面板挡住）
bin\CyberFish.exe --live-sim   .probe\livesim.log --seconds 120 --fish 30 --speed 1.65  :: 真实多屏布局跑 120 秒，统计各屏鱼数/跨屏次数
bin\CyberFish.exe --render-test .probe\render-sheet.png :: 10 鱼种 × 3 姿态渲染图 + 颜色偏差色板
bin\CyberFish.exe --panel-test  .probe\panel.png        :: 面板三页离屏渲染
bin\CyberFish.exe --light-test  .probe\light-test.png   :: 浅色桌面适配对照图
bin\CyberFish.exe --bench       .probe\bench.txt        :: 6/24/48/99 条鱼的分项耗时基准
```

`--sim-test` 会检查：鱼之间不重叠、不出水域、跨屏可往返、混养数量与每屏上限、群游一致性、逐鱼偏好不改变鱼种、任务栏缝两侧可自由往返、单屏/双屏用户可用、漫游覆盖全屏、朝向与状态优先级等 14 项。

---

## 目录结构

```
CyberFish/
├─ scripts/
│  ├─ build.cmd              # 一行构建（csc，无需 VS；产物 bin\CyberFish.exe）
│  └─ run.cmd                # 构建并直接运行
├─ assets/
│  ├─ app.manifest           # DPI（Per-Monitor v2）、longPathAware、Win7-11
│  └─ app.ico                # 多尺寸图标
├─ docs/
│  ├─ ACCEPTANCE.md          # 验收清单（构建 / 自检 / 真机 / 根因修复表）
│  ├─ INTERACTION.md         # 交互与状态机规格（含逐鱼属性、放养规则）
│  └─ images/                # README 用离屏渲染图
├─ tools/                    # 诊断/复现工具（HitProbe 命中探测、README 图片生成）
├─ archive/                  # 归档：Electron 旧原型与历史修复副本（不参与构建）
├─ src/
│  ├─ Program.cs             # 入口、命令行分支、单实例
│  ├─ Core/                  # App 主循环、Theme、Settings、日志、自检
│  ├─ UI/                    # 分层叠加窗口、自绘菜单、控制面板
│  ├─ Art/                   # 鱼/食物/粒子/图标绘制（GDI+ 预构建路径）
│  ├─ Sim/                   # 鱼状态机、群游、碰撞、食物、粒子、世界几何
│  └─ Native/                # Win32 P/Invoke、分层窗口、显示器、热键、自启
└─ .github/workflows/        # CI：windows-latest 构建 + 离屏自检
```

---

## 技术要点（给好奇的人）

- **桌面穿透**：每块显示器一个交互层 + 一个装饰层（`WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`）。交互层只画"可点像素"（鱼/菜单/投喂拦截层），**穿透完全由分层窗口的逐像素 alpha 决定**（alpha=0 的像素系统直接放行），不再依赖 `WM_NCHITTEST` 的 `HTTRANSPARENT`（它只在同线程窗口间转交，跨进程会吞点击）。装饰层（水光/粒子/名牌/提示）带 `WS_EX_TRANSPARENT`，永不接收输入。
- **预乘 Alpha**：`UpdateLayeredWindow` + 32bpp 预乘 DIB，边缘半透明不出现黑边或锯齿。
- **脏矩形**：交互层与装饰层各自收集脏矩形并合并，只重绘被影响的小区域；`UpdateLayeredWindow` 按次计费、成本与窗口面积相关，所以每层每帧只提交一次（脏矩形并集）。
- **省电**：自适应帧率——交互 20ms / 正常 40ms / 用户离开 20 秒后 80ms / 隐身 200ms；鼠标移动消息按需转发。30 条鱼 3 屏实测约 **2.6–3.4% 整机 CPU**（优化前 7.4%）。
- **不抢焦点**：全程 `MA_NOACTIVATE`，点击鱼不会把任何窗口顶到前台；`WinForms` 的 `ContextMenuStrip` 只用在托盘（系统级弹出，符合预期）。
- **C# 5 兼容**：代码刻意不用插值字符串 / `?.` / `nameof` / 模式匹配 / 元组 / 局部函数，保证旧系统上的 `csc.exe` 直接编译。
- **可回归**：所有视觉与交互都能通过命令行参数离屏跑一遍，CI/无头环境也能验收。

---

## 本次更新（v1.1.1 / v1.1.0）

**v1.1.1（2026-12-02）**：修复投喂模式点空白水面撒不出鱼食——投喂期间交互层恢复 `alpha=1` 的点击接收层（肉眼不可见），**点鱼直接喂、点空白在落点撒食**，退出投喂后整窗重画立即恢复点击穿透。

2026-12-02 的 v1.1.0 合并了第三方修复与一次完整的性能审计：

**一、合并修复（10 类行为）**

| 类别 | 说明 |
|---|---|
| 朝向一致性 | 左游用水平镜像、上/下游用受限俯仰，背侧始终朝上；不再全角度旋转导致倒立 |
| 状态优先级 | `Enter()` 引入优先级与打断白名单，`Eat` 不再被 `Pet` / `Startle` 打断 |
| TargetFood | 离开 `Seek` 时清空 `TargetFood`，中断后可重新自主觅食 |
| 亲密度持久化 | 培养的 `Affinity` 回写 `FishRecord`，重启后保留（含 0–100 ↔ 0–1 换算） |
| 拖拽物理 | 跟随改为帧率无关，`DragVel` 用于松手抛掷惯性，`Grab/Release` 自己管理深度 |
| 隐身/暂停降载 | 停止 Render / Present 与 ULW 提交，隐身接近零成本 |
| 投喂模式 | 投喂期间整块工作区可点：点鱼直接喂、点空白水面落点撒食；退出后立即恢复穿透 |
| 面板焦点恢复 | 面板关闭后恢复前一个前台窗口，避免把用户留在错误窗口 |
| 日志节流 | 异常与日志写入加节流及运行期大小检查，避免 I/O 放大 |
| 配置原子写 | `settings.json` 改为原子替换，避免中断写入丢配置 |

**二、CPU 审计与优化**（30 条鱼 / 3 屏）

| 指标 | 优化前 | 优化后 |
|---|---|---|
| 整机 CPU | 7.41% | **2.6–3.4%** |
| 每帧渲染 | ≈14.8 ms | ≈6.6–7 ms |
| 主要手段 | — | 装饰层独立脏矩形、`UpdateLayeredWindow` 每层每帧单次提交、透明笔刷缓存、鼠标移动消息按需转发、命中判定改用矩形缓存、自适应帧率（20/40/80/200 ms）、空屏自动补给 |

**三、目录与版本号整理**

- `build.cmd` / `run.cmd` → `scripts/`；`app.manifest` → `assets/`；旧原型与历史修复副本 → `archive/`（不参与构建，已被 `.gitignore` 排除）。
- 对外版本号统一为 **v1.1.x**（当前 v1.1.1）。
- CI 改用 `scripts\build.cmd`，并新增 `--hit-audit` 回归步骤。

---

## 版本

当前版本 **v1.1.1**（2026-12-02）：修复投喂模式点空白撒食；v1.1.0 合并第三方修复（状态优先级、朝向、亲密度持久化、拖拽抛掷、隐身降载、日志节流、原子写等）+ CPU 占用专项优化（整机 7.4% → 2.6–3.4%）+ 目录结构与版本号整理。

变更细节见 [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md) 与 [docs/INTERACTION.md](docs/INTERACTION.md)。

## License

[MIT](LICENSE) © 2026 Litchi01421

> 项目名称 CyberFish（赛博养鱼）。Electron 旧原型与历史修复副本归档在 `archive/`，已被 `.gitignore` 排除，不参与构建。
