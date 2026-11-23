using Agent.View.ViewModels;
using Agent.View.Views;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Agent.View.Services
{
    public interface IViewService
    {
        TViewModel OpenView<TViewModel>() where TViewModel : ViewModelBase;
        TViewModel OpenIn<TViewModel>(ContentControl host) where TViewModel : ViewModelBase;
    }

    public class ViewService : IViewService
    {
        private static readonly Dictionary<Type, Type> _vmToView = new Dictionary<Type, Type>()
        {
            [typeof(SettingViewModel)] = typeof(SettingView),
            [typeof(MainViewModel)] = typeof(MainView),
        };
        private readonly IServiceProvider _sp;

        public ViewService(IServiceProvider sp)
        {
            _sp = sp;
        }
        public TViewModel OpenView<TViewModel>() where TViewModel : ViewModelBase
        {
            var vmType = typeof(TViewModel);
            if (!_vmToView.TryGetValue(vmType, out var viewType))
                throw new InvalidOperationException($"没有为 {vmType.Name} 注册对应的 View");
            var vm = _sp.GetRequiredService<TViewModel>();
            var view = (Window)_sp.GetRequiredService(viewType);
            view.DataContext = vm;
            view.Owner = Application.Current.MainWindow;
            view.Show();
            return vm;
        }
        public TViewModel OpenIn<TViewModel>(ContentControl host) where TViewModel : ViewModelBase
        {
            var view = _sp.GetRequiredService<TViewModel>();
            host.Content = view;
            return view;
        }


    }
}
