# UI 走查记录与优化清单

日期：2026-12-10。基线为当前工作区（源码 `0.1.0-preview.2`）。先修问题，再按优先级列出剩余项。本轮完成后：构建 0 警告 0 错误，数据回归 76 项通过，真实桌面验收 36 项通过，PTY 冒烟全部通过。

## 已完成

| 问题 | 处理 |
|---|---|
| 命令面板、设置子页、更新页、空状态混用 AtomUI 带阴影按钮 | 统一为扁平/强调按钮 |
| 窗格操作只能靠命令面板或快捷键 | 窗格右键菜单（重命名、向右/向下分屏、重启、关闭）+ 标题右侧常驻 `⋯` 按钮 |
| 关闭按钮提示与实际行为不符 | 提示改为“收起到托盘（后台会话继续）”，随设置变化 |
| 成功提示常驻 | 成功提示 6 秒自动消失，错误提示保留 |
| 详情面板无入口 | 状态栏新增详情图标 + `Ctrl+Shift+I`，纳入可自定义快捷键 |
| 侧栏宽度固定 248px | 分隔条可拖拽（160–480），双击复位，宽度持久化到设置 |
| 命令面板无键盘导航、无排序 | ↑/↓ 选择、Enter 执行、子串匹配并按“前缀 > 包含”排序 |
| 缩放/透明度快捷键不可改 | `Ctrl+±`、`Ctrl+0`、`Ctrl+Alt+↑/↓`、`Ctrl+Alt+0` 全部并入快捷键目录 |
| 工作区无法调整顺序 | 侧栏工作区右键「上移/下移工作区」，顺序随布局持久化 |
| 托盘菜单只有打开/退出 | 增加新建工作区、重启后台、设置，分隔线与退出 |
| 没有配置目录入口 | 设置页新增「打开配置目录」 |
| 无 OSC 标题 | Host 解析 OSC 0/2（BEL/ST、跨读、长度上限），通过 `SessionInfo.OscTitle` 上报，状态栏显示；OSC 7 目录沿用同一解析器 |
| 图标按钮无辅助名称 | 命令、主题、设置、搜索、添加目录、窗口控制、侧栏与详情切换补充 `AutomationProperties.Name` |
| 设置页保存按钮在滚动内容底部，难发现 | 操作栏移出滚动区固定在对话框底部，保存/重置始终可见 |
| 终端背景“主题”模式忽略不透明度 | 主题色与自定义色统一套用 alpha；不透明度 <100% 时窗口本身开启透明，可真正看到桌面，非 Windows 回退到面板底色 |
| 设置操作栏背景像一条灰带 | 操作栏去掉填充色，只保留 1px 顶部分隔线；空错误行不再占高度 |
| 只有 alpha 透明，缺少 Windows Terminal 那种模糊 | 新增“窗口透明材质”：亚克力（默认）/云母/模糊/纯透明/关闭；Avalonia 材质不可用时再调用 Win32 `SetWindowCompositionAttribute` 应用亚克力/模糊，Windows 10 也能生效 |
| 底部面板图标不居中、悬停背景偏大 | 图标统一 `Stretch=Uniform` 并居中；状态栏按钮 22×18、悬停只变亮不铺背景；窗格 `⋯` 改为矢量点 |
| 状态栏密度不一致 | Git 区高度 22、Host 字号 10.5，与 26px 状态栏对齐 || 窗格标题与圆点间距过大 | 内联标题框显式 `HorizontalAlignment=Left`，去掉最大宽度导致的居中；截图测量标题从圆点右侧 10px 开始 |
| 工作区名称仍是点击后切换控件 | 改为常驻内联输入框，点击定位、Shift+F2 全选、Enter 保存、Esc 还原 |
| 终端标题编辑会跳动/变成小输入框 | 标题改为常驻内联输入框（单一控件），点击即定位光标、F2 全选、Enter 保存、Esc 还原，不再切换控件或改变布局 |
| 点击终端标题不进入编辑 | 根因是标题外层的透明 Grid 吞掉了指针命中；改为透明 Border 直接作为命中目标，并补“真实指针命中”回归 |
| 命令面板/侧栏重命名仍弹对话框 | 面板、F2、侧栏双击、右键统一走就地编辑，对话框仅作无窗格时兜底 |
| 已恢复窗格就地改名按回车会重启终端、按 Esc 会关闭窗格 | 窗格级 Enter/Esc 处理器在隧道阶段抢在标题编辑器之前；编辑器打开时让出按键，回车提交、Esc 取消，并补运行中/已恢复窗格的真实按键路由回归 |
| 搜索与添加目录图标大小不一致，标题栏/侧栏图标整体不齐 | 根因是 `Path` 按几何包围盒 `Stretch` 缩放：开放线段不参与包围盒（放大镜被放大、手柄溢出），各图标坐标系也不同；改为固定图标框 1:1 渲染（标题 16、状态 13、关闭 12），统一重绘主题、设置、目录、侧栏与省略号图标，并补图标框/关闭尺寸回归；窗口控制同样改为 1:1，最小化不再因零高度线被拉伸成一个点 |
| 更新只有一个文字提示的模态框，看不到进度 | 非模态下载窗口：百分比、已下载/总大小、速度、剩余时间；关闭或「后台下载」都不中断，状态栏条目继续显示进度 |
| 下载完只能立刻安装，否则要重新下载 | 下载并校验后可「稍后安装」；安装包与决定写入 `update-state.json`，重启后仍可一键安装；「跳过此版本」对自动检查生效 |
| 安装要跳到 Inno 向导，还要手动退出工作台 | Windows 走 ZIP 自更新：应用关闭后台并退出后，从数据目录的 updater 副本解压、切换目录、启动新版本；失败自动回滚；Inno 安装包只用于首次安装与卸载 |
| 打开更新安装包时后台进程仍在运行，安装要二次确认或被占用文件卡住 | 确认安装后自动关闭后台 host 并退出工作台，再启动安装包；UAC 取消时保留会话，并补「更新前停止后台」回归 |
| 调整透明度必须开设置并保存 | 新增 `Ctrl+Alt++/-` 实时增减终端背景不透明度、`Ctrl+Alt+Shift+0` 复原；立即生效并持久化，无需重启 |
| 透明设置始终无视觉变化 | 根因是 `TransparencyLevelHint` 在窗口显示后才设置，Win32 后端直接忽略；改为构造窗口前就申请透明能力，并新增屏幕像素级回归（不透明度 100%→20% 时合成后的桌面像素必须变化） |

