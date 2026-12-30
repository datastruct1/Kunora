using System;
using System.Collections.Generic;
using System.Text;

namespace Agent.Core.Models
{ 
    /// <summary>
    /// 用户消息附带的图片附件（用于支持 OpenAI Vision 多模态请求与历史展示）。
    /// </summary>
    public sealed class ImageAttachment
    {
        public string FileName { get; set; } = string.Empty;
        public string MediaType { get; set; } = "image/png";
        public string Base64Data { get; set; } = string.Empty;

        public string ToDataUrl()
        {
            var mime = string.IsNullOrWhiteSpace(MediaType) ? "image/png" : MediaType;
            return $"data:{mime};base64,{Base64Data}";
        }
    }

    /// <summary>
    /// 标准对话与智能体消息，包括回复与工具调用消息
    /// </summary>
    public class AgentMessage
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public AgentRole Role { get; set; }
        public string Content { get; set; } = string.Empty;
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public List<ToolCall> ToolCalls { get; set; } = new List<ToolCall>();
        public List<ImageAttachment> Images { get; set; } = new List<ImageAttachment>();

        // 当 Role 为 Tool 时，关联对应的 ToolCall.Id
        public string ToolCallId { get; set; } = string.Empty;

        // 助手回复生成统计（用于重启后仍可在气泡底部展示速度、缓存命中率与用时）
        public double DurationSeconds { get; set; }
        public double TokensPerSecond { get; set; }
        public double? CacheHitPercent { get; set; }

        public static AgentMessage System(string content)
        {
            return new AgentMessage { Role = AgentRole.System, Content = content ?? string.Empty };
        }
        public static AgentMessage User(string content)
        {
            return new AgentMessage { Role = AgentRole.User, Content = content ?? string.Empty };
        }
        public static AgentMessage User(string content, IEnumerable<ImageAttachment> images)
        {
            var msg = new AgentMessage { Role = AgentRole.User, Content = content ?? string.Empty };
            if (images != null)
            {
                foreach (var img in images)
                {
                    if (img != null && !string.IsNullOrWhiteSpace(img.Base64Data))
                        msg.Images.Add(img);
                }
            }
            return msg;
        }
        public static AgentMessage Assistant(string content)
        {
            return new AgentMessage { Role = AgentRole.Assistant, Content = content ?? string.Empty };
        }
        public static AgentMessage ToolResult(string toolCallId, string content)
        {
            return new AgentMessage
            {
                Role = AgentRole.Tool,
                ToolCallId = toolCallId ?? string.Empty,
                Content = content ?? string.Empty
            };
        }
    }
}
