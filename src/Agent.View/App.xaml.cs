using Agent.Core.Agent;
using Agent.Core.LLM;
using Agent.Core.Skills;
using Agent.Core.Storage;
using Agent.Core.Tools;
using Agent.View.Services;
using Agent.View.ViewModels;
using Agent.View.Views;
using Microsoft.Extensions.DependencyInjection;
using System;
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

        private McpManagerService _mcpManager;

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

            services.AddSingleton<IToolApprovalService, WpfToolApprovalService>();
            services.AddSingleton<ILlmClient, OpenAiLlmClient>();
            services.AddSingleton<ISessionStore, JsonSessionStore>();
            services.AddSingleton<AiSettingStore>();
            services.AddSingleton<AppUpdateService>();
            services.AddSingleton<SkillManager>();
            services.AddSingleton<WorkbenchBridgeService>();

            services.AddSingleton(sp =>
            {
                var registry = new ToolRegistry();
                registry.Register(new GetCurrentTimeTool(), "内置", isMcp: false);
                registry.Register(new ListDirectoryTool(), "内置", isMcp: false);
                registry.Register(new ReadFileTool(), "内置", isMcp: false);
                registry.Register(new SearchFileTool(), "内置", isMcp: false);
                registry.Register(new WriteFileTool(), "内置", isMcp: false);
                registry.Register(new EditFileTool(), "内置", isMcp: false);
                registry.Register(new DeleteFileTool(), "内置", isMcp: false);
                registry.Register(new RunCommandTool(), "内置", isMcp: false);
                registry.Register(new UpdatePlanTool(), "内置", isMcp: false);

                var workbenchBridge = sp.GetRequiredService<WorkbenchBridgeService>();
                registry.Register(new TerminalRunTool(workbenchBridge), "内置", isMcp: false);
                registry.Register(new TerminalReadTool(workbenchBridge), "内置", isMcp: false);
                registry.Register(new BrowserNavigateTool(workbenchBridge), "内置", isMcp: false);
                registry.Register(new BrowserReadTool(workbenchBridge), "内置", isMcp: false);
                registry.Register(new BrowserEvalTool(workbenchBridge), "内置", isMcp: false);

                var settingStore = sp.GetRequiredService<AiSettingStore>();
                var saved = settingStore.Load();
                if (saved?.DisabledTools != null && saved.DisabledTools.Count > 0)
                {
                    registry.SetDisabledTools(saved.DisabledTools);
                }

                return registry;
            });

            services.AddSingleton<McpManagerService>();
            services.AddSingleton(sp =>
            {
                var runner = new AgentRunner(
                    sp.GetRequiredService<ILlmClient>(),
                    sp.GetRequiredService<ToolRegistry>(),
                    sp.GetRequiredService<IToolApprovalService>());
                var skills = sp.GetRequiredService<SkillManager>();
                runner.ContextManager.AdditionalSystemPromptProvider = () => skills.BuildActiveSkillsPrompt();
                return runner;
            });

            Services = services.BuildServiceProvider();
            base.OnStartup(e);

            MainWindow = Services.GetRequiredService<MainView>();
            MainWindow.Show();

            _mcpManager = Services.GetRequiredService<McpManagerService>();
            var _ = Task.Run(() => _mcpManager.StartAllEnabledAsync());
        }

        public void StopAllMcpServers()
        {
            try
            {
                _mcpManager?.StopAll();
            }
            catch
            {
                // 忽略退出时的子进程清理异常
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                StopAllMcpServers();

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