## 整窗透明与 Windows Terminal 风格材质（2026-12-11）

| 问题 | 处理 |
|---|---|
| 只有终端区域透明，标题栏/侧栏/状态栏/分栏仍是不透明，看起来像“中间挖了一个洞” | 把不透明度提到窗口级：`ApplySurfaceAppearance` 用同一个 alpha 重新派生 `Canvas`/`Surface`/`Raised` 画刷（`Line` 保底 55% 以留住分栏线），所有 `DynamicResource` 消费者（标题栏、侧栏、拖拽条、状态栏、详情面板、会话状态条、窗格）一次性变透明。`TerminalSurface` 只在透明时置空，终端自己画带 tint 的底色，因此每个区域都是“一层 tint + 一层材质”，不会叠成两层。对话框改用新的 `DialogSurface`（始终不透明），否则圆角边框和阴影会浮在一张透明卡片上。 |
| 透明后整体发糊、发白，像磨砂塑料 | 根因是材质被画了两遍：`SetWindowCompositionAttribute` 的 Win32 accent 亚克力与 Avalonia WinUI 合成器的 `AcrylicBlur` 同时生效（日志里能看到先 `Win32 backdrop acrylic applied=true` 再 `actual AcrylicBlur`）。现在只保留一个材质来源：合成器已经给出 `AcrylicBlur/Mica/Blur` 时一律清掉 accent（`accentFallback=false`），只有合成器报告 `Transparent`（旧版 Windows 10 / 无 DWM）时才回退到 accent，并在 accent 上只用 `alpha × 120` 的轻 tint，不与面板画刷抢着压暗壁纸。材质变化会通过 `ActualTransparencyLevelProperty` 重新评估，避免竞态。 |
| 想要 Windows Terminal 那种“要么模糊、要么看清桌面”的明确选择 | 材质语义对齐 Windows Terminal：亚克力＝模糊并着色（默认，最接近 WT `useAcrylic: true`）；模糊＝只做高斯模糊不着色；纯透明＝完全不请求模糊材质，桌面清晰可见（等价 WT `useAcrylic: false`），回归里会断言此时 `TransparencyLevelHint` 不含任何模糊档；关闭＝释放材质并强制全不透明（`TransparencyLevelHint = [None]`，避免残留 acrylic 让不透明窗口继续发糊）。 |
| 快捷键与设置文案仍按“终端背景”表述 | `Ctrl+Alt+↑/↓`、`Ctrl+Alt+0` 改为调整窗口背景不透明度并即时作用于所有面板（`window.opacity-*`），删掉语义重复的 `terminal.opacity-*` 三档；设置项改为“背景不透明度 %（整个窗口）”。 |
| 无法从截图证明“整窗透明” | `--verify-ui` 新增断言：不透明度 50% 时 `Canvas/Surface/Raised` 的 alpha 必须同为 126–129、`DialogSurface` 必须 255、窗口 `Background` alpha 必须 0；0% 时面板 alpha 必须为 0；材质关闭时面板与窗口必须回到 255；纯透明不得请求模糊材质；快捷键必须同时改设置值和面板 alpha。新增证据图 `verification/desktop-translucent.png`（带 alpha 通道）。实测渲染树 alpha：标题栏 140、侧栏 140、状态栏 141、终端 140（不透明度 55%），改动前只有终端有 alpha。 |
## 材质重新归属 DWM 与 Windows Terminal 快捷键对齐（2026-12-11）

