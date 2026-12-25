using System;
using System.Collections.Generic;
using System.Text;

namespace Agent.Core.Mcp
{
    public class McpServerConfig
    {
        public string Name { get; set; }          // 例如 "siemens-tia"
        public string Command { get; set; }     // 例如 "E:\\...\\Siemens.McpServer.exe"
        public string WorkingDir { get; set; }    // 可选工作目录
        public string Arguments { get; set; }    // 可选启动参数
        public Dictionary<string, string> Env { get; set; }
    }   
}
