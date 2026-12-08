using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Text;

namespace Agent.Core.Models
{
    /// <summary>
    /// AI调用工具使用说明书
    /// </summary>
    public class ToolDefinition
    {
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public JObject ParametersSchema { get; set; }
    }
}
