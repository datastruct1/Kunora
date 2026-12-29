# Kunora (KAgent)

面向软件开发与工程自动化场景的通用 Windows 桌面 AI Agent 工作台（WPF + .NET Framework 4.8 + WebView2 / React + Streamdown）。

## 核心特性

- **多供应商与多会话并发**：支持 OpenAI Chat Completions 兼容接口、思考深度（Reasoning Effort）、多供应商切换、多对话并行执行互不干扰、真实模型上下文读取与自动压缩。
- **内置工具与审批回退**：文件读写/搜索/局部编辑/删除、实时流式终端命令、执行计划跟踪；支持全局与单对话独立切换「本次授权 / 完全授权」、文件快照撤销与非破坏性历史回退。
- **全工具清单与细粒度开关**：在「设置 → 工具与安全」中统一查看所有内置工具与已挂载的 MCP 工具，支持实时搜索与逐项启用/禁用。
- **通用多 MCP 服务管理（独立更新通道）**：在「设置 → MCP 服务」中接入任意标准 `stdio` MCP Server（`.exe` / `npx` / `node` / `python`），每个 MCP 服务独立配置 GitHub Release 仓库并支持**免重启热替换**。
  - 西门子 TIA Portal 专用 MCP 已独立开源：[datastruct1/Siemens.Tia.McpServer](https://github.com/datastruct1/Siemens.Tia.McpServer)
- **Skills 领域技能系统**：在「设置 → Skills 技能」中管理本地 Markdown 技能包（`%LocalAppData%\PortalAgent\skills\*.md`），按需开关并自动注入系统提示词。
- **多模态与现代渲染**：支持 `Ctrl+V` 粘贴截图与拖入图片/文件，内置完整版 Streamdown v2（Shiki 代码高亮、Mermaid 流程图、KaTeX 数学公式）与浅色/深色/跟随系统主题。
- **软件内热更新**：内置独立的 GitHub Releases 检查与一键增量更新重启（完整保留 `%LocalAppData%\PortalAgent` 下的配置、MCP 列表、Skills 与对话记录）。

## 环境与构建

- Windows 10/11 + **.NET Framework 4.8** + **Microsoft Edge WebView2 Runtime**
- Node.js（首次构建 React 聊天前端控件时需要；直接使用 [Releases](https://github.com/datastruct1/Kunora/releases) 便携包则无需安装 Node.js）

```powershell
msbuild PortalAgent.slnx /t:Build /p:Configuration=Release
```

## 数据目录与安全

用户配置、API Key、MCP 服务清单、Skills 与历史会话均保存在 `%LocalAppData%\PortalAgent\`，不会随项目仓库提交。
