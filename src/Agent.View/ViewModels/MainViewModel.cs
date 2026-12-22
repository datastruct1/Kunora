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

        public SessionItemViewModel(
            ChatSession model,
            Action<SessionItemViewModel> onRenameCommitted,
            Action<SessionItemViewModel> onDeleteRequested)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            _onRenameCommitted = onRenameCommitted;
            _onDeleteRequested = onDeleteRequested;

            StartRenameCommand = new RelayCommand(StartRename);
            CommitRenameCommand = new RelayCommand(CommitRename);
            CancelRenameCommand = new RelayCommand(CancelRename);
            DeleteCommand = new RelayCommand(RequestDelete, () => !IsRunning);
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
            set
            {
                if (SetProperty(ref _isRunning, value, nameof(IsRunning)))
                {
                    CommandManager.InvalidateRequerySuggested();
                }
            }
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

        private void StartRename()
        {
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
            if (IsRunning)
                return;
            _onDeleteRequested?.Invoke(this);
        }
    }

    public class MainViewModel : ViewModelBase, IDisposable
    {
        private sealed class SessionRuntimeState
        {
            public SessionRuntimeState(ChatSession session)
            {
                Session = session ?? throw new ArgumentNullException(nameof(session));
            }

            public ChatSession Session { get; }
            public List<ChatItemViewModel> DisplayItems { get; } = new List<ChatItemViewModel>();
            public bool IsItemsLoaded { get; set; }
            public bool IsRunning { get; set; }
            public CancellationTokenSource SendCts { get; set; }
            public string DraftInput { get; set; } = string.Empty;
        }

        private readonly AgentRunner _agentRunner;
        private readonly AiSettingStore _settingStore;
        private readonly ISessionStore _sessionStore;
        private readonly Dictionary<string, SessionRuntimeState> _sessionStates =
            new Dictionary<string, SessionRuntimeState>(StringComparer.Ordinal);

        private ChatSession _currentSession;
        private bool _isSwitchingSession;
        private bool _isSyncingQuickModel;

        public MainViewModel(
            AgentRunner agentRunner,
            AiSettingStore settingStore,
            ISessionStore sessionStore,
            SettingViewModel settingViewModel)
        {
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
            ClearMessagesCommand = new RelayCommand(StartNewSession);
            DeleteSessionCommand = new RelayCommand(
                DeleteCurrentSession, () => SelectedSession != null && !SelectedSession.IsRunning);
            ToggleSidebarCommand = new RelayCommand(() => IsSidebarOpen = !IsSidebarOpen);

            LoadInitialSession();
        }

        public event Action<string, IReadOnlyList<ChatItemViewModel>> SessionRendered;
        public event Action<string, ChatItemViewModel> ItemUpserted;
        public event Action<string, string, string, string> ItemDeltaAppended;
        public event Action<string, string> ItemRemoved;

        public string CurrentSessionId => _currentSession?.Id ?? string.Empty;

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
                    if (!_isSwitchingSession && _currentSession != null)
                    {
                        GetOrCreateState(_currentSession).DraftInput = value ?? string.Empty;
                    }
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
                    value != null)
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

        private string _contextUsageText = "0 / 64k";
        public string ContextUsageText
        {
            get => _contextUsageText;
            private set => SetProperty(ref _contextUsageText, value, nameof(ContextUsageText));
        }

        private string _contextUsageToolTip = "当前会话估算上下文长度";
        public string ContextUsageToolTip
        {
            get => _contextUsageToolTip;
            private set => SetProperty(ref _contextUsageToolTip, value, nameof(ContextUsageToolTip));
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
                    OnPropertyChanged(nameof(StatusText));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        private int _runningSessionCount;
        public int RunningSessionCount
        {
            get => _runningSessionCount;
            private set
            {
                if (SetProperty(ref _runningSessionCount, value, nameof(RunningSessionCount)))
                {
                    OnPropertyChanged(nameof(HasRunningSessions));
                    OnPropertyChanged(nameof(StatusText));
                }
            }
        }

        public bool HasRunningSessions => RunningSessionCount > 0;

        public string StatusText
        {
            get
            {
                if (RunningSessionCount == 0)
                    return "就绪";
                if (RunningSessionCount == 1)
                    return IsSending ? "正在生成回复..." : "1 个后台对话正在进行...";
                return $"{RunningSessionCount} 个对话正在同时进行...";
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
            var targetItem = SelectedSession;
            var targetSession = targetItem?.Model;
            if (targetItem == null || targetSession == null)
                return;

            var state = GetOrCreateState(targetSession);
            if (state.IsRunning || string.IsNullOrWhiteSpace(InputText))
                return;

            EnsureItemsLoaded(state);

            var userText = InputText.Trim();
            var setting = _settingStore.Load();
            if (string.IsNullOrWhiteSpace(setting.BaseUrl) ||
                string.IsNullOrWhiteSpace(setting.ApiKey) ||
                string.IsNullOrWhiteSpace(setting.ModelId))
            {
                AddMessageToSession(state, AgentMessage.Assistant("请先打开右上角「设置 → 供应商与模型」，填写 API 地址、API Key 并选择模型后保存。"));
                return;
            }

            var llmOptions = setting.ToLlmOptions();

            InputText = string.Empty;
            state.DraftInput = string.Empty;
            state.IsRunning = true;
            targetItem.IsRunning = true;
            UpdateRunningIndicators();

            // 1. 记录用户消息（绑定到发起时的目标会话，切换会话不受影响）
            var userMessage = AgentMessage.User(userText);
            int msgCount;
            lock (targetSession.SyncRoot)
            {
                targetSession.Messages.Add(userMessage);
                msgCount = targetSession.Messages.Count;
            }
            AddDisplayItem(state, new ChatMessageViewModel(userMessage));

            if (msgCount == 1)
            {
                targetSession.Title = userText.Length > 24
                    ? userText.Substring(0, 24) + "..."
                    : userText;
            }
            targetItem.RefreshMetadata();
            if (IsActiveSession(targetSession.Id))
            {
                RefreshContextUsage();
            }

            // 2. 展示用气泡按“思考过程 / 工具调用 / 回答”拆分为独立气泡（协议历史统一由 AgentRunner.RunAsync 维护）
            ThinkingItemViewModel activeThinkingVm = null;
            ChatMessageViewModel activeAssistantVm = null;
            ToolCallItemViewModel activeToolVm = null;
            var isCompleted = false;

            var progress = new Progress<AgentEvent>(ev =>
            {
                if (isCompleted)
                    return;

                switch (ev.Type)
                {
                    case AgentEventType.ReasoningDelta:
                        if (!string.IsNullOrEmpty(ev.ReasoningDelta))
                        {
                            if (activeThinkingVm == null)
                            {
                                activeThinkingVm = new ThinkingItemViewModel();
                                AddDisplayItem(state, activeThinkingVm);
                            }
                            activeThinkingVm.Append(ev.ReasoningDelta);
                            NotifyDeltaAppended(state.Session.Id, activeThinkingVm.Id, "reasoning", ev.ReasoningDelta);
                        }
                        break;

                    case AgentEventType.TextDelta:
                        if (!string.IsNullOrEmpty(ev.TextDelta))
                        {
                            if (activeThinkingVm != null)
                            {
                                activeThinkingVm.Finish();
                                UpsertDisplayItem(state, activeThinkingVm);
                                activeThinkingVm = null;
                            }

                            if (activeAssistantVm == null)
                            {
                                activeAssistantVm = new ChatMessageViewModel(AgentMessage.Assistant(string.Empty))
                                {
                                    IsStreaming = true
                                };
                                AddDisplayItem(state, activeAssistantVm);
                            }
                            activeAssistantVm.Message += ev.TextDelta;
                            NotifyDeltaAppended(state.Session.Id, activeAssistantVm.Id, "content", ev.TextDelta);
                        }
                        break;

                    case AgentEventType.ToolCallStarted:
                        if (activeThinkingVm != null)
                        {
                            activeThinkingVm.Finish();
                            UpsertDisplayItem(state, activeThinkingVm);
                            activeThinkingVm = null;
                        }

                        if (activeAssistantVm != null)
                        {
                            activeAssistantVm.IsStreaming = false;
                            if (string.IsNullOrWhiteSpace(activeAssistantVm.Message))
                            {
                                RemoveDisplayItem(state, activeAssistantVm);
                            }
                            else
                            {
                                UpsertDisplayItem(state, activeAssistantVm);
                            }
                        }
                        activeAssistantVm = null;

                        activeToolVm = new ToolCallItemViewModel(ev.ToolName, ev.ToolArgumentsJson);
                        AddDisplayItem(state, activeToolVm);
                        break;

                    case AgentEventType.ToolCallCompleted:
                        if (activeToolVm != null)
                        {
                            activeToolVm.Complete(ev.ToolResult);
                            UpsertDisplayItem(state, activeToolVm);
                            activeToolVm = null;
                        }
                        else
                        {
                            var fallbackToolVm = new ToolCallItemViewModel(ev.ToolName, string.Empty);
                            fallbackToolVm.Complete(ev.ToolResult);
                            AddDisplayItem(state, fallbackToolVm);
                        }
                        if (IsActiveSession(targetSession.Id))
                        {
                            RefreshContextUsage();
                        }
                        break;
                }
            });

            var cts = new CancellationTokenSource();
            state.SendCts = cts;

            try
            {
                await _agentRunner.RunAsync(
                    llmOptions,
                    targetSession,
                    progress,
                    cts.Token);
            }
            catch (OperationCanceledException)
            {
                var userCancelled = cts.IsCancellationRequested;
                if (activeAssistantVm == null)
                {
                    activeAssistantVm = new ChatMessageViewModel(AgentMessage.Assistant(string.Empty));
                    AddDisplayItem(state, activeAssistantVm);
                }
                activeAssistantVm.Message += userCancelled
                    ? "\n[已停止生成]"
                    : "\n[请求超时，请检查网络或重试]";
                UpsertDisplayItem(state, activeAssistantVm);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                var reason = string.IsNullOrWhiteSpace(ex.Message) ? "请重试" : ex.Message;
                if (activeAssistantVm == null)
                {
                    activeAssistantVm = new ChatMessageViewModel(AgentMessage.Assistant(string.Empty));
                    AddDisplayItem(state, activeAssistantVm);
                }
                activeAssistantVm.Message += $"\n[输出中断：{reason}]";
                UpsertDisplayItem(state, activeAssistantVm);
            }
            finally
            {
                isCompleted = true;
                if (ReferenceEquals(state.SendCts, cts))
                {
                    state.SendCts = null;
                }
                cts.Dispose();

                state.IsRunning = false;
                targetItem.IsRunning = false;

                if (activeThinkingVm != null)
                {
                    activeThinkingVm.Finish();
                    UpsertDisplayItem(state, activeThinkingVm);
                }

                if (activeAssistantVm != null)
                {
                    activeAssistantVm.IsStreaming = false;
                    if (string.IsNullOrWhiteSpace(activeAssistantVm.Message))
                    {
                        RemoveDisplayItem(state, activeAssistantVm);
                    }
                    else
                    {
                        UpsertDisplayItem(state, activeAssistantVm);
                    }
                }

                _sessionStore.Save(targetSession);
                PromoteSession(targetItem);
                targetItem.RefreshMetadata();
                UpdateRunningIndicators();
                if (IsActiveSession(targetSession.Id))
                {
                    RefreshContextUsage();
                }
            }
        }

        private void StopSending()
        {
            if (_currentSession != null && _sessionStates.TryGetValue(_currentSession.Id, out var state))
            {
                state.SendCts?.Cancel();
            }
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
            if (item == null || item.IsRunning)
                return;

            var wasActive = ReferenceEquals(_currentSession, item.Model);
            _sessionStates.Remove(item.Model.Id);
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
                DeleteSession);
        }

        public void Dispose()
        {
            foreach (var state in _sessionStates.Values)
            {
                if (state.SendCts != null)
                {
                    try
                    {
                        state.SendCts.Cancel();
                    }
                    catch
                    {
                        // 忽略取消时的竞态异常
                    }
                    state.SendCts.Dispose();
                    state.SendCts = null;
                }
            }
        }

        #endregion

        #region Helpers

        private bool CanSend()
        {
            return !IsSending && !string.IsNullOrWhiteSpace(InputText);
        }

        private SessionRuntimeState GetOrCreateState(ChatSession session)
        {
            if (session == null)
                throw new ArgumentNullException(nameof(session));

            if (!_sessionStates.TryGetValue(session.Id, out var state))
            {
                state = new SessionRuntimeState(session);
                _sessionStates[session.Id] = state;
            }
            return state;
        }

        private bool IsActiveSession(string sessionId)
        {
            return _currentSession != null &&
                   string.Equals(_currentSession.Id, sessionId, StringComparison.Ordinal);
        }

        private void UpdateRunningIndicators()
        {
            RunningSessionCount = _sessionStates.Values.Count(s => s.IsRunning);
            var activeRunning = _currentSession != null &&
                                _sessionStates.TryGetValue(_currentSession.Id, out var activeState) &&
                                activeState.IsRunning;
            IsSending = activeRunning;
            OnPropertyChanged(nameof(StatusText));
            CommandManager.InvalidateRequerySuggested();
        }

        private void LoadInitialSession()
        {
            Sessions.Clear();
            _sessionStates.Clear();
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

                var state = GetOrCreateState(item.Model);
                EnsureItemsLoaded(state);
                InputText = state.DraftInput ?? string.Empty;

                ChatMessages.Clear();
                foreach (var vm in state.DisplayItems)
                {
                    ChatMessages.Add(vm);
                }

                SessionRendered?.Invoke(item.Model.Id, ChatMessages);
                UpdateRunningIndicators();
                RefreshContextUsage();
            }
            finally
            {
                _isSwitchingSession = false;
            }
        }

        private void PromoteSession(SessionItemViewModel item)
        {
            if (item == null)
                return;

            var index = Sessions.IndexOf(item);
            if (index > 0)
            {
                var previousSelected = SelectedSession;
                _isSwitchingSession = true;
                try
                {
                    Sessions.Move(index, 0);
                    SelectedSession = previousSelected;
                }
                finally
                {
                    _isSwitchingSession = false;
                }
            }
            item.RefreshMetadata();
        }

        private void EnsureItemsLoaded(SessionRuntimeState state)
        {
            if (state == null || state.IsItemsLoaded)
                return;

            List<AgentMessage> snapshot;
            lock (state.Session.SyncRoot)
            {
                snapshot = state.Session.Messages.ToList();
            }

            state.DisplayItems.Clear();

            // 建立 ToolCallId -> 执行结果 的映射，恢复历史工具调用折叠气泡
            var toolResultMap = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var msg in snapshot)
            {
                if (msg.Role == AgentRole.Tool && !string.IsNullOrEmpty(msg.ToolCallId))
                {
                    toolResultMap[msg.ToolCallId] = msg.Content;
                }
            }

            foreach (var msg in snapshot)
            {
                if (msg.Role == AgentRole.User)
                {
                    state.DisplayItems.Add(new ChatMessageViewModel(msg));
                }
                else if (msg.Role == AgentRole.Assistant)
                {
                    if (!string.IsNullOrWhiteSpace(msg.Content))
                    {
                        state.DisplayItems.Add(new ChatMessageViewModel(msg));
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
                            state.DisplayItems.Add(toolVm);
                        }
                    }
                }
            }

            state.IsItemsLoaded = true;
        }

        private void AddDisplayItem(SessionRuntimeState state, ChatItemViewModel item)
        {
            if (state == null || item == null)
                return;

            state.DisplayItems.Add(item);
            if (IsActiveSession(state.Session.Id))
            {
                ChatMessages.Add(item);
                ItemUpserted?.Invoke(state.Session.Id, item);
            }
        }

        private void UpsertDisplayItem(SessionRuntimeState state, ChatItemViewModel item)
        {
            if (state == null || item == null)
                return;

            if (!state.DisplayItems.Contains(item))
            {
                state.DisplayItems.Add(item);
            }

            if (IsActiveSession(state.Session.Id))
            {
                if (!ChatMessages.Contains(item))
                {
                    ChatMessages.Add(item);
                }
                ItemUpserted?.Invoke(state.Session.Id, item);
            }
        }

        private void RemoveDisplayItem(SessionRuntimeState state, ChatItemViewModel item)
        {
            if (state == null || item == null)
                return;

            state.DisplayItems.Remove(item);
            if (IsActiveSession(state.Session.Id))
            {
                ChatMessages.Remove(item);
                ItemRemoved?.Invoke(state.Session.Id, item.Id);
            }
        }

        private void NotifyDeltaAppended(string sessionId, string itemId, string field, string delta)
        {
            if (IsActiveSession(sessionId))
            {
                ItemDeltaAppended?.Invoke(sessionId, itemId, field, delta);
            }
        }

        private ChatMessageViewModel AddMessageToSession(SessionRuntimeState state, AgentMessage message)
        {
            lock (state.Session.SyncRoot)
            {
                state.Session.Messages.Add(message);
            }
            var vm = new ChatMessageViewModel(message);
            AddDisplayItem(state, vm);
            if (IsActiveSession(state.Session.Id))
            {
                RefreshContextUsage();
            }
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
            var maxTokens = Math.Max(1, _agentRunner.ContextManager.MaxContextTokens);
            var maxLabel = maxTokens >= 1000 ? $"{maxTokens / 1000}k" : maxTokens.ToString();

            if (_currentSession == null)
            {
                ContextUsageText = $"0 / {maxLabel}";
                ContextUsagePercent = 0;
                ContextUsageToolTip = $"当前会话估算上下文长度（上限 {maxLabel}）";
                return;
            }

            int lastPromptTokens;
            int lastCompletionTokens;
            lock (_currentSession.SyncRoot)
            {
                lastPromptTokens = _currentSession.LastPromptTokens;
                lastCompletionTokens = _currentSession.LastCompletionTokens;
            }

            int displayTokens;
            if (lastPromptTokens > 0)
            {
                displayTokens = lastPromptTokens;
                ContextUsageToolTip = $"接口真实统计：输入 {lastPromptTokens} / 输出 {lastCompletionTokens} tokens（上限 {maxLabel}）";
            }
            else
            {
                displayTokens = _agentRunner.ContextManager.EstimateSessionTokens(_currentSession);
                ContextUsageToolTip = $"本地估算上下文长度：约 {displayTokens} tokens（上限 {maxLabel}）";
            }

            ContextUsageText = displayTokens >= 1000
                ? $"{displayTokens / 1000.0:0.0}k / {maxLabel}"
                : $"{displayTokens} / {maxLabel}";
            ContextUsagePercent = Math.Min(100.0, displayTokens * 100.0 / maxTokens);
        }

        #endregion
    }
}