| 问题 | 处理 |
|---|---|
| 透明后“非常模糊”，完全看不到后方窗口的内容 | 根因不是模糊太强，而是模糊的对象错了：Avalonia 合成器的亚克力画刷由**桌面壁纸**生成（`BlurredWallpaperBackdropBrush`），窗口后方任何真实内容都不在它里面，所以只能看到一张糊掉的壁纸。现在 `WindowsBackdrop` 自己接管材质：Windows 11 22H2+（build ≥ 22621）用 `DWMWA_SYSTEMBACKDROP_TYPE`（与 Windows Terminal 的 DesktopAcrylic/MicaController 同一套系统材质），更老的系统用 `SetWindowCompositionAttribute` 的亚克力/高斯模糊——两者模糊的都是窗口后方真实内容（含其它窗口）。合成器不再绘制任何材质（`TransparencyLevelHint` 只保留 `Transparent`，只提供带 alpha 的绘制表面），日志一行可核对：`Backdrop material=acrylic path=accent actual=Transparent`。 |
| 默认观感与 Windows Terminal 不一致 | Windows Terminal 的默认是 `useAcrylic = false`，即**纯 alpha 透明、什么都不模糊**，这样后方窗口清晰可见。`BackdropMaterial` 默认改为 `transparent`，设置页标注“纯透明（清晰看到后方窗口，默认）”；亚克力/云母/模糊变成主动选择的模糊效果。材质顺序：纯透明 → 无材质；亚克力 → DWM 系统亚克力（旧系统回退 accent）；云母 → Win11 系统云母；模糊 → Win32 高斯模糊；关闭 → 释放材质并强制不透明。 |
| Ctrl+Shift+滚轮 调整透明度缺失 | 补齐，步进与 Windows Terminal 一致（每格 1%）：`MainWindow.HandleWheel`。同时补 `Ctrl+滚轮` 缩放字号（WT 的 `scrollToZoom`）。两者在隧道阶段消费，不会让终端再滚动一次。滚轮调透明度不弹提示（视觉反馈已足够），键盘快捷键仍提示当前百分比。 |
| 默认快捷键与 Windows Terminal 有差距 | 新增 `Ctrl+Shift+D` 复制当前终端（WT 的 `duplicateTab`，同程序/同参数/同目录/同显式环境变量，开在当前工作区的分屏里）、`F11` 与 `Alt+Enter` 全屏（WT `toggleFullscreen`）。其余默认键位逐项核对见下表。 |
| 复制窗格后的焦点会被旧窗格抢回 | 重排布局时旧终端会补发一次 GotFocus，`ActivatePane` 把选中项写回去；复制流程在重排后重新确认选中项并再次聚焦克隆窗格，回归里加 200ms 等待后断言选中项。 |

### 默认快捷键对照（Windows Terminal → TermFold）

