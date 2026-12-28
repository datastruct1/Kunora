using Agent.Core.Agent;
using Agent.Core.LLM;
using Agent.Core.Mcp;
using Agent.Core.Storage;
using Agent.Core.Tools;
using Agent.View.Services;
using Agent.View.ViewModels;
using Agent.View.Views;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace Agent.View
{
    /// <summary>
    /// App.xaml 的交互逻辑
    /// </summary>
    public partial class App : Application
    {
        public static IServiceProvider Services { get; private set; }
        public static App CurrentApp => Current as App;

        private readonly List<McpStdioClient> _mcpClients = new List<McpStdioClient>();
        private readonly List<string> _registeredMcpToolNames = new List<string>();
        private ToolRegistry _toolRegistry;

        public string CurrentMcpExePath { get; private set; } = string.Empty;
        public int RegisteredMcpToolCount { get; private set; }
        public string McpStatusMessage { get; private set; } = "未检测到 Siemens.McpServer.exe";

        public event EventHandler McpStateChanged;

        protected override void OnStartup(StartupEventArgs e)
        {
            // 提升 .NET Framework 4.8 默认单主机并发连接上限（默认仅 2），避免多对话并发请求排队
            System.Net.ServicePointManager.DefaultConnectionLimit = Math.Max(
                System.Net.ServicePointManager.DefaultConnectionLimit, 64);

            AppearanceTheme.Initialize();

            var services = new ServiceCollection();

            services.AddSingleton<MainViewModel>();
            services.AddSingleton<SettingViewModel>();

            services.AddTransient<MainView>();
            // 后续的 ViewModel 和 Service，在这里手动注册即可。


            services.AddSingleton<IToolApprovalService, WpfToolApprovalService>();
            services.AddSingleton<ILlmClient, OpenAiLlmClient>();
            services.AddSingleton<ISessionStore, JsonSessionStore>();
            services.AddSingleton(sp =>
            {
                var registry = new ToolRegistry();
                registry.Register(new GetCurrentTimeTool());

                //在这里注册你自己实现的工具，例如：
                registry.Register(new ListDirectoryTool());
                registry.Register(new ReadFileTool());
                registry.Register(new SearchFileTool());
                registry.Register(new WriteFileTool());
                registry.Register(new EditFileTool());
                registry.Register(new DeleteFileTool());
                registry.Register(new RunCommandTool());
                registry.Register(new UpdatePlanTool());

                return registry;
            });
            services.AddSingleton<AgentRunner>();
            services.AddSingleton<AiSettingStore>();
            services.AddSingleton<AppUpdateService>();

            Services = services.BuildServiceProvider();
            base.OnStartup(e);

            MainWindow = Services.GetRequiredService<MainView>();
            MainWindow.Show();

            _toolRegistry = Services.GetRequiredService<ToolRegistry>();
            var _ = ReloadSiemensMcpAsync();
        }

        public void StopSiemensMcp()
        {
            List<McpStdioClient> clientsToStop;
            List<string> toolsToRemove;
            lock (_mcpClients)
            {
                clientsToStop = new List<McpStdioClient>(_mcpClients);
                _mcpClients.Clear();
                toolsToRemove = new List<string>(_registeredMcpToolNames);
                _registeredMcpToolNames.Clear();
            }

            if (_toolRegistry != null)
            {
                foreach (var toolName in toolsToRemove)
                {
                    _toolRegistry.Unregister(toolName);
                }
            }

            foreach (var client in clientsToStop)
            {
                try { client.Dispose(); } catch { }
            }

            RegisteredMcpToolCount = 0;
            McpStatusMessage = "已停止";
            McpStateChanged?.Invoke(this, EventArgs.Empty);
        }

        public async Task<int> ReloadSiemensMcpAsync()
        {
            StopSiemensMcp();

            var registry = _toolRegistry;
            if (registry == null)
                return 0;

            var serverExe = FindSiemensMcpServerExe();
            CurrentMcpExePath = serverExe ?? string.Empty;
            if (string.IsNullOrEmpty(serverExe))
            {
                McpStatusMessage = "未检测到 Siemens.McpServer.exe（可在设置 → 关于中一键在线安装）";
                McpStateChanged?.Invoke(this, EventArgs.Empty);
                return 0;
            }

            return await Task.Run(async () =>
            {
                try
                {
                    var client = new McpStdioClient(new McpServerConfig
                    {
                        Name = "siemens-tia",
                        Command = serverExe
                    });
                    await client.StartAsync().ConfigureAwait(false);
                    var tools = await client.ListToolsAsync().ConfigureAwait(false);

                    var addedNames = new List<string>();
                    foreach (var tool in tools)
                    {
                        registry.Register(new McpToolAdapter(client, tool));
                        addedNames.Add(tool.Name);
                    }

                    lock (_mcpClients)
                    {
                        _mcpClients.Add(client);
                        _registeredMcpToolNames.AddRange(addedNames);
                    }

                    RegisteredMcpToolCount = addedNames.Count;
                    McpStatusMessage = $"已挂载 siemens-tia（{addedNames.Count} 个工具）";
                    Debug.WriteLine($"[MCP] 已挂载 siemens-tia，共注册 {addedNames.Count} 个工具。");
                    McpStateChanged?.Invoke(this, EventArgs.Empty);
                    return addedNames.Count;
                }
                catch (Exception ex)
                {
                    RegisteredMcpToolCount = 0;
                    McpStatusMessage = "启动失败：" + ex.Message;
                    Debug.WriteLine("[MCP] 启动 siemens-tia 失败：" + ex.Message);
                    McpStateChanged?.Invoke(this, EventArgs.Empty);
                    return 0;
                }
            }).ConfigureAwait(false);
        }

        public static string FindSiemensMcpServerExe()
        {
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDir, "mcp", "Siemens.McpServer.exe"),
                Path.Combine(baseDir, "Siemens.McpServer.exe"),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\Siemens.McpServer\bin\Release\Siemens.McpServer.exe")),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\Siemens.McpServer\bin\Debug\Siemens.McpServer.exe")),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Siemens.McpServer\bin\Release\Siemens.McpServer.exe")),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Siemens.McpServer\bin\Debug\Siemens.McpServer.exe"))
            };

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                    return candidate;
            }
            return null;
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                StopSiemensMcp();

                // 根容器负责释放它创建的 IDisposable 服务。
                (Services as IDisposable)?.Dispose();
            }
            finally
            {
                AppearanceTheme.Shutdown();
                Services = null;
                base.OnExit(e);
            }
        }
    }
}
