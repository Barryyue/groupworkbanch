# preview.2 审查整改验收记录

日期：2026-12-10。基线 `c8c2632`，当前工作区源码版本 `0.1.0-preview.2`。本轮未提交、推送、创建 tag 或发布安装包；preview.1 版本包保持原样。逐项状态见 [remediation-plan.md](remediation-plan.md)。

## 已执行

| 验证 | 结果 | 覆盖 |
|---|---|---|
| `dotnet build TermFold.slnx -c Release -v minimal` | 通过，0 警告/错误 | 全解决方案及打包 Host 依赖 |
| `dotnet run --project src/Workbench.Data/Verification -c Release` | 81 项通过 | 原有 43 项；新增生命周期默认值、设置枚举、参数模板、布局/历史持久化、旧 schema 兼容、导入原子性等 22 项 |
| `./scripts/verify-ui.ps1` | 41 项通过，Passed=true，Error=null | 原有 UI 场景；窗口按钮为矢量图标并校验最大化/还原切换；移除顶部标签栏后标题栏显示文件夹/工作区并支持 F2 就地改名；新终端进入当前工作区成为窗格且窗格头不再有重启按钮；侧栏按目录 → 工作区分层并默认隐藏终端节点、开启后显示；工作区重命名同步标题栏/侧栏/持久化；窗格标题是真正的按钮，点击就地改终端名且不再有 ✎ 按钮；旧后台版本提示按版本去重并在空闲时自动切换；窗格右键菜单与常驻 ⋯ 按钮、成功提示自动消失、详情面板快捷键/状态栏入口、侧栏宽度可拖拽、命令面板键盘导航、全部快捷键可重绑、工作区排序、托盘菜单与配置目录入口、OSC 标题；设置操作栏固定可见与重置；终端背景不透明度在主题模式下生效，并在 Windows 上以亚克力/云母/模糊材质真正透出桌面（屏幕像素级验证）；F2/Shift+F2 分别改终端/工作区；快捷键可重绑并有解析/覆盖存储回归；侧栏折叠箭头只在显示终端节点时出现；侧栏可由状态栏图标/Ctrl+B 收起并持久化，搜索框占用标题行并在完成后还原；对话框有可见边框/阴影与图标关闭按钮；分栏与窗格边框改用主题动态资源，浅色主题不再出现深色分隔条；错误退出保留输出；杀 Host 后三窗格布局/标题/cwd 恢复及工作区全部重启；运行中与已恢复窗格的就地改名都按真实按键路由提交，回车不再重启、Esc 不再关闭已退出窗格 |
| `dotnet run --project tests/Workbench.Smoke -c Release` | 78 项通过 | 见下方分组说明 |
| Inno Setup 6.7 编译最终脚本 | 通过 | 安装/卸载钩子 Pascal 代码；使用最小本地夹具编译，仅作编译验收，不作为交付安装包 |
| PowerShell 脚本语法解析及 `git diff --check` | 通过 | 当前全部 scripts/*.ps1 与补丁格式 |

Smoke 覆盖分组：

- **协议与传输**：JSON 行、超大行拒绝、EOF、字节保真；传输断线后用新连接继续交付，按偏移裁掉重叠回放且每字节只交付一次；回放缓冲已淘汰缺口时报可读错误而不伪造进程退出；重连发现进程被替换则拒绝合并输出。
- **OSC 7 目录**：跨读分片、BEL 与 ST 终止、混合其它 OSC 序列、超长序列有界丢弃后仍能解析下一条、远端主机与不存在目录被忽略、终端字节不被改写；真实 PTY 中会话目录与 `Launch.WorkingDirectory` 同步更新，restart 使用终端报告的目录，非法序列保持上一个有效目录。
- **PTY 行为**：argv/env/cwd、读写、resize、500 条有序输出、并行输入、8 次快速脱离/重附着字节一致、1 MiB 有界回放后缀、退出码与 exit 事件一致。
- **后台生命周期**：Host 崩溃后的历史与精确启动参数恢复、版本返回、受控 shutdown 等待进程退出且无后台重复 shutdown；禁用 replay 时实时输出仍可用且无历史回放；禁用日志不建文件；空闲状态文件不重写；shutdown 回收运行中 PTY 子进程并保留可恢复历史。

最新桌面证据：[ui-result.json](../artifacts/ui-20261210-182312/verification/ui-result.json)，标题栏截图 [window-controls-dark.png](../artifacts/ui-20261210-182312/verification/window-controls-dark.png)、侧栏截图 [sidebar-dark.png](../artifacts/ui-20261210-182312/verification/sidebar-dark.png)。数据 runner 会在临时目录打印证据路径。

Windows CI 已接入真实 UI runner 和结果上传。上述为本机执行结果，云端 CI 尚未运行确认；本轮未重新执行 Linux 桌面或安装验收。原始评审代码行号保留作历史，不用于定位当前实现。

## 发布前仍需完成

- 干净 Windows 上实际安装、运行会话中升级、静默升级阻止、卸载与旧版本数据保留；目前安装器仅通过编译。
- Linux 完整桌面和安装交互、远端 CI 实际结果。
- 事件推送替代 3 秒轮询、AI CLI 专属 resume 接线、LaunchPlan/导入 UI，以及逐步 UI 架构调整。会话恢复仍不重建已终止进程，也不把终端输出落盘。