| Windows Terminal | TermFold | 状态 |
|---|---|---|
| `ctrl+shift+t` 新建标签 | 新建终端 | 一致 |
| `ctrl+shift+d` 复制标签 | 复制当前终端（同目录同程序） | 新增，一致 |
| `ctrl+shift+w` 关闭窗格 | 关闭当前终端 | 一致 |
| `ctrl+shift+n` 新建窗口 | 新建工作区 | 一致（语义按本应用的工作区） |
| `ctrl+tab` / `ctrl+shift+tab` | 下一个 / 上一个工作区 | 一致 |
| `ctrl+shift+p` 命令面板 | 命令面板 | 一致 |
| `ctrl+shift+f` 查找 | 搜索终端记录 | 一致 |
| `ctrl+plus` / `ctrl+minus` / `ctrl+0` | 放大 / 缩小 / 重置字号 | 一致 |
| `alt+方向键` 切换窗格焦点 | 一致 | 一致 |
| `alt+shift+方向键` 调整窗格大小 | 一致 | 一致 |
| `alt+shift+plus` / `minus` 分屏 | 左右 / 上下分屏 | 一致 |
| `ctrl+shift+滚轮` 背景不透明度 ±1% | 一致 | 新增，一致 |
| `ctrl+滚轮` 缩放 | 一致 | 新增，一致 |
| `f11` / `alt+enter` 全屏 | 一致 | 新增，一致 |
| `ctrl+shift+up/down`、`ctrl+shift+pgup/pgdn`、`ctrl+shift+home/end` 滚动 | 终端控件内置滚动（Shift+PgUp/PgDn 同样可用） | 行为一致，未重复绑定以免双跳 |
| `ctrl+shift+c/v`、`ctrl+insert`、`shift+insert` 复制粘贴 | 终端控件内置剪贴板手势 | 一致 |
| `ctrl+shift+a` 全选、`ctrl+shift+m` 标记模式 | 未绑定 | 终端控件未暴露对应命令，待库支持 |
| `ctrl+alt+1..8` 切换到第 N 个标签 | 未绑定 | 工作区数量动态，需要动态绑定；暂用 `ctrl+tab` 循环 |
| `ctrl+alt+left` 上一个用过的窗格（MRU） | 未绑定 | 需要记录 MRU 顺序，列入后续 |
| （无键盘默认） | `ctrl+alt+↑/↓` 每次 10% 调透明度、`ctrl+alt+0` 恢复 | 本应用额外提供，与 WT 无冲突 |
## 透明度观感、快捷键收尾与性能测量（2026-12-11 第二轮）

### 透过率实测（饱和青色 fixture 置于窗口后方，不透明度 50%）

| 材质 | 侧栏取样 RGB | 结论 |
|---|---|---|
| 关闭 | (25,30,38) | 面板原色，完全不透明 |
| 纯透明 | (13,115,146) | 等于 `0.5×Surface + 0.5×fixture`（理论值 (12.5,115,146.5)）：**alpha 合成正确，后方窗口清晰可见** |
| 亚克力 | (18,95,119) | 同一 fixture 色、被 DWM 亚克力轻微压暗：模糊的是**后方真实内容**，不再是壁纸 |
| 模糊 | (18,103,128) | 同上，无亚克力着色 |

数据说明“模糊对象错了”的问题已经修好；此前 Avalonia 合成器的壁纸画刷只会给出糊掉的壁纸。

### 观感调整

| 问题 | 处理 |
|---|---|
| 整窗一层平铺的 haze，没有层次 | 面板保留比终端多一点实体：`chrome = α + (1-α)·α·0.35`（α=50% 时面板 150/255、终端 128/255；0% 与 100% 两端仍完全一致）。标题栏、侧栏、状态栏之间有层次，文字对比也更稳。 |
| Win10 亚克力偏灰、发闷 | accent 着色从 `40·α` 降到量化的 `28·α`（按 8 级量化），亚克力只负责模糊，着色交给面板画刷，避免同一颜色叠两遍。 |
| 想快速对比几种材质 | 新增 `Ctrl+Alt+M` 循环切换材质（关闭→纯透明→亚克力→模糊→云母），立即生效并落盘，不用每次开设置页。 |

### 快捷键补齐（本轮新增）

| 键 | 动作 | 说明 |
|---|---|---|
| `ctrl+alt+m` | 循环透明材质 | 本应用新增，便于对比观感 |
| `ctrl+alt+left` | 回到上一个用过的窗格 | WT `moveFocus previous`（MRU） |
| `ctrl+alt+1..8` | 激活第 N 个工作区 | WT 的 `switchToTab`；工作区数量动态，故不进可重绑目录 |
| `ctrl+,` | 打开设置 | WT `openSettings` |
| `ctrl+shift+home` / `ctrl+shift+end` | 滚动到最早/最新 | WT `scrollToTop` / `scrollToBottom`，走终端控件命令 |
| `ctrl+shift+pgup` / `ctrl+shift+pgdn` | 向上/向下翻页 | WT `scrollUpPage` / `scrollDownPage` |

仍未实现（终端库能力或架构限制，已在对照表中标注）：`ctrl+shift+a` 全选（控件未暴露 SelectAll）、`ctrl+shift+m` 标记模式、`ctrl+shift+up/down` 行滚动（只有整页/首尾 API）、`ctrl+alt+1..8` 之外的 `ctrl+shift+space` 下拉菜单（本应用无标签下拉）。

### 性能测量与优化

测量方式：进程外采样（进程启动→窗口句柄出现、`TotalProcessorTime` 增量、工作集），透明度步进在应用内用 `Stopwatch` 计时后移除。

