# Workbench.Data：持久化、配置和诊断 API

类库目标为 .NET 10，命名空间 `Workbench.Data`，引用 `Microsoft.Data.Sqlite 10.0.0`。首次还原时该包的默认原生 SQLite 依赖触发 NU1903，因此项目显式引用兼容的 `SQLitePCLRaw.bundle_e_sqlite3 2.1.14`，保留 NuGet 审计和 warnings-as-errors。

## 数据位置与数据库行为

```csharp
var store = new WorkbenchStore();
// Windows 默认：%LOCALAPPDATA%\Workbench\workbench.db
var isolated = new WorkbenchStore(@"D:\WorkbenchData");
Console.WriteLine(isolated.DatabasePath);
```

`DataDirectory` 与 `DatabasePath` 为公开只读属性。构造时创建目录/数据库并初始化 schema 1。SQLite 开启 WAL，可能出现 `workbench.db-wal` 和 `workbench.db-shm`；运行中备份推荐使用 `ExportAsync`，不要只复制数据库主文件。每个调用独立打开/关闭连接，事务保证写入原子性，锁等待最多约 5 秒。未使用长生命周期连接，无需 Dispose store。

表 `documents(kind,id,json)` 按类型与 ID 保存 JSON 文档，`PRAGMA user_version=1` 保存数据库版本。遇到更新的数据库或 JSON schema 会抛出异常，保留原库。磁盘、访问、SQLite 锁或格式错误向调用者传播，UI 应展示实际错误；不会自动替换损坏数据。

首次建库仅初始化一次五个工具：`powershell`（pwsh，`-NoLogo`）、`cmd`（cmd）、`claude`（claude）、`codex`（codex）、`custom`（空 executable 的编辑模板）。初始化不会声称这些工具已安装。用户删除工具后重新打开 store 不会再添加。Custom 需要用户设置实际 executable；还可以使用任意新 ID 的 ToolProfile 添加更多工具。

## preview.2 生命周期字段

数据库及 JSON schema 仍为 1。新增字段具有旧文档默认值：`CloseOnExit="graceful"`（另支持 `always|never`）、`RestoreOnHostRestart="ask"`（另支持 `auto|never`）、`ConfirmCloseRunningSessions=true`、`ShowSidebarTerminals=false`（侧栏默认只显示工作区，启用后显示工作区内的终端节点）、`Shortcuts`（命令 id → 快捷键覆盖，默认空表示使用内置值，仅保存与默认不同的项）、`SidebarCollapsed`（左侧面板是否收起，默认展开）。保存设置和导入时校验枚举，错误导入保持原库。

`ToolProfile.ResumeArguments` 默认为空列表，使用与 `Arguments` 相同的参数校验，支持持久化和导出导入。它目前只作为恢复模板保存；普通启动与重启使用原始 Arguments，不隐式添加 AI resume 参数。历史 exited 会话 ID 及布局叶节点保留，终端输出只在 Host 内存中回放，不在数据库保存。

桌面层通过 `Program.CreateSessionClientOptions()` 将数据目录、ReplayEnabled、LogEnabled 传给 Host；设置在启动新 Host 时生效。默认目录保留旧 pipe 并迁移旧 Host 元数据，自定义目录使用目录哈希隔离 pipe。原先 `new WorkbenchStore()` 的类库默认目录与桌面传入目录是不同接口，桌面当前默认路径见 README。

## 模型

所有模型均为公开可变 class，具有无参构造，适用于 UI 编辑与 JSON 序列化；未实现 INotifyPropertyChanged。ID 默认为随机 GUID 的 N 格式字符串，匹配区分大小写。

