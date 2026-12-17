# PortalAgent 工具开发手把手指南（边看边写版）

> 本文档结合当前仓库结构（`Agent.Core` 基于 `netstandard2.0`，`Agent.View` 基于 `.NET Framework 4.8` WPF）整理，按**推荐开发顺序**拆解接下来要完成的所有工具与安全审批机制，供你边看边写。

---

## 一、当前工具全景与开发路线图

| 顺序 | 模块 / 工具名 | 类名 / 接口名 | 风险等级 | 状态 | 核心作用 |
| :-: | :--- | :--- | :--- | :---: | :--- |
| - | `get_current_time` | `GetCurrentTimeTool` | `ReadOnly` | ✅ 已完成 | 获取本机当前时间 |
| - | `list_directory` | `ListDirectoryTool` | `ReadOnly` | ✅ 已完成 | 列出单层目录内容 |
| - | `read_file` | `ReadFileTool` | `ReadOnly` | ✅ 已完成 | 读取指定文件文本内容 |
| - | `search_file` | `SearchFileTool` | `ReadOnly` | ✅ 已完成 | 递归按文件名/内容关键字搜索 |
| **1** | `write_file` | `WriteFileTool` | `Write` | ⏳ 待开发 | 新建或覆写本地文件（如 `.scl` / `.cs`） |
| **2** | 人工审批闸门 | `IToolApprovalService` + `AgentRunner` | 拦截 `Write` / `Dangerous` | ⏳ 待开发 | **强烈建议紧跟 `WriteFileTool` 完成**，保护所有写/高危操作 |
| **3** | `edit_file` | `EditFileTool` | `Write` | ⏳ 待开发 | 局部精确替换文件内容，避免整文件重写出错 |
| **4** | `delete_file` | `DeleteFileTool` | `Dangerous` | ⏳ 待开发 | 删除单个指定文件（禁止删目录） |
| **5** | `run_command` | `RunCommandTool` | `Dangerous` | ⏳ 待开发 | 执行本机命令行（如 `dotnet build` / 脚本校验） |
| **6** | `read_file` 进阶 | `ReadFileTool` 分页参数 | `ReadOnly` | 💡 进阶升级 | 支持 `start_line` / `line_count` 分段带行号读取 |
| **7** | 西门子领域工具 | `Agent.Tools.Siemens` | `ReadOnly` / `Write` / `Dangerous` | 🔭 远期规划 | SCL 规范检查、TIA Openness 导出/导入/编译 |

> [!TIP]
> **为什么把“人工审批闸门”放在第 2 位？**
> 一旦有了 `write_file`，Agent 就具备改写本地文件的能力。紧接着把 `IToolApprovalService` 接进 `AgentRunner`，后续的 `edit_file`、`delete_file`、`run_command` 都能直接复用同一套弹窗确认保护，开发与测试更安心。

---

## 二、逐个任务开发卡片

### 任务 1：`WriteFileTool`（`write_file`）

- **目标文件**：`src/Agent.Core/Tools/WriteFileTool.cs`
- **风险等级**：`ToolRiskLevel.Write`
- **工具名**：`write_file`
- **建议 Description**：
  > `"将完整文本内容写入指定本地文件。支持自动创建不存在的父目录；当目标文件已存在时默认拒绝覆盖，除非显式传入 overwrite=true。"`

#### 1. `ParametersSchema` 设计
三个参数平级放在 `properties`   中，必填项为 `path` 和 `content`：
- `path`（`string`，必填）：`"要写入的目标文件绝对路径"`
- `content`（`string`，必填）：`"要写入文件的完整文本内容"`
- `overwrite`（`boolean`，可选）：`"当文件已存在时是否允许覆盖，默认 false"`

