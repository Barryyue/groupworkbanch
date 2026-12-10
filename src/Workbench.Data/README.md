# Workbench.Data

.NET 10 SQLite 配置持久化与本地诊断类库，命名空间 `Workbench.Data`。

完整模型、API、默认数据位置 `%LOCALAPPDATA%\Workbench\workbench.db`、环境覆盖顺序、JSON 导入导出与恢复限制见 [数据文档](../../docs/data.md)。

```powershell
dotnet build src/Workbench.Data/Workbench.Data.csproj -c Release --nologo
dotnet run --project src/Workbench.Data/Verification/Workbench.Data.Verification.csproj --nologo
```

默认不发网络请求；版本诊断仅返回版本数字和执行状态。保存的环境值和 JSON 导出为明文。会话只持久化启动/近期元数据；录制、重放和重新创建交互终端由 UI/终端层负责。
