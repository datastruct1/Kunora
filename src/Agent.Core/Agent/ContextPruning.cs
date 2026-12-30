using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Text;

namespace Agent.Core.Agent
{
    /// <summary>
    /// 参考 d3ara1n/asterism 的 context-pruning.ts 与 maintenance-prompts.ts：
    /// 负责工具记录标记、移除标注转义、严格 JSON 校验解析及两阶段维护提示词。
    /// </summary>
    public static class ContextPruning
    {
        public const string PruningPrompt =
            "上下文智能裁剪（Context Pruning）：请暂停当前任务，仅基于下方对话审视所有带 `<tool-record id=\"T...\" />` 标记的历史工具调用。\n" +
            "本轮请求仅输出纯 JSON 对象，禁止调用任何工具。\n\n" +
            "请仅选出**已被后续信息取代、重复查询、已纠正错误或与继续当前任务明显无关**的工具调用：\n" +
            "- 必须保留独一无二的证据、关键修改操作以及尚未解决的报错信息。\n" +
            "- 没有删除配额；如果全部调用仍有用或不确定，请返回 `{}`。\n" +
            "- 每个 key 必须是对话中真实出现的 `T{序号}` 标签，每个 value 必须是简短的非空中文原因（说明为何冗余，不要复述内容）。\n" +
            "- 直接返回 JSON 对象本身，例如：`{\"T4\": \"已由后续完整读取结果取代\"}`。";

        public const string StructuredSummaryPrompt =
            "上下文检查点压缩（Context Compaction）：请暂停当前任务，仅输出一份高信息密度的 Markdown 检查点，供后续继续对话的模型接棒使用。\n" +
            "本轮请求仅输出文本，禁止调用任何工具。\n\n" +
            "要求：\n" +
            "1. 将既有摘要（如有）与新增对话合并整理；用户最新的明确纠正优先级更高。\n" +
            "2. 忽略 `<removed-tool-call>` 裁剪标注与维护过程提示。\n" +
            "3. 严格区分已完成、进行中、待确认和未验证的结论，严禁编造信息。\n" +
            "4. 精确保留关键文件路径、函数/类名、命令、报错原文与约束条件。\n" +
            "5. 使用以下 Markdown 章节（保持简洁，无内容的章节写 `(none)`）：\n" +
            "## Goal\n" +
            "## Constraints & Preferences\n" +
            "## Progress\n" +
            "### Done\n" +
            "### In Progress\n" +
            "### Blocked\n" +
            "## Key Decisions\n" +
            "## Next Steps\n" +
            "## Critical Context\n" +
            "## Inputs\n" +
            "## Read & Modified Resources";

        public static string FormatToolRecordMarker(int sequence)
        {
            return "<tool-record id=\"T" + sequence + "\" />";
        }

        public static string FormatRemovedToolCall(string toolName, string outcome, string reason)
        {
            return "<removed-tool-call name=\"" + EscapeAttribute(toolName) +
                   "\" outcome=\"" + EscapeAttribute(string.IsNullOrWhiteSpace(outcome) ? "ok" : outcome) +
                   "\">" + EscapeText(reason) + "</removed-tool-call>";
        }

        public static int EstimatePruningMarkerTokens(IEnumerable<int> sequences)
        {
            if (sequences == null)
                return 0;

            var characters = 0;
            foreach (var seq in sequences)
            {
                characters += FormatToolRecordMarker(seq).Length + 1;
            }
            return (int)Math.Ceiling(characters / 4.0);
        }

        /// <summary>
        /// 严格解析模型返回的裁剪 JSON：仅接受本轮实际打标过的 T* ID 且原因非空。
        /// 任何非法格式或越界 ID 直接抛异常，避免部分提交脏状态。
        /// </summary>
        public static Dictionary<string, string> ParsePruningJson(
            string rawResponse,
            IDictionary<string, string> tagToToolCallId)
        {
            if (string.IsNullOrWhiteSpace(rawResponse))
                throw new InvalidOperationException("裁剪返回为空。");
            if (tagToToolCallId == null)
                throw new ArgumentNullException(nameof(tagToToolCallId));

            var cleaned = StripJsonCodeFence(rawResponse.Trim());
            JObject obj;
            try
            {
                obj = JObject.Parse(cleaned);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("裁剪输出不是合法 JSON 对象：" + ex.Message, ex);
            }

            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var prop in obj.Properties())
            {
                var tag = (prop.Name ?? string.Empty).Trim();
                string toolCallId;
                if (!tagToToolCallId.TryGetValue(tag, out toolCallId))
                {
                    throw new InvalidOperationException("裁剪输出包含无效工具标签：" + tag);
                }

                if (prop.Value == null || prop.Value.Type != JTokenType.String)
                {
                    throw new InvalidOperationException("裁剪标签原因必须为字符串：" + tag);
                }

                var reason = ((string)prop.Value ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(reason))
                {
                    throw new InvalidOperationException("裁剪标签原因不能为空：" + tag);
                }

                result[toolCallId] = reason;
            }

            return result;
        }

        private static string StripJsonCodeFence(string text)
        {
            if (!text.StartsWith("```", StringComparison.Ordinal))
                return text;

            var firstNewLine = text.IndexOf('\n');
            if (firstNewLine < 0)
                return text;

            var body = text.Substring(firstNewLine + 1);
            var endFence = body.LastIndexOf("```", StringComparison.Ordinal);
            if (endFence >= 0)
                body = body.Substring(0, endFence);

            return body.Trim();
        }

        private static string EscapeAttribute(string value)
        {
            return EscapeText(value).Replace("\"", "&quot;");
        }

        private static string EscapeText(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            var sb = new StringBuilder(value.Length);
            foreach (var ch in value)
            {
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }
    }
}
