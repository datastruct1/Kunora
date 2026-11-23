# PortalAgent

基于 WPF、.NET Framework 4.8 和 MVVM 的桌面 AI 聊天客户端原型。

## 当前功能

- WPF 聊天界面，支持用户消息和 AI 回复展示。
- OpenAI Chat Completions 兼容 API 的模型列表查询与流式回复。
- 单份 AI 服务配置保存在当前 Windows 用户的 `%LOCALAPPDATA%\\PortalAgent\\ai-settings.json`。
- 自定义浅色窗口外观、窗口控制按钮和圆角边框。
- Microsoft.Extensions.DependencyInjection 构造函数注入。

> 当前版本使用单个活动配置；多供应商列表、对话历史持久化、工具调用和自动化测试尚未实现。流式接口需服务商支持 OpenAI 兼容 SSE 格式。

## 环境与构建

- Windows
- Visual Studio（包含 .NET Framework 4.8 Developer Pack 和 WPF 桌面开发组件）
- NuGet restore

打开 `PortalAgent.slnx`，还原 NuGet 包后，将 `Agent.View` 设为启动项目并运行。

也可使用 Visual Studio MSBuild：

```powershell
msbuild PortalAgent.slnx /t:Build /p:Configuration=Debug
```

## 配置与安全

在应用的供应商/设置界面填写 API 地址、API Key 并获取、选择模型。当前 API Key 配置文件以明文保存在本机用户目录，不要提交该文件、API Key、日志或其他凭据到 GitHub。后续建议使用 Windows DPAPI 保护密钥。

## License

尚未指定许可证。未经另行许可，本仓库内容不应被视为可自由再分发或商用。