| 指标 | 数值 | 说明 |
|---|---|---|
| 启动到窗口出现 | 2.72–2.78 s（3 次） | 冷启动，含 JIT、AtomUI 主题初始化 |
| 空闲 CPU（可见，光标闪烁开） | 1.77% 单核 | 15s 稳定采样 |
| 空闲 CPU（可见，光标闪烁关） | **0.62%** 单核 | 光是光标闪烁就占 ~1.15% |
| 空闲 CPU（最小化） | 0.16–0.47% 单核 | 说明轮询定时器很便宜，开销在渲染 |
| 工作集 / 私有 | 258 MB / 172 MB | Skia + AtomUI + 终端缓冲 |
| 线程 / 句柄 | 57 / 874 | |
| 单次不透明度步进 | 5–7 ms | 旧实现含 SQLite 写入、字体重排与逐格 DWM 调用 |

本轮优化：

1. **不透明度不再每格写 SQLite**：改为 700 ms 防抖 + 关窗时强制落盘（`FlushPendingSettings`），滚轮连续调整只写一次。
2. **过渡路径只更新与不透明度相关的属性**：终端只重设 `Background`/`Foreground`/`CursorBlink`，不再每次重设字体（旧实现每次都触发终端整块重排）。
3. **DWM 材质按签名去重 + tint 8 级量化**：滚轮连滚时 20 格只触发 0–1 次 `DwmSetWindowAttribute`（旧实现每格两次）。
4. **滚轮事件按帧合并**：一帧内的多次滚轮只重建一次调色板画刷。
5. **光标闪烁开关**（设置 → 光标闪烁）：关掉可省约 1% 单核；默认保持开启。

剩余可优化项（未实施，按收益排序）：

- **启动 2.7 s**：主要是 JIT 与主题初始化。可考虑 ReadyToRun/发布时 AOT、AtomUI 主题延迟到首帧之后、`EnsureHostAsync` 与首个工作区恢复并行。
- **258 MB 工作集**：终端回放缓冲与 Skia 表面占大头；可以把 `MaxScrollback` 收敛为设置项（当前用库默认值）。
- **光标闪烁 1.15% 单核**：库内部用定时器重绘整块终端；已用设置规避，彻底解决需要库支持局部重绘。
- **3 s 轮询**：最小化时总开销已很低，但可改为 host 推送事件，省掉每 3 s 一次 IPC。
- **15 s Git 状态**：每次会拉起 git 子进程，可改为窗口激活/目录切换时按需刷新。
- **侧栏渲染**：`RenderNavigation` 在会话变化时整树重建，可做增量更新。
## 窗格交界处透明与终端标识颜色（2026-12-11 第三轮）

| 问题 | 处理 |
|---|---|
| 终端与窗格外框交界处“直接全透明”，标题文字看不清 | 根因是 `Border.pane-frame` 的背景取自 `TerminalSurface`，而该资源在透明模式下被置为 `Transparent`：窗格标题那 32px 和终端控件外圈 5px 留白因此没有任何 tint，直接坐在桌面上，50% 不透明度时文字等于画在亮背景上。现在 `TerminalSurface` 改为承载终端 tint（主题色或自定义终端背景色 @ 当前不透明度），终端控件本身改为绘制透明背景——整个窗格仍然只有一层 tint，不会叠加变暗。 |
| 同一区域在浅色主题/亮壁纸下尤其明显 | 面板 alpha 采用“比终端略多一点实体”的曲线（`α + (1-α)·α·0.35`），冷/暖配色下标题对比都稳定；窗格边框仍用 `Line` 色，1px 不受影响。 |
| 终端标题前的圆点只有工具预设颜色 | 新增点击切换：圆点现在可点（外加 4px 命中区），按 8 档调色板循环（首档“跟随工具预设”，其余为显式颜色）。选择存在 `SavedLayout.SessionColors`（session id → `#RRGGBB`），随布局持久化，重启/切换工作区都保留。 |

实测（青色 fixture #00C8FF 置于窗口后方，不透明度 50%，纯透明材质，抓屏取样）：

| 区域 | 修复前 | 修复后 |
|---|---|---|
| 窗格标题带 | 接近 fixture 原色（全透明，文字不可读） | (99,124,147)：tint 已生效，文字恢复对比 |
| 终端上方留白 | 同上 | (104,129,150) |
| 终端正文 | tint + 背景 | (48,93,128)，与标题带同一层 tint |

回归新增：`TerminalSurface` 在 50% 时 alpha 必须 126–129、终端控件背景 alpha 必须 0（不能叠第二层）；标识颜色循环后必须落盘为 `#RRGGBB` 且 `LoadLayout()` 能读回。
## 左栏分隔条透明与启动性能（2026-12-11 第四轮）

