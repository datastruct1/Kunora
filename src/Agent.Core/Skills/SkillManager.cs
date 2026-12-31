using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Agent.Core.Skills
{
    /// <summary>
    /// 管理本地 Markdown 格式的 Agent Skills（存放在 %LocalAppData%\PortalAgent\skills\*.md）。
    /// 支持 YAML Frontmatter（name / description / enabled）与热启用/热编辑。
    /// </summary>
    public sealed class SkillManager
    {
        private readonly object _syncRoot = new object();
        private readonly string _skillsDir;
        private readonly List<AgentSkill> _skills = new List<AgentSkill>();

        public const int MaxTotalSkillPromptChars = 12000;

        public SkillManager(string skillsDirectory = null)
        {
            _skillsDir = string.IsNullOrWhiteSpace(skillsDirectory)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PortalAgent",
                    "skills")
                : skillsDirectory;

            Directory.CreateDirectory(_skillsDir);
            EnsureDefaultSkillsSeeded();
            Reload();
        }

        private void EnsureDefaultSkillsSeeded()
        {
            var markerPath = Path.Combine(_skillsDir, ".initialized");
            if (File.Exists(markerPath))
                return;

            try
            {
                var preset = CreateSiemensTiaTemplateSkill(enabled: false);
                var targetPath = Path.Combine(_skillsDir, preset.Id + ".md");
                if (!File.Exists(targetPath))
                {
                    SaveSkill(preset);
                }
                File.WriteAllText(markerPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            }
            catch
            {
                // 忽略首次初始化写入失败
            }
        }

        public string SkillsDirectory => _skillsDir;

        public event EventHandler SkillsChanged;

        public IReadOnlyList<AgentSkill> GetAll()
        {
            lock (_syncRoot)
            {
                return _skills.Select(Clone).ToList();
            }
        }

        public void Reload()
        {
            Directory.CreateDirectory(_skillsDir);
            var loaded = new List<AgentSkill>();

            foreach (var file in Directory.GetFiles(_skillsDir, "*.md", SearchOption.TopDirectoryOnly)
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var skill = ParseSkillFile(file);
                    if (skill != null)
                        loaded.Add(skill);
                }
                catch
                {
                    // 忽略损坏的单个技能文件
                }
            }

            lock (_syncRoot)
            {
                _skills.Clear();
                _skills.AddRange(loaded);
            }

            SkillsChanged?.Invoke(this, EventArgs.Empty);
        }

        public AgentSkill SaveSkill(AgentSkill skill)
        {
            if (skill == null)
                throw new ArgumentNullException(nameof(skill));

            Directory.CreateDirectory(_skillsDir);

            var name = string.IsNullOrWhiteSpace(skill.Name) ? "未命名技能" : skill.Name.Trim();
            var id = string.IsNullOrWhiteSpace(skill.Id) ? MakeSafeId(name) : MakeSafeId(skill.Id);
            var filePath = !string.IsNullOrWhiteSpace(skill.FilePath) &&
                           string.Equals(Path.GetDirectoryName(skill.FilePath), _skillsDir, StringComparison.OrdinalIgnoreCase)
                ? skill.FilePath
                : Path.Combine(_skillsDir, id + ".md");

            var saved = new AgentSkill
            {
                Id = Path.GetFileNameWithoutExtension(filePath),
                Name = name,
                Description = (skill.Description ?? string.Empty).Trim(),
                Content = (skill.Content ?? string.Empty).Trim(),
                IsEnabled = skill.IsEnabled,
                FilePath = filePath,
                UpdatedAt = DateTime.Now
            };

            var markdown = SerializeSkillMarkdown(saved);
            File.WriteAllText(filePath, markdown, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            lock (_syncRoot)
            {
                var idx = _skills.FindIndex(s => string.Equals(s.Id, saved.Id, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0)
                    _skills[idx] = saved;
                else
                    _skills.Add(saved);
            }

            SkillsChanged?.Invoke(this, EventArgs.Empty);
            return Clone(saved);
        }

        public bool SetEnabled(string id, bool enabled)
        {
            if (string.IsNullOrWhiteSpace(id))
                return false;

            AgentSkill target = null;
            lock (_syncRoot)
            {
                target = _skills.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
                if (target == null)
                    return false;
                if (target.IsEnabled == enabled)
                    return true;
                target.IsEnabled = enabled;
                target.UpdatedAt = DateTime.Now;
            }

            SaveSkill(target);
            return true;
        }

        public bool DeleteSkill(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return false;

            AgentSkill removed = null;
            lock (_syncRoot)
            {
                var idx = _skills.FindIndex(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
                if (idx < 0)
                    return false;
                removed = _skills[idx];
                _skills.RemoveAt(idx);
            }

            if (!string.IsNullOrWhiteSpace(removed.FilePath) && File.Exists(removed.FilePath))
            {
                try { File.Delete(removed.FilePath); } catch { }
            }

            SkillsChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        public AgentSkill ImportMarkdownFile(string sourcePath)
        {
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                throw new FileNotFoundException("找不到指定的技能 Markdown 文件。", sourcePath);

            var parsed = ParseSkillFile(sourcePath);
            if (parsed == null)
                throw new InvalidOperationException("无法解析技能文件。");

            parsed.Id = MakeSafeId(Path.GetFileNameWithoutExtension(sourcePath));
            parsed.FilePath = Path.Combine(_skillsDir, parsed.Id + ".md");
            return SaveSkill(parsed);
        }

        /// <summary>
        /// 汇总全部已启用的 Skills，用于动态拼入系统提示词。
        /// </summary>
        public string BuildActiveSkillsPrompt()
        {
            List<AgentSkill> active;
            lock (_syncRoot)
            {
                active = _skills
                    .Where(s => s.IsEnabled && !string.IsNullOrWhiteSpace(s.Content))
                    .Select(Clone)
                    .ToList();
            }

            if (active.Count == 0)
                return string.Empty;

            var sb = new StringBuilder();
            sb.AppendLine("## 已启用的领域技能（Skills）");
            foreach (var skill in active)
            {
                sb.AppendLine();
                sb.Append("### ").AppendLine(skill.Name);
                if (!string.IsNullOrWhiteSpace(skill.Description))
                {
                    sb.Append("> ").AppendLine(skill.Description);
                }
                sb.AppendLine(skill.Content);

                if (sb.Length > MaxTotalSkillPromptChars)
                {
                    return sb.ToString(0, MaxTotalSkillPromptChars) + "\n...[已启用技能内容总长超限，其余部分已截断]";
                }
            }

            return sb.ToString().Trim();
        }

        public static AgentSkill CreateSiemensTiaTemplateSkill(bool enabled = false)
        {
            return new AgentSkill
            {
                Id = "siemens-tia-v20-engineering",
                Name = "西门子 TIA Portal V20 工程开发规范（内置预设）",
                Description = "默认关闭；启用后指导 Agent 通过 Siemens MCP 读写 SCL 与 SIMATIC SD (.s7dcl) LAD 梯形图（可随时编辑或移除）。",
                IsEnabled = enabled,
                Content =
@"当项目已挂载西门子 `tia_*` MCP 工具且用户需要操作 TIA Portal / S7-1200 / S7-1500 时，严格遵守以下规则：

1. **工具选择优先级**
   - 读写 **SCL / DB**：优先用 `tia_export_scl_source` 与 `tia_import_scl_source`（直接传纯 `.scl` 文本，不要手拼 SimaticML XML）。
   - 读写 **LAD / FBD 梯形图**：优先用 `tia_export_block_sd` 与 `tia_import_block_sd`（使用 TIA V20 SIMATIC SD `.s7dcl` 文本格式）。
   - 仅当目标块不支持上述两种格式时，才回退到 `tia_export_block` / `tia_import_block`（Openness XML）。

2. **SIMATIC SD（`.s7dcl`）符号规范与块调用边界**
   - 块内局部接口变量（`VAR_INPUT` / `VAR_OUTPUT` / `VAR_IN_OUT` / `VAR_TEMP` / `VAR`）**必须加 `#` 前缀**（例如 `Contact( #Start )`）。
   - 带双引号的 `""Symbol""` 代表全局符号或 DB 变量，切勿将局部接口变量写成双引号。
   - **LAD 块调用写法（`.s7dcl`）**：`.s7dcl` 中**没有 `Call(...)` 或 `Box(...)` 关键字**（乱写会导致导入器静默返回 `Failure` 且无报错信息），必须直接用带双引号的块名在 `RUNG wire#powerrail` 内调用：
     - **LAD 调 FC**：
       ```
       NETWORK
       RUNG wire#powerrail
           ""FC_Name""( InParam := ""DB_Data"".In1, OutParam => ""DB_Data"".Out1 )
       END_RUNG
       END_NETWORK
       ```
     - **LAD 调 FB**（需先建背景 DB）：
       ```
       NETWORK
       RUNG wire#powerrail
           ""FB_Name_DB"".""FB_Name""( Start := ""DB_Data"".Start, RunOut => ""DB_Data"".Run )
       END_RUNG
       END_NETWORK
       ```
     - 若某些 TIA V20 子版本或复杂块调用在 `.s7dcl` 中仍导入失败：若用户未强制要求 `Main (OB1)` 保持 LAD，**直接改用 `tia_import_scl_source` 写 SCL 调用链**；若必须保持 LAD，则回退到 `tia_export_block` / `tia_import_block`（Openness XML）。

3. **S7-1200 / S7-1500 编程铁律与实测避坑**
   - **SCL 调用 FC 与 FB 规范**：
     - 调 FC：`""FC_Name""(InParam := ..., OutParam => ...);`（输入用 `:=`，输出用 `=>`）。
     - 调 FB：**必须先创建对应的背景/实例 DB**（`DATA_BLOCK ""FB_Name_DB"" ... ""FB_Name"" ... END_DATA_BLOCK`），再按实例 DB 名称调用 `""FB_Name_DB""(...);`；新建的实例 DB 应一并归入对应的功能块分组。
   - **严禁在 `FC` 中用 `VAR_TEMP` 保存跨扫描周期状态**（如起保停自锁、边沿记忆、计数、定时状态）；`VAR_TEMP` 仅可用于单扫描周期内的纯函数中间计算。
   - 需要保持状态（自锁、步序、定时器 `TON/TOF`、边沿 `R_TRIG/F_TRIG`）时，优先使用 **`FB` + `VAR`（Static 静态变量）**；若用户明确要求使用 `FC` 且要读写外部状态位，应把状态参数定义为 **`VAR_IN_OUT`**。
   - **SCL 函数返回值赋值不要加双引号**：例如写 `FC_ScaleLevel := #Result;`（不要写 `""FC_ScaleLevel"" := #Result;`）。
   - **S7-1200 V4.2 避免 `REAL(#IntVar)` 强转**：请用 `INT_TO_REAL(#IntVar)` 或 `#IntVar * 1.0` 触发类型提升，避免 `Invalid function name` 编译错误。
   - **收尾清理与编译验收**：排查过程中创建的临时测试块（如 `FC_TmpTest`）在收尾前必须调用 `tia_delete_block` 清理干净；每次修改后务必调用 `tia_compile_plc` 验证 0 错误 0 警告；未经用户明确确认不要自动调用 `tia_save_project`。"
            };
        }

        private static AgentSkill ParseSkillFile(string filePath)
        {
            var raw = File.ReadAllText(filePath, Encoding.UTF8);
            var fileId = Path.GetFileNameWithoutExtension(filePath);
            var name = fileId;
            var description = string.Empty;
            var enabled = true;
            var body = raw;

            var normalized = raw.Replace("\r\n", "\n");
            if (normalized.StartsWith("---\n", StringComparison.Ordinal))
            {
                var endIdx = normalized.IndexOf("\n---\n", 4, StringComparison.Ordinal);
                if (endIdx < 0 && normalized.EndsWith("\n---", StringComparison.Ordinal))
                    endIdx = normalized.Length - 4;

                if (endIdx > 4)
                {
                    var header = normalized.Substring(4, endIdx - 4);
                    body = endIdx + 5 <= normalized.Length ? normalized.Substring(endIdx + 5) : string.Empty;

                    foreach (var line in header.Split('\n'))
                    {
                        var colon = line.IndexOf(':');
                        if (colon <= 0)
                            continue;
                        var key = line.Substring(0, colon).Trim().ToLowerInvariant();
                        var val = line.Substring(colon + 1).Trim().Trim('"', '\'');
                        if (key == "name" && !string.IsNullOrWhiteSpace(val))
                            name = val;
                        else if (key == "description")
                            description = val;
                        else if (key == "enabled" && bool.TryParse(val, out var parsedEnabled))
                            enabled = parsedEnabled;
                    }
                }
            }

            return new AgentSkill
            {
                Id = fileId,
                Name = name,
                Description = description,
                Content = body.Trim(),
                IsEnabled = enabled,
                FilePath = filePath,
                UpdatedAt = File.GetLastWriteTime(filePath)
            };
        }

        private static string SerializeSkillMarkdown(AgentSkill skill)
        {
            var sb = new StringBuilder();
            sb.AppendLine("---");
            sb.Append("name: ").AppendLine(SanitizeHeaderValue(skill.Name));
            sb.Append("description: ").AppendLine(SanitizeHeaderValue(skill.Description));
            sb.Append("enabled: ").AppendLine(skill.IsEnabled ? "true" : "false");
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine(skill.Content ?? string.Empty);
            return sb.ToString();
        }

        private static string SanitizeHeaderValue(string value)
        {
            return (value ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
        }

        private static string MakeSafeId(string raw)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (var ch in (raw ?? string.Empty).Trim())
            {
                if (Array.IndexOf(invalid, ch) >= 0 || ch == ' ')
                    sb.Append('_');
                else
                    sb.Append(ch);
            }
            var result = sb.ToString().Trim('_');
            return string.IsNullOrWhiteSpace(result) ? "skill_" + DateTime.Now.ToString("HHmmss") : result;
        }

        private static AgentSkill Clone(AgentSkill s)
        {
            return new AgentSkill
            {
                Id = s.Id,
                Name = s.Name,
                Description = s.Description,
                Content = s.Content,
                IsEnabled = s.IsEnabled,
                FilePath = s.FilePath,
                UpdatedAt = s.UpdatedAt
            };
        }
    }
}
