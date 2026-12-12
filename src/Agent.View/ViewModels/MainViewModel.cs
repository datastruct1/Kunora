using Agent.Core.Agent;
using Agent.Core.Models;
using Agent.Core.Storage;
using Agent.View.Base;
using Agent.View.Services;
using System;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace Agent.View.ViewModels
{
    public class MainViewModel : ViewModelBase
    {
        private readonly IViewService _view;
        private readonly AgentRunner _agentRunner;
        private readonly AiSettingStore _settingStore;
        private readonly ISessionStore _sessionStore;

        private ChatSession _currentSession;
        private CancellationTokenSource _sendCts;

        public MainViewModel(
            IViewService view,
            AgentRunner agentRunner,
            AiSettingStore settingStore,
            ISessionStore sessionStore)
        {
            _view = view;
            _agentRunner = agentRunner;
            _settingStore = settingStore;
            _sessionStore = sessionStore;

            _settingStore.ActiveSettingChanged += OnActiveSettingChanged;
            RefreshModel();

            ChatMessages = new ObservableCollection<ChatMessageViewModel>();
            ChatMessages.CollectionChanged += (s, e) =>
            {
                OnPropertyChanged(nameof(HasMessages));
                CommandManager.InvalidateRequerySuggested();
            };

            SendMessageCommand = new RelayCommand(
                async () => await SendMessageAsync(), CanSend);
            StopCommand = new RelayCommand(
                StopSending, () => IsSending);
            OpenSettingCommand = new RelayCommand(OpenSetting);
            ClearMessagesCommand = new RelayCommand(
                StartNewSession, () => !IsSending && ChatMessages.Count > 0);

            LoadInitialSession();
        }

        #region Properties

        private string _inputText;
        public string InputText
        {
            get => _inputText;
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

        #region Commands

        public ICommand SendMessageCommand { get; }
        public ICommand StopCommand { get; }
        public ICommand OpenSettingCommand { get; }
        public ICommand ClearMessagesCommand { get; }

        private async Task SendMessageAsync()
        {
            if (!CanSend()) return;

            var userText = InputText.Trim();
            var setting = _settingStore.Load();
            if (string.IsNullOrWhiteSpace(setting.BaseUrl) ||
                string.IsNullOrWhiteSpace(setting.ApiKey) ||
                string.IsNullOrWhiteSpace(setting.ModelId))
            {
                AddMessage(AgentMessage.Assistant("请先打开右上角「供应商配置」，填写 API 地址、API Key 并选择模型后保存。"));
                return;
            }

            InputText = string.Empty;
            IsSending = true;

            // 1. 记录用户消息
            var userMessage = AgentMessage.User(userText);
            AddMessage(userMessage);

            if (_currentSession.Messages.Count == 1)
            {
                _currentSession.Title = userText.Length > 24
                    ? userText.Substring(0, 24) + "..."
                    : userText;
            }

            // 2. 创建展示用回复气泡（协议历史统一由 AgentRunner.RunAsync 维护）
            var replyVm = new ChatMessageViewModel(AgentMessage.Assistant(string.Empty));
            ChatMessages.Add(replyVm);

            var progress = new Progress<AgentEvent>(ev =>
            {
                switch (ev.Type)
                {
                    case AgentEventType.TextDelta:
                        if (!string.IsNullOrEmpty(ev.TextDelta))
                        {
                            replyVm.Message += ev.TextDelta;
                        }
                        break;

                    case AgentEventType.ToolCallStarted:
                        if (!string.IsNullOrEmpty(replyVm.Message) && !replyVm.Message.EndsWith("\n"))
                        {
                            replyVm.Message += "\n";
                        }
                        replyVm.Message += $"[调用工具: {ev.ToolName}]\n";
                        break;

                    case AgentEventType.ToolCallCompleted:
                        replyVm.Message += $"[工具完成: {ev.ToolName}]\n";
                        break;
                }
            });

            _sendCts = new CancellationTokenSource();

            try
            {
                await _agentRunner.RunAsync(
                    setting.ToLlmOptions(),
                    _currentSession,
                    progress,
                    _sendCts.Token);
            }
            catch (OperationCanceledException)
            {
                var userCancelled = _sendCts.IsCancellationRequested;
                replyVm.Message += userCancelled
                    ? "\n[已停止生成]"
                    : "\n[请求超时，请检查网络或重试]";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                var reason = string.IsNullOrWhiteSpace(ex.Message) ? "请重试" : ex.Message;
                replyVm.Message += $"\n[输出中断：{reason}]";
            }
            finally
            {
                _sendCts.Dispose();
                _sendCts = null;
                IsSending = false;

                if (string.IsNullOrWhiteSpace(replyVm.Message))
                {
                    ChatMessages.Remove(replyVm);
                }

                _sessionStore.Save(_currentSession);
            }
        }

        private void StopSending()
        {
            _sendCts?.Cancel();
        }

        private void OpenSetting()
        {
            _view.OpenView<SettingViewModel>();
        }

        private void StartNewSession()
        {
            if (IsSending) return;

            _currentSession = new ChatSession();
            ChatMessages.Clear();
        }

        #endregion

        #region Helpers

        private bool CanSend()
        {
            return !IsSending && !string.IsNullOrWhiteSpace(InputText);
        }

        private void LoadInitialSession()
        {
            _currentSession = _sessionStore.LoadLatest() ?? new ChatSession();
            ChatMessages.Clear();

            foreach (var msg in _currentSession.Messages)
            {
                if (msg.Role == AgentRole.User ||
                    (msg.Role == AgentRole.Assistant && !string.IsNullOrWhiteSpace(msg.Content)))
                {
                    ChatMessages.Add(new ChatMessageViewModel(msg));
                }
            }
        }

        private ChatMessageViewModel AddMessage(AgentMessage message)
        {
            _currentSession.Messages.Add(message);
            var vm = new ChatMessageViewModel(message);
            ChatMessages.Add(vm);
            return vm;
        }

        private void OnActiveSettingChanged(object sender, EventArgs e)
        {
            RefreshModel();
        }

        private void RefreshModel()
        {
            var modelId = _settingStore.Load().ModelId;
            ModelName = string.IsNullOrWhiteSpace(modelId) ? "未选择模型" : modelId;
        }

        #endregion
    }
}