### 左侧分隔条

| 问题 | 处理 |
|---|---|
| 侧栏与终端区之间那条 6px 分隔条在透明模式下是“全透明” | `SidebarSplitter` 的背景原来是 `Transparent`，整条 6px 直接透出桌面，和已经带上 tint 的侧栏/终端并排时出现一条亮缝。改为 `{DynamicResource Canvas}`（跟随窗口不透明度与主题），1px 的 `Line` 分隔线保留在中间。 |
| 同一问题在窗格内分屏处不存在 | `GridSplitter.split-handle` 原本就用 `Canvas`，只是这次一起确认过。 |

实测（青色 fixture 置于窗口后方，不透明度 50%，纯透明材质，逐像素取样）：

| x 位置 | 修复前 | 修复后 |
|---|---|---|
| 246–253（分隔条带） | 接近 fixture 原色，整条亮缝 | `(10,94,121)`：tint 已生效 |
| 258–262（终端区） | `(13,65,84)` | 不变（本来就有 tint） |

### 启动与性能

先用临时探针把启动拆成阶段（探针已移除，仅保留两行 `Boot:` 日志：窗口显示、就绪）：

| 阶段 | 优化前 | 优化后 |
|---|---|---|
| 进程启动 → Main | 30 ms | 30 ms |
| AtomUI builder 配置 | 148 ms | 148 ms |
| 平台/Skia 初始化（到 `base.RegisterServices`） | 458 ms | 458 ms |
| AtomUI `ApplicationStartup.Attach` | 301 ms | 301 ms |
| App.axaml 资源加载 | 90 ms | 90 ms |
| MainWindow 构造（XAML + 透明能力） | 350 ms | 350 ms |
| 设置 + 主色（含 AtomUI 主题目录） | 474 ms | **~110 ms**（目录延后） |
| 宿主握手 | 317 ms | **~0 ms**（与主题并行，被完全掩盖） |
| 首次刷新（含 git） | 406 ms | **~190 ms**（git 移出首帧路径） |
| **窗口显示** | ~1.5 s | **1.50–1.81 s** |
| **就绪（宿主 + 首刷）** | **2.59–2.66 s** | **2.13–2.23 s** |

本轮优化项：

1. **宿主握手提前**：`EnsureHostAsync()` 在读取设置/主题之前就发出，和主题计算并行，省掉约 300 ms 串行等待。
2. **AtomUI 主题目录延后**：启动时只应用调色板（用户立刻看到的东西），控件主题目录改由 400 ms 一次性 `DispatcherTimer` 在首帧之后重建。注意不能用 `Dispatcher.Post`——即使是 Background 优先级也可能抢在首帧前把窗口卡住几百毫秒。
3. **首刷跳过 git**：`RefreshAsync(skipGit: true)`，git 状态在首帧之后以 Background 优先级补齐，省掉一次子进程等待。
4. **发布构建启用 ReadyToRun**（`PublishReadyToRun`，仅 Release）：启动时间的大头是 Avalonia/AtomUI 的 JIT，预编译后发行包会明显更快；开发构建不受影响。

稳定态实测（可见窗口、光标闪烁开）：空闲 CPU **0.8–1.8% 单核**（关掉光标闪烁 0.62%），工作集 **259 MB**、私有 178 MB、56 线程、870 句柄。

剩余可做（未实施）：平台/Skia 初始化 458 ms 与窗口构造 350 ms 是剩余最大两块，前者受渲染后端约束（WinUIComposition 需要 AngleEgl），后者是 XAML/模板首次 JIT，需要 R2R/AOT 或延迟加载侧栏；工作集可把 `MaxScrollback` 收敛为设置项。
## 命名统一为 TermFold（0.1.0-preview.5）

| 项 | 变化 |
|---|---|
| 项目/程序集/命名空间 | `Workbench.Data`、`Workbench.Desktop`、`Workbench.Protocol`、`Workbench.SessionHost`、`Workbench.Sessions`、`Workbench.Smoke` 全部改为 `TermFold.*`；目录、csproj、`WorkbenchStore` 类同步改名，解决方案仍是 `TermFold.slnx` |
| 进程名 | 桌面程序 `TermFold.exe`（原本已是），会话宿主由 `Workbench.SessionHost.exe` 改为 **`TermFold.SessionHost.exe`**，`host/` 目录、publish/package 脚本、CI、安装器的路径与进程检测一并更新 |
| IPC 管道 | `workbench-v1-*` → `termfold-v1-*`；宿主与客户端共用同一常量，升级后旧宿主由安装器结束 |
| 升级路径 | 安装器新增 `[InstallDelete]` 清理 `host\Workbench.SessionHost.exe` 及 `.deps.json`/`.runtimeconfig.json`/`.pdb`；`PrepareToInstall`/`InitializeUninstall` 会先杀掉旧名字的宿主（它用旧管道，`--shutdown-host` 到不了，只能直接结束） |
| 有意保留的旧名字 | 数据库文件 `workbench.db`、环境变量 `GROUPWORKBENCH_DATA`、旧数据目录 `%LOCALAPPDATA%\GroupWorkbench` 与 `%LOCALAPPDATA%\Workbench`、`sessions-<hash>.json` 旧宿主元数据——这些是升级兼容与迁移入口，改名会让老安装丢数据 |
| 配色预设 id | 首个预设 id 由 `workbench` 改为 `termfold`；旧值不在预设表时回落到同一套颜色，用户无感 |

