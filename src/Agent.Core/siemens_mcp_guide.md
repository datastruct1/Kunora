# 方案 B 开发指导：KAgent 轻量 MCP Client + 西门子 Openness MCP Server

本指南带你从 0 搭出一个**轻量可用的第一版**：
- **`Agent.Core`**：新增极简 `stdio` MCP Client（~200 行），把外部 MCP 工具无缝适配为 `IAgentTool` 注册进现有 `ToolRegistry`（自动复用审批弹窗、完全授权、Diff 预览、历史回溯）。
- **`Siemens.McpServer`**：独立的 `.NET Framework 4.8` / `x64` Console 进程，封装 TIA Portal Openness（隔离版本依赖与 STA 线程，崩溃也不拖垮 KAgent）。

---

## 一、总体架构

```text
KAgent (Agent.View / net48)
   │
   ▼
Agent.Core (netstandard2.0)
   ├── ToolRegistry
   │     ├── ReadFileTool / WriteFileTool / ... (现有本地工具)
   │     └── McpToolAdapter : IAgentTool        (新增：代理调用 MCP)
   └── Mcp/
         ├── McpServerConfig.cs                 (配置：exe 路径、参数、环境变量)
         ├── McpStdioClient.cs                  (stdio JSON-RPC 2.0 客户端)
         └── McpToolAdapter.cs                  (将 MCP tool 包装为 IAgentTool)
   │
   │  stdin / stdout (逐行 UTF-8 JSON-RPC 2.0)
   ▼
Siemens.McpServer (net48 / x64 Console)
   ├── Program.cs                               (JSON-RPC 循环：initialize / tools/list / tools/call)
   ├── StaDispatcher.cs                         (Openness 专用单线程 STA 调度器)
   └── TiaService.cs                            (连接 TIA、列设备/块、导出/导入、编译)
```

> **⚠️ 避坑第一条（最重要）**
> `stdio` MCP 协议里，**`stdout` 只能输出合法的 JSON-RPC 消息（一行一条 JSON）**！
> `Siemens.McpServer` 里**绝不能**用 `Console.WriteLine("调试信息")`，所有日志必须写到 `Console.Error.WriteLine(...)`（`stderr`）。

---

## 二、MCP `stdio` 协议最小集合（JSON-RPC 2.0）

第一版只需要实现 4 条消息，逐行 `\n` 分隔（UTF-8 无 BOM）：

### 1. `initialize`（客户端 → 服务端）
```json
{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"KAgent","version":"1.0.0"}}}
```
服务端返回：
```json
{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2024-11-05","capabilities":{"tools":{}},"serverInfo":{"name":"Siemens.McpServer","version":"0.1.0"}}}
```

### 2. `notifications/initialized`（客户端 → 服务端，无 `id`，无需回复）
```json
{"jsonrpc":"2.0","method":"notifications/initialized"}
```

### 3. `tools/list`（客户端 → 服务端）
```json
{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}
```
服务端返回：
```json
{"jsonrpc":"2.0","id":2,"result":{"tools":[{"name":"tia_ping","description":"检查 TIA MCP 服务状态","inputSchema":{"type":"object","properties":{}}}]}}
```

### 4. `tools/call`（客户端 → 服务端）
```json
{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"tia_ping","arguments":{}}}
```
服务端返回：
```json
{"jsonrpc":"2.0","id":3,"result":{"content":[{"type":"text","text":"TIA MCP 服务正常运行"}],"isError":false}}
```

---

## 三、任务拆解与伪代码指导

### 任务 1：在 `Agent.Core` 新增轻量 MCP Client

新建目录 `src/Agent.Core/Mcp/`（SDK 风格 `netstandard2.0`，自动纳入编译）。

#### 1.1 `McpServerConfig.cs`
```csharp
class McpServerConfig:
    string Name          // 例如 "siemens-tia"
    string Command       // 例如 "E:\\...\\Siemens.McpServer.exe"
    string Arguments     // 可选启动参数
    string WorkingDir    // 可选工作目录
    Dictionary<string, string> Env
```

#### 1.2 `McpStdioClient.cs`
关键点：
- 用 `ProcessStartInfo` 启动子进程：`UseShellExecute = false`, `RedirectStandardInput = true`, `RedirectStandardOutput = true`, `RedirectStandardError = true`, `CreateNoWindow = true`, `StandardOutputEncoding = Encoding.UTF8`, `StandardErrorEncoding = Encoding.UTF8`。
- 内部维护：
  - `int _nextId`（用 `Interlocked.Increment`）
  - `ConcurrentDictionary<int, TaskCompletionSource<JObject>> _pending`
  - `SemaphoreSlim _writeLock = new SemaphoreSlim(1, 1)`（防止并发写 `stdin` 串行）
- 后台读线程循环 `reader.ReadLineAsync()`：
  1. 忽略空行或非 `{` 开头的行。
  2. `JObject.Parse(line)`，取 `id`。
  3. 如果 `_pending.TryRemove(id, out var tcs)`，调用 `tcs.TrySetResult(obj)`。
- 三个核心方法：
  1. `StartAsync(ct)`：启动进程 → 发送 `initialize` → 发送 `notifications/initialized`。
  2. `ListToolsAsync(ct)`：发送 `tools/list` → 解析 `result.tools` 返回 `List<McpToolInfo>`（含 `Name`, `Description`, `InputSchema`）。
  3. `CallToolAsync(name, args, ct)`：发送 `tools/call` → 从 `result.content` 拼接所有 `type == "text"` 的 `text`；如果 `result.isError == true`，前面加上 `"错误："`（这样 `AgentRunner` 的连续失败检测和 UI 报错标红会自动生效！）。
- `Dispose()`：关闭 `stdin`，尝试结束子进程并取消所有 `_pending`。

