using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    public class EditFileTool : IAgentTool
    {
        public string Name => "edit_file";

        public string Description => "精确替换本地文件中的指定文本片段。比 write_file 更安全，适合局部修改已有代码或配置；调用前应先用 read_file 确认上下文。";

        public ToolRiskLevel RiskLevel => ToolRiskLevel.Write;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["path"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "要修改的文件绝对路径",
                },
                ["old_text"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "文件中需要被替换的原文本片段（需包含足够上下文以保证唯一匹配）"
                },
                ["new_text"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "替换后的新文本内容（传空字符串表示删除 old_text）"
                },
                ["replace_all"] = new JObject
                {
                    ["type"] = "boolean",
                    ["description"] = "当 old_text 在文件中出现多次时，是否全部替换，默认 false"
                },
            }
        };

        public Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default)
        {
            var path = ((string)arguments?["path"]).Trim();
            if (string.IsNullOrWhiteSpace(path))
            {
                return Task.FromResult("错误：路径不存在");
            }

        }
    }
}
