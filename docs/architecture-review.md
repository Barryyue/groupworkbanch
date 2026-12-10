# 架构与产品化走查（2026-12-11）

范围：`src/Workbench.Desktop`、`Workbench.SessionHost`、`Workbench.Sessions`、`Workbench.Protocol`、`Workbench.Data`、`tests/`、`scripts/`。方法：两路只读审计（桌面交互/逻辑、后台并发/性能）+ 热路径逐行检查 + 真实桌面与 PTY 回归。

## 本轮已修

### P0 · 数据与崩溃

| 问题 | 处理 |
|---|---|
| 设置保存用 `new AppSettings` 重建对象，静默清空快捷键、侧栏宽度/折叠态 | 改为克隆当前设置后逐字段覆盖；新增“保存后快捷键仍保留”回归 |
| “项目设置 → 移除项目”绕过工作区关闭、把已清理的布局重新写回，留下无法回收的后台 PTY | 统一走 `RemoveProjectFromListAsync`（先关工作区、再删项目、最后保存一次） |
| `RefreshAsync` 尾部的延迟后台切换在 try/catch 之外，`async void` 定时器会把异常抛到 Dispatcher | Tick 处理与延迟切换都加异常兜底；失败显示提示并记录日志 |
| 单条 `DeleteAsync` 失败被当成“后台断线”，中断整轮刷新 | 每个退出的会话独立 try/catch，失败只记录并保留待清理标记 |
| 继承的完整进程环境被写入 state 并随每次 list 回传（凭据落盘/明文回传） | 桌面只把显式覆盖层放进 `LaunchSpec.Environment`；Host 加载旧 state 时丢弃与本进程环境相同的继承项 |

### P0 · 会话生命周期

| 问题 | 处理 |
|---|---|
| PTY EOF 后无界等待 `WaitForExit`，子孙进程持有从端时会话永远 `running` | 收尾改为 5 秒 deadline；未回收时以 `-1` 结束并保证发布 exit、落盘状态 |
| restart 跨 Stop/Spawn 非原子，list/attach/delete 可能撞上中间态并产生孤儿进程 | 引入 `_restarting` 集合；restart 全程标记，delete/attach 明确拒绝并提示重试 |

### P1 · 性能

| 问题 | 处理 |
|---|---|
| 回放裁剪在锁内 `ToArray + Clear + 重排`，小包输出下 O(n²) | 改为 `LinkedList`，裁剪与插回都是 O(1) |
| 每帧输出都 `AsSpan(skip).ToArray()`，skip=0 也复制 | skip 为 0 时直接复用帧数组 |
| 无订阅者仍逐帧构造 `Message`（JSON+base64） | 无订阅者时跳过序列化 |
| 3 秒/15 秒轮询在托盘隐藏时继续跑 | 隐藏时停止定时器，显示/托盘恢复时重启并立即刷新 |
| 拖动侧栏分隔条每个 pointer move 都写 SQLite | 拖动只更新布局，释放时落库一次 |
| 透明度快捷键每次都重跑 AtomUI 主题管理器 | 拆出 `ApplyTerminalSurface`，只更新画刷/背景材质/accent |
| 复用终端每次重渲染都重复 `AttachConnection`、指针 handler 累加 | 每会话只挂一次连接；移除终端控件上重复的指针订阅 |

### P1 · 一致性 / 可访问性

| 问题 | 处理 |
|---|---|
| 快捷键录制时按 Esc 会直接关闭对话框并丢弃整批修改 | `FormDialog.EscapeHook` 让录制态消费 Esc |
| `Alt+Shift+方向键调整大小` 只有文案没有绑定 | 新增 `pane.resize-left/right/up/down` 并纳入可自定义目录 |
| 标题栏提示把工作区重命名写成 F2 | 改为 Shift+F2 |
| 表单没有默认按钮/初始焦点；4 个图标按钮无可访问名称；提示条不播报 | 保存键 `IsDefault`、首个输入框聚焦、补 `AutomationProperties.Name`、`NoticeText` 加 live region |
| 合并导入仍会覆盖 settings/layout | 仅 `replace=true` 时写入；新增合并/替换两种导入回归 |
| Host 参数解析在 try 之外，非法参数直接崩溃且无日志 | `TryParse` + 日志 + 返回码 2 |

## 仍建议排期（未在本轮完成）

### P1

1. **协议二进制帧**：output/exit 走 `len|kind|payload`，控制消息保留 JSON；去掉 `JsonElement` 中转与 base64，可显著降低高输出会话的 CPU/GC。
2. **常驻管理连接 + 事件推送**：替换每 3 秒新建命名管道与全量 `list`，由 Host 的 `_changed` 广播 `session-changed`。
3. **`WorkbenchStore` 并发保护**：`DeleteSession`/`DeleteProject` 是读-改-写，需实例级 `SemaphoreSlim` 或 SQL 条件更新。
4. **PTY 读取可取消**：给 pump 加 `CancellationToken`，并订阅 `ProcessExited` 作为第二退出来源，避免依赖 EOF。
5. **`Resize`/`Kill` 的 sync-over-async**：UI 线程上最多阻塞 20 秒，应改为折叠（coalescing）异步发送。
6. **Attach 快照在锁内复制 1 MiB**：锁内只快照引用列表，出锁再拼接/序列化。
7. **状态写放大**：resize 不应触发全量 state 重写；管理操作末尾重复两次 `SaveState` 可合并。

### P2

8. `LoadState` 单条坏记录容错；恢复会话 `ExitCode` 不要伪造 `-1`。
9. 日志文件名按 pipe 区分，避免多实例轮转冲突。
10. 删除 `WorkbenchStore.Json` 死字段，统一 JSON options；`LoadLayout` 增加深度校验。
11. 错误提示本地化（不再直接透出宿主英文异常）。
12. 工具预设“删除”按钮禁用态与空状态。
13. 统一尺寸/字号常量（标题栏 236 vs 侧栏默认 248 等）。
14. 恢复会话的 `CloseOnExit` 语义与设置文案对齐。
15. 托盘隐藏期间保留低频探测，避免“回来发现一堆已退出窗格”。

## 验证

- `dotnet build TermFold.slnx -c Release`：0 警告 / 0 错误
- 数据回归：**81 项通过**
- 真实桌面验收：**38 项通过**
- PTY / Host 冒烟：全部通过