验证：`dotnet build TermFold.slnx`（Debug/Release）0 警告 0 错误；数据回归 81 项；UI 回归 52 项；PTY 冒烟全部通过；实机启动确认 `TermFold.exe` 拉起的宿主是 `host\TermFold.SessionHost.exe`。
## CI 抖动：管理管道 reset（0.1.0-preview.6）

现象：Ubuntu runner 上 PTY 冒烟约一半概率失败，失败点随机（`OscVerification` 的 create、burst 回放等），客户端栈固定是 `PipeStream.ReadAsyncCore → IOException: Connection reset by peer`；同一提交重跑即通过。

定位与处理：

| 项 | 说明 |
|---|---|
| 触发窗口 | 宿主的监听管道在每次连接后重建（`new NamedPipeServerStream` → `WaitForConnectionAsync` → 交给 `ServeAsync`）。Linux 上这是 Unix domain socket，客户端 connect 可能正好落进旧套接字被替换的瞬间，被内核回 RST（ECONNRESET），而非 EOF/拒绝连接。Windows 命名管道没有这个过程，所以本地 6/6 通过、CI 上两三次一抖。 |
| 只读请求重试 | `ping`/`list` 在连接重置后重试一次（新建连接、50 ms 间隔），重复执行安全。`EnsureHostAsync` 的探测也因此更稳。 |
| create 幂等恢复 | 连接重置后先按调用方给定的会话 id 查一次列表：请求可能已经生效、只是回复丢了；直接重发会误报 `already exists`。查到就直接返回，查不到才重发一次。 |
| 失败可诊断 | 冒烟失败时打印宿主日志尾部（`host.log` 最后 40 行）。之前只有客户端栈，"宿主为什么关连接"无法事后定位。 |

验证：Windows 本地连续 5 轮冒烟全通过、UI 回归 52 项、数据回归 81 项；CI run #24（Ubuntu + Windows 矩阵）通过。注意 0.1.0-preview.5 的安装包仍然可用，本版只影响主机通信的重试与冒烟诊断。
## 设置页保存方式评估

- **立即生效**：优点是无需记得保存；缺点是本页有字号、不透明度、环境变量等需要整体校验的输入，逐控件即时写盘会产生大量中间状态，也失去“取消”的语义，主题/快捷键还会被局部改动反复应用。
- **保存/重置置顶**：能解决发现性，但与表单“从上往下填写、最后确认”的顺序相反，滚动后视线仍要回到顶部。
- **采用方案（已实现）**：操作栏固定在对话框底部、位于滚动区之外，保存/重置/取消始终可见；Esc 等同取消。这样既保留一次性校验与可取消，又不会因为表单变长而找不到按钮。

## 明确保留（不在本轮完成）

| 项 | 原因 / 后续 |
|---|---|
| Host 事件推送替代 3 秒轮询 | 需要协议新增订阅/事件帧并改 Host 调度，属于 preview.3 计划项，单独做回归更稳 |
| AI CLI 专属 resume 接线 | 涉及各 CLI 的参数语义与“恢复启动参数 vs 恢复已退出进程”的产品定义，需单独设计与开关 |
| 界面本地化 | 需要抽取全部中文字符串到资源并补英文，工作量大且影响所有测试文案 |
| 安装/升级/卸载实测与云端 CI | 依赖干净 Windows 环境与远端 runner，本地只能验证脚本编译 |
| ComboBox 弹出层、滚动条主题核对 | 需要逐一截图比对，当前未发现阻塞问题；已修 TextBox 模板黑底与分隔条残留画刷 |
| 工作区拖拽排序 | 已提供右键上移/下移；鼠标拖拽需要处理指针捕获与放置指示，留待下一轮 |
| 终端区域右键被终端自身消费 | 已用常驻 `⋯` 按钮兜底；如需真正接管右键，需要终端控件的事件透传配置 |