> **C# 7.3 提示**：`netstandard2.0` 下别用 `using var` 或 `System.Text.Json`，直接沿用项目已有的 `Newtonsoft.Json.Linq`。

#### 1.3 `McpToolAdapter.cs`
```text
class McpToolAdapter : IAgentTool:
    private readonly McpStdioClient _client
    public string Name { get; }
    public string Description { get; }
    public JObject ParametersSchema { get; }
    public ToolRiskLevel RiskLevel { get; }

    // 简单风险分级规则（后续可在 MCP 工具元数据里细化）
    static ToolRiskLevel GuessRiskLevel(string name):
        如果 name 包含 import / write / create / delete / compile / download -> Write 或 Dangerous
        否则 -> ReadOnly

    public Task<string> ExecuteAsync(JObject arguments, CancellationToken ct):
        return _client.CallToolAsync(Name, arguments ?? new JObject(), ct)
```

---

### 任务 2：新建 `src/Siemens.McpServer` 独立进程

在 Visual Studio 中新建 **控制台应用（.NET Framework 4.8）**，命名为 `Siemens.McpServer`，**平台目标务必设为 `x64`**。

#### 2.1 `Program.cs`（第一版先不接 TIA，用假数据跑通协议！）
伪代码流程：
```text
1. 设置 Console.InputEncoding / OutputEncoding = new UTF8Encoding(false)（无 BOM）
2. 初始化 StaDispatcher（单线程 STA）和 TiaService
3. 循环读取 Console.In.ReadLine()：
   - 为空 -> break
   - 解析为 JObject，读取 id 和 method
   - switch (method):
       "initialize"                -> 回复 protocolVersion 与 capabilities.tools
       "notifications/initialized" -> 不回复
       "tools/list"                -> 回复工具列表（第一版先放 tia_ping、tia_list_blocks）
       "tools/call"                -> 取 params.name 与 params.arguments，分发给 TiaService
                                      捕获异常时返回 isError = true
       default                     -> 若有 id，返回 JSON-RPC error (-32601 Method not found)
   - WriteResponse(json)：一行输出 Console.Out.WriteLine(json); Console.Out.Flush();
```

#### 2.2 `StaDispatcher.cs`（Openness 必坑点！）
TIA Portal Openness 是 COM/WPF 系接口，很多调用必须在 **STA 线程**执行。
```text
class StaDispatcher : IDisposable:
    BlockingCollection<Action> _queue
    Thread _thread (IsBackground = true, SetApartmentState(ApartmentState.STA))

    Task<T> InvokeAsync<T>(Func<T> func):
        tcs = new TaskCompletionSource<T>()
        _queue.Add(() => {
            try   { tcs.SetResult(func()); }
            catch (Exception ex) { tcs.SetException(ex); }
        })
        return tcs.Task
```

#### 2.3 `TiaService.cs`（按阶段接入 Openness）
- **阶段 1（跑通链路）**：只实现 `tia_ping`（返回当前进程位数 `IntPtr.Size * 8`、.NET 版本、时间戳）。
- **阶段 2（接入真 TIA）**：
  1. 添加引用 `Siemens.Engineering.dll`（设为 `Copy Local = False`），并在 `AppDomain.CurrentDomain.AssemblyResolve` 中按本机 TIA Portal 安装路径动态加载。
  2. 将当前 Windows 账号加入 `Siemens TIA Openness` 用户组（改完需注销重登）。
  3. 依次实现最小 6 工具：
     - `tia_connect`：枚举 `TiaPortal.GetProcesses()` 附加到已打开实例（或按路径打开 `.apXX`）
     - `tia_list_devices`：遍历 `project.Devices` 返回设备/PLC 清单
     - `tia_list_blocks`：遍历 `PlcSoftware.BlockGroup` 返回 OB/FB/FC/DB
     - `tia_export_block`：导出指定块为 XML 文件并返回路径/内容
     - `tia_import_block`：从 XML 导入覆盖块（风险设为 `Write`）
     - `tia_compile_plc`：调用 `ICompilable.Compile()`，结构化返回错误与警告

---

### 任务 3：在 `KAgent`（`Agent.View`）中挂载测试

在 `src/Agent.View/App.xaml.cs` 注册工具处（先写死路径测试，后续再做到设置页 JSON 配置）：
```text
1. 检查 Siemens.McpServer.exe 是否存在（不存在就跳过，不影响 KAgent 正常启动）
2. 异步/启动时调用 client.StartAsync() -> client.ListToolsAsync()
3. 对每个 McpToolInfo，调用 toolRegistry.Register(new McpToolAdapter(client, info))
4. 应用退出时（OnExit）调用 client.Dispose() 关闭子进程
```

---

## 四、推荐验证顺序

1. **单独测 MCP Server**（不启动 KAgent）：
   在 PowerShell 里管道喂两条 JSON，确认 `stdout` 只输出合法 JSON-RPC：
   ```powershell
   '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}' + "`n" + '{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}' | .\Siemens.McpServer.exe
   ```
2. **挂进 KAgent 测 `tia_ping`**：
   打开 KAgent 问：“帮我调用 tia_ping 检查西门子 MCP 服务是否在线”。
3. **挂进真 TIA Portal Openness**：
   先打开一个测试项目，让 KAgent 调用 `tia_connect` → `tia_list_devices` → `tia_list_blocks` → `tia_export_block`。

---

## 五、后续可扩展方向（第一版跑通后再做）
- 在「设置 → 工具与安全」增加 **MCP 服务器管理**（读取 `mcp.json`，支持增删启停外部任意 MCP 服务）。
- 给 `McpStdioClient` 增加断线自动重连与超时保护。
- 为 `tia_import_block` 在审批弹窗中提供结构化 XML/SCL Diff 预览。
