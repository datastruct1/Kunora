using System;
using System.Collections.Generic;

namespace Agent.View.Models
{
    /// <summary>
    /// 持久化保存的外部 stdio MCP 服务配置项（支持任意标准 MCP Server 与独立 GitHub 更新通道）。
    /// </summary>
    public sealed class McpServerProfile
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>服务名称（用于工具来源标识，如 siemens-tia、filesystem）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>服务简要说明。</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>是否启用（启用时随 KAgent 自动拉起并挂载工具）。</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>启动命令或可执行文件绝对路径（如 Siemens.McpServer.exe、npx、python、node）。</summary>
        public string Command { get; set; } = string.Empty;

        /// <summary>可选：命令行参数。</summary>
        public string Arguments { get; set; } = string.Empty;

        /// <summary>可选：工作目录。</summary>
        public string WorkingDir { get; set; } = string.Empty;

        /// <summary>可选：独立更新通道的 GitHub 仓库（格式 owner/repo，例如 datastruct1/Siemens.Tia.McpServer）。</summary>
        public string UpdateRepo { get; set; } = string.Empty;

        /// <summary>可选：独立更新通道的 Release 压缩包前缀（例如 Siemens.McpServer-，留空匹配首个 .zip）。</summary>
        public string AssetPrefix { get; set; } = string.Empty;

        /// <summary>可选：压缩包内主可执行文件名（用于热更新定位与版本检测，如 Siemens.McpServer.exe）。</summary>
        public string ExecutableName { get; set; } = string.Empty;

        /// <summary>可选：环境变量。</summary>
        public Dictionary<string, string> Env { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
    }
}