## 走查方法

- 检查每个事件处理器是否存在可见入口（发现详情面板、窗格操作缺口）。
- 对真实窗口截图做像素采样，核对主题切换后的分隔条、输入框与提示条（已修 `GridSplitter` 深色画刷残留、TextBox 模板黑底与紫字）。
- 对照 `ShortcutMap` 与 `OnKeyDown`，把残留硬编码快捷键并入目录。
- 对照设置模型，确认侧栏宽度、折叠、快捷键等用户可调状态均已持久化。

证据：[ui-result.json](../artifacts/ui-20261210-213307/verification/ui-result.json)。
## 应用内更新体验（0.1.0-preview.7）

| 项 | 处理 |
|---|---|
| 更新只有一个文字提示的模态框，看不到进度 | 非模态下载窗口：百分比、已下载/总大小、速度与剩余时间；关闭或「后台下载」都不中断，状态栏条目继续显示进度 |
| 下载完只能立刻安装，否则要重新下载 | 下载并校验后可「稍后安装」；安装包与决定写入 `update-state.json`，重启后仍可一键安装；「跳过此版本」对自动检查生效 |
| 安装要跳到 Inno 向导，还要手动退出工作台 | Windows 走 ZIP 自更新：应用关闭后台并退出后，从数据目录的 updater 副本解压、切换目录、启动新版本；8 秒健康检查失败自动回滚；Inno 安装包只用于首次安装与卸载 |
| 右下角没有升级入口 | 状态栏新增更新条目（可下载 / 下载中 / 可安装 / 失败），托盘菜单补「检查更新」与「安装已下载的更新」 |
| 下载中断要从头再来 | HTTP Range 续传，下载目录按「版本 + 文件名」固定，退出后下次启动继续 |

回归：数据 91 项（新增安全解压、目录切换、保留 `unins*`、回滚、计划校验、清理），UI 60 项（新增状态栏条目、非模态窗口、安装计划、跨重启、跳过版本、双向切换、回滚）。另端到端跑过更新器进程：退出码 0、文件替换正确、卸载信息保留、备份清理。

## CI 平台适配（0.1.0-preview.7）

| 项 | 处理 |
|---|---|
| macOS 冒烟卡在 Reconnect：`CoreFxPipe_` 套接字路径超过 104 字符 | 测试改用短管道名，新增 `Wire.FitPipeName` 在 Unix 下把超长名稳定哈希成短名，客户端连接与拉起 host 共用同一名字 |
| macOS 断言 `child working directory preserves spaces` 失败 | `/var` 是 `/private/var` 的符号链接，且长路径在 120 列 PTY 里会折行截断 base64；子进程改为把 cwd 写进文件回报，比较前对两边做规范路径解析 |
| AlmaLinux 安装依赖失败：`curl-minimal` 与 `curl` 互斥 | 仅在缺少 `curl` 命令时安装，优先 `curl-minimal` |
| CI 失败只能靠人工贴日志 | 冒烟与数据验证支持 `TERMFOLD_SMOKE_DIR` / `TERMFOLD_VERIFY_DIR`；CI 失败时上传 `regression-evidence-<runtime 或 distro>`，含宿主日志、状态与数据库快照 |
## 更新包校验的大小写（0.1.0-preview.8）

现象：preview.7 发布后，本地更新提示「更新包与版本不匹配」，但清单、文件名、SHA256 都正确。

原因：仓库改名为 `Barryyue/TermFold` 后，`GITHUB_REPOSITORY` 变成新大小写，清单里的下载地址随之变成 `.../Barryyue/TermFold/releases/download/...`；而客户端常量仍是 `Barryyue/termfold`，`ValidateAsset` 用序数比较整条路径，于是每个真实清单都被判为不匹配。GitHub 的 owner/repository 本身不区分大小写，这个比较过严。

处理：

| 项 | 说明 |
|---|---|
| 客户端比较 | 仓库段改为 `OrdinalIgnoreCase`（主机名同理），版本号、文件名、运行时前缀仍严格匹配；换成别的仓库依旧拒绝 |
| 常量 | `UpdateService.Repository` 改为规范形式 `Barryyue/TermFold` |
| 清单生成 | `create-channel-manifest.ps1` 把仓库段统一转小写，这样仍在旧严格比较逻辑上的 preview.6/.7 客户端也能通过校验；GitHub 对大小写不敏感，下载会重定向 |
| 回归 | UI 回归新增「清单在任意仓库名大小写下都能通过校验」，并断言外部仓库被拒绝 |

验证：UI 回归 61 项通过；`package.ps1` 与 README 里的仓库地址同步为规范大小写。
