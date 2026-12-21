using Agent.Core.Agent;
using Agent.Core.Models;
using Agent.Core.Storage;
using Agent.View.Base;
using Agent.View.Models;
using Agent.View.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace Agent.View.ViewModels
{
    public class SessionItemViewModel : OnProperty
    {
        private readonly Action<SessionItemViewModel> _onRenameCommitted;
        private readonly Action<SessionItemViewModel> _onDeleteRequested;
        private readonly Func<bool> _canModify;

        public SessionItemViewModel(
            ChatSession model,
            Action<SessionItemViewModel> onRenameCommitted,
            Action<SessionItemViewModel> onDeleteRequested,
            Func<bool> canModify)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            _onRenameCommitted = onRenameCommitted;
            _onDeleteRequested = onDeleteRequested;
            _canModify = canModify;

            StartRenameCommand = new RelayCommand(StartRename, CanModify);
            CommitRenameCommand = new RelayCommand(CommitRename);
            CancelRenameCommand = new RelayCommand(CancelRename);
            DeleteCommand = new RelayCommand(RequestDelete, CanModify);
        }

        public ChatSession Model { get; }

        public string Title
        {
            get => string.IsNullOrWhiteSpace(Model.Title) ? "新对话" : Model.Title;
            set
            {
                var next = string.IsNullOrWhiteSpace(value) ? "新对话" : value.Trim();
                if (Model.Title == next)
                    return;
                Model.Title = next;
                OnPropertyChanged(nameof(Title));
            }
        }

        public string UpdatedAtText
        {
            get
            {
                var dt = Model.UpdatedAt;
                return dt.Date == DateTime.Today
                    ? dt.ToString("HH:mm")
                    : dt.ToString("MM-dd HH:mm");
            }
        }

        private bool _isEditing;
        public bool IsEditing
        {
            get => _isEditing;
            set => SetProperty(ref _isEditing, value, nameof(IsEditing));
        }

        private bool _isRunning;
        public bool IsRunning
        {
            get => _isRunning;
            set => SetProperty(ref _isRunning, value, nameof(IsRunning));
        }

        private string _editingTitle = string.Empty;
        public string EditingTitle
        {
            get => _editingTitle;
            set => SetProperty(ref _editingTitle, value, nameof(EditingTitle));
        }

        public ICommand StartRenameCommand { get; }
        public ICommand CommitRenameCommand { get; }
        public ICommand CancelRenameCommand { get; }
        public ICommand DeleteCommand { get; }

        public void RefreshMetadata()
        {
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(UpdatedAtText));
        }

        private bool CanModify()
        {
            return _canModify == null || _canModify();
        }

        private void StartRename()
        {
            if (!CanModify())
                return;
            EditingTitle = Title;
            IsEditing = true;
        }

        private void CommitRename()
        {
            if (!IsEditing)
                return;

            var trimmed = EditingTitle?.Trim();
            IsEditing = false;

            if (string.IsNullOrWhiteSpace(trimmed))
                return;

            if (!string.Equals(Model.Title, trimmed, StringComparison.Ordinal))
            {
                Model.Title = trimmed;
                _onRenameCommitted?.Invoke(this);
            }
            RefreshMetadata();
        }

        private void CancelRename()
        {
            IsEditing = false;
            EditingTitle = Title;
        }

        private void RequestDelete()
        {
            if (!CanModify())
                return;
            _onDeleteRequested?.Invoke(this);
        }
    }

    public class MainViewModel : ViewModelBase
    {
        private readonly IViewService _view;
        private readonly AgentRunner _agentRunner;
        private readonly AiSettingStore _settingStore;
        private readonly ISessionStore _sessionStore;

        private ChatSession _currentSession;
        private CancellationTokenSource _sendCts;
        private bool _isSwitchingSession;
        private bool _isSyncingQuickModel;

        public MainViewModel(
            IViewService view,
            AgentRunner agentRunner,
            AiSettingStore settingStore,
            ISessionStore sessionStore,
            SettingViewModel settingViewModel)
        {
            _view = view;
            _agentRunner = agentRunner;
            _settingStore = settingStore;
            _sessionStore = sessionStore;
            SettingViewModel = settingViewModel ?? throw new ArgumentNullException(nameof(settingViewModel));
            SettingViewModel.BackRequested += (s, e) => CloseSetting();

            QuickModels = new ObservableCollection<string>();
            SettingViewModel.AvaliableModels.CollectionChanged += (s, e) => RefreshQuickModels();
            SettingViewModel.SelectedModels.CollectionChanged += (s, e) => RefreshQuickModels();

            _settingStore.ActiveSettingChanged += OnActiveSettingChanged;
            RefreshModel();
            RefreshQuickModels();

            ChatMessages = new ObservableCollection<ChatItemViewModel>();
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
            CloseSettingCommand = new RelayCommand(CloseSetting, () => IsSettingsOpen);
            ClearMessagesCommand = new RelayCommand(
                StartNewSession, () => !IsSending);
            DeleteSessionCommand = new RelayCommand(
                DeleteCurrentSession, () => !IsSending && _currentSession != null);
            ToggleSidebarCommand = new RelayCommand(() => IsSidebarOpen = !IsSidebarOpen);

            LoadInitialSession();
        }

        public SettingViewModel SettingViewModel { get; }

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

        public ObservableCollection<ChatItemViewModel> ChatMessages { get; }

        public ObservableCollection<SessionItemViewModel> Sessions { get; } = new ObservableCollection<SessionItemViewModel>();

        private SessionItemViewModel _selectedSession;
        public SessionItemViewModel SelectedSession
        {
            get => _selectedSession;
            set
            {
                if (SetProperty(ref _selectedSession, value, nameof(SelectedSession)) &&
                    !_isSwitchingSession &&
                    value != null &&
                    !IsSending)
                {
                    SwitchToSession(value);
                }
            }
        }

        private bool _isSidebarOpen = true;
        public bool IsSidebarOpen
        {
            get => _isSidebarOpen;
            set => SetProperty(ref _isSidebarOpen, value, nameof(IsSidebarOpen));
        }
        public ObservableCollection<string> QuickModels { get; }
        public IReadOnlyList<string> ReasoningEffortOptions => SettingViewModel.ReasoningEffortOptions;

        private string _selectedQuickModel;
        public string SelectedQuickModel
        {
            get => _selectedQuickModel;
            set
            {
                if (!SetProperty(ref _selectedQuickModel, value, nameof(SelectedQuickModel)))
                    return;

                if (_isSyncingQuickModel || string.IsNullOrWhiteSpace(value) || value == "未选择模型")
                    return;

                var setting = _settingStore.Load();
                if (string.Equals(setting.ModelId, value, StringComparison.Ordinal))
                    return;

                _settingStore.Save(new AiSetting
                {
                    BaseUrl = setting.BaseUrl,
                    ApiKey = setting.ApiKey,
                    ModelId = value,
                    SelectedModels = setting.SelectedModels,
                    ReasoningEffort = setting.ReasoningEffort,
                    TimeOutSeconds = setting.TimeOutSeconds > 0 ? setting.TimeOutSeconds : 120
                });
                SettingViewModel.RefreshFromStore();
            }
        }

        private string _selectedReasoningEffort = "默认";
        public string SelectedReasoningEffort
        {
            get => _selectedReasoningEffort;
            set
            {
                var normalized = string.IsNullOrWhiteSpace(value) ? "默认" : value;
                if (!SetProperty(ref _selectedReasoningEffort, normalized, nameof(SelectedReasoningEffort)))
                    return;

                if (_isSyncingQuickModel)
                    return;

                var code = SettingViewModel.FromReasoningDisplay(normalized);
                var setting = _settingStore.Load();
                if (string.Equals(setting.ReasoningEffort ?? string.Empty, code, StringComparison.Ordinal))
                    return;

                _settingStore.Save(new AiSetting
                {
                    BaseUrl = setting.BaseUrl,
                    ApiKey = setting.ApiKey,
                    ModelId = setting.ModelId,
                    SelectedModels = setting.SelectedModels,
                    ReasoningEffort = code,
                    TimeOutSeconds = setting.TimeOutSeconds > 0 ? setting.TimeOutSeconds : 120
                });
                SettingViewModel.RefreshFromStore();
            }
        }

        private string _contextUsageText = "0 / 128k";
        public string ContextUsageText
        {
            get => _contextUsageText;
            private set => SetProperty(ref _contextUsageText, value, nameof(ContextUsageText));
        }

        private double _contextUsagePercent;
        public double ContextUsagePercent
        {
            get => _contextUsagePercent;
            private set => SetProperty(ref _contextUsagePercent, value, nameof(ContextUsagePercent));
        }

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

        private bool _isSettingsOpen;
        public bool IsSettingsOpen
        {
            get => _isSettingsOpen;
            private set
            {
                if (SetProperty(ref _isSettingsOpen, value, nameof(IsSettingsOpen)))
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
        public ICommand CloseSettingCommand { get; }
        public ICommand ClearMessagesCommand { get; }
        public ICommand DeleteSessionCommand { get; }
        public ICommand ToggleSidebarCommand { get; }

        private async Task SendMessageAsync()
        {
            if (!CanSend()) return;

            var userText = InputText.Trim();
            var setting = _settingStore.Load();
            if (string.IsNullOrWhiteSpace(setting.BaseUrl) ||
                string.IsNullOrWhiteSpace(setting.ApiKey) ||
                string.IsNullOrWhiteSpace(setting.ModelId))
            {
                AddMessage(AgentMessage.Assistant("请先打开右上角「设置 → 供应商与模型」，填写 API 地址、API Key 并选择模型后保存。"));
                return;
            }

            InputText = string.Empty;
            IsSending = true;
            var runningItem = SelectedSession;
            if (runningItem != null)
                runningItem.IsRunning = true;

            // 1. 记录用户消息
            var userMessage = AgentMessage.User(userText);
            AddMessage(userMessage);

            if (_currentSession.Messages.Count == 1)
            {
                _currentSession.Title = userText.Length > 24
                    ? userText.Substring(0, 24) + "..."
                    : userText;
                SelectedSession?.RefreshMetadata();
            }

            // 2. 展示用气泡按“思考过程 / 工具调用 / 回答”拆分为独立气泡（协议历史统一由 AgentRunner.RunAsync 维护）
            ThinkingItemViewModel activeThinkingVm = null;
            ChatMessageViewModel activeAssistantVm = null;
            ToolCallItemViewModel activeToolVm = null;

            var progress = new Progress<AgentEvent>(ev =>
            {
                switch (ev.Type)
                {
                    case AgentEventType.ReasoningDelta:
                        if (!string.IsNullOrEmpty(ev.ReasoningDelta))
                        {
                            if (activeThinkingVm == null)
                            {
                                activeThinkingVm = new ThinkingItemViewModel();
                                ChatMessages.Add(activeThinkingVm);
                            }
                            activeThinkingVm.Append(ev.ReasoningDelta);
                        }
                        break;

                    case AgentEventType.TextDelta:
                        if (!string.IsNullOrEmpty(ev.TextDelta))
                        {
                            if (activeThinkingVm != null)
                            {
                                activeThinkingVm.Finish();
                                activeThinkingVm = null;
                            }

                            if (activeAssistantVm == null)
                            {
                                activeAssistantVm = new ChatMessageViewModel(AgentMessage.Assistant(string.Empty));
                                ChatMessages.Add(activeAssistantVm);
                            }
                            activeAssistantVm.Message += ev.TextDelta;
                        }
                        break;

                    case AgentEventType.ToolCallStarted:
                        if (activeThinkingVm != null)
                        {
                            activeThinkingVm.Finish();
                            activeThinkingVm = null;
                        }

                        if (activeAssistantVm != null && string.IsNullOrWhiteSpace(activeAssistantVm.Message))
                        {
                            ChatMessages.Remove(activeAssistantVm);
                        }
                        activeAssistantVm = null;

                        activeToolVm = new ToolCallItemViewModel(ev.ToolName, ev.ToolArgumentsJson);
                        ChatMessages.Add(activeToolVm);
                        break;

                    case AgentEventType.ToolCallCompleted:
                        if (activeToolVm != null)
                        {
                            activeToolVm.Complete(ev.ToolResult);
                            activeToolVm = null;
                        }
                        else
                        {
                            var fallbackToolVm = new ToolCallItemViewModel(ev.ToolName, string.Empty);
                            fallbackToolVm.Complete(ev.ToolResult);
                            ChatMessages.Add(fallbackToolVm);
                        }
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
                if (activeAssistantVm == null)
                {
                    activeAssistantVm = new ChatMessageViewModel(AgentMessage.Assistant(string.Empty));
                    ChatMessages.Add(activeAssistantVm);
                }
                activeAssistantVm.Message += userCancelled
                    ? "\n[已停止生成]"
                    : "\n[请求超时，请检查网络或重试]";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                var reason = string.IsNullOrWhiteSpace(ex.Message) ? "请重试" : ex.Message;
                if (activeAssistantVm == null)
                {
                    activeAssistantVm = new ChatMessageViewModel(AgentMessage.Assistant(string.Empty));
                    ChatMessages.Add(activeAssistantVm);
                }
                activeAssistantVm.Message += $"\n[输出中断：{reason}]";
            }
            finally
            {
                _sendCts.Dispose();
                _sendCts = null;
                IsSending = false;
                if (runningItem != null)
                    runningItem.IsRunning = false;

                activeThinkingVm?.Finish();

                if (activeAssistantVm != null && string.IsNullOrWhiteSpace(activeAssistantVm.Message))
                {
                    ChatMessages.Remove(activeAssistantVm);
                }

                _sessionStore.Save(_currentSession);
                PromoteCurrentSession();
                SelectedSession?.RefreshMetadata();
                RefreshContextUsage();
            }
        }

        private void StopSending()
        {
            _sendCts?.Cancel();
        }

        private void OpenSetting()
        {
            SettingViewModel.RefreshFromStore();
            IsSettingsOpen = true;
        }

        private void CloseSetting()
        {
            IsSettingsOpen = false;
        }

        private void StartNewSession()
        {
            if (IsSending) return;

            var newItem = CreateSessionItem(new ChatSession());
            Sessions.Insert(0, newItem);
            SwitchToSession(newItem);
        }

        private void DeleteCurrentSession()
        {
            DeleteSession(SelectedSession);
        }

        private void RenameSession(SessionItemViewModel item)
        {
            if (item == null)
                return;

            _sessionStore.Save(item.Model);
            item.RefreshMetadata();
        }

        private void DeleteSession(SessionItemViewModel item)
        {
            if (IsSending || item == null)
                return;

            var wasActive = ReferenceEquals(_currentSession, item.Model);
            _sessionStore.Delete(item.Model.Id);
            Sessions.Remove(item);

            if (!wasActive)
                return;

            if (Sessions.Count > 0)
            {
                SwitchToSession(Sessions[0]);
            }
            else
            {
                var freshItem = CreateSessionItem(new ChatSession());
                Sessions.Add(freshItem);
                SwitchToSession(freshItem);
            }
        }

        private SessionItemViewModel CreateSessionItem(ChatSession session)
        {
            return new SessionItemViewModel(
                session,
                RenameSession,
                DeleteSession,
                () => !IsSending);
        }

        #endregion

        #region Helpers

        private bool CanSend()
        {
            return !IsSending && !string.IsNullOrWhiteSpace(InputText);
        }

        private void LoadInitialSession()
        {
            Sessions.Clear();
            foreach (var s in _sessionStore.ListAll())
            {
                Sessions.Add(CreateSessionItem(s));
            }

            if (Sessions.Count == 0)
            {
                Sessions.Add(CreateSessionItem(new ChatSession()));
            }

            SwitchToSession(Sessions[0]);
        }

        private void SwitchToSession(SessionItemViewModel item)
        {
            if (item == null)
                return;

            _isSwitchingSession = true;
            try
            {
                _currentSession = item.Model;
                SelectedSession = item;
                RenderSessionMessages(item.Model);
                RefreshContextUsage();
            }
            finally
            {
                _isSwitchingSession = false;
            }
        }

        private void PromoteCurrentSession()
        {
            if (_currentSession == null)
                return;

            var item = Sessions.FirstOrDefault(s => ReferenceEquals(s.Model, _currentSession));
            if (item == null)
                return;

            var index = Sessions.IndexOf(item);
            if (index > 0)
            {
                _isSwitchingSession = true;
                try
                {
                    Sessions.Move(index, 0);
                    SelectedSession = item;
                }
                finally
                {
                    _isSwitchingSession = false;
                }
            }
            item.RefreshMetadata();
        }

        private void RenderSessionMessages(ChatSession session)
        {
            ChatMessages.Clear();

            // 建立 ToolCallId -> 执行结果 的映射，恢复历史工具调用折叠气泡
            var toolResultMap = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var msg in session.Messages)
            {
                if (msg.Role == AgentRole.Tool && !string.IsNullOrEmpty(msg.ToolCallId))
                {
                    toolResultMap[msg.ToolCallId] = msg.Content;
                }
            }

            foreach (var msg in session.Messages)
            {
                if (msg.Role == AgentRole.User)
                {
                    ChatMessages.Add(new ChatMessageViewModel(msg));
                }
                else if (msg.Role == AgentRole.Assistant)
                {
                    if (!string.IsNullOrWhiteSpace(msg.Content))
                    {
                        ChatMessages.Add(new ChatMessageViewModel(msg));
                    }

                    if (msg.ToolCalls != null)
                    {
                        foreach (var tc in msg.ToolCalls)
                        {
                            var toolVm = new ToolCallItemViewModel(tc.Name, tc.ArgumentsJson, msg.Timestamp);
                            var result = toolResultMap.TryGetValue(tc.Id, out var found)
                                ? found
                                : "未记录返回结果";
                            toolVm.Complete(result);
                            ChatMessages.Add(toolVm);
                        }
                    }
                }
            }

            RefreshContextUsage();
        }

        private ChatMessageViewModel AddMessage(AgentMessage message)
        {
            _currentSession.Messages.Add(message);
            var vm = new ChatMessageViewModel(message);
            ChatMessages.Add(vm);
            RefreshContextUsage();
            return vm;
        }

        private void OnActiveSettingChanged(object sender, EventArgs e)
        {
            RefreshModel();
            RefreshQuickModels();
        }

        private void RefreshModel()
        {
            var modelId = _settingStore.Load().ModelId;
            ModelName = string.IsNullOrWhiteSpace(modelId) ? "未选择模型" : modelId;
        }

        private void RefreshQuickModels()
        {
            _isSyncingQuickModel = true;
            try
            {
                var setting = _settingStore.Load();
                var activeModelId = setting.ModelId;
                QuickModels.Clear();

                if (setting.SelectedModels != null)
                {
                    foreach (var model in setting.SelectedModels)
                    {
                        if (!string.IsNullOrWhiteSpace(model) && !QuickModels.Contains(model))
                        {
                            QuickModels.Add(model);
                        }
                    }
                }

                if (SettingViewModel.SelectedProvider == null || SettingViewModel.SelectedProvider.IsActive)
                {
                    foreach (var model in SettingViewModel.SelectedModels)
                    {
                        if (!string.IsNullOrWhiteSpace(model) && !QuickModels.Contains(model))
                        {
                            QuickModels.Add(model);
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(activeModelId) && !QuickModels.Contains(activeModelId))
                {
                    QuickModels.Insert(0, activeModelId);
                }

                if (QuickModels.Count == 0)
                {
                    QuickModels.Add("未选择模型");
                }

                SelectedQuickModel = !string.IsNullOrWhiteSpace(activeModelId)
                    ? activeModelId
                    : QuickModels[0];
                SelectedReasoningEffort = SettingViewModel.ToReasoningDisplay(setting.ReasoningEffort);
            }
            finally
            {
                _isSyncingQuickModel = false;
            }
        }

        private void RefreshContextUsage()
        {
            if (_currentSession == null)
            {
                ContextUsageText = "0 / 128k";
                ContextUsagePercent = 0;
                return;
            }

            var totalChars = string.IsNullOrEmpty(_currentSession.SystemPrompt)
                ? 0
                : _currentSession.SystemPrompt.Length;

            foreach (var msg in _currentSession.Messages)
            {
                if (!string.IsNullOrEmpty(msg.Content))
                    totalChars += msg.Content.Length;

                if (msg.ToolCalls != null)
                {
                    foreach (var tc in msg.ToolCalls)
                    {
                        if (!string.IsNullOrEmpty(tc.Name))
                            totalChars += tc.Name.Length;
                        if (!string.IsNullOrEmpty(tc.ArgumentsJson))
                            totalChars += tc.ArgumentsJson.Length;
                    }
                }
            }

            var maxTokens = Math.Max(1, _agentRunner.ContextManager.MaxContextTokens);
            var maxLabel = maxTokens >= 1000 ? $"{maxTokens / 1000}k" : maxTokens.ToString();

            if (_currentSession == null)
            {
                ContextUsageText = $"0 / {maxLabel}";
                ContextUsagePercent = 0;
                return;
            }

            var estimatedTokens = _agentRunner.ContextManager.EstimateSessionTokens(_currentSession);
            ContextUsageText = estimatedTokens >= 1000
                ? $"{estimatedTokens / 1000.0:0.0}k / {maxLabel}"
                : $"{estimatedTokens} / {maxLabel}";
            ContextUsagePercent = Math.Min(100.0, estimatedTokens * 100.0 / maxTokens);
        }

        #endregion
    }
}