| 模型 | 属性及默认值 |
| --- | --- |
| `ProjectProfile` | `Id`, `Name`, `Directory`, `IsFavorite=false`, `Environment: Dictionary<string,string>`；还提供 `(string id,string name,string directory,bool isFavorite=false)` 构造 |
| `ToolProfile` | `Id`, `Name`, `Executable`, `Arguments: List<string>`, `Environment: Dictionary<string,string>`, `Color="#7C8CFF"` |
| `AppSettings` | `Theme="dark"`（dark/light）、`FontSize=14`、`FontFamily="Cascadia Mono"`、`CloseToTray=true`、`ReplayEnabled=true`、`LogEnabled=false`、`GlobalEnvironment`、`GlobalProxy=""` |
| `SavedLayout` | nullable `SelectedProjectId`, `SelectedSessionId`, `SecondarySessionId`；`SplitOrientation="vertical"`（vertical/horizontal） |
| `ProjectLaunchPlan` | `Id`, `ProjectId`, `Name="Default"`, `ToolId="powershell"`, nullable `WorkingDirectory`, nullable `Arguments`, `Environment` |
| `SessionMetadata` | `Id`, `ProjectId`, `ToolId`, nullable `LaunchPlanId`, `Title`, `WorkingDirectory`, `CreatedAt`, `LastUsedAt`（UTC now）, nullable `ExitCode`, `IsPinned=false` |
| `WorkbenchSnapshot` | `SchemaVersion=1`, `Projects`, `Tools`, `Settings`, `Layout`, `LaunchPlans`, `Sessions` |

保存校验：必需的 ID/名称非空，项目 Directory 非空；Theme、SplitOrientation 与字号有效；环境名不能含 `=`/NUL、值非 null 且无 NUL。Tool.Executable 允许空值以保存 Custom 编辑草稿。保存不会执行工具或要求路径已存在，路径检查使用诊断 API。

## WorkbenchStore API

```csharp
IReadOnlyList<ProjectProfile> LoadProjects(); // 收藏优先，再按名称排序
void SaveProject(ProjectProfile project);   // 按 ID upsert
void DeleteProject(string id);
IReadOnlyList<ToolProfile> LoadTools();
void SaveTool(ToolProfile tool);
void DeleteTool(string id);
AppSettings LoadSettings();
void SaveSettings(AppSettings settings);
SavedLayout LoadLayout();
void SaveLayout(SavedLayout layout);
IReadOnlyList<ProjectLaunchPlan> LoadLaunchPlans(string? projectId = null);
void SaveLaunchPlan(ProjectLaunchPlan plan);
void DeleteLaunchPlan(string id);
IReadOnlyList<SessionMetadata> LoadSessions(string? projectId = null, int limit = 100);
void SaveSession(SessionMetadata session);
void DeleteSession(string id);
WorkbenchSnapshot LoadSnapshot();
Task ExportAsync(string path, CancellationToken cancellationToken = default);
Task<ImportResult> ImportAsync(string path, bool replace = false,
    CancellationToken cancellationToken = default);
```

`Load*` 返回独立对象，编辑后需要显式 Save。Delete 删除不存在的 ID 也可完成。`DeleteProject` 在同一事务中删除对应启动方案与会话记录，并清空受影响的 layout 引用。`DeleteSession` 清空对应 selected/secondary 引用。`DeleteTool`/`DeleteLaunchPlan` 保留历史元数据；UI 恢复时应重新查找关联工具/方案，并处理工具被删除的情况。API 允许孤立的关联 ID，便于分步保存，调用 UI 负责维持跨对象一致性。

`LoadSessions` 返回 pinned 优先、最近使用优先的记录；`limit=0` 返回空列表。`LoadSnapshot`、导出包括全部会话，不受默认 100 条限制。SessionMetadata 是恢复启动选项和近期列表的记录；本库不保存运行中 PTY、进程句柄、完整终端缓冲区，不会把历史会话标记为仍在运行。ReplayEnabled/LogEnabled 为持久化偏好，具体录制/重放行为由终端层实现。

同步 Load/Save 适合少量本机配置；大量记录或慢磁盘上，UI 可用 Task.Run 移出 UI 线程。异步导入导出的 JSON 文件读写可取消；SQLite 事务部分为同步操作，写入之间检查取消并回滚未提交事务。

## JSON 导入与导出

