using Agent.Core.Agent;
using Agent.Core.LLM;
using Agent.Core.Storage;
using Agent.Core.Tools;
using Agent.View.Services;
using Agent.View.ViewModels;
using Agent.View.Views;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Windows;

namespace Agent.View
{
    /// <summary>
    /// App.xaml 的交互逻辑
    /// </summary>
    public partial class App : Application
    {
        public static IServiceProvider Services { get; private set; }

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

            Services = services.BuildServiceProvider();
            base.OnStartup(e);

            MainWindow = Services.GetRequiredService<MainView>();
            MainWindow.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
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
