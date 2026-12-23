using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Input;

namespace Agent.View.Base
{
    public class RelayCommand : ICommand
    {
        private readonly Action _execute;
        private readonly Func<bool> _canExecute;

        public RelayCommand(Action execute, Func<bool> canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }

        public bool CanExecute(object parameter) => _canExecute == null || _canExecute();
        public void Execute(object parameter) => _execute();

    }

    /// <summary>支持泛型参数的 RelayCommand</summary>
    public class RelayCommand<T> : ICommand
    {
        private readonly Action<T> _execute;
        private readonly Func<T, bool> _canExecute;

        public RelayCommand(Action<T> execute, Func<T, bool> canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }

        public bool CanExecute(object parameter)
        {
            if (_canExecute == null) return true;
            if (parameter is T direct)
                return _canExecute(direct);
            if (parameter == null && !typeof(T).IsValueType)
                return _canExecute(default(T));
            var typed = (T)Convert.ChangeType(parameter, typeof(T));
            return _canExecute(typed);
        }

        public void Execute(object parameter)
        {
            if (parameter is T direct)
            {
                _execute(direct);
                return;
            }
            if (parameter == null && !typeof(T).IsValueType)
            {
                _execute(default(T));
                return;
            }
            var typed = (T)Convert.ChangeType(parameter, typeof(T));
            _execute(typed);
        }

    }
}
