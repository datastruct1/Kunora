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



# PortalAgent Agent 核心能力完善指南（伪代码 + 定位版）

> [!NOTE]
> 本章聚焦接入西门子 TIA Openness 前必须补齐的 **5 项通用 Agent 核心能力**，只给**精确文件位置、签名清单、伪代码流程与关键语法提示**，方便你自己动手实现。
>
> **全局约束**：
> - `Agent.Core`（`netstandard2.0`）与 `Agent.View`（`.NET Framework 4.8`）统一使用 **C# 7.3**：避免 `using var`、`switch` 表达式、范围切片 `..`、可空注解、`Path.GetRelativePath`、`string.Contains(s, StringComparison)`、`Process.WaitForExitAsync`。
> - **多对话并发**：读写 `ChatSession` 字段必须包在 `lock (session.SyncRoot)` 内，且**锁块内绝不出现 `await`**；禁止用静态可变字段保存“当前工作区/当前会话”，统一走 `AsyncLocal<T>`。

## 一、任务总览与推荐顺序

| 顺序 | 任务 | 涉及文件 | 一句话目标 | 依赖 |
| :-: | :--- | :--- | :--- | :-: |
| **A1** | `ReadFileTool` 分页带行号 + 工程级 `SystemPrompt` | `ReadFileTool.cs`、`ChatSession.cs` | 大文件可分段带行号读取；规范工具调用纪律 | 无 |
| **A2** | 工作区绑定 + 并发隔离 + 项目规则加载 | 新增 `ToolExecutionContext.cs`、`WorkspacePathResolver.cs`；改 `ChatSession.cs`、`AgentRunner.cs`、7 个工具、`ContextManager.cs`、`MainViewModel.cs`、`MainView.xaml`、`Agent.View.csproj` | 每个对话独立绑定工作区，工具支持相对路径，自动读取 `PORTAL_AGENT.md` | 建议先做 A1 |
| **A3** | LLM 瞬时重试 + 重复失败防死循环 | `OpenAiLlmClient.cs`、`AgentRunner.cs` | 首包前自动退避重试 `429/502/503/504`；同类失败连错 3 次纠偏 | 无 |
| **A4** | 升级人工审批（Diff + 反馈 + 会话级放行） | `IToolApprovalService.cs`、`ChatSession.cs`、`AgentRunner.cs`、新增 `ApprovalPreviewBuilder.cs`、`ToolApprovalDialog.xaml(.cs)`、`WpfToolApprovalService.cs` | 预览改动内容与越界警示；拒绝可带原因；`Write` 支持本会话放行 | 依赖 A2 |
| **A5** | 任务规划工具 + 手动压缩 + 模型窗口可配 | 新增 `PlanStep.cs`、`UpdatePlanTool.cs`；改 `AgentEvent.cs`、`ChatSession.cs`、`AgentRunner.cs`、`App.xaml.cs`、`MainViewModel.cs`、`MainView.xaml` | 多步任务不跑偏；补齐 `CompactContextCommand`；上限可配置 | 依赖 A2 |

