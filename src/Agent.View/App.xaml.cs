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
            AppearanceTheme.Initialize();

            var services = new ServiceCollection();
            
            services.AddSingleton<MainViewModel>();
            services.AddTransient<SettingViewModel>();
            
            
            
            services.AddTransient<MainView>();
            services.AddTransient<SettingView>();
            // 后续的 ViewModel 和 Service，在这里手动注册即可。

            services.AddSingleton<IAiService, AiService>();
            services.AddSingleton<IViewService, ViewService>();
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
                Services = null;
                base.OnExit(e);
            }
        }
    }
}
