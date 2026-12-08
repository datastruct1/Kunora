using Agent.View.Base;
using Agent.View.Models;
using Agent.View.Services;
using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows.Input;

namespace Agent.View.ViewModels
{
    public class MainViewModel : ViewModelBase
    {
        private readonly IViewService _view;
        private readonly IAiService _ai;
        private readonly AiSettingStore _store;
        public MainViewModel(IViewService view, IAiService ai, AiSettingStore store)
        {

            _view = view;
            _ai = ai;
            _store = store;

            _store.ActiveSettingChanged += OnActiveSettingChanged;
            RefreshModel();


            SendMessageCommand = new RelayCommand(
                async () => await SendMessageAsync(), CanSend);
            OpenSettingCommand = new RelayCommand(OpenSetting);
            ClearMessagesCommand = new RelayCommand(
                ClearMessages, () => !IsSending && ChatMessages.Count > 0);

            ChatMessages = new ObservableCollection<ChatMessageViewModel>();
            ChatMessages.CollectionChanged += (s, e) =>
            {
                OnPropertyChanged(nameof(HasMessages));
                CommandManager.InvalidateRequerySuggested();
            };
        }





        #region property
        private string _inputText;
        public string InputText
        {
            get { return _inputText; }
            set
            {
                if (SetProperty(ref _inputText, value, nameof(InputText)))
                {
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }
        private string _modelName;

        public string ModelName
        {
            get => _modelName;
            set => SetProperty(ref _modelName, value, nameof(ModelName));
        }


        public ObservableCollection<ChatMessageViewModel> ChatMessages { get; }

        public bool HasMessages => ChatMessages.Count > 0;

        private bool _isSending;
        public bool IsSending
        {
            get => _isSending;
            private set
            {
                if (SetProperty(ref _isSending, value, nameof(IsSending)))
                {
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        #endregion


        #region command
        public ICommand SendMessageCommand { get; }
        private async Task SendMessageAsync()
        {
            if (!CanSend()) return;
            var userMsg = InputText;
            ChatMessageViewModel reply = null;
            IsSending = true;
            try
            {
                AddMessage(userMsg, true);
                InputText = string.Empty;
                reply = AddMessage(string.Empty, false);
                var progress = new Progress<string>(chunk =>
                {
                    if (!string.IsNullOrEmpty(chunk))
                        reply.Message += chunk;
                });
                var setting = _store.Load();
                if (string.IsNullOrWhiteSpace(setting.BaseUrl) ||
                    string.IsNullOrWhiteSpace(setting.ApiKey) ||
                    string.IsNullOrWhiteSpace(setting.ModelId))
                {
                    throw new InvalidOperationException(
                        "请先打开设置，填写 API 地址、API Key 并选择模型，然后保存。");
                }
                await _ai.SendMessageStreamAsync(setting, userMsg, progress);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                var reason = string.IsNullOrWhiteSpace(ex.Message) ? "请重试" : ex.Message;
                if (reply != null)
                    reply.Message += $"\n[输出中断：{reason}]";
                else
                    AddMessage($"回复失败：{reason}", false);
            }
            finally
            {
                IsSending = false;
            }

        }
        public ICommand OpenSettingCommand { get; }
        private void OpenSetting()
        {
            _view.OpenView<SettingViewModel>();
        }

        public ICommand ClearMessagesCommand { get; }
        private void ClearMessages()
        {
            if (IsSending) return;
            ChatMessages.Clear();
        }

        #endregion


        #region function
        private bool CanSend()
        {
            return !_isSending && !string.IsNullOrWhiteSpace(InputText);
        }
        private ChatMessageViewModel AddMessage(string msg, bool isUser)
        {
            var message = new ChatMessage()
            {
                IsUser = isUser,
                Message = msg,
                SendAt = DateTime.Now
            };
            var item = new ChatMessageViewModel(message);
            ChatMessages.Add(item);
            return item;
        }

        private void OnActiveSettingChanged(object sender, EventArgs e)
        {
            RefreshModel();
        }
        private void RefreshModel()
        {
            var modelId = _store.Load().ModelId;
            ModelName = string.IsNullOrWhiteSpace(modelId) ? "未选择模型" : modelId;
        }
        private async Task ReplyMessageStreamAsync(string userMsg, IProgress<string> progress)
        {
            var chunks = new[]
            {
                 "你好！",
                 "\n你刚才输入的是：",
                 userMsg,
                 "\n\n",
                 "现在演示流式输出。",
                 "每收到一段文本，",
                 "都会追加到同一个聊天气泡，",
                 "而不是等全部完成后再显示。"
            };
            foreach (var c in chunks)
            {
                await Task.Delay(200);
                progress.Report(c);
            }
        }

        #endregion
    }
}