> [!TIP]
> 顺手修一个小笔误：[WriteFileTool.cs 第 77–88 行](file:///e:/PortalAgent/src/Agent.Core/Tools/WriteFileTool.cs#L77-L88) 3 个 `catch` 文案写成了“删除”（复制自 `DeleteFileTool`），做 A2 时顺手改成“写入”即可。

---

## 二、分任务实现指导

### 任务 A1：`ReadFileTool` 分页带行号 + 工程级 `DefaultSystemPrompt`

#### 1. `ReadFileTool` 分页读取
- **位置**：[ReadFileTool.cs](file:///e:/PortalAgent/src/Agent.Core/Tools/ReadFileTool.cs) 的 `ParametersSchema`（第 18–30 行）与 `ExecuteAsync`（第 32–49 行）。
- **Schema 新增两个可选参数**（不要放进 `required`）：
  - `start_line`（`integer`）：起始行号（从 1 开始），默认 `1`
  - `line_count`（`integer`）：最多读取行数，默认 `200`，范围 `1..500`
- **新增私有辅助方法**：
  - `private static int TryGetInt(JToken token, int defaultValue)`
- **伪代码流程**：
  ```text
  1. 校验 path 非空、File.Exists、文件大小 <= 2MB（超限提示改用 search_file）
  2. startLine = max(1, TryGetInt(args["start_line"], 1))
     lineCount = clamp(TryGetInt(args["line_count"], 200), 1, 500)
     maxChars = 8000
  3. 用 StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true) 逐行 ReadLine()
     - 循环内检查 cancellationToken.ThrowIfCancellationRequested()
     - totalLines++
     - 若 totalLines < startLine：continue
     - 若 shownLines >= lineCount 或 已触发字符上限：continue（仅继续计数以拿准确总行数）
     - formatted = "{totalLines}: {line}"
     - 若拼接后超过 maxChars：
         * sb 已有内容 -> 标记 truncatedByChars = true，continue
         * sb 为空（说明单行就超长，如压缩 JS）-> 截取前 maxChars 并标注 [单行过长，已截断]，计 1 行，标记截断
     - 否则 AppendLine(formatted)，更新 endLineIncluded = totalLines，shownLines++
  4. 边界返回：
     - totalLines == 0 -> "文件内容为空"
     - startLine > totalLines -> "错误：start_line 超出总行数"
  5. 头部拼装：
     "文件：{path} | 显示第 {startLine}-{endLineIncluded} 行 / 共 {totalLines} 行"
     + 若 truncatedByChars 追加 "（已触发字符上限截断）"
     + 若 endLineIncluded < totalLines 追加 " | 可传入 start_line={endLineIncluded + 1} 继续读取"
     + "\n" + 正文
  6. catch OperationCanceledException -> throw；catch Exception -> 返回 "错误：读取文件失败：..."
  ```
- **语法提示**：
  - `TryGetInt` 里先判 `token.Type == JTokenType.Integer`，再兼容 `JTokenType.String` + `int.TryParse`，防止模型把数字传成字符串 `"100"` 时抛异常。
  - `StreamReader` 用传统 `using (...) { }` 块（C# 7.3 不支持 `using var`）。
- **验收**：读 `MainViewModel.cs` 的 `start_line=1, line_count=80` 和 `start_line=400, line_count=80`，确认带行号与续读提示；传 `start_line=99999` 确认返回错误文本而不崩溃。

#### 2. 升级工程级 `DefaultSystemPrompt`
- **位置**：[ChatSession.cs 第 12–14 行](file:///e:/PortalAgent/src/Agent.Core/Models/ChatSession.cs#L12-L14)。
- **要点清单**（写成 5 条编号准则即可）：
  1. **先查再改**：改文件/评论前先 `read_file` 或 `search_file`，禁止猜测路径或 API。
  2. **最小改动**：改已有文件优先用 `edit_file`，避免无故用 `write_file` 整文件覆写。
  3. **尊重审批**：工具被拒绝时停止强行重试，按用户反馈调整方案。
  4. **遇阻塞先确认**：需求有歧义、涉及危险命令或影响较大时先问用户。
  5. **输出风格**：简洁务实的中文，引用文件路径与关键符号，说明改动内容与是否验证。

---

### 任务 A2：工作区绑定 + `AsyncLocal` 并发隔离 + 规则文件自动加载

#### 1. 新建 `src/Agent.Core/Tools/ToolExecutionContext.cs`
- **成员签名**：
  - `private static readonly AsyncLocal<ToolExecutionContext> _current = new AsyncLocal<ToolExecutionContext>();`
  - `public static ToolExecutionContext Current => _current.Value;`
  - `public string SessionId { get; }`
  - `public string WorkspacePath { get; }`
  - `public Action<IReadOnlyList<PlanStep>> OnPlanUpdated { get; }`（为 A5 预留）
  - `public static IDisposable BeginScope(ToolExecutionContext context)`
  - 内部 `private sealed class Scope : IDisposable`（保存 `previous`，`Dispose` 时还原 `_current.Value = _previous`）
- **逻辑提示**：进入作用域时 `previous = _current.Value; _current.Value = context;`，退出时用 `_disposed` 防重复还原。
- **语法提示**：`AsyncLocal<T>` 位于 `System.Threading`；`netstandard2.0` 原生支持，会随 `async/await` 自动流转且多任务各自隔离。

#### 2. 新建 `src/Agent.Core/Tools/WorkspacePathResolver.cs`
- **成员签名**：
  - `public static string GetCurrentWorkspace()`
  - `public static bool TryResolvePath(string rawPath, out string fullPath, out string error)`
  - `public static bool IsInsideWorkspace(string fullPath, string workspacePath)`
- **伪代码流程**：
  ```text
  TryResolvePath(rawPath):
    - 若 rawPath 为空白 -> error = "错误：路径不能为空。"，return false
    - 若 Path.IsPathRooted(trimmed) -> fullPath = Path.GetFullPath(trimmed)，return true
    - 否则读取 workspace = GetCurrentWorkspace()
        * 若未绑定工作区 -> error 提示“请传绝对路径或先选择工作区”，return false
        * 否则 fullPath = Path.GetFullPath(Path.Combine(workspace, trimmed))，return true
    - catch 路径非法字符异常 -> 写 error，return false

  IsInsideWorkspace(fullPath, workspacePath):
    - 任一为空返回 false
    - 两者都用 Path.GetFullPath(...) 并 TrimEnd('\\', '/')
    - 相等（OrdinalIgnoreCase）-> return true
    - 否则判断 target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
      （必须拼分隔符！防止 E:\Proj2 被误判为在 E:\Proj 内）
  ```

#### 3. 扩展 `ChatSession` 与 `AgentRunner`
- **位置 1**：[ChatSession.cs](file:///e:/PortalAgent/src/Agent.Core/Models/ChatSession.cs) 新增 `public string WorkspacePath { get; set; } = string.Empty;`。
- **位置 2**：[AgentRunner.cs](file:///e:/PortalAgent/src/Agent.Core/Agent/AgentRunner.cs) 的 `RunAsync` 顶部（进入 `for (var step = 0; ...)` 循环前）：
  ```text
  lock (session.SyncRoot) 读取 sessionId 和 workspacePath
  execContext = new ToolExecutionContext(sessionId, workspacePath)
  using (ToolExecutionContext.BeginScope(execContext))
  {
      // 原来的 step 循环完整包在这里面
  }
  ```
  - 提示：`using` 块结束前 `RunFinalSummaryAsync` 也会自然继承同一个 `AsyncLocal` 作用域。

#### 4. 改造 7 个现有工具
- **位置**：`ReadFileTool`、`ListDirectoryTool`、`SearchFileTool`、`WriteFileTool`、`EditFileTool`、`DeleteFileTool` 的 `ExecuteAsync` 开头；以及 [RunCommandTool.cs 第 52–61 行](file:///e:/PortalAgent/src/Agent.Core/Tools/RunCommandTool.cs#L52-L61)。
- **逻辑**：
  - 前 6 个工具统一改为调用 `WorkspacePathResolver.TryResolvePath(rawPath, out var path, out var pathError)`，失败直接返回 `pathError`；同步更新 Schema 中 `path` 的描述（说明支持相对工作区路径）。
  - `RunCommandTool`：若 `working_directory` 未填，优先取 `GetCurrentWorkspace()`（需 `Directory.Exists`），否则回退 `Environment.CurrentDirectory`；若填了则走 `TryResolvePath` 并校验目录存在。

#### 5. `ContextManager` 注入环境信息与规则文件
- **位置**：[ContextManager.cs](file:///e:/PortalAgent/src/Agent.Core/Agent/ContextManager.cs) 的 `BuildEffectiveSystemPrompt(ChatSession session)`，顺带在 `EstimateSessionTokens` 中将 `EstimateTokens(session.SystemPrompt)` 替换为 `EstimateTokens(BuildEffectiveSystemPrompt(session))`（或单独抽个不含 `summary` 的方法以免重复计入 `summary`！）。
- **伪代码流程**：
  ```text
  1. 在 lock (session.SyncRoot) 内读取 SystemPrompt / Summary / WorkspacePath 快照
  2. 追加 "## 运行环境"：当前日期、操作系统
  3. 若 WorkspacePath 非空且目录存在：
     - 写入当前工作区路径
     - AppendTopLevelOverview：收集顶层最多 20 项（跳过 .git / bin / obj / node_modules，目录带 / 后缀）
     - TryLoadWorkspaceRules：按顺序找 PORTAL_AGENT.md / AGENTS.md / .portalagent.md，读到第一个非空文件（上限 4000 字符截断），追加 "## 项目规则"
  4. 若 WorkspacePath 为空：提示“未绑定，文件工具请用绝对路径”
  5. 若 Summary 非空：最后追加早期对话摘要
  ```
- **避坑**：若在 `EstimateSessionTokens` 里计入规则文件，注意**别把 `Summary` 算两遍**（抽一个 `BuildSystemPromptWithEnv(session)`，在 `BuildEffectiveSystemPrompt` 末尾再拼 `Summary`）。

#### 6. WPF 侧选目录按钮
- **位置 1**：[Agent.View.csproj](file:///e:/PortalAgent/src/Agent.View/Agent.View.csproj) 增加 `<Reference Include="System.Windows.Forms" />`（`.NET Framework 4.8` 无原生 `OpenFolderDialog`）。
- **位置 2**：[MainViewModel.cs](file:///e:/PortalAgent/src/Agent.View/ViewModels/MainViewModel.cs)：
  - 新增 `CurrentWorkspaceText`（未绑定 `"选择工作区"`，已绑定 `Path.GetFileName`）、`CurrentWorkspaceToolTip`（完整路径）、`SelectWorkspaceCommand`。
  - `SelectWorkspace` 逻辑：弹出 `System.Windows.Forms.FolderBrowserDialog` -> 选中后在 `lock (_currentSession.SyncRoot)` 更新 `WorkspacePath` -> `_sessionStore.Save(_currentSession)` -> 刷新文本与 `RefreshContextUsage()`。
  - 在 `SwitchToSession` 里同步刷新 `CurrentWorkspaceText` / `CurrentWorkspaceToolTip`。
- **位置 3**：[MainView.xaml](file:///e:/PortalAgent/src/Agent.View/Views/MainView.xaml) 底部控制条或标题栏放一个轻量按钮绑定 `SelectWorkspaceCommand`。
- **验收**：开两个对话分别绑目录 A 和 B，同时发“列出当前目录”，验证互不串台；在 A 放 `PORTAL_AGENT.md` 验证规则生效。

---

### 任务 A3：执行可靠性（LLM 瞬时重试 + 重复失败防死循环）

#### 1. `OpenAiLlmClient` 瞬时错误退避重试
- **位置**：[OpenAiLlmClient.cs 第 77–97 行](file:///e:/PortalAgent/src/Agent.Core/LLM/OpenAiLlmClient.cs#L77-L97)（把 `_client.SendAsync(...)` 抽出为私有方法 `SendWithRetryAsync`）。
- **新增私有方法签名**：
  - `private async Task<HttpResponseMessage> SendWithRetryAsync(Uri endpoint, string apiKey, string payloadJson, CancellationToken cancellationToken)`
  - `private static bool IsTransientStatusCode(int statusCode)`（判断 `429 / 502 / 503 / 504`）
  - `private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)`
- **伪代码流程**：
  ```text
  maxRetries = 2, attempt = 0
  while true:
    cancellationToken.ThrowIfCancellationRequested()
    每次循环新建 HttpRequestMessage（已发送过的不能复用！）并重新挂载 Headers 和 StringContent
    try:
      response = await _client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token)
      若 response.IsSuccessStatusCode -> return response
      若 attempt >= maxRetries 或 !IsTransientStatusCode(statusCode) -> return response（交回原逻辑抛异常）
      delay = GetRetryDelay(response, attempt)  // 优先读 Retry-After.Delta（钳制 1~10s），否则 2^attempt 秒（1s, 2s）
      释放 response 和 req
      attempt++
      await Task.Delay(delay, cancellationToken)
    catch (HttpRequestException) when (attempt < maxRetries && !cancellationToken.IsCancellationRequested):
      释放 req，等 2^attempt 秒，attempt++
    catch:
      释放 req，throw
  ```
- **铁律**：**只能在响应头返回前重试**；一旦开始读 SSE 流并向 UI 吐字，绝对禁止自动重试（否则画面会重复输出）。
- **语法提示**：先在外部 `var payloadJson = payload.ToString(Formatting.None);` 序列化一次，避免重试时重复序列化 JSON。

#### 2. `AgentRunner` 重复失败检测（Loop Guard）
- **位置**：[AgentRunner.cs](file:///e:/PortalAgent/src/Agent.Core/Agent/AgentRunner.cs) 的 `RunAsync` 方法体内。
- **伪代码流程**：
  ```text
  在 RunAsync 开头声明局部变量（天然并发隔离）：
    toolFailureCounts = new Dictionary<string, int>(StringComparer.Ordinal)
    maxConsecutiveSameFailure = 3

  在每次 _tools.ExecuteAsync(...) 得到 result 后：
    callKey = tc.Name + "|" + (tc.ArgumentsJson ?? "").Trim()
    若 result 以 "错误" 开头：
      count = toolFailureCounts[callKey] + 1
      若 count >= 3：
        在 result 末尾追加系统纠偏提示（禁止继续原样重试，要求换方法排查或直接询问用户）
    否则：
      toolFailureCounts.Remove(callKey)  // 成功即清零
  ```
- **验收**：用不存在路径或返回 503 的地址验证重试退避（约 3s 后才最终报错，期间点「停止」可立即中断）。

---

### 任务 A4：升级人工审批系统（Diff 预览 + 拒绝附原因 + 会话级放行）

#### 1. 升级 `IToolApprovalService.cs`
- **位置**：[IToolApprovalService.cs](file:///e:/PortalAgent/src/Agent.Core/Tools/IToolApprovalService.cs)。
- **新增类型**：
  - `enum ToolApprovalAction { AllowOnce, AllowForSession, Deny }`
  - `sealed class ToolApprovalRequest`：`SessionId`、`ToolCall`、`RiskLevel`、`PreviewTitle`、`PreviewContent`、`IsOutsideWorkspace`（bool）、`TargetPath`
  - `sealed class ToolApprovalDecision`：`Action`、`Feedback` + 静态工厂方法 `AllowOnce()` / `AllowForSession()` / `Deny(string feedback = null)`
  - 接口方法改为：`Task<ToolApprovalDecision> ApproveAsync(ToolApprovalRequest request, CancellationToken cancellationToken = default(CancellationToken))`

#### 2. 会话级放行名单
- **位置**：[ChatSession.cs](file:///e:/PortalAgent/src/Agent.Core/Models/ChatSession.cs)。
- **新增字段**：`[JsonIgnore] public HashSet<string> ApprovedToolsInSession { get; } = new HashSet<string>(StringComparer.Ordinal);`
  - **注意**：加 `[JsonIgnore]`，仅本次运行有效，重启软件后重新询问更安全。

#### 3. 新建 `src/Agent.Core/Tools/ApprovalPreviewBuilder.cs`
- **签名**：`public static ToolApprovalRequest Build(string sessionId, string workspacePath, ToolCall toolCall, ToolRiskLevel riskLevel)`
- **伪代码流程**：
  ```text
  1. 尝试 JObject.Parse(toolCall.ArgumentsJson)；失败则直接原样放入 PreviewContent 返回
  2. 提取 args["path"] ?? args["working_directory"]：
     - 若 TryResolvePath 成功 -> 填入 TargetPath
     - 若 workspacePath 非空 -> IsOutsideWorkspace = !IsInsideWorkspace(fullPath, workspacePath)
  3. 按工具名定制可读预览（超出长度如 1200~2000 字符时截断并注明原长度）：
     - edit_file：目标文件 + replace_all + "- " 前缀旧文本 + "+ " 前缀新文本
     - write_file：目标文件（区分“新建”/“覆盖已有文件”）+ 内容长度 + 内容预览
     - run_command：工作目录 + 执行命令
     - 其他工具：Indented JSON 格式化
  ```

#### 4. `AgentRunner` 接入决策与反馈
- **位置**：[AgentRunner.cs](file:///e:/PortalAgent/src/Agent.Core/Agent/AgentRunner.cs) 的审批判断块（`_tools.ExecuteAsync` 之前）。
- **伪代码流程**：
  ```text
  1. req = ApprovalPreviewBuilder.Build(sessionId, workspacePath, tc, tool.RiskLevel)
  2. 检查是否可跳过弹窗（lock session.SyncRoot）：
     仅当 RiskLevel == Write && !req.IsOutsideWorkspace && ApprovedToolsInSession.Contains(tc.Name)
     （Dangerous 工具或越界路径一律强制弹窗！）
  3. 若需弹窗：decision = await _toolApprovalService.ApproveAsync(req, cancellationToken)
     - Deny：若 Feedback 非空，拼入拒绝结果文本返回给模型（“用户拒绝并给出反馈：...”），气泡显示简短拒绝状态，continue
     - AllowForSession：仅当 RiskLevel == Write && !req.IsOutsideWorkspace 时，加锁写入 ApprovedToolsInSession
  ```

#### 5. View 层：新增 `Views/ToolApprovalDialog.xaml(.cs)`
- **替换对象**：[WpfToolApprovalService.cs](file:///e:/PortalAgent/src/Agent.View/Services/WpfToolApprovalService.cs) 中原有的 `MessageBox.Show(...)`。
- **布局要点（4 区，直接复用现有 `PortalTheme` 资源）**：
  1. 顶部：风险徽章（`Write` 强调色 / `Dangerous` 危险色）+ 工具名；`IsOutsideWorkspace == true` 时显示黄色警示条。
  2. 中部：`FontFamilyMono` 只读可滚动 `TextBox` 显示 `PreviewContent`。
  3. 下部：可选单行反馈 `TextBox`（拒绝时填写原因）。
  4. 底部按钮：`允许本次` / `本会话允许 {ToolName}`（仅 `Write && !IsOutsideWorkspace` 显示）/ `拒绝`。
- **并发提醒**：继续保留 `WpfToolApprovalService` 里的 `SemaphoreSlim(1, 1)` 串行化，防止多个并发对话弹窗重叠；`ShowDialog()` 前检查 `cancellationToken.IsCancellationRequested`。

---

### 任务 A5：任务规划工具（`update_plan`）+ 手动压缩 + 模型窗口可配

#### 1. `PlanStep` 与 `AgentEvent`
- **新建** `src/Agent.Core/Models/PlanStep.cs`：属性 `Title`（string）、`Status`（`pending` / `in_progress` / `completed` / `skipped`）。
- **[ChatSession.cs](file:///e:/PortalAgent/src/Agent.Core/Models/ChatSession.cs)**：新增 `public List<PlanStep> CurrentPlan { get; set; } = new List<PlanStep>();`。
- **[AgentEvent.cs](file:///e:/PortalAgent/src/Agent.Core/Agent/AgentEvent.cs)**：`AgentEventType` 新增 `PlanUpdated`，加属性 `IReadOnlyList<PlanStep> PlanSteps` 和静态工厂 `FromPlanUpdated(...)`。

#### 2. 新建 `src/Agent.Core/Tools/UpdatePlanTool.cs`
- **基本属性**：`Name => "update_plan"`、`RiskLevel => ToolRiskLevel.ReadOnly`。
- **Schema**：必填 `steps` 数组，元素为 `{ title: string, status: string }`。
- **伪代码流程**：
  ```text
  1. 解析 arguments["steps"] 为 JArray，校验非空
  2. 遍历构造 List<PlanStep>（status 转小写，非 4 个合法值之一则回退 "pending"）
  3. 调用 ToolExecutionContext.Current?.OnPlanUpdated?.Invoke(steps)  // 通过 AsyncLocal 精确推给发起会话
  4. 返回更新后的文本清单摘要
  ```
- **接入位置**：
  - 在 `AgentRunner.RunAsync` 构造 `ToolExecutionContext` 时传入 `onPlanUpdated` 回调：加锁更新 `session.CurrentPlan`，并 `progress?.Report(AgentEvent.FromPlanUpdated(steps))`。
  - 在 [App.xaml.cs](file:///e:/PortalAgent/src/Agent.View/App.xaml.cs) 的 `ToolRegistry` 中注册 `new UpdatePlanTool()`。

#### 3. 补齐 `MainViewModel.CompactContextCommand`（手动压缩）
- **位置**：[MainViewModel.cs](file:///e:/PortalAgent/src/Agent.View/ViewModels/MainViewModel.cs) 与 [MainView.xaml 第 644–681 行](file:///e:/PortalAgent/src/Agent.View/Views/MainView.xaml#L644-L681)。
- **伪代码流程**：
  ```text
  CanCompactCurrentSession():
    当前会话非空 && 该会话对应 SessionRuntimeState.IsRunning == false
    && _agentRunner.ContextManager.FindCompactSplitIndex(_currentSession) > 0

  CompactCurrentSessionAsync():
    1. 快照 targetItem / targetSession / state，校验 !state.IsRunning
    2. 校验当前 API 设置完整并快照 llmOptions
    3. 新建局部 cts 写入 state.SendCts，置 state.IsRunning = true / targetItem.IsRunning = true，调用 UpdateRunningIndicators()
    4. await _agentRunner.CompactAsync(llmOptions, targetSession, cts.Token)
       - 若返回 true：加锁读 SummarizedMessageCount，通过 AddDisplayItem 提示一条系统消息，调用 _sessionStore.Save(targetSession)
    5. catch -> AddDisplayItem 显示失败原因
    6. finally -> 清理/释放局部 cts，复位 IsRunning，UpdateRunningIndicators()，若仍为活跃会话调用 RefreshContextUsage()
  ```
- **UI 挂载**：在 `MainView.xaml` 底部上下文胶囊 `<Border>` 内旁加一个小按钮绑定 `CompactContextCommand`。

#### 4. 模型上下文上限可配（可选）
- **位置**：`AiSetting` / `SettingView` / `MainViewModel`。
- **要点**：新增 `MaxContextTokens`（默认 `64000`，常见选项 `32000 / 64000 / 128000 / 200000`）；切换模型或保存设置时写入 `_agentRunner.ContextManager.MaxContextTokens` 并调 `RefreshContextUsage()`。

---

## 三、本阶段通用自检清单

1. **零静态可变会话状态**：工作区路径与计划回调全部走 `AsyncLocal<ToolExecutionContext>`。
2. **加锁纪律**：读写 `ChatSession` 任何字段均在 `lock (session.SyncRoot)` 内，且锁内无 `await`。
3. **重试边界**：`OpenAiLlmClient` 仅在响应头返回前重试，吐字后严禁重试。
4. **`netstandard2.0` + C# 7.3**：编译无新警告、无新错误。
5. **注册完整**：`UpdatePlanTool` 已在 `App.xaml.cs` 注册进 `ToolRegistry`。
6. **并发回归**：每完成一项，开 2 个不同工作区的对话同时执行一次，确认互不串台、停止互不影响。
