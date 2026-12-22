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




# PortalAgent 上下文管理开发指南（边看边写版）

> 本文档结合当前仓库结构（`Agent.Core` 基于 `netstandard2.0`，`Agent.View` 基于 `.NET Framework 4.8` WPF）编写，按**推荐开发顺序**把上下文管理拆成 4 个渐进任务，供你边看边写。

---

## 一、现状诊断与升级路线图

### 当前已有基础
- [AgentRunner.cs](file:///e:/PortalAgent/src/Agent.Core/Agent/AgentRunner.cs#L194-L226) 已有简单的滑动窗口裁剪 `BuildContextWindow`（限制 60 条消息 / 60,000 字符，并剔除窗口开头孤立的 `Tool` 消息）。
- [MainViewModel.cs](file:///e:/PortalAgent/src/Agent.View/ViewModels/MainViewModel.cs) 已有底部的 `上下文 X / 128k` 进度条，但按 `总字符数 / 2` 粗略估算。

### 当前存在的 4 个短板
1. **前后口径脱节**：UI 按 `128k tokens` 显示，但 `AgentRunner` 在 `60,000 字符`（约 25k~35k tokens）或 `60 条` 就开始硬丢弃旧消息了。
2. **统计漏算工具调用参数**：`BuildContextWindow` 只统计了 `msg.Content?.Length`，像 `write_file` / `edit_file` 这种把大量代码放在 `ToolCalls[].ArgumentsJson` 里的消息没有算进去。
3. **只有硬丢弃，没有摘要压缩**：长任务中旧消息被直接裁掉，模型容易在多轮改代码后忘记最初需求。
4. **缺少真实 `usage` 统计与旧工具结果折叠**：连续读几个大文件就会快速挤占窗口，且界面显示的是估算值而非接口真实消耗。

### 推荐开发顺序

| 顺序 | 任务 | 涉及文件 | 核心目标 |
| :-: | :--- | :--- | :--- |
| **1** | 抽离 `ContextManager` + 统一口径 | 新增 `Agent.Core/Agent/ContextManager.cs`、改 `AgentRunner.cs` / `MainViewModel.cs` | 精准估算 Token（含 `ToolCalls` 与 `SystemPrompt`），让 UI 和引擎共用同一个上限 |
| **2** | 上下文自动 / 手动压缩 | 改 `ChatSession.cs`、`ContextManager.cs`、`AgentRunner.cs`、`AgentEvent.cs`、`MainViewModel.cs` | 新增 `Summary` + `SummarizedMessageCount` 游标，不删用户可见历史，自动/手动把早期对话压成摘要 |
| **3** | 解析 SSE 真实 `usage` Token | 改 `LlmStreamEvent.cs`、`OpenAiLlmClient.cs`、`LlmOptions.cs`、`ChatSession.cs` | 接入接口真实 `prompt_tokens` / `completion_tokens`，UI 优先展示真实值 |
| **4** | 旧工具结果自动折叠（进阶） | 改 `ContextManager.cs` | 组装请求时临时折叠多轮以前的超大 `Tool` 返回结果（不破坏本地持久化原文） |

---

## 二、逐个任务开发卡片

### 任务 1：抽离 `ContextManager` + 精准估算 Token + 统一前后端口径

- **目标文件**：新建 `src/Agent.Core/Agent/ContextManager.cs`
- **为什么抽离成独立类？**
  以后 `AgentRunner` 发请求前、以及 `MainViewModel` 刷新底部上下文进度条时，**调用同一个 `ContextManager` 实例/方法**，彻底杜绝“UI 显示没满、后端其实已经裁掉”的不一致。

#### 1. 核心属性与默认配置
```csharp
public class ContextManager
{
    public int MaxContextTokens { get; set; } = 64000;      // 统一上限（后续可接入设置页）
    public int ReserveOutputTokens { get; set; } = 8000;    // 给模型本轮回复预留的输出空间
    public int MaxContextMessages { get; set; } = 60;       // 单次请求最大消息条数保护
    public double AutoCompactRatio { get; set; } = 0.75;    // 达到 75% 时触发自动压缩（任务 2 使用）
    public int KeepRecentMessages { get; set; } = 10;       // 压缩时至少保留最近 N 条（任务 2 使用）
}
```
> 实际可用的输入预算：`inputBudget = MaxContextTokens - ReserveOutputTokens`。

#### 2. 精准估算 Token（比粗暴 `÷ 2` 准得多）
在 `ContextManager` 中写两个小方法：

- **`EstimateTokens(string text)`**：
  - 逐字符判断：`ch < 128`（英文/数字/代码符号）累加 `0.28`，`ch >= 128`（中文/全角字符）累加 `0.7`。
  - 返回 `(int)Math.Ceiling(sum)`。
- **`EstimateMessageTokens(AgentMessage msg)`**：
  - 基础消息结构开销：`+4` tokens。
  - **必须全部计入**：
    - `msg.Content`
    - 如果 `msg.ToolCalls != null`：遍历每个 `tc`，累加 `tc.Name` 和 `tc.ArgumentsJson`（再加 `+8` 结构开销）
    - 如果 `!string.IsNullOrEmpty(msg.ToolCallId)`：`+6`
- **`EstimateSessionTokens(ChatSession session)`**：
  - 计入 `session.SystemPrompt` + `session.Summary`（任务 2 加入）+ 从 `session.SummarizedMessageCount` 开始的所有未压缩消息。

#### 3. 安全裁剪窗口 `BuildRequestMessages(ChatSession session)`
1. 取出未压缩区间的起始下标 `startIdx`（任务 1 暂时为 `0`，任务 2 改为 `session.SummarizedMessageCount`）。
2. 从 `allMessages.Count - 1` 倒序向前收集消息，累加 `usedTokens`（扣除 `SystemPrompt` 和 `Summary` 的 token 占用）。
3. 当 `selected.Count > 0` 且（`selected.Count >= MaxContextMessages` 或 `usedTokens + msgTokens > inputBudget`）时 `break`。
4. `selected.Reverse()` 恢复时间正序。
5. **协议防错保护（关键！）**：
   - 裁剪后的窗口开头**绝不能**是孤立的 `AgentRole.Tool` 消息（否则 OpenAI 接口必报 HTTP 400）：
     ```csharp
     while (selected.Count > 1 && selected[0].Role == AgentRole.Tool)
     {
         selected.RemoveAt(0);
     }
     ```
   - 如果 `selected[0]` 是带 `ToolCalls` 的 `Assistant` 消息，且它的后续 `Tool` 消息完整，则合法；若开头只剩一条残缺的 `Assistant(ToolCalls)` 没紧跟全部 `Tool` 结果，也一并检查保护（因为你是倒序收集的，一般只可能截断在 `Tool` 消息上，上面的 `while` 即可挡住）。

#### 4. 接回 `AgentRunner` 与 `MainViewModel`
1. 在 [AgentRunner.cs](file:///e:/PortalAgent/src/Agent.Core/Agent/AgentRunner.cs) 中：
   - 持有 `public ContextManager Context { get; } = new ContextManager();`
   - 把 `BuildContextWindow(session.Messages)` 替换为 `Context.BuildRequestMessages(session)`（顺便删掉原来写死的 `MaxContextChars`）。
2. 在 [MainViewModel.cs](file:///e:/PortalAgent/src/Agent.View/ViewModels/MainViewModel.cs) 中：
   - 修改 `RefreshContextUsage()`：直接调用 `_agentRunner.Context.EstimateSessionTokens(_currentSession)` 和 `_agentRunner.Context.MaxContextTokens`。
   - UI 格式化统一用同一个上限（例如 `1.4k / 64k`，不再写死 `128k`）。

#### 5. 验收检查
- 随便读一个几千字的文件再调一次 `write_file`，确认底部上下文数值明显上涨（说明 `ToolCalls[].ArgumentsJson` 已正确计入）。
- 调低 `MaxContextTokens` 做测试（比如临时设成 `1000`），确认不会报 HTTP 400（不会出现孤立 `Tool` 消息）。

---

### 任务 2：上下文自动 / 手动压缩（Compaction）

> [!IMPORTANT]
> **核心设计原则：只移动游标，绝不删除 `session.Messages`！**
> 这样界面上的历史气泡和磁盘上的 JSON 聊天记录永远完整保留，用户随时可以往上翻看最初的对话，而发给大模型的上下文却变得很轻量。

#### 1. 扩展 [ChatSession.cs](file:///e:/PortalAgent/src/Agent.Core/Models/ChatSession.cs)
新增 2 个字段（Newtonsoft.Json 自动兼容旧会话文件，反序列化默认为空串和 `0`）：
```csharp
/// <summary>早期对话压缩后生成的结构化摘要。</summary>
public string Summary { get; set; } = string.Empty;

/// <summary>已经被纳入 Summary 的历史消息条数（游标位置）。</summary>
public int SummarizedMessageCount { get; set; }
```

#### 2. 把摘要注入请求（改 `ContextManager` 或 `AgentRunner`）
组装 `LlmRequest.SystemPrompt` 时写一个辅助方法 `BuildEffectiveSystemPrompt(ChatSession session)`：
- 如果 `string.IsNullOrWhiteSpace(session.Summary)`，原样返回 `session.SystemPrompt`。
- 否则拼接：
  ```csharp
  return (session.SystemPrompt ?? string.Empty) +
      "\n\n[早期对话摘要（系统自动压缩，供继续参考）：]\n" +
      session.Summary;
  ```
- 同时 `BuildRequestMessages(session)` 只从 `i = session.SummarizedMessageCount` 开始取未压缩消息
- （注意防御性钳制：`Math.Max(0, Math.Min(session.SummarizedMessageCount, session.Messages.Count))`）。

#### 3. 切分点选择算法（防止拆散工具调用）
在 `ContextManager` 中写 `int FindCompactSplitIndex(ChatSession session)`：
1. 计算未压缩消息区间：`start = session.SummarizedMessageCount`，`end = session.Messages.Count`。
2. 如果 `end - start <= KeepRecentMessages + 4`，返回 `-1`（消息太少，不需要压缩）。
3. 候选切分点 `split = end - KeepRecentMessages`。
4. **对齐到用户消息边界（避坑重点！）**：
   - 向上（往前）找最近的 `session.Messages[i].Role == AgentRole.User`（要求 `i > start + 2`，避免刚压缩完游标几乎没动）。
   - 如果往前找不到，再往后找最近的 `AgentRole.User`（要求 `i < end - 1`）。
   - 这样保证：
     - **待压缩区 `[start, split)`** 结束在一条完整轮次之后；
     - **保留区 `[split, end)`** 肯定以一条 `User` 消息开头，绝不会把 `Assistant(ToolCalls)` 和它的 `Tool` 结果拆成两半！

#### 4. 实现 `CompactAsync(...)`（放在 `AgentRunner`）
1. 找到 `split = Context.FindCompactSplitIndex(session)`；如果 `split < 0` 直接返回 `false`。
2. 把 `session.Summary`（若有旧摘要）和 `session.Messages[start..split)` 序列化成可读纯文本剧本（注意对单条过长的 `Tool` 返回结果先截断到前 600 字符，避免摘要请求本身超长报错）：
   ```text
   [用户]: ...
   [助手]: ...
   [调用工具 read_file]: {"path":"..."}
   [工具返回]: ...(前600字)
   ```
3. 使用**无工具（`Tools = new List<ToolDefinition>()`）**的单次请求调用 `_llm.StreamChatAsync(...)`，配合清晰的压缩提示词：
   > `"你是对话上下文压缩助手。请将下方既有摘要（如有）与新增对话整理为一份简洁、高信息密度的中文工作记忆（不超过 600 字），必须保留：1) 用户的核心目标与约束；2) 已完成的改动与涉及的文件路径；3) 关键技术结论/报错原因；4) 尚未完成的待办事项。不要编造信息，不要回答用户问题，直接输出摘要正文。"`
4. 拿到非空摘要后：
   - 更新 `session.Summary = newSummary;`
   - 推进游标 `session.SummarizedMessageCount = split;`
   - 返回 `true`。

#### 5. 自动触发 + 手动触发
- **自动触发**：在 `AgentRunner.RunAsync` 每轮发请求前判断：
  - 若 `Context.ShouldAutoCompact(session)`（即当前未压缩 token >= `MaxContextTokens * AutoCompactRatio`）：
    - 先 `progress?.Report(AgentEvent.FromText("\n[正在自动压缩早期上下文...]\n"))`（或新增专用事件类型 `AgentEventType.ContextCompacted`）；
    - 调用 `await CompactAsync(options, session, cancellationToken).ConfigureAwait(false);`
    - **防死循环保护**：单次 `RunAsync` 最多自动压缩 1~2 次，避免极端情况下一直触发。
- **手动触发**：
  - 在 `MainViewModel` 添加 `CompactContextCommand`（条件：`!IsSending && _currentSession != null && _agentRunner.Context.FindCompactSplitIndex(_currentSession) > 0`）。
  - 在底部的「上下文胶囊」旁加一个小按钮或点击胶囊弹窗触发手动压缩，完成后调用 `_sessionStore.Save(_currentSession)` + `RefreshContextUsage()`。

#### 6. 验收测试
1. 临时把 `MaxContextTokens` 调小（如 `4000`、`KeepRecentMessages = 4`），连续发几轮带文件读取的对话。
2. 观察是否自动触发压缩、`session.json` 里是否生成了 `Summary` 且 `SummarizedMessageCount > 0`。
3. 追问第一轮里提到过的特定名词/文件名，验证模型还能准确回答。
4. 重启软件加载同一会话，验证 `Messages` 气泡一条没少，但 `Summary` 依然保留生效。

---

### 任务 3：解析 OpenAI SSE 真实 `usage` Token

估算永远只是近似值，接上真实 `usage` 后，底部进度条就会和服务端实际计费/窗口完全一致。

#### 1. 扩展 [LlmStreamEvent.cs](file:///e:/PortalAgent/src/Agent.Core/LLM/LlmStreamEvent.cs)
1. 在 `LlmStreamEventType` 枚举中增加 `Usage`。
2. 增加属性：`PromptTokens`、`CompletionTokens`、`TotalTokens`（都是 `int`）。
3. 增加静态工厂方法 `FromUsage(int promptTokens, int completionTokens, int totalTokens)`。

#### 2. 扩展 [OpenAiLlmClient.cs](file:///e:/PortalAgent/src/Agent.Core/LLM/OpenAiLlmClient.cs)
1. **请求开启 `usage` 回传**：在 `BuildPayload` 中，受 `options.IncludeUsage`（默认 `true`，放进 `LlmOptions` 以防极少数老旧中转站不认识该字段报 400）控制，附加：
   ```csharp
   if (options.IncludeUsage)
   {
       payload["stream_options"] = new JObject { ["include_usage"] = true };
   }
   ```
2. **解析 `usage` 帧（最大避坑点！）**：
   OpenAI 兼容 SSE 流在最后会单独发一帧包含 `usage` 的 JSON，**它的 `choices` 往往是空数组 `[]`！**
   所以你**必须**把下面这段解析写在 [OpenAiLlmClient.cs 第 134 行](file:///e:/PortalAgent/src/Agent.Core/LLM/OpenAiLlmClient.cs#L134) `if (choices == null || choices.Count == 0) continue;` **之前**：
   ```csharp
   var usageObj = json["usage"] as JObject;
   if (usageObj != null && usageObj.HasValues)
   {
       var promptTokens = usageObj["prompt_tokens"]?.Value<int>() ?? 0;
       var completionTokens = usageObj["completion_tokens"]?.Value<int>() ?? 0;
       var totalTokens = usageObj["total_tokens"]?.Value<int>() ?? (promptTokens + completionTokens);
       progress.Report(LlmStreamEvent.FromUsage(promptTokens, completionTokens, totalTokens));
   }
   ```
   > 另外提醒：有的服务商在发完 `usage` 帧后会紧接着发 `data: [DONE]`，这段逻辑完全兼容。

#### 3. 接回 `AgentRunner`、`ChatSession` 与 UI
1. 在 `ChatSession` 新增 `public int LastPromptTokens { get; set; }` 和 `public int LastCompletionTokens { get; set; }`。
2. 在 `AgentRunner` 的 `streamCollector` 中收到 `LlmStreamEventType.Usage` 时更新 `session.LastPromptTokens` 和 `session.LastCompletionTokens`（注意：压缩后要把 `LastPromptTokens` 归零，因为下一轮发出去的是新窗口）。
3. 在 `MainViewModel.RefreshContextUsage()` 中：
   - 若 `_currentSession.LastPromptTokens > 0`，直接用 `LastPromptTokens` 展示；
   - 否则（刚新建/刚压缩完还没发请求）回退到 `ContextManager.EstimateSessionTokens(_currentSession)`。
   - 在 `ToolTip` 里注明当前显示的是“接口真实值”还是“本地估算值”。

---

### 任务 4（进阶）：历史旧工具结果自动折叠

在没有达到压缩阈值之前，最容易吃满上下文的就是**连续读取大文件或搜索结果**（每条 `Tool` 消息动辄几千字）。

#### 实现思路（放在 `ContextManager.BuildRequestMessages` 中）
1. **绝不直接改原 `session.Messages[i].Content`！**
   只对即将放进 `LlmRequest.Messages` 的那份列表创建一个浅拷贝 `AgentMessage` 副本。
2. **折叠规则**：
   - 假设保留最近 `6` 条消息的完整工具结果不动；
   - 对于更早的 `AgentRole.Tool` 消息，如果 `msg.Content.Length > 1200`，生成临时副本：
     ```csharp
     Content = msg.Content.Substring(0, 300) +
               $"\n...[历史工具输出过长（原 {msg.Content.Length} 字符），已自动折叠；如需原文请重新调用工具]"
     ```
3. **效果**：模型仍记得“以前查过这个文件、大概长什么样”，但不会重复把几万字旧源码每轮重新发送计费。

---

## 三、开发完成后的自检清单

1. **统一口径**：底部上下文上限与 `ContextManager.MaxContextTokens` 是否完全一致？
2. **计全长度**：估算 token 是否包含 `SystemPrompt`、`Summary`、`Content`、`ToolCalls[].Name` 和 `ToolCalls[].ArgumentsJson`？
3. **协议不破**：裁剪和压缩切分后，窗口首条是否绝不可能是孤立的 `Tool` 消息？
4. **无损历史**：压缩是否只移动 `SummarizedMessageCount` 游标而未删除 `session.Messages`？
5. **`usage` 位置**：`OpenAiLlmClient` 解析 `json["usage"]` 是否放在判断 `choices.Count == 0` **之前**？
6. **兼容旧接口**：若某个中转站不支持 `stream_options.include_usage` 返回 400，是否可通过开关关闭？


---

# PortalAgent Agent 核心能力完善指南（详尽实战版）

> [!NOTE]
> 本章节在接入西门子 TIA Openness 接口前，补齐成熟桌面 Agent 所需的 5 项核心能力。所有代码示例严格遵循当前仓库约束：
> - **`Agent.Core`**：`netstandard2.0` + **C# 7.3**（不要使用 `using var`、`switch` 表达式、范围切片 `..`、可空注解、`Path.GetRelativePath`、`string.Contains(s, StringComparison)`、`Process.WaitForExitAsync`）。
> - **`Agent.View`**：`.NET Framework 4.8` + WPF + **C# 7.3**。
> - **多对话并发**：任何读写 `ChatSession` 字段的操作都要包进 `lock (session.SyncRoot)`（锁不要跨越 `await`）；**严禁使用静态全局可变变量保存“当前工作区/当前会话”**，统一走 `AsyncLocal<T>`。

## 一、5 项核心任务总览

| 编号 | 任务 | 主要改动文件 | 核心设计点 | 依赖 |
| :-: | :--- | :--- | :--- | :-: |
| **A1** | `ReadFileTool` 分页带行号 + 工程级 `SystemPrompt` | `ReadFileTool.cs`、`ChatSession.cs`、`ContextManager.cs` | 流式分页读取 + 总字符保护；明确工具使用准则与动态环境注入 | 无 |
| **A2** | 工作区绑定 + 并发隔离 + 规则文件自动加载 | 新增 `ToolExecutionContext.cs`、`WorkspacePathResolver.cs`；改 `ChatSession.cs`、`AgentRunner.cs`、7 个工具、`ContextManager.cs`、UI | `AsyncLocal<ToolExecutionContext>` 保证多对话各自绑定不同工作区不串台；自动读取 `PORTAL_AGENT.md` / `AGENTS.md` | 建议先做 A1 |
| **A3** | 执行可靠性（LLM 瞬时重试 + 重复失败防死循环） | `OpenAiLlmClient.cs`、`AgentRunner.cs` | 仅在收到首帧前重试 `429/502/503/504`；连续 3 次同类失败主动纠偏 | 无 |
| **A4** | 升级人工审批（Diff 预览 + 拒绝附原因 + 会话级放行） | `IToolApprovalService.cs`、`ChatSession.cs`、`AgentRunner.cs`、新增 `ApprovalPreviewBuilder.cs`、`ToolApprovalDialog.xaml(.cs)` | 区分 `AllowOnce` / `AllowForSession` / `Deny` + `Feedback`；越出工作区强警告 | 依赖 A2（用于越界检测） |
| **A5** | 任务规划工具（`update_plan`）+ 手动压缩入口 + 模型窗口可配 | 新增 `PlanStep.cs`、`UpdatePlanTool.cs`；改 `AgentEvent.cs`、`ChatSession.cs`、`MainViewModel.cs`、`MainView.xaml` | 通过 `ToolExecutionContext.Current` 并发安全推送计划进度；补齐 `CompactContextCommand` | 依赖 A2（`ToolExecutionContext`） |

> [!TIP]
> **顺手修复一个小笔误**：在当前 [WriteFileTool.cs](file:///e:/PortalAgent/src/Agent.Core/Tools/WriteFileTool.cs#L77-L88) 中，3 个 `catch` 的提示文案写成了“没有删除权限 / 删除失败 / 删除文件时发生异常”（复制自 `DeleteFileTool`），做 A2 顺手改成“写入”即可。

---

## 二、逐项详尽开发指南

### 任务 A1：升级 `ReadFileTool` 分页带行号读取 + 工程级 `SystemPrompt`

#### 1. 改造 `ReadFileTool.cs`

- **目标文件**：[ReadFileTool.cs](file:///e:/PortalAgent/src/Agent.Core/Tools/ReadFileTool.cs)
- **要解决的问题**：
  1. 原实现用 `File.ReadAllText` 一次性截断到 `8000` 字符，大文件后半段永远看不到；
  2. 没有行号，模型用 `edit_file` 修改大文件时难以定位和确认上下行。

完整替换参考代码（已兼容 `netstandard2.0` 与 C# 7.3）：

```csharp
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    public class ReadFileTool : IAgentTool
    {
        public string Name => "read_file";

        public string Description =>
            "按行分页读取本地文本文件内容并附带行号。适合查看源码或配置；大文件请配合 start_line 和 line_count 分段读取。";

        public ToolRiskLevel RiskLevel => ToolRiskLevel.ReadOnly;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["path"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "要读取的文件路径（完成任务 A2 后支持相对工作区路径）"
                },
                ["start_line"] = new JObject
                {
                    ["type"] = "integer",
                    ["description"] = "起始行号（从 1 开始），默认 1"
                },
                ["line_count"] = new JObject
                {
                    ["type"] = "integer",
                    ["description"] = "最多读取行数，默认 200，范围 1~500"
                }
            },
            ["required"] = new JArray("path")
        };

        public Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default(CancellationToken))
        {
            var rawPath = ((string)arguments?["path"])?.Trim();
            if (string.IsNullOrWhiteSpace(rawPath))
                return Task.FromResult("错误：缺少参数 path。");

            // 完成任务 A2 后，这里改为 WorkspacePathResolver.ResolvePath(rawPath)
            var path = rawPath;

            if (!File.Exists(path))
                return Task.FromResult($"错误：文件不存在：{path}");

            var fileLength = new FileInfo(path).Length;
            if (fileLength > 2 * 1024 * 1024)
                return Task.FromResult($"错误：文件过大（{fileLength / 1024} KB），请改用 search_file 搜索关键字或缩小目标。");

            var startLine = Math.Max(1, TryGetInt(arguments?["start_line"], 1));
            var lineCount = Math.Max(1, Math.Min(500, TryGetInt(arguments?["line_count"], 200)));
            const int maxChars = 8000;

            try
            {
                var sb = new StringBuilder();
                var totalLines = 0;
                var endLineIncluded = startLine - 1;
                var shownLines = 0;
                var truncatedByChars = false;

                using (var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        totalLines++;

                        if (totalLines < startLine)
                            continue;

                        if (shownLines >= lineCount || truncatedByChars)
                            continue; // 继续计数以得到准确总行数（最多到 2MB，开销很小）

                        var formatted = $"{totalLines}: {line}";
                        if (sb.Length > 0 && sb.Length + formatted.Length + 2 > maxChars)
                        {
                            truncatedByChars = true;
                            continue;
                        }

                        if (formatted.Length > maxChars)
                        {
                            // 单行超长（如压缩后的 JS/JSON），截断该行而不是返回空结果
                            sb.AppendLine(formatted.Substring(0, maxChars) + "...[单行过长，已截断]");
                            endLineIncluded = totalLines;
                            shownLines++;
                            truncatedByChars = true;
                            continue;
                        }

                        sb.AppendLine(formatted);
                        endLineIncluded = totalLines;
                        shownLines++;
                    }
                }

                if (totalLines == 0)
                    return Task.FromResult($"文件内容为空：{path}");

                if (startLine > totalLines)
                    return Task.FromResult($"错误：start_line={startLine} 超出文件总行数（共 {totalLines} 行）。");

                var header = new StringBuilder();
                header.Append($"文件：{path} | 显示第 {startLine}-{endLineIncluded} 行 / 共 {totalLines} 行");
                if (truncatedByChars)
                    header.Append("（已触发字符上限截断）");
                if (endLineIncluded < totalLines)
                    header.Append($" | 可传入 start_line={endLineIncluded + 1} 继续读取");

                return Task.FromResult(header.ToString() + "\n" + sb.ToString().TrimEnd());
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return Task.FromResult($"错误：读取文件失败：{ex.Message}");
            }
        }

        private static int TryGetInt(JToken token, int defaultValue)
        {
            if (token == null || token.Type == JTokenType.Null)
                return defaultValue;

            if (token.Type == JTokenType.Integer)
                return token.Value<int>();

            int parsed;
            if (token.Type == JTokenType.String && int.TryParse((string)token, out parsed))
                return parsed;

            return defaultValue;
        }
    }
}
```

> [!TIP]
> **为什么用 `TryGetInt` 而不是 `arguments?["start_line"]?.Value<int>()`？**
> 部分模型在工具调用时偶尔会把数字传成字符串 `"100"` 或浮点 `100.0`，直接 `Value<int>()` 遇到非标准值容易抛异常；`TryGetInt` 可以安全兼容。

#### 2. 升级工程级 `DefaultSystemPrompt`

打开 [ChatSession.cs](file:///e:/PortalAgent/src/Agent.Core/Models/ChatSession.cs)，将 `DefaultSystemPrompt` 改为结构清晰、带明确工具使用纪律的版本：

```csharp
public const string DefaultSystemPrompt =
    "你是 Portal Agent，一位专注西门子工业自动化（TIA Portal / S7 / SCL）与软件工程的桌面智能助手。\n\n" +
    "## 工作准则\n" +
    "1. **先查再改**：修改或评论任何文件前，先用 `read_file` 或 `search_file` 确认真实内容，严禁凭猜测编造路径、API 或代码。\n" +
    "2. **最小改动**：修改已有文件优先使用 `edit_file` 做局部精确替换，不要无故用 `write_file` 整文件覆盖。\n" +
    "3. **尊重审批**：工具调用若被用户拒绝，立刻停止强行重试，结合用户的反馈（如有）询问或调整方案。\n" +
    "4. **遇到阻塞先确认**：需求存在歧义、涉及危险命令或影响范围较大时，先简明向用户说明并确认。\n" +
    "5. **表达风格**：使用简洁务实的中文回答，引用文件路径与关键符号，结论先行；完成修改后明确列出改了什么及是否做过验证。";
```

#### 3. 验收步骤
1. 让模型调用 `read_file` 读取 `MainViewModel.cs` 的 `start_line=1, line_count=80` 和 `start_line=400, line_count=80`。
2. 确认返回头部包含 `显示第 X-Y 行 / 共 Z 行 | 可传入 start_line=... 继续读取`，且每行带 `行号: ` 前缀。
3. 故意让模型读一个 `start_line=99999`，确认返回可读错误提示而不崩溃。

---

### 任务 A2：工作区（Workspace）绑定 + `AsyncLocal` 并发隔离 + 规则文件自动加载

> [!IMPORTANT]
> **并发安全铁律**：因为 `PortalAgent` 支持多个对话同时运行，**绝对不能**用 `public static string CurrentWorkspacePath` 保存当前目录！否则对话 A 切到 `E:\ProjA`、对话 B 切到 `E:\ProjB` 时，两边工具会互相写错项目。
> 正确做法是使用 **`AsyncLocal<T>`**：它随 `async/await` 执行流自动传递，每个并发 `RunAsync` 各自拥有完全独立的一份上下文。

#### 1. 新建 `src/Agent.Core/Tools/ToolExecutionContext.cs`

```csharp
using System;
using System.Collections.Generic;
using System.Threading;

namespace Agent.Core.Tools
{
    /// <summary>
    /// 当前异步调用链上的工具执行上下文（基于 AsyncLocal，多对话并发互不干扰）。
    /// </summary>
    public sealed class ToolExecutionContext
    {
        private static readonly AsyncLocal<ToolExecutionContext> _current =
            new AsyncLocal<ToolExecutionContext>();

        public static ToolExecutionContext Current => _current.Value;

        public string SessionId { get; }
        public string WorkspacePath { get; }

        /// <summary>
        /// 供任务 A5（update_plan）复用：在不污染全局状态的情况下向发起会话推送事件。
        /// </summary>
        public Action<IReadOnlyList<Models.PlanStep>> OnPlanUpdated { get; }

        public ToolExecutionContext(
            string sessionId,
            string workspacePath,
            Action<IReadOnlyList<Models.PlanStep>> onPlanUpdated = null)
        {
            SessionId = sessionId ?? string.Empty;
            WorkspacePath = string.IsNullOrWhiteSpace(workspacePath)
                ? string.Empty
                : workspacePath.Trim();
            OnPlanUpdated = onPlanUpdated;
        }

        public static IDisposable BeginScope(ToolExecutionContext context)
        {
            var previous = _current.Value;
            _current.Value = context;
            return new Scope(previous);
        }

        private sealed class Scope : IDisposable
        {
            private readonly ToolExecutionContext _previous;
            private bool _disposed;

            public Scope(ToolExecutionContext previous)
            {
                _previous = previous;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _current.Value = _previous;
            }
        }
    }
}
```

#### 2. 新建 `src/Agent.Core/Tools/WorkspacePathResolver.cs`

```csharp
using System;
using System.IO;

namespace Agent.Core.Tools
{
    /// <summary>
    /// 统一解析相对路径 / 绝对路径，并判断目标路径是否位于当前工作区内部。
    /// </summary>
    public static class WorkspacePathResolver
    {
        public static string GetCurrentWorkspace()
        {
            return ToolExecutionContext.Current?.WorkspacePath ?? string.Empty;
        }

        /// <summary>
        /// 解析工具传入的路径：
        /// - 绝对路径：规范化后返回；
        /// - 相对路径：若当前绑定了工作区，则基于工作区拼接并规范化；否则返回 false。
        /// </summary>
        public static bool TryResolvePath(string rawPath, out string fullPath, out string error)
        {
            fullPath = string.Empty;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(rawPath))
            {
                error = "错误：路径不能为空。";
                return false;
            }

            var trimmed = rawPath.Trim();
            try
            {
                if (Path.IsPathRooted(trimmed))
                {
                    fullPath = Path.GetFullPath(trimmed);
                    return true;
                }

                var workspace = GetCurrentWorkspace();
                if (string.IsNullOrWhiteSpace(workspace))
                {
                    error = "错误：当前对话未绑定工作区，请提供绝对路径，或在界面左上角先选择工作区目录。";
                    return false;
                }

                fullPath = Path.GetFullPath(Path.Combine(workspace, trimmed));
                return true;
            }
            catch (Exception ex)
            {
                error = $"错误：路径格式无效（{trimmed}）：{ex.Message}";
                return false;
            }
        }

        /// <summary>
        /// 判断 fullPath 是否在 workspace 内部（兼容大小写不敏感与末尾斜杠差异，防前缀误判如 E:\Proj 与 E:\Proj2）。
        /// </summary>
        public static bool IsInsideWorkspace(string fullPath, string workspacePath)
        {
            if (string.IsNullOrWhiteSpace(fullPath) || string.IsNullOrWhiteSpace(workspacePath))
                return false;

            try
            {
                var target = Path.GetFullPath(fullPath)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var root = Path.GetFullPath(workspacePath)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                if (string.Equals(target, root, StringComparison.OrdinalIgnoreCase))
                    return true;

                var rootWithSep = root + Path.DirectorySeparatorChar;
                return target.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }
}
```

#### 3. 扩展 `ChatSession.cs`

在 [ChatSession.cs](file:///e:/PortalAgent/src/Agent.Core/Models/ChatSession.cs) 中增加 1 个持久化属性：

```csharp
/// <summary>当前会话绑定的工作区根目录（为空表示未绑定）。</summary>
public string WorkspacePath { get; set; } = string.Empty;
```

#### 4. 在 `AgentRunner.RunAsync` 中建立作用域

打开 [AgentRunner.cs](file:///e:/PortalAgent/src/Agent.Core/Agent/AgentRunner.cs)，在 `RunAsync` 顶部读取 `session.WorkspacePath`（加锁），并把执行工具的代码包裹在 `using (ToolExecutionContext.BeginScope(execContext))` 中：

```csharp
string workspacePath;
string sessionId;
lock (session.SyncRoot)
{
    workspacePath = session.WorkspacePath;
    sessionId = session.Id;
}

var execContext = new ToolExecutionContext(sessionId, workspacePath);
using (ToolExecutionContext.BeginScope(execContext))
{
    // 原来的 for (var step = 0; step < MaxSteps; step++) 循环全部放在这里面
    // 注意：RunFinalSummaryAsync 也自然处于同一个 AsyncLocal 作用域内
}
```

#### 5. 改造 7 个现有工具接入 `WorkspacePathResolver`

替换方式非常统一：
- **`ReadFileTool` / `ListDirectoryTool` / `SearchFileTool` / `WriteFileTool` / `EditFileTool` / `DeleteFileTool`**：
  ```csharp
  if (!WorkspacePathResolver.TryResolvePath((string)arguments?["path"], out var path, out var pathError))
      return Task.FromResult(pathError);
  ```
  并把工具 `ParametersSchema` 中 `path` 的 description 改为 `"文件/目录路径（支持相对当前工作区的路径）"`。
- **`RunCommandTool`**：
  ```csharp
  var rawWorkDir = ((string)arguments?["working_directory"])?.Trim();
  string workingDir;
  if (string.IsNullOrWhiteSpace(rawWorkDir))
  {
      var ws = WorkspacePathResolver.GetCurrentWorkspace();
      workingDir = (!string.IsNullOrWhiteSpace(ws) && Directory.Exists(ws))
          ? ws
          : Environment.CurrentDirectory;
  }
  else
  {
      if (!WorkspacePathResolver.TryResolvePath(rawWorkDir, out workingDir, out var pathError))
          return pathError;
      if (!Directory.Exists(workingDir))
          return $"错误：工作目录不存在：{workingDir}";
  }
  ```

#### 6. 在 `ContextManager.BuildEffectiveSystemPrompt` 注入环境信息与项目规则

打开 [ContextManager.cs](file:///e:/PortalAgent/src/Agent.Core/Agent/ContextManager.cs)，升级 `BuildEffectiveSystemPrompt(ChatSession session)`：

```csharp
public string BuildEffectiveSystemPrompt(ChatSession session)
{
    if (session == null) return string.Empty;

    string basePrompt;
    string summary;
    string workspacePath;
    lock (session.SyncRoot)
    {
        basePrompt = session.SystemPrompt ?? string.Empty;
        summary = session.Summary;
        workspacePath = session.WorkspacePath;
    }

    var sb = new StringBuilder(basePrompt);

    // 1. 运行时环境上下文
    sb.AppendLine();
    sb.AppendLine();
    sb.AppendLine("## 运行环境");
    sb.AppendLine($"- 当前日期：{DateTime.Now:yyyy-MM-dd}");
    sb.AppendLine($"- 操作系统：{Environment.OSVersion}");
    if (!string.IsNullOrWhiteSpace(workspacePath) && Directory.Exists(workspacePath))
    {
        sb.AppendLine($"- 当前工作区：{workspacePath}（工具支持相对该目录的路径）");
        AppendTopLevelOverview(sb, workspacePath);

        // 2. 自动加载项目级规则文件（以后西门子团队规范可直接写进 PORTAL_AGENT.md）
        var rules = TryLoadWorkspaceRules(workspacePath);
        if (!string.IsNullOrWhiteSpace(rules))
        {
            sb.AppendLine();
            sb.AppendLine("## 项目规则（自动加载自工作区）");
            sb.AppendLine(rules);
        }
    }
    else
    {
        sb.AppendLine("- 当前工作区：未绑定（调用文件工具请使用绝对路径）");
    }

    // 3. 早期对话摘要
    if (!string.IsNullOrWhiteSpace(summary))
    {
        sb.AppendLine();
        sb.AppendLine("[早期对话摘要（系统自动压缩，供继续参考）：]");
        sb.AppendLine(summary);
    }

    return sb.ToString();
}

private static void AppendTopLevelOverview(StringBuilder sb, string workspacePath)
{
    try
    {
        var entries = new List<string>();
        foreach (var dir in Directory.GetDirectories(workspacePath))
        {
            var name = Path.GetFileName(dir);
            if (name == ".git" || name == "bin" || name == "obj" || name == "node_modules")
                continue;
            entries.Add(name + "/");
            if (entries.Count >= 20) break;
        }
        if (entries.Count < 20)
        {
            foreach (var file in Directory.GetFiles(workspacePath))
            {
                entries.Add(Path.GetFileName(file));
                if (entries.Count >= 20) break;
            }
        }
        if (entries.Count > 0)
            sb.AppendLine("- 工作区顶层：" + string.Join(", ", entries));
    }
    catch
    {
        // 目录权限受限时静默跳过概览
    }
}

private static string TryLoadWorkspaceRules(string workspacePath)
{
    string[] candidates = { "PORTAL_AGENT.md", "AGENTS.md", ".portalagent.md" };
    const int maxRuleChars = 4000;

    foreach (var fileName in candidates)
    {
        var fullPath = Path.Combine(workspacePath, fileName);
        if (!File.Exists(fullPath)) continue;

        try
        {
            var text = File.ReadAllText(fullPath, Encoding.UTF8).Trim();
            if (string.IsNullOrEmpty(text)) continue;

            return text.Length > maxRuleChars
                ? text.Substring(0, maxRuleChars) + "\n...[规则文件过长，已截断]"
                : text;
        }
        catch
        {
            return string.Empty;
        }
    }
    return string.Empty;
}
```

> [!WARNING]
> 别忘了同步给 `EstimateSessionTokens` 也预留一点空间，或把 `BuildEffectiveSystemPrompt(session)` 的结果传给 `EstimateTokens`，这样规则文件很大时也能准确触发上下文压缩。

#### 7. UI 侧选工作区（`Agent.View`）
`.NET Framework 4.8` WPF 原生没有 `OpenFolderDialog`，最省事零依赖的方案是：
- 在 `Agent.View.csproj` 里加 `<Reference Include="System.Windows.Forms" />`；
- 在 `MainViewModel` 中新增：
  - `CurrentWorkspaceText`（未绑定显示 `"选择工作区"`，已绑定显示目录名，完整路径放 `ToolTip`）；
  - `SelectWorkspaceCommand`：打开 `System.Windows.Forms.FolderBrowserDialog`，确认后写入 `_currentSession.WorkspacePath`（加 `lock (_currentSession.SyncRoot)`），调用 `_sessionStore.Save(_currentSession)` 并刷新 `CurrentWorkspaceText` 和 `RefreshContextUsage()`；
  - 在 `SwitchToSession` 里同步刷新 `CurrentWorkspaceText`；
- 在 `MainView.xaml` 底部控制条（模型/思考强度旁边）或标题栏放一个轻量按钮绑定 `SelectWorkspaceCommand`。

#### 8. 验收步骤
1. 开两个对话：对话 A 绑定 `E:\PortalAgent`，对话 B 绑定另一个临时测试目录。
2. 在对话 A 里直接说：“用相对路径读取 `src/Agent.Core/Models/ChatSession.cs` 的前 30 行”。
3. 在对话 A 和 B 同时发“列出当前目录”，确认两者互不串台。
4. 在测试目录放一个 `PORTAL_AGENT.md` 写一句“每次回答开头加 `[TEST-RULE]`”，新发消息验证模型确实读到了规则。

---

### 任务 A3：执行可靠性增强（LLM 瞬时重试 + 重复失败防死循环）

#### 1. `OpenAiLlmClient.cs` 瞬时故障指数退避重试

> [!IMPORTANT]
> **重试边界铁律**：**只允许在尚未拿到响应流（即 `SendAsync` 返回成功之前）重试！** 一旦已经开始往 UI 吐字了，中途断流绝对不能自动重试，否则用户屏幕上会出现半截旧文字 + 重来一遍的重复文本。

在 [OpenAiLlmClient.cs](file:///e:/PortalAgent/src/Agent.Core/LLM/OpenAiLlmClient.cs) 中把发送请求部分抽成 `SendWithRetryAsync`：

```csharp
private async Task<HttpResponseMessage> SendWithRetryAsync(
    Uri endpoint,
    string apiKey,
    string payloadJson,
    CancellationToken cancellationToken)
{
    const int maxRetries = 2; // 最多重试 2 次（合计最多请求 3 次）
    var attempt = 0;

    while (true)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // 每次重试都必须新建 HttpRequestMessage，已发送的实例不能复用！
        var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint);
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        httpRequest.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");

        try
        {
            var response = await _client.SendAsync(
                httpRequest,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                // 注意：httpRequest 由 response 关联持有，成功返回后交给调用方 using (response) 处理
                return response;
            }

            if (attempt >= maxRetries || !IsTransientStatusCode((int)response.StatusCode))
            {
                return response; // 非瞬时错误（如 400/401/403/404）或重试耗尽，交给原逻辑读错误体并抛出
            }

            var delay = GetRetryDelay(response, attempt);
            response.Dispose();
            httpRequest.Dispose();
            attempt++;
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException) when (attempt < maxRetries && !cancellationToken.IsCancellationRequested)
        {
            httpRequest.Dispose();
            var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt)); // 1s, 2s
            attempt++;
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            httpRequest.Dispose();
            throw;
        }
    }
}

private static bool IsTransientStatusCode(int statusCode)
{
    return statusCode == 429 || statusCode == 502 || statusCode == 503 || statusCode == 504;
}

private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
{
    var retryAfter = response.Headers.RetryAfter;
    if (retryAfter != null && retryAfter.Delta.HasValue)
    {
        var seconds = Math.Max(1.0, Math.Min(10.0, retryAfter.Delta.Value.TotalSeconds));
        return TimeSpan.FromSeconds(seconds);
    }
    return TimeSpan.FromSeconds(Math.Pow(2, attempt)); // 第 1 次等 1s，第 2 次等 2s
}
```

在 `StreamChatAsync` 中（[OpenAiLlmClient.cs 第 80–96 行](file:///e:/PortalAgent/src/Agent.Core/LLM/OpenAiLlmClient.cs#L80-L96)）：
```csharp
var payloadJson = payload.ToString(Formatting.None);
using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
{
    timeout.CancelAfter(idleTimeout);
    using (var response = await SendWithRetryAsync(endpoint, options.ApiKey, payloadJson, timeout.Token)
        .ConfigureAwait(false))
    {
        // 原来读取 response.IsSuccessStatusCode 和 SSE 流的逻辑原封不动放这里
    }
}
```

#### 2. `AgentRunner.cs` 重复失败检测（Loop Guard）

在 [AgentRunner.cs](file:///e:/PortalAgent/src/Agent.Core/Agent/AgentRunner.cs) 的 `RunAsync` 局部声明一个失败计数器（**局部变量，天然支持多对话并发**）：

```csharp
var toolFailureCounts = new Dictionary<string, int>(StringComparer.Ordinal);
const int maxConsecutiveSameFailure = 3;
```

在每次执行完 `var result = await _tools.ExecuteAsync(...)` 后判断：

```csharp
var normalizedArgs = (tc.ArgumentsJson ?? string.Empty).Trim();
var callKey = tc.Name + "|" + normalizedArgs;
var isToolError = !string.IsNullOrEmpty(result) &&
                  result.StartsWith("错误", StringComparison.Ordinal);

if (isToolError)
{
    int count;
    toolFailureCounts.TryGetValue(callKey, out count);
    count++;
    toolFailureCounts[callKey] = count;

    if (count >= maxConsecutiveSameFailure)
    {
        result += "\n[系统提示：检测到你已连续 3 次用相同参数调用该工具均失败。" +
                  "请勿继续原样重试！请先换一种方法排查、修正参数，或直接向用户说明遇到的障碍。]";
    }
}
else
{
    // 成功一次即清零计数
    toolFailureCounts.Remove(callKey);
}
```

#### 3. 验收步骤
- 故意让模型去读一个不存在的文件，或暂时填一个会返回 `503` 的测试地址验证退避延迟（约 3 秒后才最终报错，期间点「停止」能立刻取消）。

---

### 任务 A4：升级人工审批系统（Diff 预览 + 拒绝附原因 + 会话级放行）

#### 1. 扩展 `src/Agent.Core/Tools/IToolApprovalService.cs`

建议把返回类型从 `bool` 升级为结构化决策模型（这样一次改动就能同时支持“本次允许 / 本会话同类放行 / 拒绝并附带反馈原因”）：

```csharp
using Agent.Core.Models;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    public enum ToolApprovalAction
    {
        AllowOnce,
        AllowForSession,
        Deny
    }

    public sealed class ToolApprovalRequest
    {
        public string SessionId { get; set; } = string.Empty;
        public ToolCall ToolCall { get; set; }
        public ToolRiskLevel RiskLevel { get; set; }
        public string PreviewTitle { get; set; } = string.Empty;
        public string PreviewContent { get; set; } = string.Empty;
        public bool IsOutsideWorkspace { get; set; }
        public string TargetPath { get; set; } = string.Empty;
    }

    public sealed class ToolApprovalDecision
    {
        public ToolApprovalAction Action { get; set; }
        public string Feedback { get; set; } = string.Empty;

        public static ToolApprovalDecision AllowOnce()
        {
            return new ToolApprovalDecision { Action = ToolApprovalAction.AllowOnce };
        }

        public static ToolApprovalDecision AllowForSession()
        {
            return new ToolApprovalDecision { Action = ToolApprovalAction.AllowForSession };
        }

        public static ToolApprovalDecision Deny(string feedback = null)
        {
            return new ToolApprovalDecision
            {
                Action = ToolApprovalAction.Deny,
                Feedback = feedback ?? string.Empty
            };
        }
    }

    public interface IToolApprovalService
    {
        Task<ToolApprovalDecision> ApproveAsync(
            ToolApprovalRequest request,
            CancellationToken cancellationToken = default(CancellationToken));
    }
}
```

#### 2. 在 `ChatSession.cs` 记录会话级放行名单

注意加 `[JsonIgnore]`——**会话级放行只对当前运行有效，重启软件后重新询问更安全**：

```csharp
[JsonIgnore]
public HashSet<string> ApprovedToolsInSession { get; } =
    new HashSet<string>(StringComparer.Ordinal);
```

> [!WARNING]
> **安全边界建议**：`Dangerous` 风险等级的工具（如 `delete_file`、`run_command`）即使弹窗里给了“本次允许”，也建议**禁用或隐藏**“本会话自动放行”选项，只对 `ToolRiskLevel.Write`（`write_file` / `edit_file`）开放，防止模型误跑危险指令。

#### 3. 新建预览构建辅助类 `src/Agent.Core/Tools/ApprovalPreviewBuilder.cs`

让审批窗口直接展示人话而不是原始 JSON：

```csharp
using Agent.Core.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Text;

namespace Agent.Core.Tools
{
    public static class ApprovalPreviewBuilder
    {
        public static ToolApprovalRequest Build(
            string sessionId,
            string workspacePath,
            ToolCall toolCall,
            ToolRiskLevel riskLevel)
        {
            var req = new ToolApprovalRequest
            {
                SessionId = sessionId ?? string.Empty,
                ToolCall = toolCall,
                RiskLevel = riskLevel,
                PreviewTitle = toolCall?.Name ?? string.Empty
            };

            JObject args = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(toolCall?.ArgumentsJson))
                    args = JObject.Parse(toolCall.ArgumentsJson);
            }
            catch
            {
                req.PreviewContent = toolCall?.ArgumentsJson ?? "(无参数)";
                return req;
            }

            if (args == null)
            {
                req.PreviewContent = "(无参数)";
                return req;
            }

            // 1. 提取目标路径并检查是否越出工作区
            var rawPath = (string)(args["path"] ?? args["working_directory"]);
            if (!string.IsNullOrWhiteSpace(rawPath) &&
                WorkspacePathResolver.TryResolvePath(rawPath, out var fullPath, out _))
            {
                req.TargetPath = fullPath;
                if (!string.IsNullOrWhiteSpace(workspacePath))
                    req.IsOutsideWorkspace = !WorkspacePathResolver.IsInsideWorkspace(fullPath, workspacePath);
            }

            // 2. 针对常见工具生成可读预览
            if (toolCall.Name == "edit_file")
            {
                var oldText = (string)args["old_text"] ?? string.Empty;
                var newText = (string)args["new_text"] ?? string.Empty;
                var sb = new StringBuilder();
                sb.AppendLine($"目标文件：{req.TargetPath}");
                sb.AppendLine($"全部替换：{(args["replace_all"]?.Value<bool>() ?? false)}");
                sb.AppendLine();
                sb.AppendLine("--- 原文本（将被替换）---");
                sb.AppendLine(Truncate(PrefixLines(oldText, "- "), 1200));
                sb.AppendLine();
                sb.AppendLine("+++ 新文本（替换后）+++");
                sb.AppendLine(Truncate(PrefixLines(newText, "+ "), 1200));
                req.PreviewContent = sb.ToString();
            }
            else if (toolCall.Name == "write_file")
            {
                var content = (string)args["content"] ?? string.Empty;
                var existed = !string.IsNullOrEmpty(req.TargetPath) && File.Exists(req.TargetPath);
                var sb = new StringBuilder();
                sb.AppendLine($"目标文件：{req.TargetPath}（{(existed ? "覆盖已有文件" : "新建文件")}）");
                sb.AppendLine($"内容长度：{content.Length} 字符");
                sb.AppendLine();
                sb.AppendLine(Truncate(content, 2000));
                req.PreviewContent = sb.ToString();
            }
            else if (toolCall.Name == "run_command")
            {
                req.PreviewContent =
                    $"工作目录：{(string.IsNullOrEmpty(req.TargetPath) ? "(工作区根目录)" : req.TargetPath)}\n" +
                    $"执行命令：\n{(string)args["command"]}";
            }
            else
            {
                req.PreviewContent = Truncate(args.ToString(Formatting.Indented), 2000);
            }

            return req;
        }

        private static string PrefixLines(string text, string prefix)
        {
            if (string.IsNullOrEmpty(text)) return "(空)";
            var lines = text.Replace("\r\n", "\n").Split('\n');
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                sb.Append(prefix).AppendLine(lines[i]);
            }
            return sb.ToString().TrimEnd();
        }

        private static string Truncate(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text.Length <= maxChars
                ? text
                : text.Substring(0, maxChars) + $"\n...(内容过长，已截断，原 {text.Length} 字符)";
        }
    }
}
```

#### 4. 在 `AgentRunner.cs` 接入新审批逻辑

```csharp
if (_tools.TryGet(tc.Name, out var tool)
    && tool.RiskLevel != ToolRiskLevel.ReadOnly
    && _toolApprovalService != null)
{
    var req = ApprovalPreviewBuilder.Build(sessionId, workspacePath, tc, tool.RiskLevel);

    bool alreadyApproved;
    lock (session.SyncRoot)
    {
        alreadyApproved = tool.RiskLevel == ToolRiskLevel.Write &&
                          !req.IsOutsideWorkspace &&
                          session.ApprovedToolsInSession.Contains(tc.Name);
    }

    if (!alreadyApproved)
    {
        var decision = await _toolApprovalService
            .ApproveAsync(req, cancellationToken)
            .ConfigureAwait(false);

        if (decision == null || decision.Action == ToolApprovalAction.Deny)
        {
            var feedback = decision?.Feedback?.Trim();
            var deniedMsg = string.IsNullOrWhiteSpace(feedback)
                ? "错误：用户拒绝了本次工具调用，请勿强制重试，请向用户确认或改用其他方案。"
                : $"错误：用户拒绝了本次工具调用，并给出反馈：「{feedback}」。请严格按用户反馈调整方案。";

            progress?.Report(AgentEvent.ToolCompleted(tc.Name,
                string.IsNullOrWhiteSpace(feedback) ? "[用户已拒绝执行]" : $"[用户已拒绝：{feedback}]"));
            toolResultMessages.Add(AgentMessage.ToolResult(tc.Id, deniedMsg));
            continue;
        }

        if (decision.Action == ToolApprovalAction.AllowForSession &&
            tool.RiskLevel == ToolRiskLevel.Write &&
            !req.IsOutsideWorkspace)
        {
            lock (session.SyncRoot)
            {
                session.ApprovedToolsInSession.Add(tc.Name);
            }
        }
    }
}
```

#### 5. View 层：新增 `Views/ToolApprovalDialog.xaml(.cs)` 替换 `MessageBox`

窗口建议包含 4 个区域（直接复用你现有的 `PortalTheme` 颜色资源和按钮样式）：
1. **顶部标题栏**：显示风险标签（`Write` 蓝色 / `Dangerous` 红色）+ 工具名；如果 `request.IsOutsideWorkspace == true`，额外显示一条黄色警示条 `⚠️ 目标路径位于当前工作区之外`。
2. **中间预览区**：等宽字体（`FontFamilyMono`）的只读 `TextBox`（支持滚动与复制），展示 `request.PreviewContent`。
3. **可选反馈输入框**：一行 `TextBox`（占位提示 `"拒绝时可填写原因，例如：不要改这个文件，改另一个"`）。
4. **底部按钮栏**：
   - `允许本次`（`ToolApprovalAction.AllowOnce`）
   - `本会话允许 {ToolName}`（仅当 `RiskLevel == Write && !IsOutsideWorkspace` 时显示）
   - `拒绝`（`ToolApprovalAction.Deny`，带上反馈输入框内容）

`WpfToolApprovalService.ApproveAsync` 依然保留 `SemaphoreSlim(1, 1)` 串行化，防止多个并发对话同时弹出审批框重叠。

---

### 任务 A5：任务规划工具（`update_plan`）+ 手动压缩入口 + 模型窗口可配

#### 1. 新建 `src/Agent.Core/Models/PlanStep.cs`

```csharp
namespace Agent.Core.Models
{
    public class PlanStep
    {
        public string Title { get; set; } = string.Empty;
        /// <summary>pending / in_progress / completed / skipped</summary>
        public string Status { get; set; } = "pending";
    }
}
```

在 [ChatSession.cs](file:///e:/PortalAgent/src/Agent.Core/Models/ChatSession.cs) 中增加：
```csharp
public List<PlanStep> CurrentPlan { get; set; } = new List<PlanStep>();
```

在 [AgentEvent.cs](file:///e:/PortalAgent/src/Agent.Core/Agent/AgentEvent.cs) 的 `AgentEventType` 中增加 `PlanUpdated`，加属性：
```csharp
public IReadOnlyList<Models.PlanStep> PlanSteps { get; set; }

public static AgentEvent FromPlanUpdated(IReadOnlyList<Models.PlanStep> steps)
{
    return new AgentEvent
    {
        Type = AgentEventType.PlanUpdated,
        PlanSteps = steps
    };
}
```

#### 2. 新建 `src/Agent.Core/Tools/UpdatePlanTool.cs`

```csharp
using Agent.Core.Models;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    public class UpdatePlanTool : IAgentTool
    {
        public string Name => "update_plan";

        public string Description =>
            "维护当前复杂任务的执行步骤清单（3 步及以上任务建议先创建计划，每完成一步更新状态）。传入完整步骤列表。";

        public ToolRiskLevel RiskLevel => ToolRiskLevel.ReadOnly;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["steps"] = new JObject
                {
                    ["type"] = "array",
                    ["description"] = "完整有序的步骤列表",
                    ["items"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject
                        {
                            ["title"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "简短步骤名称"
                            },
                            ["status"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "状态：pending / in_progress / completed / skipped"
                            }
                        },
                        ["required"] = new JArray("title", "status")
                    }
                }
            },
            ["required"] = new JArray("steps")
        };

        public Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default(CancellationToken))
        {
            var stepsArray = arguments?["steps"] as JArray;
            if (stepsArray == null)
                return Task.FromResult("错误：缺少参数 steps 数组。");

            var steps = new List<PlanStep>();
            var sb = new StringBuilder("已更新计划：");
            sb.AppendLine();

            foreach (var item in stepsArray)
            {
                var obj = item as JObject;
                if (obj == null) continue;

                var title = ((string)obj["title"])?.Trim();
                if (string.IsNullOrEmpty(title)) continue;

                var status = (((string)obj["status"]) ?? "pending").Trim().ToLowerInvariant();
                if (status != "pending" && status != "in_progress" && status != "completed" && status != "skipped")
                    status = "pending";

                steps.Add(new PlanStep { Title = title, Status = status });
                sb.AppendLine($"- [{status}] {title}");
            }

            // 通过 AsyncLocal 回调推送给当前发起会话（多对话并发绝不串台）
            var ctx = ToolExecutionContext.Current;
            ctx?.OnPlanUpdated?.Invoke(steps);

            return Task.FromResult(sb.ToString().TrimEnd());
        }
    }
}
```

然后在 `AgentRunner.RunAsync` 构造 `ToolExecutionContext` 时传入回调：
```csharp
var execContext = new ToolExecutionContext(
    sessionId,
    workspacePath,
    steps =>
    {
        lock (session.SyncRoot)
        {
            session.CurrentPlan = new List<PlanStep>(steps);
        }
        progress?.Report(AgentEvent.FromPlanUpdated(steps));
    });
```
最后别忘了在 [App.xaml.cs](file:///e:/PortalAgent/src/Agent.View/App.xaml.cs) 里加上 `registry.Register(new UpdatePlanTool());`。

#### 3. 补齐 `MainViewModel.CompactContextCommand`（手动压缩）

打开 [MainViewModel.cs](file:///e:/PortalAgent/src/Agent.View/ViewModels/MainViewModel.cs)：
1. 在构造函数初始化：
   ```csharp
   CompactContextCommand = new RelayCommand(
       async () => await CompactCurrentSessionAsync(),
       CanCompactCurrentSession);
   ```
2. 实现方法（复用现有 per-session `SessionRuntimeState` 并发隔离机制）：
   ```csharp
   private bool CanCompactCurrentSession()
   {
       if (_currentSession == null) return false;
       if (_sessionStates.TryGetValue(_currentSession.Id, out var state) && state.IsRunning)
           return false;
       return _agentRunner.ContextManager.FindCompactSplitIndex(_currentSession) > 0;
   }

   private async Task CompactCurrentSessionAsync()
   {
       var targetItem = SelectedSession;
       var targetSession = targetItem?.Model;
       if (targetItem == null || targetSession == null)
           return;

       var state = GetOrCreateState(targetSession);
       if (state.IsRunning)
           return;

       var setting = _settingStore.Load();
       if (string.IsNullOrWhiteSpace(setting.BaseUrl) ||
           string.IsNullOrWhiteSpace(setting.ApiKey) ||
           string.IsNullOrWhiteSpace(setting.ModelId))
       {
           return;
       }

       var llmOptions = setting.ToLlmOptions();
       var cts = new CancellationTokenSource();
       state.SendCts = cts;
       state.IsRunning = true;
       targetItem.IsRunning = true;
       UpdateRunningIndicators();

       try
       {
           var compacted = await _agentRunner.CompactAsync(llmOptions, targetSession, cts.Token);
           if (compacted)
           {
               int count;
               lock (targetSession.SyncRoot)
               {
                   count = targetSession.SummarizedMessageCount;
               }
               var notice = new ChatMessageViewModel(
                   AgentMessage.Assistant($"[已手动压缩早期上下文，当前已归档 {count} 条消息]"));
               AddDisplayItem(state, notice);
               _sessionStore.Save(targetSession);
           }
       }
       catch (Exception ex)
       {
           var err = new ChatMessageViewModel(
               AgentMessage.Assistant($"[手动压缩失败：{ex.Message}]"));
           AddDisplayItem(state, err);
       }
       finally
       {
           if (ReferenceEquals(state.SendCts, cts))
               state.SendCts = null;
           cts.Dispose();
           state.IsRunning = false;
           targetItem.IsRunning = false;
           UpdateRunningIndicators();
           if (IsActiveSession(targetSession.Id))
               RefreshContextUsage();
       }
   }
   ```
3. 在 [MainView.xaml](file:///e:/PortalAgent/src/Agent.View/Views/MainView.xaml) 底部上下文胶囊 `<Border>` 里放一个紧凑小按钮（或给 `<Border>` 加右键菜单/点击事件）绑定 `CompactContextCommand`。

#### 4. 模型上下文上限可配（可选小升级）
在 `AiSetting` / `SettingView` 新增 `MaxContextTokens`（默认 `64000`，常见选项 `32000` / `64000` / `128000` / `200000`），切换模型或保存设置时同步写入 `_agentRunner.ContextManager.MaxContextTokens` 并调用 `RefreshContextUsage()`。

---

## 三、本阶段通用自检清单

1. **零静态可变会话状态**：工作区路径、计划回调均走 `AsyncLocal<ToolExecutionContext>`，绝对不写 `static string CurrentWorkspace`。
2. **加锁纪律**：所有对 `ChatSession` 字段（`Messages`、`Summary`、`WorkspacePath`、`CurrentPlan`、`ApprovedToolsInSession`、`LastPromptTokens`）的访问都在 `lock (session.SyncRoot)` 内，且锁块内绝不出现 `await`。
3. **重试边界**：`OpenAiLlmClient` 的退避重试仅发生在响应头返回之前，已开始读 SSE 流后禁止重试。
4. **`netstandard2.0` + C# 7.3**：新建文件编译 `Agent.Core.csproj` 无报错无警告。
5. **DI 注册完整**：新增工具（如 `UpdatePlanTool`）务必在 [App.xaml.cs](file:///e:/PortalAgent/src/Agent.View/App.xaml.cs) 注册进 `ToolRegistry`。
6. **并发回归测试**：每次改完一个任务，至少开 2 个对话同时运行一次，确认互不串台、停止互不影响、重启历史完整。
