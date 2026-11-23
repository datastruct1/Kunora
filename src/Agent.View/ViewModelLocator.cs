using Agent.View.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using System.ComponentModel;
using System.Windows;

namespace Agent.View
{
    public class ViewModelLocator
    {
        public MainViewModel MainViewModel => Get<MainViewModel>();
        public SettingViewModel SettingViewModel=> Get<SettingViewModel>();

        // 新增 VM 时，增加一个同样的属性即可。
        private static T Get<T>() where T : class
        {
            if (DesignerProperties.GetIsInDesignMode(new DependencyObject()))
            {
                return null;
            }

            return App.Services.GetRequiredService<T>();
     
        }
    }
}