```csharp
await store.ExportAsync(@"D:\backup\workbench.json");
var result = await isolated.ImportAsync(@"D:\backup\workbench.json", replace: true);
// result: Projects, Tools, LaunchPlans, Sessions, Replaced
```

导出从一致的数据库事务读取快照，在目标同目录创建临时文件，写入成功后替换目标。目标父目录需已存在。禁止直接覆盖自身 SQLite 主文件/WAL/SHM。

`replace=false`（默认）按各集合的 ID 合并，保留未出现的旧条目；Settings/Layout 整体替换。`replace=true` 全量替换，快照中没有的条目会删除；不会重新填入五个默认工具。先完整解析与校验（含重复 ID/schema），再用一个事务写入；解析、校验或事务失败时保持原数据。JSON 属性名大小写不敏感，忽略额外未知字段；模型缺省字段采用默认值。导出没有加密：配置中的环境变量/代理值也会导出。库不记录环境变量值、不写诊断日志；调用端负责导出文件的存放位置与保护。

## 环境变量与启动方案

```csharp
var settings = store.LoadSettings();
var project = store.LoadProjects().First();
var tool = store.LoadTools().First(t => t.Id == "powershell");
var plan = store.LoadLaunchPlans(project.Id).FirstOrDefault(p => p.ToolId == tool.Id);
var launch = EnvironmentResolver.ResolveLaunch(settings, tool, project, plan);
// launch: Executable, Arguments, WorkingDirectory, Environment
// 交给终端层使用 argv 启动；本库不创建交互终端。
```

覆盖顺序由低到高：**当前进程环境 → GlobalProxy 提供的 HTTP_PROXY/HTTPS_PROXY/ALL_PROXY → GlobalEnvironment → Tool.Environment → Project.Environment → ProjectLaunchPlan.Environment**。显式环境值可覆盖代理默认值；空字符串也是有效覆盖值，不代表删除变量。GlobalProxy 留空则不添加代理，也不清除继承的代理。Windows 键比较忽略大小写，其他平台使用区分大小写比较。Resolver 返回新字典，不修改传入模型或系统环境。

```csharp
Dictionary<string,string> env = EnvironmentResolver.Resolve(
    settings, tool, project, plan, includeProcessEnvironment: true);
// 可使用只有 Environment 的 ProjectLaunchPlan 表示一次性会话覆盖：
var once = new ProjectLaunchPlan { Environment = new() { ["MODE"] = "dev" } };
var sessionEnv = EnvironmentResolver.Resolve(settings, tool, project, once);
```

`ResolveLaunch` 会检查 plan 的 ProjectId/ToolId 对应传入对象。WorkingDirectory 取非空 plan.WorkingDirectory，否则 project.Directory。plan.Arguments 为 null 时继承工具参数；空列表表示有意清空工具参数。普通 Resolve 只执行环境分层，不要求 plan ID 对应。

## 启动诊断

```csharp
var diagnostics = new DiagnosticsService();
var report = await diagnostics.CheckAsync(tool, launch.WorkingDirectory, launch.Environment,
    timeout: TimeSpan.FromSeconds(5), cancellationToken: ct);
// report.Executable: Requested,Found,FullPath,Error
// report.WorkingDirectoryExists
// report.Version: Attempted,Succeeded,Version,ExitCode,TimedOut,Error
// report.Connectivity: Attempted,Reachable,StatusCode,TimedOut,Error
```

`ResolveExecutable(string executable,string? workingDirectory=null,IReadOnlyDictionary<string,string>? environment=null)` 使用给定环境（省略则当前进程环境）的 PATH/PATHEXT。Windows 支持 `.exe/.com/.cmd/.bat` 与 PATHEXT 顺序、带空格路径、显式绝对或相对路径。裸命令先查 cwd，再查 PATH；Unix 要求执行权限。解析阶段只检查文件存在与扩展名/权限，不保证文件可执行，实际启动错误由 Version 反映。

