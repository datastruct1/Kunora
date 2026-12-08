using System;
using System.Collections.Generic;
using System.Text;

namespace Agent.Core.Models
{
    /// <summary>
    /// 模型发起的一次工具调用请求。
    /// </summary>
    public class ToolCall
    {
        public string Id {  get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string ArgumentsJson {  get; set; } = string.Empty;
    }
}