#### 2. 实现步骤（分步引导）
1. **解析并校验参数**：
   - 取出 `path = ((string)arguments?["path"])?.Trim()`。
   - 检查 `!string.IsNullOrWhiteSpace(path)`，且 `Path.IsPathRooted(path)` 为真（拒绝相对路径，防止写入未知工作目录）。
   - 检查 `!Directory.Exists(path)`（防止模型把文件夹路径当成文件路径）。
   - 检查 `content` 字段是否存在且非 `Null`（**注意：允许写入空字符串 `""`，不能用 `string.IsNullOrEmpty` 拦截**）：
     ```csharp
     var contentToken = arguments?["content"];
     if (contentToken == null || contentToken.Type == JTokenType.Null)
         return Task.FromResult("错误：缺少参数 content。");
     var content = (string)contentToken ?? string.Empty;
     ```
   - 解析 `overwrite`：
     ```csharp
     var overwrite = arguments?["overwrite"]?.Value<bool>() ?? false;
     ```
2. **防误覆盖检查**：
   - 记录 `var existed = File.Exists(path);`
   - 若 `existed && !overwrite`，直接返回：
     `"错误：目标文件已存在，为防误覆盖已中止；若确认覆盖请将 overwrite 设为 true。"`
3. **自动创建父目录并写入**：
   - `var dir = Path.GetDirectoryName(path);`
   - 若 `!string.IsNullOrWhiteSpace(dir)`，调用 `Directory.CreateDirectory(dir);`
   - 写入文件（放到 `Task.Run` 或直接同步写均可，建议加 `try/catch` 捕获 `UnauthorizedAccessException` / `IOException` 返回可读错误）。
   - 统计行数（如按 `\n` 计数）与字符数 `content.Length`，返回清晰摘要：
     `$"写入成功（{(existed ? "覆盖" : "新建")}）：{path}，共 {lineCount} 行，{content.Length} 字符。"`