CheckAsync 检查 cwd，再执行静态 `--version`（cmd.exe 使用固定 `/d /c ver`），不会执行 Tool.Arguments 或启动方案参数。Windows cmd/bat 版本探测使用固定 cmd 包装；含 `%`/`!`/双引号/换行的脚本路径返回错误，避免 cmd 的变量展开。对不支持 --version 的工具，版本检查可能失败；这与“exe 存在”的结果相互独立。

默认超时 5 秒，允许范围 `(0,2 分钟]`。同时读取 stdout/stderr、限制内存捕获量、超时终止进程树；调用者取消传播 OperationCanceledException。外部进程的完整输出与异常文本不放入诊断报告，仅提取成功输出中的版本数字，避免把 token/环境输出传给 UI。进程返回非零或未识别出版本号时 Succeeded=false。

默认 `connectivityUrl=null`，不创建网络请求。明确传 URL 时使用无默认凭证、不带 Cookie、不自动重定向的 HTTP HEAD；也可单独调用 `CheckConnectivityAsync(Uri url,TimeSpan? timeout=null,CancellationToken=default)`。仅接受无 user-info 的 HTTP(S) 绝对 URL。Reachable 表示收到 HTTP 响应，404/500 也代表服务器可达；UI 应结合 StatusCode 展示健康状态。不会把 URL 或网络异常原文放入报告。

## Git API

```csharp
var git = new GitService(executable: "git", timeout: TimeSpan.FromSeconds(10));
GitStatusResult status = await git.GetStatusAsync(project.Directory, ct);
GitCommandResult branch = await git.GetBranchAsync(project.Directory, ct);
GitCommandResult working = await git.GetDiffAsync(project.Directory, path: "src/file.cs", cancellationToken: ct);
GitCommandResult staged = await git.GetDiffAsync(project.Directory, path: null, staged: true, cancellationToken: ct);
```

只执行只读本地命令，使用 `ProcessStartInfo.ArgumentList`，Git 必须解析为原生 executable；不会通过 cmd/bash 拼接命令。路径位于 `--` 后，开启 `--literal-pathspecs`，空格、`&`、方括号、通配符均按字面参数传递。关闭 pager、ext-diff、textconv、fsmonitor、optional locks、终端认证提示；不请求网络、不运行 fetch、不改变配置或 Git 历史。清除继承的其他 GIT_* 变量，防止外部 GIT_DIR/GIT_INDEX_FILE 等把工作目录查询指向另一仓库。忽略子模块内部变化。

Status 使用 porcelain v1 -z，结构化返回 Branch/IsDetached/Entries（IndexStatus、WorkTreeStatus、Path、OriginalPath）；支持未提交过的新仓库分支。Branch API 对 detached HEAD 返回成功且 Output 为空。Command 结果含 Succeeded/Output/ExitCode/TimedOut/Truncated/Error；状态查询含同类执行状态。输出上限为每个流 128 Ki 字符，大 diff/status 的 Truncated=true，UI 应提示结果不完整。Git 错误输出不直接传回，非仓库/缺少 Git/超时均返回失败状态。Diff 输出是用户请求查看的仓库内容，应按源文件内容处理。

## 构建与可复现验证

```powershell
dotnet build src/Workbench.Data/Workbench.Data.csproj -c Release --nologo
dotnet run --project src/Workbench.Data/Verification/Workbench.Data.Verification.csproj --nologo
```

Verification 是无额外测试框架依赖的可执行 smoke：在自身输出目录 artifacts 下创建隔离数据库、JSON 和临时 Git 仓库；不创建 commit/push。通过逐条断言验证模型持久化、全量 JSON 往返、无效导入原子性、schema 检查、环境每层覆盖及代理优先级、Windows PATH/PATHEXT 与 cmd/bat、诊断原始输出不外泄、超时/取消、真实 Git status/branch/diff 与特殊字符字面路径。验证结束输出结果目录，目录内 results.json 记录通过项目及真实 dotnet 版本。测试要求 dotnet/git 可用；Windows 上超时 fixture 还要求 pwsh。