4. **注册工具**：在 [App.xaml.cs](file:///e:/PortalAgent/src/Agent.View/App.xaml.cs) 的 `ToolRegistry` 中加上 `registry.Register(new WriteFileTool());`。

#### 3. `netstandard2.0` 避坑点
- **编码请用无 BOM UTF-8**：`File.WriteAllText(path, content, new UTF8Encoding(false))`。`.NET` 默认 `Encoding.UTF8` 带 BOM，写 `.scl`、`.json`、`.cs` 或脚本时无 BOM 兼容性最好。
- 若参数 `overwrite` 被模型误传成字符串 `"true"`，用 `arguments?["overwrite"]?.Value<bool>()` 时注意外层放进 `try/catch` 或先判 `Type == JTokenType.Boolean` 更稳。

#### 4. 聊天框验收 Prompt
> “在 `E:\PortalAgent\scratch_motor.scl` 写一个简单的电机启保停 SCL 功能块代码；写完后再在末尾追加一句注释并覆盖保存。”
- 预期：第 1 次新建成功；第 2 次若未传 `overwrite=true` 会收到提示并主动重试传 `overwrite=true` 成功覆盖。

---

### 任务 2：人工审批闸门（`IToolApprovalService` + `AgentRunner` + WPF 弹窗）

> [!IMPORTANT]
> `ToolRiskLevel` 已经在 [ToolRiskLevel.cs](file:///e:/PortalAgent/src/Agent.Core/Tools/ToolRiskLevel.cs) 
中定义好了，本任务就是让它真正生效，拦截所有 `Write` 和 `Dangerous` 操作。

#### 1. Core 层接口：`src/Agent.Core/Tools/IToolApprovalService.cs`
定义极简异步接口：
```csharp
using Agent.Core.Models;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    public interface IToolApprovalService
    {
        Task<bool> ApproveAsync(
            ToolCall toolCall,
            ToolRiskLevel riskLevel,
            CancellationToken cancellationToken = default(CancellationToken));
    }
}
```

#### 2. Core 层引擎改造：[AgentRunner.cs](file:///e:/PortalAgent/src/Agent.Core/Agent/AgentRunner.cs)
1. 在 `AgentRunner` 构造函数新增可选参数（保持向后兼容，方便以后写单元测试）：
   ```csharp
   private readonly IToolApprovalService _approvalService;

   public AgentRunner(ILlmClient llm, ToolRegistry tools, IToolApprovalService approvalService = null)
   ```
2. 在工具执行循环（调用 `_tools.ExecuteAsync` 之前）加入审批判断：
   - 通过 `_tools.TryGet(tc.Name, out var tool)` 拿到工具实例。
   - 判断条件：`if (tool != null && tool.RiskLevel != ToolRiskLevel.ReadOnly && _approvalService != null)`
   - 调用 `var approved = await _approvalService.ApproveAsync(tc, tool.RiskLevel, cancellationToken).ConfigureAwait(false);`
   - **如果 `!approved`（用户拒绝）**：
     - **不要抛异常中断整轮对话！**
     - 汇报 `progress?.Report(AgentEvent.ToolCompleted(tc.Name, "[用户已拒绝执行]"));`
     - 生成一条拒绝结果消息：`toolResultMessages.Add(AgentMessage.ToolResult(tc.Id, "错误：用户拒绝了本次工具调用，请勿强制重试，请向用户确认或改用其他方案。"));`
     - 然后 `continue;` 进入下一个工具或下一轮让模型礼貌回应。

#### 3. View 层实现：`src/Agent.View/Services/WpfToolApprovalService.cs`
1. **必须切回 UI 线程**：`AgentRunner` 里使用了 `.ConfigureAwait(false)`，调用 `ApproveAsync` 时很可能在线程池线程，直接弹窗会报“调用线程必须为 STA”异常。
   - 使用 `await Application.Current.Dispatcher.InvokeAsync(() => { ... });`
2. **美化参数展示**：
   - 将 `toolCall.ArgumentsJson` 尝试用 `JToken.Parse(...).ToString(Formatting.Indented)` 格式化；解析失败则原样显示。
   - 若参数过长（如 `write_file` 的 `content` 有几百行），弹窗内限制最大预览长度（如前 1000 字符 + `...`），避免 `MessageBox` 撑出屏幕外。
3. **弹窗内容建议**：
   - 标题区分风险级别：`Write` 显示“确认写入操作”，`Dangerous` 显示“⚠️ 高危操作确认”。
   - 正文列出：工具名、风险等级、参数预览，提示“是否允许执行？”。
   - 先用 `MessageBox.Show(Application.Current.MainWindow, message, title, MessageBoxButton.YesNo, icon)` 快速跑通；后续可随时替换为自定义 WPF 对话框窗口（支持折叠看完整参数）。
4. **注册到 DI**：在 [App.xaml.cs](file:///e:/PortalAgent/src/Agent.View/App.xaml.cs) 增加：
   `services.AddSingleton<IToolApprovalService, WpfToolApprovalService>();`
   （`Microsoft.Extensions.DependencyInjection` 会自动把它注入 `AgentRunner` 构造函数）。

#### 4. 验收 Prompt
- 让模型执行写入测试：一次点“否（拒绝）”，验证对话不崩溃、模型会理解被拒绝；再测一次点“是（允许）”，验证文件正常写入。

---

### 任务 3：`EditFileTool`（`edit_file`）

- **目标文件**：`src/Agent.Core/Tools/EditFileTool.cs`
- **风险等级**：`ToolRiskLevel.Write`
- **工具名**：`edit_file`
- **建议 Description**：
  > `"精确替换本地文件中的指定文本片段。比 write_file 更安全，适合局部修改已有代码或配置；调用前应先用 read_file 确认上下文。"`

#### 1. `ParametersSchema` 设计
- `path`（`string`，必填）：`"要修改的文件绝对路径"`
- `old_text`（`string`，必填）：`"文件中需要被替换的原文本片段（需包含足够上下文以保证唯一匹配）"`
- `new_text`（`string`，必填）：`"替换后的新文本内容（传空字符串表示删除 old_text）"`
- `replace_all`（`boolean`，可选）：`"当 old_text 在文件中出现多次时，是否全部替换，默认 false"`

#### 2. 实现步骤（分步引导）
1. **校验入参**：
   - 检查 `path` 非空且 `File.Exists(path)`；限制文件大小（如 `> 1MB` 拒绝）。
   - `old_text` 不能为空字符串（`string.IsNullOrEmpty(oldText)` 报错，因为空串无法定位）。
   - `new_text` 允许为空字符串（用于删除片段），仅禁止缺字段 / `Null`。
   - `replace_all` 默认 `false`。
2. **读取与换行符兼容处理（关键！）**：
   - 模型在 JSON 中传过来的 `old_text` 几乎总是 `\n`，而 Windows 本地文件往往是 `\r\n`。
   - **处理技巧**：先在原文 `content` 中直接查找 `oldText`；如果找不到，且原文包含 `\r\n`、而 `oldText` 不包含 `\r\n`，可把 `oldText` 和 `newText` 中的 `\n` 归一化为 `\r\n` 后再尝试匹配一次。这样既保留原文件换行风格，又不会因为 `\r\n` 对不上而报错。
3. **唯一性检查（防误改核心）**：
   - 写一个辅助方法统计匹配次数 `count`（用 `IndexOf(..., StringComparison.Ordinal)` 循环推进下标即可）：
     - `count == 0`：返回 `"错误：未在文件中找到指定的 old_text，请先调用 read_file 确认最新内容。"`
     - `count > 1 && !replaceAll`：返回 `$"错误：old_text 在文件中出现了 {count} 次，请补充更多上下文使其唯一，或将 replace_all 设为 true。"`
4. **执行替换并写回**：
   - 若 `replaceAll` 为 `true`，用 `content.Replace(targetOld, targetNew)`；
   - 若为 `false`（且 `count == 1`），用单次替换（找到 `idx` 后拼 `Substring(0, idx) + targetNew + Substring(idx + targetOld.Length)`）。
   - 用无 BOM UTF-8（`new UTF8Encoding(false)`）写回文件，返回 `$"修改成功：{path}，共替换 {count} 处。"`。
5. **注册工具**：注册到 `App.xaml.cs`。

#### 3. 验收 Prompt
> “请先读取 `E:\PortalAgent\scratch_motor.scl`，然后把里面的注释修改为中文说明（使用 edit_file）。”

---

### 任务 4：`DeleteFileTool`（`delete_file`）

- **目标文件**：`src/Agent.Core/Tools/DeleteFileTool.cs`
- **风险等级**：`ToolRiskLevel.Dangerous`
- **工具名**：`delete_file`
- **建议 Description**：
  > `"永久删除本地磁盘上的单个文件（不支持删除文件夹）。此操作不可撤销，必须填写明确的删除原因。"`

#### 1. `ParametersSchema` 设计
- `path`（`string`，必填）：`"要删除的文件绝对路径"`
- `reason`（`string`，必填）：`"删除该文件的简短原因（将展示给用户审批确认）"`

#### 2. 实现步骤与安全边界
1. 校验 `path` 和 `reason` 均不能为空或纯空白。
2. **禁止删目录**：如果 `Directory.Exists(path)` 为真，直接返回 `"错误：delete_file 仅支持删除单个文件，不允许删除目录。"`
3. 检查 `File.Exists(path)`，不存在则返回可读提示。
4. 在 `try/catch` 中执行 `File.Delete(path)`，捕获权限不足或文件被占用异常并返回错误信息。
5. 成功返回 `$"已删除文件：{path}"`。
6. 注册到 `App.xaml.cs`。

#### 3. 验收 Prompt
> “帮我删除刚才测试用的 `E:\PortalAgent\scratch_motor.scl`。”
- 预期：触发高危审批弹窗（显示路径与 `reason`），确认后文件被删除。

---

### 任务 5：`RunCommandTool`（`run_command`）

- **目标文件**：`src/Agent.Core/Tools/RunCommandTool.cs`
- **风险等级**：`ToolRiskLevel.Dangerous`
- **工具名**：`run_command`
- **建议 Description**：
  > `"在本地 Windows 环境下执行命令行指令（通过 cmd.exe），并返回退出码与标准输出/错误。适用于编译项目、运行测试或检查工具版本。"`

#### 1. `ParametersSchema` 设计
- `command`（`string`，必填）：`"要执行的命令行内容，例如 dotnet build"`
- `working_directory`（`string`，可选）：`"命令执行的工作目录绝对路径，不填默认当前目录"`
- `timeout_seconds`（`integer`，可选）：`"超时秒数，默认 30，最大允许 120"`

#### 2. 实现步骤（分步引导）
1. **校验参数**：
   - `command` 不能为空。
   - 若传了 `working_directory`，检查 `Directory.Exists(workingDir)`；不传则用 `Environment.CurrentDirectory`。
   - `timeoutSeconds` 默认 30，钳制在 `1..120` 之间（`Math.Max(1, Math.Min(120, ...))`）。
2. **配置 `ProcessStartInfo`**：
   ```csharp
   var psi = new ProcessStartInfo
   {
       FileName = "cmd.exe",
       Arguments = "/c " + command,
       WorkingDirectory = workingDir,
       UseShellExecute = false,
       RedirectStandardOutput = true,
       RedirectStandardError = true,
       CreateNoWindow = true,
       StandardOutputEncoding = Encoding.UTF8,
       StandardErrorEncoding = Encoding.UTF8
   };
   ```
   > [!NOTE]
   > 如果运行 `dotnet` 或常见英文/UTF-8 工具用 `Encoding.UTF8`；某些中文 Windows 原生命令（如 `dir`、`ipconfig`）可能输出系统默认编码（GBK/CP936），遇到乱码时可按需调整编码或切换 `chcp 65001`。
3. **启动并并发异步读取输出（核心避坑点）**：
   - 在 `Task.Run(async () => { ... })` 中执行（`ExecuteAsync` 可标 `async`）。
   - 启动 `process.Start()` 后，**同时**开始读取两个流，防止缓冲区写满造成进程卡死：
     ```csharp
     var stdoutTask = process.StandardOutput.ReadToEndAsync();
     var stderrTask = process.StandardError.ReadToEndAsync();
     ```
   - **等待退出并支持超时 + 取消**：
     `netstandard2.0` **没有** `process.WaitForExitAsync(token)`！推荐用 `Task.Run(() => process.WaitForExit())` 配合 `CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)` + `CancelAfter(timeoutSeconds * 1000)`：
     - 注册取消回调：当超时或用户点“停止”时，在 `try/catch` 中调用 `if (!process.HasExited) process.Kill();`。
     - 等待进程退出任务与 `Task.WhenAll(stdoutTask, stderrTask)`。
4. **组装并截断输出**：
   - 合并 `ExitCode`、`STDOUT`、`STDERR`。
   - 总输出超过 4000 字符时截断并注明 `...[输出过长，已截断]`。
   - 如果是用户主动取消（`cancellationToken.IsCancellationRequested`），重抛 `OperationCanceledException`；如果是超时，返回 `"命令执行超时（已终止），部分输出如下：\n..."`。
5. 注册到 `App.xaml.cs`。

#### 3. `netstandard2.0` 避坑点
- `Process.Kill()` 在 `netstandard2.0` 中没有 `Kill(bool entireProcessTree)` 重载，直接调用 `process.Kill()` 即可。
- 切忌先 `process.WaitForExit()` 再 `ReadToEnd()` —— 输出超过 4KB 系统缓冲区就会永久死锁。

#### 4. 验收 Prompt
> “帮我运行 `dotnet build E:\PortalAgent\src\Agent.Core\Agent.Core.csproj --no-restore` 检查核心库是否能编译通过。”

---

### 任务 6（进阶）：升级 `ReadFileTool` 支持分页带行号读取

当前 [ReadFileTool.cs](file:///e:/PortalAgent/src/Agent.Core/Tools/ReadFileTool.cs) 一次性读全文并截断到 8000 字符。当项目代码或 `.scl` 源文件超过 300 行时，后半部分内容模型将永远看不到。

#### 改进思路
1. 在 `ParametersSchema` 中追加两个**可选**参数（不放入 `required`，保持向后兼容）：
   - `start_line`（`integer`，可选）：`"起始行号（从 1 开始），默认 1"`
   - `line_count`（`integer`，可选）：`"最多读取行数，默认 200，上限 500"`
2. 使用 `File.ReadLines(path)` 流式跳过前 `start_line - 1` 行，收集最多 `line_count` 行。
3. 每行按 `{行号}: {内容}` 拼接，并在顶部或底部附上摘要（例如：`"显示第 1-200 行（文件共 450 行，可传入 start_line=201 继续读取）"`）。
4. 仍保留总字符数上限（如 8000 字符）防止单行超长（比如压缩 JS/JSON）撑爆上下文。

---

### 任务 7（展望）：西门子工业自动化领域工具规划

当上面 1～6 步全部稳定后，建议在 `src/` 下新建独立类库 `Agent.Tools.Siemens`（同样可引用 `Agent.Core` 并实现 `IAgentTool`），通过 `App.xaml.cs` 注册进同一个 `ToolRegistry`：

| 工具名 | 风险等级 | 用途说明 |
| :--- | :---: | :--- |
| `check_scl_syntax` | `ReadOnly` | 对 SCL 代码做静态规范检查（块头声明、`END_FUNCTION_BLOCK` 配对、未声明变量、定时器/边沿误用等） |
| `export_tia_block` | `ReadOnly` | 通过 TIA Openness 读取项目树、PLC 变量表或导出指定 FC/FB/DB 为文本 |
| `import_tia_scl` | `Write` | 将生成的 `.scl` / UDT 源文件导入 TIA Portal 项目（自动走你的审批弹窗） |
| `compile_tia_plc` | `Dangerous` | 触发 TIA Portal 编译并返回错误与警告列表（强警告审批） |

---

## 三、写每个新工具时的通用自检清单

每次写完一个新工具、准备启动 `Agent.View` 测试前，对照这 6 条过一遍：

1. **Schema 正确性**：`properties` 下的字段是否平级？`required` 数组是否只放真正必填项？字段类型是否用标准 JSON Schema 类型（`string` / `integer` / `boolean`）？
2. **空安全取参**：是否全部用了 `arguments?["xxx"]` 且对缺参/空路径返回中文提示，而不是直接抛 `NullReferenceException`？
3. **`netstandard2.0` 兼容**：是否避开了 `.NET Core / .NET 5+` 才有的方法（如 `string.Contains(str, StringComparison)`、`Path.GetRelativePath`、`Process.WaitForExitAsync`、`Process.Kill(true)`）？
4. **取消与大结果防护**：耗时循环是否检查 `cancellationToken.ThrowIfCancellationRequested()`？`catch (Exception)` 时是否对 `OperationCanceledException` 放行重抛？返回文本是否有字符/条数上限？
5. **风险分级准确**：读操作标 `ReadOnly`，创建/改写文件标 `Write`，删除/执行外部命令标 `Dangerous`。
6. **DI 注册完成**：是否在 [App.xaml.cs](file:///e:/PortalAgent/src/Agent.View/App.xaml.cs) 里调用了 `registry.Register(new XxxTool());`？
