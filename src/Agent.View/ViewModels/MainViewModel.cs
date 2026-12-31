using Agent.Core.Agent;
using Agent.Core.LLM;
using Agent.Core.Models;
using Agent.Core.Storage;
using Agent.Core.Tools;
using Agent.View.Base;
using Agent.View.Models;
using Agent.View.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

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
                if (dt.Date == DateTime.Today)
                    return "今天 " + dt.ToString("HH:mm");
                if (dt.Date == DateTime.Today.AddDays(-1))
                    return "昨天 " + dt.ToString("HH:mm");
                return dt.ToString("MM-dd HH:mm");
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
                    OnPropertyChanged(nameof(StatusSubtitle));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        private string _runningStatus = string.Empty;
        public string RunningStatus
        {
            get => _runningStatus;
            set
            {
                if (SetProperty(ref _runningStatus, value ?? string.Empty, nameof(RunningStatus)))
                {
                    OnPropertyChanged(nameof(StatusSubtitle));
                }
            }
        }

        public string StatusSubtitle =>
            IsRunning && !string.IsNullOrWhiteSpace(RunningStatus)
                ? RunningStatus
                : UpdatedAtText;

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
            OnPropertyChanged(nameof(StatusSubtitle));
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

    public sealed class HistoryNodeViewModel : OnProperty
    {
        public int TurnNumber { get; set; }
        public string TurnLabel => "#" + TurnNumber;
        public string ItemId { get; set; } = string.Empty;
        public string TimeText { get; set; } = string.Empty;
        public string Preview { get; set; } = string.Empty;
        public string FullText { get; set; } = string.Empty;

        private bool _isPendingRewindTarget;
        public bool IsPendingRewindTarget
        {
            get => _isPendingRewindTarget;
            set => SetProperty(ref _isPendingRewindTarget, value, nameof(IsPendingRewindTarget));
        }
    }

    public sealed class BranchItemViewModel : OnProperty
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = "主线";
        public int ForkTurnNumber { get; set; }
        public int TurnCount { get; set; }
        public bool IsActive { get; set; }
        public bool CanDelete { get; set; }
        public string Subtitle => ForkTurnNumber > 0 ? $"从 #{ForkTurnNumber} 分叉 · {TurnCount} 轮" : $"{TurnCount} 轮";
        public string DisplayLabel => ForkTurnNumber > 0 ? $"{Name} (#{ForkTurnNumber})" : Name;
        public string ToolTipText => ForkTurnNumber > 0
            ? $"{Name}（从第 #{ForkTurnNumber} 轮分叉，共 {TurnCount} 轮）· 点击切换"
            : $"{Name}（共 {TurnCount} 轮）· 点击切换";
    }

    public sealed class WorkspaceFileItemViewModel
    {
        public string Name { get; set; } = string.Empty;
        public string FullPath { get; set; } = string.Empty;
        public bool IsDirectory { get; set; }
        public string SizeText { get; set; } = string.Empty;
        public string KindGlyph => IsDirectory ? "📁" : "📄";
    }

    public sealed class PendingImageViewModel
    {
        public ImageAttachment Model { get; set; }
        public BitmapImage Thumbnail { get; set; }
        public string FileName => Model?.FileName ?? "image.png";
    }

    public sealed class ContextBreakdownItemViewModel
    {
        public string Label { get; set; } = string.Empty;
        public string TokensText { get; set; } = "null";
        public string PercentText { get; set; } = "null";
        public double BarPercent { get; set; }
    }

    public sealed class ArtifactItemViewModel
    {
        public string Key { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string KindLabel { get; set; } = "文件";
        public string FilePath { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public string TimeText { get; set; } = string.Empty;
        public bool CanOpenFile => !string.IsNullOrWhiteSpace(FilePath) && (File.Exists(FilePath) || Directory.Exists(FilePath));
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
            public FileCheckpointTracker LastCheckpoint { get; set; }
            public string PendingRewindItemId { get; set; } = string.Empty;
            public int PendingRewindTurnNumber { get; set; }
            public string DraftBeforeRewind { get; set; } = string.Empty;
            public string RetryableUserItemId { get; set; } = string.Empty;
            public int TurnTotalTokensReported { get; set; }
            public int TurnEstimatedPromptTokens { get; set; }
            public List<PendingImageViewModel> PendingImages { get; } = new List<PendingImageViewModel>();
            public Stopwatch TurnStopwatch { get; set; }
            public Stopwatch GenerationStopwatch { get; set; }
            public bool IsExecutingTool { get; set; }
            public int StreamedOutputChars { get; set; }
            public int ReportedPromptTokens { get; set; }
            public int ReportedCompletionTokens { get; set; }
            public int ReportedCacheReadTokens { get; set; }
            public int ReportedCacheWriteTokens { get; set; }
            public double LastTurnDurationSeconds { get; set; }
            public double LastTurnTokensPerSec { get; set; }
            public double? LastTurnCacheHitPercent { get; set; }
            public int LastTurnOutputTokens { get; set; }
        }

        private readonly AgentRunner _agentRunner;
        private readonly AiSettingStore _settingStore;
        private readonly ISessionStore _sessionStore;
        private readonly ILlmClient _llmClient;
        private readonly DispatcherTimer _metricsTimer;
        private readonly Dictionary<string, SessionRuntimeState> _sessionStates =
            new Dictionary<string, SessionRuntimeState>(StringComparer.Ordinal);
        private readonly HashSet<string> _fetchedContextKeys =
            new HashSet<string>(StringComparer.Ordinal);

        private ChatSession _currentSession;
        private bool _isSwitchingSession;
        private bool _isSyncingQuickModel;
        private bool _isContextLimitFromProvider;
        private string _lastGlobalApprovalMode = string.Empty;

        public MainViewModel(
            AgentRunner agentRunner,
            AiSettingStore settingStore,
            ISessionStore sessionStore,
            ILlmClient llmClient,
            SettingViewModel settingViewModel)
        {
            _agentRunner = agentRunner;
            _settingStore = settingStore;
            _sessionStore = sessionStore;
            _llmClient = llmClient;
            SettingViewModel = settingViewModel ?? throw new ArgumentNullException(nameof(settingViewModel));
            SettingViewModel.BackRequested += (s, e) => CloseSetting();
            SettingViewModel.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(SettingViewModel.HasAvailableUpdate) ||
                    e.PropertyName == nameof(SettingViewModel.UpdateBadgeText))
                {
                    OnPropertyChanged(nameof(HasAvailableUpdate));
                    OnPropertyChanged(nameof(UpdateBadgeText));
                }
            };

            QuickModels = new ObservableCollection<string>();
            SettingViewModel.AvaliableModels.CollectionChanged += (s, e) => RefreshQuickModels();
            SettingViewModel.SelectedModels.CollectionChanged += (s, e) => RefreshQuickModels();

            _settingStore.ActiveSettingChanged += OnActiveSettingChanged;
            _lastGlobalApprovalMode = _settingStore.Load().ApprovalMode ?? string.Empty;
            RefreshModel();
            RefreshQuickModels();
            RefreshApprovalMode();

            ChatMessages = new ObservableCollection<ChatItemViewModel>();
            HistoryNodes = new ObservableCollection<HistoryNodeViewModel>();
            SessionBranches = new ObservableCollection<BranchItemViewModel>();
            SessionArtifacts = new ObservableCollection<ArtifactItemViewModel>();
            WorkspaceFiles = new ObservableCollection<WorkspaceFileItemViewModel>();
            PendingImages = new ObservableCollection<PendingImageViewModel>();
            ContextBreakdownItems = new ObservableCollection<ContextBreakdownItemViewModel>();
            ApplyActiveModelContextLimit(_settingStore.Load());
            _metricsTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _metricsTimer.Tick += (s, e) => RefreshRunMetrics();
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
            OpenUpdateSettingsCommand = new RelayCommand(OpenUpdateSettings);
            CloseSettingCommand = new RelayCommand(CloseSetting, () => IsSettingsOpen);
            ClearMessagesCommand = new RelayCommand(StartNewSession);
            DeleteSessionCommand = new RelayCommand(
                DeleteCurrentSession, () => SelectedSession != null && !SelectedSession.IsRunning);
            ToggleSidebarCommand = new RelayCommand(() => IsSidebarOpen = !IsSidebarOpen);
            SelectWorkspaceCommand = new RelayCommand(SelectWorkspace);
            PruneContextCommand = new RelayCommand(
                async () => await PruneCurrentSessionAsync(), CanPruneCurrentSession);
            CompactContextCommand = new RelayCommand(
                async () => await CompactCurrentSessionAsync(), CanCompactCurrentSession);
            RetryLastCommand = new RelayCommand(
                async () => await RetryLastAsync(), CanRetryLast);
            UndoLastChangesCommand = new RelayCommand(
                UndoLastChanges, () => CanUndoLastChanges);
            ToggleApprovalModeCommand = new RelayCommand(ToggleApprovalMode);
            ToggleHistorySidebarCommand = new RelayCommand(
                () => IsHistorySidebarOpen = !IsHistorySidebarOpen);
            OpenInspectorTabCommand = new RelayCommand<object>(OpenInspectorTab);
            CloseInspectorToolTabCommand = new RelayCommand<object>(CloseInspectorToolTab);
            ToggleTerminalPanelCommand = new RelayCommand(ToggleTerminalPanel);
            ToggleOverviewPopupCommand = new RelayCommand(ToggleOverviewPopup);
            OpenWorkspaceFileItemCommand = new RelayCommand<WorkspaceFileItemViewModel>(OpenWorkspaceFileItem);
            NavigateWorkspaceUpCommand = new RelayCommand(NavigateWorkspaceUp, CanNavigateWorkspaceUp);
            RefreshWorkspaceFilesCommand = new RelayCommand(() => RefreshWorkspaceFiles(_currentBrowseDirectory));
            InsertFilePathToInputCommand = new RelayCommand<WorkspaceFileItemViewModel>(InsertFilePathToInput);
            OpenArtifactFileCommand = new RelayCommand<ArtifactItemViewModel>(OpenArtifactFile);
            OpenArtifactFolderCommand = new RelayCommand<ArtifactItemViewModel>(OpenArtifactFolder);
            JumpToHistoryNodeCommand = new RelayCommand<HistoryNodeViewModel>(JumpToHistoryNode);
            RewindToHistoryNodeCommand = new RelayCommand<HistoryNodeViewModel>(
                node =>
                {
                    if (node != null)
                        StageRewindToUserMessage(CurrentSessionId, node.ItemId);
                },
                node => node != null && !IsSending);
            CancelRewindCommand = new RelayCommand(
                () => CancelPendingRewind(), () => HasPendingRewind);
            SwitchBranchCommand = new RelayCommand<BranchItemViewModel>(
                SwitchBranch, b => b != null && !b.IsActive && !IsSending);
            DeleteBranchCommand = new RelayCommand<BranchItemViewModel>(
                DeleteBranch, b => b != null && b.CanDelete && !IsSending);
            RemovePendingImageCommand = new RelayCommand<PendingImageViewModel>(RemovePendingImage);
            ToggleContextPopupCommand = new RelayCommand(ToggleContextPopup);
            SelectContextPopupTabCommand = new RelayCommand<object>(SelectContextPopupTab);

            LoadInitialSession();
            SettingViewModel.TriggerSilentUpdateCheck();
        }

        public event Action<string, IReadOnlyList<ChatItemViewModel>> SessionRendered;
        public event Action<string, ChatItemViewModel> ItemUpserted;
        public event Action<string, string, string, string> ItemDeltaAppended;
        public event Action<string, string> ItemRemoved;
        public event Action<string, string> ScrollToItemRequested;
        public event Action<string, string> PendingRewindChanged;
        public event Action<string, string> RetryableItemChanged;
        public event Action TerminalPanelClosed;
        public event Action FocusComposerRequested;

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
        public ObservableCollection<HistoryNodeViewModel> HistoryNodes { get; }
        public ObservableCollection<BranchItemViewModel> SessionBranches { get; }
        public ObservableCollection<ArtifactItemViewModel> SessionArtifacts { get; }
        public ObservableCollection<WorkspaceFileItemViewModel> WorkspaceFiles { get; }

        public bool HasMultipleBranches => SessionBranches.Count > 1;
        public bool HasWorkspaceFiles => WorkspaceFiles.Count > 0;

        private string _currentBrowseDirectory = string.Empty;
        public string CurrentBrowseDirectory
        {
            get => _currentBrowseDirectory;
            private set
            {
                if (SetProperty(ref _currentBrowseDirectory, value, nameof(CurrentBrowseDirectory)))
                {
                    OnPropertyChanged(nameof(CurrentBrowseDirectoryDisplay));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public string CurrentBrowseDirectoryDisplay
        {
            get
            {
                if (string.IsNullOrWhiteSpace(_currentBrowseDirectory))
                    return "尚未绑定工作区";
                var name = Path.GetFileName(_currentBrowseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                return string.IsNullOrWhiteSpace(name) ? _currentBrowseDirectory : name;
            }
        }
        public ObservableCollection<PendingImageViewModel> PendingImages { get; }
        public ObservableCollection<ContextBreakdownItemViewModel> ContextBreakdownItems { get; }

        private const int MaxPendingImages = 6;

        public bool HasPendingImages => PendingImages.Count > 0;

        private bool _isContextPopupOpen;
        public bool IsContextPopupOpen
        {
            get => _isContextPopupOpen;
            set => SetProperty(ref _isContextPopupOpen, value, nameof(IsContextPopupOpen));
        }

        private Geometry _contextRingArcGeometry = Geometry.Empty;
        public Geometry ContextRingArcGeometry
        {
            get => _contextRingArcGeometry;
            private set => SetProperty(ref _contextRingArcGeometry, value, nameof(ContextRingArcGeometry));
        }

        private string _contextPercentLabel = "0%";
        public string ContextPercentLabel
        {
            get => _contextPercentLabel;
            private set => SetProperty(ref _contextPercentLabel, value, nameof(ContextPercentLabel));
        }

        private int _contextUsageLevel;
        public int ContextUsageLevel
        {
            get => _contextUsageLevel;
            private set => SetProperty(ref _contextUsageLevel, value, nameof(ContextUsageLevel));
        }

        private int _contextPopupTabIndex;
        /// <summary>上下文弹窗页签：0 = 上下文（窗口与体积构成），1 = 模型用量（请求与累计 tokens、缓存命中）。</summary>
        public int ContextPopupTabIndex
        {
            get => _contextPopupTabIndex;
            set => SetProperty(ref _contextPopupTabIndex, value, nameof(ContextPopupTabIndex));
        }

        private string _lastInputTokensText = "null";
        public string LastInputTokensText
        {
            get => _lastInputTokensText;
            private set => SetProperty(ref _lastInputTokensText, value, nameof(LastInputTokensText));
        }

        private string _lastOutputTokensText = "null";
        public string LastOutputTokensText
        {
            get => _lastOutputTokensText;
            private set => SetProperty(ref _lastOutputTokensText, value, nameof(LastOutputTokensText));
        }

        private string _totalInputTokensText = "null";
        public string TotalInputTokensText
        {
            get => _totalInputTokensText;
            private set => SetProperty(ref _totalInputTokensText, value, nameof(TotalInputTokensText));
        }

        private string _totalOutputTokensText = "null";
        public string TotalOutputTokensText
        {
            get => _totalOutputTokensText;
            private set => SetProperty(ref _totalOutputTokensText, value, nameof(TotalOutputTokensText));
        }

        private string _contextPopupSummary = string.Empty;
        public string ContextPopupSummary
        {
            get => _contextPopupSummary;
            private set => SetProperty(ref _contextPopupSummary, value, nameof(ContextPopupSummary));
        }

        private string _contextPopupSourceLabel = "模型默认";
        public string ContextPopupSourceLabel
        {
            get => _contextPopupSourceLabel;
            private set => SetProperty(ref _contextPopupSourceLabel, value, nameof(ContextPopupSourceLabel));
        }

        private string _contextTotalConsumedText = "null";
        public string ContextTotalConsumedText
        {
            get => _contextTotalConsumedText;
            private set => SetProperty(ref _contextTotalConsumedText, value, nameof(ContextTotalConsumedText));
        }

        private string _contextWindowText = "null";
        public string ContextWindowText
        {
            get => _contextWindowText;
            private set => SetProperty(ref _contextWindowText, value, nameof(ContextWindowText));
        }

        private string _modelUsageSummaryText = "null";
        public string ModelUsageSummaryText
        {
            get => _modelUsageSummaryText;
            private set => SetProperty(ref _modelUsageSummaryText, value, nameof(ModelUsageSummaryText));
        }

        // Asterism 风格 WindowMeter 三段比例（已用 / 可用 / 预留）与图例
        private GridLength _windowUsedGridLength = new GridLength(0, GridUnitType.Star);
        public GridLength WindowUsedGridLength
        {
            get => _windowUsedGridLength;
            private set => SetProperty(ref _windowUsedGridLength, value, nameof(WindowUsedGridLength));
        }

        private GridLength _windowFreeGridLength = new GridLength(85, GridUnitType.Star);
        public GridLength WindowFreeGridLength
        {
            get => _windowFreeGridLength;
            private set => SetProperty(ref _windowFreeGridLength, value, nameof(WindowFreeGridLength));
        }

        private GridLength _windowReserveGridLength = new GridLength(15, GridUnitType.Star);
        public GridLength WindowReserveGridLength
        {
            get => _windowReserveGridLength;
            private set => SetProperty(ref _windowReserveGridLength, value, nameof(WindowReserveGridLength));
        }

        private string _windowUsedLegendText = "null";
        public string WindowUsedLegendText
        {
            get => _windowUsedLegendText;
            private set => SetProperty(ref _windowUsedLegendText, value, nameof(WindowUsedLegendText));
        }

        private string _windowFreeLegendText = "null";
        public string WindowFreeLegendText
        {
            get => _windowFreeLegendText;
            private set => SetProperty(ref _windowFreeLegendText, value, nameof(WindowFreeLegendText));
        }

        private string _windowReserveLegendText = "null";
        public string WindowReserveLegendText
        {
            get => _windowReserveLegendText;
            private set => SetProperty(ref _windowReserveLegendText, value, nameof(WindowReserveLegendText));
        }

        private bool _isUsageStaleAfterMaintenance;
        public bool IsUsageStaleAfterMaintenance
        {
            get => _isUsageStaleAfterMaintenance;
            private set => SetProperty(ref _isUsageStaleAfterMaintenance, value, nameof(IsUsageStaleAfterMaintenance));
        }

        private string _staleUsageNoticeText = "上下文已维护，下次请求后刷新精确 tokens";
        public string StaleUsageNoticeText
        {
            get => _staleUsageNoticeText;
            private set => SetProperty(ref _staleUsageNoticeText, value, nameof(StaleUsageNoticeText));
        }

        // Asterism 风格 CacheMeter（Prompt Cache 命中率）
        private bool _hasCacheTelemetry;
        public bool HasCacheTelemetry
        {
            get => _hasCacheTelemetry;
            private set => SetProperty(ref _hasCacheTelemetry, value, nameof(HasCacheTelemetry));
        }

        private GridLength _cacheReadGridLength = new GridLength(0, GridUnitType.Star);
        public GridLength CacheReadGridLength
        {
            get => _cacheReadGridLength;
            private set => SetProperty(ref _cacheReadGridLength, value, nameof(CacheReadGridLength));
        }

        private GridLength _cacheWriteGridLength = new GridLength(0, GridUnitType.Star);
        public GridLength CacheWriteGridLength
        {
            get => _cacheWriteGridLength;
            private set => SetProperty(ref _cacheWriteGridLength, value, nameof(CacheWriteGridLength));
        }

        private GridLength _cacheUncachedGridLength = new GridLength(100, GridUnitType.Star);
        public GridLength CacheUncachedGridLength
        {
            get => _cacheUncachedGridLength;
            private set => SetProperty(ref _cacheUncachedGridLength, value, nameof(CacheUncachedGridLength));
        }

        private string _cacheSummaryText = string.Empty;
        public string CacheSummaryText
        {
            get => _cacheSummaryText;
            private set => SetProperty(ref _cacheSummaryText, value, nameof(CacheSummaryText));
        }

        // Reasoning tokens 统计
        private bool _hasReasoningTokens;
        public bool HasReasoningTokens
        {
            get => _hasReasoningTokens;
            private set => SetProperty(ref _hasReasoningTokens, value, nameof(HasReasoningTokens));
        }

        private string _reasoningTokensText = string.Empty;
        public string ReasoningTokensText
        {
            get => _reasoningTokensText;
            private set => SetProperty(ref _reasoningTokensText, value, nameof(ReasoningTokensText));
        }

        private string _currentRunMetricsText = string.Empty;
        public string CurrentRunMetricsText
        {
            get => _currentRunMetricsText;
            private set => SetProperty(ref _currentRunMetricsText, value, nameof(CurrentRunMetricsText));
        }

        public string CurrentRetryableUserItemId
        {
            get
            {
                if (_currentSession != null && _sessionStates.TryGetValue(_currentSession.Id, out var state))
                    return state.RetryableUserItemId ?? string.Empty;
                return string.Empty;
            }
        }

        public bool HasHistoryNodes => HistoryNodes.Count > 0;
        public bool HasSessionArtifacts => SessionArtifacts.Count > 0;
        public string ArtifactsCountText => SessionArtifacts.Count > 0 ? $"{SessionArtifacts.Count} 项" : "0 项";
        public string HistoryNodesText => HistoryNodes.Count > 0 ? $"历史 ({HistoryNodes.Count})" : "历史";

        private bool _isHistorySidebarOpen;
        public bool IsHistorySidebarOpen
        {
            get => _isHistorySidebarOpen;
            set
            {
                if (SetProperty(ref _isHistorySidebarOpen, value, nameof(IsHistorySidebarOpen)))
                {
                    OnPropertyChanged(nameof(IsOverviewTabActive));
                }
            }
        }

        /// <summary>
        /// 右侧详情面板当前页签：0=任务进度，1=产物，2=对话历史，3=终端，4=浏览器，5=文件，6=概览。
        /// </summary>
        private int _selectedInspectorTabIndex = 6;
        public int SelectedInspectorTabIndex
        {
            get => _selectedInspectorTabIndex;
            set
            {
                if (SetProperty(ref _selectedInspectorTabIndex, value, nameof(SelectedInspectorTabIndex)))
                {
                    OnPropertyChanged(nameof(InspectorTitleText));
                    OnPropertyChanged(nameof(IsOverviewTabActive));
                }
            }
        }

        public bool IsOverviewTabActive => IsHistorySidebarOpen && _selectedInspectorTabIndex == 6;

        private bool _isOverviewPopupOpen;
        /// <summary>顶部概览弹出卡开关。</summary>
        public bool IsOverviewPopupOpen
        {
            get => _isOverviewPopupOpen;
            set => SetProperty(ref _isOverviewPopupOpen, value, nameof(IsOverviewPopupOpen));
        }

        private bool _isHistoryTabOpen;
        /// <summary>对话历史页签是否已按需开启。</summary>
        public bool IsHistoryTabOpen
        {
            get => _isHistoryTabOpen;
            private set => SetProperty(ref _isHistoryTabOpen, value, nameof(IsHistoryTabOpen));
        }

        private bool _isFilesPanelOpen;
        /// <summary>工作区文件面板是否已按需开启。</summary>
        public bool IsFilesPanelOpen
        {
            get => _isFilesPanelOpen;
            private set => SetProperty(ref _isFilesPanelOpen, value, nameof(IsFilesPanelOpen));
        }

        private bool _isTerminalPanelOpen;
        /// <summary>集成终端是否已按需开启（默认关闭，不占用右侧边栏页签）。</summary>
        public bool IsTerminalPanelOpen
        {
            get => _isTerminalPanelOpen;
            private set => SetProperty(ref _isTerminalPanelOpen, value, nameof(IsTerminalPanelOpen));
        }

        private bool _isBrowserPanelOpen;
        /// <summary>内置浏览器是否已按需开启（默认关闭，不占用右侧边栏页签）。</summary>
        public bool IsBrowserPanelOpen
        {
            get => _isBrowserPanelOpen;
            private set => SetProperty(ref _isBrowserPanelOpen, value, nameof(IsBrowserPanelOpen));
        }

        public string InspectorTitleText
        {
            get
            {
                switch (_selectedInspectorTabIndex)
                {
                    case 0: return "任务进度";
                    case 1: return "产物";
                    case 2: return "对话历史";
                    case 3: return "终端";
                    case 4: return "浏览器";
                    case 5: return "文件";
                    case 6: return "概览";
                    default: return "侧边栏";
                }
            }
        }

        public string CurrentPendingRewindItemId
        {
            get
            {
                if (_currentSession != null && _sessionStates.TryGetValue(_currentSession.Id, out var state))
                    return state.PendingRewindItemId ?? string.Empty;
                return string.Empty;
            }
        }

        public bool HasPendingRewind => !string.IsNullOrEmpty(CurrentPendingRewindItemId);

        public string PendingRewindBannerText
        {
            get
            {
                if (_currentSession == null || !_sessionStates.TryGetValue(_currentSession.Id, out var state))
                    return string.Empty;
                if (string.IsNullOrEmpty(state.PendingRewindItemId))
                    return string.Empty;
                var turn = state.PendingRewindTurnNumber > 0 ? state.PendingRewindTurnNumber : 1;
                return $"将从第 #{turn} 轮创建新分支继续（发送后生效，原分支完整保留；取消则不动历史）";
            }
        }

        private bool _isFullAutoApproval;
        public bool IsFullAutoApproval
        {
            get => _isFullAutoApproval;
            private set
            {
                if (SetProperty(ref _isFullAutoApproval, value, nameof(IsFullAutoApproval)))
                {
                    OnPropertyChanged(nameof(ApprovalModeText));
                    OnPropertyChanged(nameof(ApprovalModeToolTip));
                }
            }
        }

        public string ApprovalModeText => IsFullAutoApproval ? "完全授权" : "本次授权";

        public string ApprovalModeToolTip => IsFullAutoApproval
            ? "当前：完全授权（自动放行写入与命令工具）。点击切换为「本次授权」"
            : "当前：本次授权（写入与高危工具弹窗确认）。点击切换为「完全授权」";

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

                SaveActiveSettingUpdate(latest =>
                {
                    latest.ModelId = value;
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

                SaveActiveSettingUpdate(latest =>
                {
                    latest.ReasoningEffort = code;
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
                    return IsSending ? CurrentActivityText : "1 个后台对话正在进行...";
                return $"{RunningSessionCount} 个对话正在同时进行...";
            }
        }

        public string CurrentActivityText
        {
            get
            {
                if (!IsSending)
                    return string.Empty;
                var status = SelectedSession?.RunningStatus;
                return string.IsNullOrWhiteSpace(status) ? "正在处理..." : status;
            }
        }

        public string ActiveSessionStatusText => IsSending ? CurrentActivityText : "就绪";

        public bool HasAvailableUpdate => SettingViewModel.HasAvailableUpdate;
        public string UpdateBadgeText => SettingViewModel.UpdateBadgeText;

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

        private string _currentWorkspaceText = "选择工作区";
        public string CurrentWorkspaceText
        {
            get => _currentWorkspaceText;
            private set => SetProperty(ref _currentWorkspaceText, value, nameof(CurrentWorkspaceText));
        }

        private string _currentWorkspaceToolTip = "为当前对话绑定工作区根目录（工具支持相对路径并自动加载 PORTAL_AGENT.md）";
        public string CurrentWorkspaceToolTip
        {
            get => _currentWorkspaceToolTip;
            private set => SetProperty(ref _currentWorkspaceToolTip, value, nameof(CurrentWorkspaceToolTip));
        }

        public ObservableCollection<PlanStep> CurrentPlanSteps { get; } = new ObservableCollection<PlanStep>();

        public bool HasCurrentPlan => CurrentPlanSteps.Count > 0;

        public string PlanProgressText
        {
            get
            {
                var total = CurrentPlanSteps.Count;
                if (total == 0) return "0/0";
                var completed = CurrentPlanSteps.Count(s => string.Equals(s.Status, "completed", StringComparison.OrdinalIgnoreCase));
                return $"{completed}/{total}";
            }
        }

        public double PlanProgressPercent
        {
            get
            {
                var total = CurrentPlanSteps.Count;
                if (total == 0) return 0;
                var completed = CurrentPlanSteps.Count(s => string.Equals(s.Status, "completed", StringComparison.OrdinalIgnoreCase));
                return completed * 100.0 / total;
            }
        }

        #endregion

        #region Commands

        public ICommand SendMessageCommand { get; }
        public ICommand StopCommand { get; }
        public ICommand OpenSettingCommand { get; }
        public ICommand OpenUpdateSettingsCommand { get; }
        public ICommand CloseSettingCommand { get; }
        public ICommand ClearMessagesCommand { get; }
        public ICommand DeleteSessionCommand { get; }
        public ICommand ToggleSidebarCommand { get; }
        public ICommand SelectWorkspaceCommand { get; }
        public ICommand CompactContextCommand { get; }
        public ICommand PruneContextCommand { get; }
        public ICommand RetryLastCommand { get; }
        public ICommand UndoLastChangesCommand { get; }
        public ICommand ToggleApprovalModeCommand { get; }
        public ICommand ToggleHistorySidebarCommand { get; }
        public ICommand OpenInspectorTabCommand { get; }
        public ICommand CloseInspectorToolTabCommand { get; }
        public ICommand ToggleTerminalPanelCommand { get; }
        public ICommand ToggleOverviewPopupCommand { get; }
        public ICommand OpenWorkspaceFileItemCommand { get; }
        public ICommand NavigateWorkspaceUpCommand { get; }
        public ICommand RefreshWorkspaceFilesCommand { get; }
        public ICommand InsertFilePathToInputCommand { get; }
        public ICommand OpenArtifactFileCommand { get; }
        public ICommand OpenArtifactFolderCommand { get; }
        public ICommand JumpToHistoryNodeCommand { get; }
        public ICommand RewindToHistoryNodeCommand { get; }
        public ICommand CancelRewindCommand { get; }
        public ICommand SwitchBranchCommand { get; }
        public ICommand DeleteBranchCommand { get; }
        public ICommand RemovePendingImageCommand { get; }
        public ICommand ToggleContextPopupCommand { get; }
        public ICommand SelectContextPopupTabCommand { get; }

        public bool CanUndoLastChanges
        {
            get
            {
                return _currentSession != null &&
                       !IsSending &&
                       _sessionStates.TryGetValue(_currentSession.Id, out var state) &&
                       state.LastCheckpoint != null &&
                       state.LastCheckpoint.HasChanges;
            }
        }

        public string UndoLastChangesText
        {
            get
            {
                if (_currentSession != null &&
                    _sessionStates.TryGetValue(_currentSession.Id, out var state) &&
                    state.LastCheckpoint != null &&
                    state.LastCheckpoint.HasChanges)
                {
                    return $"撤销改动 ({state.LastCheckpoint.ChangedFileCount})";
                }
                return "撤销改动";
            }
        }

        private void NotifyUndoStateChanged()
        {
            OnPropertyChanged(nameof(CanUndoLastChanges));
            OnPropertyChanged(nameof(UndoLastChangesText));
            CommandManager.InvalidateRequerySuggested();
        }

        private async Task SendMessageAsync()
        {
            var targetItem = SelectedSession;
            var targetSession = targetItem?.Model;
            if (targetItem == null || targetSession == null)
                return;

            var state = GetOrCreateState(targetSession);
            var hasImages = state.PendingImages.Count > 0;
            if (state.IsRunning || (string.IsNullOrWhiteSpace(InputText) && !hasImages))
                return;

            EnsureItemsLoaded(state);

            var userText = string.IsNullOrWhiteSpace(InputText)
                ? "请分析附带的图片。"
                : InputText.Trim();
            var setting = _settingStore.Load();
            if (string.IsNullOrWhiteSpace(setting.BaseUrl) ||
                string.IsNullOrWhiteSpace(setting.ApiKey) ||
                string.IsNullOrWhiteSpace(setting.ModelId))
            {
                AddMessageToSession(state, AgentMessage.Assistant("请先打开右上角「设置 → 供应商与模型」，填写 API 地址、API Key 并选择模型后保存。"));
                return;
            }

            var llmOptions = setting.ToLlmOptions();
            llmOptions.ApprovalMode = ResolveSessionApprovalMode(targetSession, setting);

            if (!string.IsNullOrWhiteSpace(state.PendingRewindItemId))
            {
                CommitPendingRewind(state);
            }

            var attachedImages = state.PendingImages
                .Select(p => p.Model)
                .Where(m => m != null && !string.IsNullOrWhiteSpace(m.Base64Data))
                .ToList();
            state.PendingImages.Clear();
            if (IsActiveSession(targetSession.Id))
            {
                SyncPendingImagesFromState(state);
            }

            InputText = string.Empty;
            state.DraftInput = string.Empty;

            // 1. 记录用户消息（绑定到发起时的目标会话，切换会话不受影响）
            var userMessage = AgentMessage.User(userText, attachedImages);
            int msgCount;
            lock (targetSession.SyncRoot)
            {
                targetSession.Messages.Add(userMessage);
                msgCount = targetSession.Messages.Count;
            }
            var userVm = new ChatMessageViewModel(userMessage);
            AddDisplayItem(state, userVm);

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

            await RunTurnAsync(targetItem, targetSession, state, llmOptions, userVm.Id);
        }

        private bool CanRetryLast()
        {
            if (_currentSession == null || IsSending || HasPendingRewind)
                return false;

            lock (_currentSession.SyncRoot)
            {
                return _currentSession.Messages.Any(m => m != null && m.Role == AgentRole.User);
            }
        }

        private async Task RetryLastAsync()
        {
            var targetItem = SelectedSession;
            var targetSession = targetItem?.Model;
            if (targetItem == null || targetSession == null)
                return;

            var state = GetOrCreateState(targetSession);
            if (state.IsRunning)
                return;

            var setting = _settingStore.Load();
            if (string.IsNullOrWhiteSpace(setting.BaseUrl) ||
                string.IsNullOrWhiteSpace(setting.ApiKey) ||
                string.IsNullOrWhiteSpace(setting.ModelId))
            {
                AddMessageToSession(state, AgentMessage.Assistant("请先打开右上角「设置 → 供应商与模型」，填写 API 地址、API Key 并选择模型后保存。"));
                return;
            }

            EnsureItemsLoaded(state);

            lock (targetSession.SyncRoot)
            {
                var lastUserIdx = -1;
                for (int i = targetSession.Messages.Count - 1; i >= 0; i--)
                {
                    if (targetSession.Messages[i]?.Role == AgentRole.User)
                    {
                        lastUserIdx = i;
                        break;
                    }
                }
                if (lastUserIdx < 0)
                    return;

                if (lastUserIdx < targetSession.Messages.Count - 1)
                {
                    targetSession.Messages.RemoveRange(lastUserIdx + 1, targetSession.Messages.Count - lastUserIdx - 1);
                }
                targetSession.SummarizedMessageCount = Math.Min(targetSession.SummarizedMessageCount, targetSession.Messages.Count);
                targetSession.LastPromptTokens = 0;
                targetSession.LastCompletionTokens = 0;
            }

            var lastUserVmIdx = -1;
            string retryUserItemId = string.Empty;
            for (int i = state.DisplayItems.Count - 1; i >= 0; i--)
            {
                if (state.DisplayItems[i] is ChatMessageViewModel cm && cm.IsUser)
                {
                    lastUserVmIdx = i;
                    retryUserItemId = cm.Id;
                    break;
                }
            }
            if (lastUserVmIdx >= 0 && lastUserVmIdx < state.DisplayItems.Count - 1)
            {
                state.DisplayItems.RemoveRange(lastUserVmIdx + 1, state.DisplayItems.Count - lastUserVmIdx - 1);
            }

            if (IsActiveSession(targetSession.Id))
            {
                ChatMessages.Clear();
                foreach (var vm in state.DisplayItems)
                    ChatMessages.Add(vm);
                SessionRendered?.Invoke(targetSession.Id, ChatMessages);
                RefreshContextUsage();
            }

            var retryOptions = setting.ToLlmOptions();
            retryOptions.ApprovalMode = ResolveSessionApprovalMode(targetSession, setting);
            await RunTurnAsync(targetItem, targetSession, state, retryOptions, retryUserItemId);
        }

        private async Task RunTurnAsync(
            SessionItemViewModel targetItem,
            ChatSession targetSession,
            SessionRuntimeState state,
            LlmOptions llmOptions,
            string turnUserItemId)
        {
            state.IsRunning = true;
            state.IsExecutingTool = false;
            state.LastCheckpoint = null;
            state.RetryableUserItemId = string.Empty;
            state.TurnStopwatch = Stopwatch.StartNew();
            state.GenerationStopwatch = null;
            state.StreamedOutputChars = 0;
            state.ReportedPromptTokens = 0;
            state.ReportedCompletionTokens = 0;
            state.ReportedCacheReadTokens = 0;
            state.ReportedCacheWriteTokens = 0;
            state.TurnTotalTokensReported = 0;
            state.TurnEstimatedPromptTokens = _agentRunner.ContextManager.EstimateSessionTokens(targetSession);
            if (IsActiveSession(targetSession.Id))
            {
                RetryableItemChanged?.Invoke(targetSession.Id, string.Empty);
            }
            targetItem.IsRunning = true;
            SetSessionRunningStatus(targetItem, "正在连接模型...");
            UpdateRunningIndicators();
            RefreshRunMetrics();
            NotifyUndoStateChanged();

            ThinkingItemViewModel activeThinkingVm = null;
            ChatMessageViewModel activeAssistantVm = null;
            ToolCallItemViewModel activeToolVm = null;
            var isCompleted = false;
            var turnFailedOrStopped = false;
            var checkpoint = new FileCheckpointTracker();

            var progress = new Progress<AgentEvent>(ev =>
            {
                if (isCompleted)
                    return;

                switch (ev.Type)
                {
                    case AgentEventType.ReasoningDelta:
                        if (!string.IsNullOrEmpty(ev.ReasoningDelta))
                        {
                            state.IsExecutingTool = false;
                            if (state.GenerationStopwatch == null)
                                state.GenerationStopwatch = Stopwatch.StartNew();
                            else if (!state.GenerationStopwatch.IsRunning)
                                state.GenerationStopwatch.Start();
                            state.StreamedOutputChars += ev.ReasoningDelta.Length;
                            SetSessionRunningStatus(targetItem, "正在深度思考...");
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
                            state.IsExecutingTool = false;
                            if (state.GenerationStopwatch == null)
                                state.GenerationStopwatch = Stopwatch.StartNew();
                            else if (!state.GenerationStopwatch.IsRunning)
                                state.GenerationStopwatch.Start();
                            state.StreamedOutputChars += ev.TextDelta.Length;
                            SetSessionRunningStatus(targetItem, "正在生成回复...");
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
                        state.IsExecutingTool = true;
                        state.GenerationStopwatch?.Stop();
                        SetSessionRunningStatus(targetItem, $"正在执行工具：{ev.ToolName}");
                        if (IsActiveSession(targetSession.Id))
                        {
                            RefreshRunMetrics();
                        }
                        break;

                    case AgentEventType.ToolOutputDelta:
                        if (activeToolVm != null && !string.IsNullOrEmpty(ev.ToolResult))
                        {
                            activeToolVm.AppendLiveOutput(ev.ToolResult);
                            NotifyDeltaAppended(state.Session.Id, activeToolVm.Id, "toolOutput", ev.ToolResult);
                        }
                        break;

                    case AgentEventType.UsageReported:
                        if (ev.PromptTokens > 0)
                        {
                            state.ReportedPromptTokens += ev.PromptTokens;
                        }
                        if (ev.CompletionTokens > 0)
                        {
                            state.ReportedCompletionTokens += ev.CompletionTokens;
                        }
                        if (ev.CacheReadTokens > 0)
                        {
                            state.ReportedCacheReadTokens += ev.CacheReadTokens;
                        }
                        if (ev.CacheWriteTokens > 0)
                        {
                            state.ReportedCacheWriteTokens += ev.CacheWriteTokens;
                        }
                        if (ev.PromptTokens + ev.CompletionTokens > 0)
                        {
                            state.TurnTotalTokensReported += ev.PromptTokens + ev.CompletionTokens;
                        }
                        if (IsActiveSession(targetSession.Id))
                        {
                            RefreshRunMetrics();
                            RefreshContextUsage();
                        }
                        break;

                    case AgentEventType.ApprovalWaiting:
                        state.IsExecutingTool = true;
                        state.GenerationStopwatch?.Stop();
                        SetSessionRunningStatus(targetItem, $"等待审批确认：{ev.ToolName}");
                        if (IsActiveSession(targetSession.Id))
                        {
                            RefreshRunMetrics();
                        }
                        break;

                    case AgentEventType.ApprovalResolved:
                        SetSessionRunningStatus(targetItem, $"正在执行工具：{ev.ToolName}");
                        break;

                    case AgentEventType.ToolCallCompleted:
                        state.IsExecutingTool = false;
                        SetSessionRunningStatus(targetItem, "正在整合工具结果...");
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
                            RefreshRunMetrics();
                            RefreshContextUsage();
                            RefreshSessionArtifacts();
                        }
                        break;

                    case AgentEventType.PlanUpdated:
                        if (IsActiveSession(targetSession.Id))
                        {
                            var hadPlan = CurrentPlanSteps.Count > 0;
                            ApplyPlanSteps(ev.PlanSteps);
                            if (!hadPlan && CurrentPlanSteps.Count > 0)
                            {
                                SelectedInspectorTabIndex = 0;
                            }
                        }
                        break;

                    case AgentEventType.MaintenanceStatus:
                        if (!string.IsNullOrWhiteSpace(ev.MaintenanceMessage))
                        {
                            SetSessionRunningStatus(targetItem, ev.MaintenanceMessage);
                            if (IsActiveSession(targetSession.Id))
                            {
                                RefreshContextUsage();
                            }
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
                    cts.Token,
                    checkpoint);
            }
            catch (OperationCanceledException)
            {
                turnFailedOrStopped = true;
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
                turnFailedOrStopped = true;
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
                state.IsExecutingTool = false;
                state.TurnStopwatch?.Stop();
                state.GenerationStopwatch?.Stop();
                var totalSec = state.TurnStopwatch != null ? state.TurnStopwatch.Elapsed.TotalSeconds : 0.0;
                var genSec = state.GenerationStopwatch != null ? state.GenerationStopwatch.Elapsed.TotalSeconds : 0.0;
                var outTokens = state.ReportedCompletionTokens > 0
                    ? state.ReportedCompletionTokens
                    : (int)Math.Ceiling(state.StreamedOutputChars * 0.45);
                state.LastTurnDurationSeconds = totalSec;
                state.LastTurnOutputTokens = outTokens;
                state.LastTurnTokensPerSec = (outTokens > 0 && genSec >= 0.15)
                    ? outTokens / genSec
                    : 0.0;
                state.LastTurnCacheHitPercent = (state.ReportedPromptTokens > 0 &&
                                                 (state.ReportedCacheReadTokens > 0 || state.ReportedCacheWriteTokens > 0))
                    ? Math.Min(100.0, state.ReportedCacheReadTokens * 100.0 / state.ReportedPromptTokens)
                    : (double?)null;

                state.LastCheckpoint = checkpoint.HasChanges ? checkpoint : null;
                state.RetryableUserItemId = turnFailedOrStopped && !string.IsNullOrEmpty(turnUserItemId)
                    ? turnUserItemId
                    : string.Empty;
                targetItem.IsRunning = false;
                SetSessionRunningStatus(targetItem, string.Empty);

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
                        activeAssistantVm.DurationSeconds = totalSec;
                        activeAssistantVm.TokensPerSecond = state.LastTurnTokensPerSec;
                        activeAssistantVm.CacheHitPercent = state.LastTurnCacheHitPercent;
                        UpsertDisplayItem(state, activeAssistantVm);
                    }
                }

                lock (targetSession.SyncRoot)
                {
                    if (targetSession.Messages.Count > 0)
                    {
                        var lastMsg = targetSession.Messages[targetSession.Messages.Count - 1];
                        if (lastMsg != null && lastMsg.Role == AgentRole.Assistant)
                        {
                            lastMsg.DurationSeconds = totalSec;
                            lastMsg.TokensPerSecond = state.LastTurnTokensPerSec;
                            lastMsg.CacheHitPercent = state.LastTurnCacheHitPercent;
                        }
                    }
                }

                _sessionStore.Save(targetSession);
                PromoteSession(targetItem);
                targetItem.RefreshMetadata();
                UpdateRunningIndicators();
                RefreshRunMetrics();
                NotifyUndoStateChanged();
                if (IsActiveSession(targetSession.Id))
                {
                    RetryableItemChanged?.Invoke(targetSession.Id, state.RetryableUserItemId);
                    RefreshContextUsage();
                }
            }
        }

        private void UndoLastChanges()
        {
            if (_currentSession == null ||
                !_sessionStates.TryGetValue(_currentSession.Id, out var state) ||
                state.LastCheckpoint == null ||
                !state.LastCheckpoint.HasChanges)
            {
                return;
            }

            var summary = state.LastCheckpoint.UndoAll();
            state.LastCheckpoint = null;
            AddDisplayItem(state, new ChatMessageViewModel(AgentMessage.Assistant(summary)));
            _sessionStore.Save(_currentSession);
            NotifyUndoStateChanged();
        }

        public void InsertDroppedFilePaths(IEnumerable<string> paths)
        {
            if (paths == null)
                return;

            var imagePaths = new List<string>();
            var otherPaths = new List<string>();
            foreach (var raw in paths)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                if (ImageAttachmentHelper.IsSupportedImagePath(raw))
                    imagePaths.Add(raw);
                else
                    otherPaths.Add(raw);
            }

            if (imagePaths.Count > 0)
            {
                TryAddImageFiles(imagePaths);
            }

            if (otherPaths.Count == 0)
                return;

            string workspace = string.Empty;
            if (_currentSession != null)
            {
                lock (_currentSession.SyncRoot)
                {
                    workspace = _currentSession.WorkspacePath;
                }
            }

            var refs = new List<string>();
            foreach (var raw in otherPaths)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;

                var display = raw.Trim();
                if (!string.IsNullOrWhiteSpace(workspace) &&
                    WorkspacePathResolver.IsInsideWorkspace(display, workspace))
                {
                    var root = Path.GetFullPath(workspace)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    var full = Path.GetFullPath(display);
                    if (full.Length > root.Length + 1)
                    {
                        display = full.Substring(root.Length + 1).Replace('\\', '/');
                    }
                }
                refs.Add("@" + display);
            }

            if (refs.Count == 0)
                return;

            var snippet = string.Join(" ", refs) + " ";
            if (string.IsNullOrEmpty(InputText))
            {
                InputText = snippet;
            }
            else if (InputText.EndsWith(" ", StringComparison.Ordinal) || InputText.EndsWith("\n", StringComparison.Ordinal))
            {
                InputText += snippet;
            }
            else
            {
                InputText += " " + snippet;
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

        private void OpenUpdateSettings()
        {
            SettingViewModel.RefreshFromStore();
            SettingViewModel.SelectedSectionIndex = 5;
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

        public int TryAddImageFiles(IEnumerable<string> paths)
        {
            if (paths == null || _currentSession == null)
                return 0;

            var state = GetOrCreateState(_currentSession);
            var added = 0;
            foreach (var path in paths)
            {
                if (state.PendingImages.Count >= MaxPendingImages)
                    break;

                if (!ImageAttachmentHelper.IsSupportedImagePath(path))
                    continue;

                try
                {
                    var attachment = ImageAttachmentHelper.FromFile(path);
                    if (attachment == null)
                        continue;

                    state.PendingImages.Add(new PendingImageViewModel
                    {
                        Model = attachment,
                        Thumbnail = ImageAttachmentHelper.DecodeThumbnail(attachment)
                    });
                    added++;
                }
                catch
                {
                    // 单张损坏或无法读取的图片静默跳过
                }
            }

            if (added > 0)
            {
                SyncPendingImagesFromState(state);
            }
            return added;
        }

        public bool TryAddClipboardImage(BitmapSource source)
        {
            if (source == null || _currentSession == null)
                return false;

            var state = GetOrCreateState(_currentSession);
            if (state.PendingImages.Count >= MaxPendingImages)
                return false;

            try
            {
                var attachment = ImageAttachmentHelper.FromBitmapSource(source);
                if (attachment == null)
                    return false;

                state.PendingImages.Add(new PendingImageViewModel
                {
                    Model = attachment,
                    Thumbnail = ImageAttachmentHelper.DecodeThumbnail(attachment)
                });
                SyncPendingImagesFromState(state);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void RemovePendingImage(PendingImageViewModel image)
        {
            if (image == null || _currentSession == null)
                return;

            var state = GetOrCreateState(_currentSession);
            if (state.PendingImages.Remove(image))
            {
                SyncPendingImagesFromState(state);
            }
        }

        private void SyncPendingImagesFromState(SessionRuntimeState state)
        {
            PendingImages.Clear();
            if (state != null)
            {
                foreach (var img in state.PendingImages)
                    PendingImages.Add(img);
            }
            OnPropertyChanged(nameof(HasPendingImages));
            CommandManager.InvalidateRequerySuggested();
        }

        public void Dispose()
        {
            _metricsTimer.Stop();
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
            return !IsSending && (!string.IsNullOrWhiteSpace(InputText) || HasPendingImages);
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
            if (RunningSessionCount > 0)
            {
                if (!_metricsTimer.IsEnabled)
                    _metricsTimer.Start();
            }
            else if (_metricsTimer.IsEnabled)
            {
                _metricsTimer.Stop();
            }
            RefreshRunMetrics();
            OnPropertyChanged(nameof(CurrentActivityText));
            OnPropertyChanged(nameof(ActiveSessionStatusText));
            OnPropertyChanged(nameof(StatusText));
            CommandManager.InvalidateRequerySuggested();
        }

        private void RefreshRunMetrics()
        {
            if (_currentSession == null || !_sessionStates.TryGetValue(_currentSession.Id, out var state))
            {
                CurrentRunMetricsText = string.Empty;
                return;
            }

            if (state.IsRunning)
            {
                var elapsed = state.TurnStopwatch != null ? state.TurnStopwatch.Elapsed.TotalSeconds : 0.0;
                var durationText = FormatDuration(elapsed);
                var isGenerating = !state.IsExecutingTool &&
                                   state.GenerationStopwatch != null &&
                                   state.GenerationStopwatch.IsRunning;
                var estTokens = state.ReportedCompletionTokens > 0
                    ? state.ReportedCompletionTokens
                    : (int)Math.Ceiling(state.StreamedOutputChars * 0.45);
                var genSec = state.GenerationStopwatch != null ? state.GenerationStopwatch.Elapsed.TotalSeconds : 0.0;
                var speed = (isGenerating && estTokens > 0 && genSec >= 0.25) ? estTokens / genSec : 0.0;

                if (speed > 0.1)
                {
                    CurrentRunMetricsText = $"{speed:0.0} tok/s · 已运行 {durationText}";
                }
                else
                {
                    CurrentRunMetricsText = $"已运行 {durationText}";
                }
            }
            else
            {
                CurrentRunMetricsText = string.Empty;
            }
        }

        private static string FormatDuration(double seconds)
        {
            if (seconds < 0)
                seconds = 0;
            if (seconds < 60.0)
                return $"{seconds:0.0}s";
            var totalSec = (int)Math.Floor(seconds);
            var mins = totalSec / 60;
            var secs = totalSec % 60;
            return $"{mins}m {secs:00}s";
        }

        private void SetSessionRunningStatus(SessionItemViewModel item, string status)
        {
            if (item == null)
                return;

            item.RunningStatus = status ?? string.Empty;
            if (ReferenceEquals(SelectedSession, item))
            {
                OnPropertyChanged(nameof(CurrentActivityText));
                OnPropertyChanged(nameof(ActiveSessionStatusText));
                OnPropertyChanged(nameof(StatusText));
            }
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
                RefreshWorkspaceDisplay();
                RefreshApprovalMode();
                RefreshPlanFromSession(item.Model);
                RefreshHistoryNodes();
                SyncPendingRewindUi(state);
                SyncPendingImagesFromState(state);
                UpdateRunningIndicators();
                RefreshRunMetrics();
                NotifyUndoStateChanged();
                RetryableItemChanged?.Invoke(item.Model.Id, state.RetryableUserItemId);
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
                if (item is ChatMessageViewModel cm && cm.IsUser)
                {
                    RefreshHistoryNodes();
                }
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
            var latest = _settingStore.Load();
            var latestGlobalMode = latest.ApprovalMode ?? string.Empty;
            if (!string.Equals(latestGlobalMode, _lastGlobalApprovalMode, StringComparison.Ordinal))
            {
                _lastGlobalApprovalMode = latestGlobalMode;
                if (_currentSession != null)
                {
                    lock (_currentSession.SyncRoot)
                    {
                        _currentSession.ApprovalMode = string.Empty;
                    }
                    _sessionStore.Save(_currentSession);
                }
            }

            RefreshModel();
            RefreshQuickModels();
            RefreshApprovalMode();
            ApplyActiveModelContextLimit(latest);
        }

        private static ToolApprovalMode ResolveSessionApprovalMode(ChatSession session, AiSetting setting)
        {
            string raw = null;
            if (session != null)
            {
                lock (session.SyncRoot)
                {
                    raw = session.ApprovalMode;
                }
            }
            if (string.IsNullOrWhiteSpace(raw))
            {
                raw = setting?.ApprovalMode;
            }
            ToolApprovalMode mode;
            return Enum.TryParse(raw, true, out mode) ? mode : ToolApprovalMode.AskEveryTime;
        }

        private void RefreshApprovalMode()
        {
            var mode = ResolveSessionApprovalMode(_currentSession, _settingStore.Load());
            IsFullAutoApproval = mode == ToolApprovalMode.FullAuto;
        }

        private void ToggleApprovalMode()
        {
            var nextMode = IsFullAutoApproval
                ? nameof(ToolApprovalMode.AskEveryTime)
                : nameof(ToolApprovalMode.FullAuto);

            if (_currentSession != null)
            {
                lock (_currentSession.SyncRoot)
                {
                    _currentSession.ApprovalMode = nextMode;
                }
                _sessionStore.Save(_currentSession);
                RefreshApprovalMode();
                return;
            }

            SaveActiveSettingUpdate(target =>
            {
                target.ApprovalMode = nextMode;
            });
            SettingViewModel.RefreshFromStore();
        }

        public void TriggerRetryFromMessage(string sessionId)
        {
            if (string.IsNullOrWhiteSpace(sessionId) || !IsActiveSession(sessionId) || !CanRetryLast())
                return;

            var _ = RetryLastAsync();
        }

        public void EditAndResendFromMessage(string sessionId, string itemId)
        {
            StageRewindToUserMessage(sessionId, itemId);
            FocusComposerRequested?.Invoke();
        }

        private void JumpToHistoryNode(HistoryNodeViewModel node)
        {
            if (node == null || string.IsNullOrWhiteSpace(node.ItemId))
                return;

            ScrollToItemRequested?.Invoke(CurrentSessionId, node.ItemId);
        }

        private void RefreshHistoryNodes()
        {
            HistoryNodes.Clear();
            if (_currentSession != null && _sessionStates.TryGetValue(_currentSession.Id, out var state))
            {
                var pendingId = state.PendingRewindItemId ?? string.Empty;
                var turn = 0;
                foreach (var item in state.DisplayItems)
                {
                    if (item is ChatMessageViewModel cm && cm.IsUser)
                    {
                        turn++;
                        var full = cm.Message ?? string.Empty;
                        var singleLine = full
                            .Replace("\r\n", " ")
                            .Replace('\n', ' ')
                            .Replace('\r', ' ')
                            .Trim();
                        var preview = singleLine.Length > 42
                            ? singleLine.Substring(0, 42) + "..."
                            : singleLine;

                        HistoryNodes.Add(new HistoryNodeViewModel
                        {
                            TurnNumber = turn,
                            ItemId = cm.Id,
                            TimeText = cm.SendAt.ToString("HH:mm:ss"),
                            Preview = string.IsNullOrWhiteSpace(preview) ? "（空消息）" : preview,
                            FullText = full,
                            IsPendingRewindTarget = !string.IsNullOrEmpty(pendingId) &&
                                                    string.Equals(cm.Id, pendingId, StringComparison.Ordinal)
                        });
                    }
                }
            }

            OnPropertyChanged(nameof(HasHistoryNodes));
            OnPropertyChanged(nameof(HistoryNodesText));
            RefreshSessionBranches();
            RefreshSessionArtifacts();
            CommandManager.InvalidateRequerySuggested();
        }

        private void RefreshSessionBranches()
        {
            SessionBranches.Clear();
            if (_currentSession != null)
            {
                lock (_currentSession.SyncRoot)
                {
                    if (_currentSession.Branches != null && _currentSession.Branches.Count > 1)
                    {
                        var activeId = _currentSession.ActiveBranchId ?? string.Empty;
                        foreach (var b in _currentSession.Branches)
                        {
                            if (b == null)
                                continue;

                            var isActive = string.Equals(b.Id, activeId, StringComparison.Ordinal);
                            var msgs = isActive ? _currentSession.Messages : b.Messages;
                            var turns = msgs != null
                                ? msgs.Count(m => m != null && m.Role == AgentRole.User)
                                : 0;

                            SessionBranches.Add(new BranchItemViewModel
                            {
                                Id = b.Id,
                                Name = string.IsNullOrWhiteSpace(b.Name) ? "分支" : b.Name,
                                ForkTurnNumber = b.ForkTurnNumber,
                                TurnCount = turns,
                                IsActive = isActive,
                                CanDelete = _currentSession.Branches.Count > 1 && !isActive
                            });
                        }
                    }
                }
            }

            OnPropertyChanged(nameof(HasMultipleBranches));
            CommandManager.InvalidateRequerySuggested();
        }

        private void SwitchBranch(BranchItemViewModel branch)
        {
            if (branch == null || _currentSession == null || IsSending)
                return;

            if (!_sessionStates.TryGetValue(_currentSession.Id, out var state) || state.IsRunning)
                return;

            if (!string.IsNullOrEmpty(state.PendingRewindItemId))
            {
                CancelPendingRewind(_currentSession.Id);
            }

            bool switched;
            lock (_currentSession.SyncRoot)
            {
                switched = _currentSession.SwitchToBranch(branch.Id);
            }
            if (!switched)
                return;

            state.IsItemsLoaded = false;
            EnsureItemsLoaded(state);
            state.LastCheckpoint = null;
            state.RetryableUserItemId = string.Empty;

            _sessionStore.Save(_currentSession);
            SelectedSession?.RefreshMetadata();

            ChatMessages.Clear();
            foreach (var vm in state.DisplayItems)
            {
                ChatMessages.Add(vm);
            }
            SessionRendered?.Invoke(_currentSession.Id, ChatMessages);
            RetryableItemChanged?.Invoke(_currentSession.Id, string.Empty);
            RefreshPlanFromSession(_currentSession);
            RefreshHistoryNodes();
            RefreshContextUsage();
            NotifyUndoStateChanged();
        }

        private void DeleteBranch(BranchItemViewModel branch)
        {
            if (branch == null || _currentSession == null || IsSending)
                return;

            if (!_sessionStates.TryGetValue(_currentSession.Id, out var state) || state.IsRunning)
                return;

            bool deleted;
            bool wasActive;
            lock (_currentSession.SyncRoot)
            {
                wasActive = string.Equals(_currentSession.ActiveBranchId, branch.Id, StringComparison.Ordinal);
                deleted = _currentSession.DeleteBranch(branch.Id);
            }
            if (!deleted)
                return;

            _sessionStore.Save(_currentSession);

            if (wasActive)
            {
                state.IsItemsLoaded = false;
                EnsureItemsLoaded(state);
                ChatMessages.Clear();
                foreach (var vm in state.DisplayItems)
                {
                    ChatMessages.Add(vm);
                }
                SessionRendered?.Invoke(_currentSession.Id, ChatMessages);
                RefreshPlanFromSession(_currentSession);
                RefreshContextUsage();
            }

            RefreshHistoryNodes();
        }

        private void ToggleOverviewPopup()
        {
            if (!IsOverviewPopupOpen)
            {
                RefreshSessionArtifacts();
            }
            IsOverviewPopupOpen = !IsOverviewPopupOpen;
        }

        private void OpenInspectorTab(object parameter)
        {
            var idx = 6;
            if (parameter is int i)
                idx = i;
            else if (parameter != null && int.TryParse(parameter.ToString(), out var parsed))
                idx = parsed;

            if (idx < 0 || idx > 6)
                idx = 6;

            // 概览卡片常驻显示，不随点击工具项自动关闭（仅由顶部概览按钮手动开关）
            if (idx == 2)
            {
                IsHistoryTabOpen = true;
            }
            else if (idx == 3)
            {
                IsTerminalPanelOpen = true;
            }
            else if (idx == 4)
            {
                IsBrowserPanelOpen = true;
            }
            else if (idx == 5)
            {
                IsFilesPanelOpen = true;
                RefreshWorkspaceFiles(GetCurrentWorkspacePath());
            }
            else if (idx == 6)
            {
                RefreshSessionArtifacts();
            }

            SelectedInspectorTabIndex = idx;
            IsHistorySidebarOpen = true;
        }

        private void ToggleTerminalPanel()
        {
            if (IsTerminalPanelOpen && IsHistorySidebarOpen && SelectedInspectorTabIndex == 3)
            {
                CloseInspectorToolTab("3");
            }
            else
            {
                OpenInspectorTab(3);
            }
        }

        private void CloseInspectorToolTab(object parameter)
        {
            if (parameter == null || !int.TryParse(parameter.ToString(), out var idx))
                return;

            if (idx == 2)
            {
                IsHistoryTabOpen = false;
                if (SelectedInspectorTabIndex == 2)
                    SelectedInspectorTabIndex = 6;
            }
            else if (idx == 3)
            {
                IsTerminalPanelOpen = false;
                if (SelectedInspectorTabIndex == 3)
                    SelectedInspectorTabIndex = 6;
                TerminalPanelClosed?.Invoke();
            }
            else if (idx == 4)
            {
                IsBrowserPanelOpen = false;
                if (SelectedInspectorTabIndex == 4)
                    SelectedInspectorTabIndex = 6;
            }
            else if (idx == 5)
            {
                IsFilesPanelOpen = false;
                if (SelectedInspectorTabIndex == 5)
                    SelectedInspectorTabIndex = 6;
            }
        }

        private void RefreshWorkspaceFiles(string targetDir)
        {
            WorkspaceFiles.Clear();
            var dir = !string.IsNullOrWhiteSpace(targetDir) ? targetDir : GetCurrentWorkspacePath();
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                CurrentBrowseDirectory = string.Empty;
                OnPropertyChanged(nameof(HasWorkspaceFiles));
                return;
            }

            CurrentBrowseDirectory = dir;
            try
            {
                var ignoredDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    ".git", "node_modules", "bin", "obj", ".vs", ".idea", "__pycache__"
                };

                foreach (var sub in Directory.GetDirectories(dir).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                {
                    var name = Path.GetFileName(sub);
                    if (string.IsNullOrWhiteSpace(name) || ignoredDirs.Contains(name))
                        continue;

                    WorkspaceFiles.Add(new WorkspaceFileItemViewModel
                    {
                        Name = name,
                        FullPath = sub,
                        IsDirectory = true,
                        SizeText = string.Empty
                    });
                }

                foreach (var file in Directory.GetFiles(dir).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                {
                    var info = new FileInfo(file);
                    WorkspaceFiles.Add(new WorkspaceFileItemViewModel
                    {
                        Name = info.Name,
                        FullPath = info.FullName,
                        IsDirectory = false,
                        SizeText = FormatByteSize(info.Length)
                    });
                }
            }
            catch
            {
                // 忽略无权限目录读取异常
            }

            OnPropertyChanged(nameof(HasWorkspaceFiles));
        }

        private bool CanNavigateWorkspaceUp()
        {
            if (string.IsNullOrWhiteSpace(_currentBrowseDirectory))
                return false;
            var root = GetCurrentWorkspacePath();
            if (!string.IsNullOrWhiteSpace(root) &&
                string.Equals(_currentBrowseDirectory.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return Directory.GetParent(_currentBrowseDirectory) != null;
        }

        private void NavigateWorkspaceUp()
        {
            if (string.IsNullOrWhiteSpace(_currentBrowseDirectory))
                return;
            var parent = Directory.GetParent(_currentBrowseDirectory);
            if (parent != null && parent.Exists)
            {
                RefreshWorkspaceFiles(parent.FullName);
            }
        }

        private void OpenWorkspaceFileItem(WorkspaceFileItemViewModel item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.FullPath))
                return;

            if (item.IsDirectory && Directory.Exists(item.FullPath))
            {
                RefreshWorkspaceFiles(item.FullPath);
                return;
            }

            if (File.Exists(item.FullPath))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(item.FullPath) { UseShellExecute = true });
                }
                catch
                {
                    // 忽略打开文件失败
                }
            }
        }

        private void InsertFilePathToInput(WorkspaceFileItemViewModel item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.FullPath))
                return;

            var token = $"`{item.FullPath}`";
            if (string.IsNullOrWhiteSpace(InputText))
            {
                InputText = token + " ";
            }
            else
            {
                InputText = InputText.TrimEnd() + " " + token + " ";
            }
            FocusComposerRequested?.Invoke();
        }

        private void RefreshSessionArtifacts()
        {
            SessionArtifacts.Clear();
            if (_currentSession != null && _sessionStates.TryGetValue(_currentSession.Id, out var state))
            {
                var map = new Dictionary<string, ArtifactItemViewModel>(StringComparer.OrdinalIgnoreCase);
                var order = new List<string>();
                string workspacePath;
                lock (_currentSession.SyncRoot)
                {
                    workspacePath = _currentSession.WorkspacePath;
                }

                foreach (var item in state.DisplayItems)
                {
                    var tool = item as ToolCallItemViewModel;
                    if (tool == null || string.IsNullOrWhiteSpace(tool.ToolName))
                        continue;

                    var extracted = TryExtractArtifact(tool, workspacePath);
                    if (extracted == null)
                        continue;

                    if (!map.ContainsKey(extracted.Key))
                    {
                        order.Add(extracted.Key);
                    }
                    map[extracted.Key] = extracted;
                }

                for (var i = order.Count - 1; i >= 0; i--)
                {
                    SessionArtifacts.Add(map[order[i]]);
                }
            }
            OnPropertyChanged(nameof(HasSessionArtifacts));
            OnPropertyChanged(nameof(ArtifactsCountText));
        }

        private static ArtifactItemViewModel TryExtractArtifact(ToolCallItemViewModel tool, string workspacePath)
        {
            var name = tool.ToolName.Trim().ToLowerInvariant();
            var argsJson = tool.ArgumentsJson ?? string.Empty;
            var resultText = tool.Result ?? string.Empty;
            var timeText = tool.SendAt.ToString("HH:mm:ss");

            if (name == "write_file" || name == "edit_file")
            {
                var rawPath = TryReadJsonString(argsJson, "path");
                if (string.IsNullOrWhiteSpace(rawPath))
                    return null;

                var fullPath = rawPath;
                if (!Path.IsPathRooted(fullPath) && !string.IsNullOrWhiteSpace(workspacePath))
                {
                    try { fullPath = Path.GetFullPath(Path.Combine(workspacePath, rawPath)); } catch { }
                }
                return new ArtifactItemViewModel
                {
                    Key = "file:" + fullPath,
                    Title = Path.GetFileName(fullPath),
                    KindLabel = name == "write_file" ? "写入文件" : "编辑文件",
                    FilePath = fullPath,
                    Subtitle = fullPath,
                    TimeText = timeText
                };
            }

            if (name == "tia_export_block_sd" || name == "tia_export_scl_source" || name == "tia_export_block")
            {
                var exportedPath = TryReadJsonString(resultText, "s7dclPath");
                if (string.IsNullOrWhiteSpace(exportedPath))
                    exportedPath = TryReadJsonString(resultText, "exportPath");
                var blockName = TryReadJsonString(argsJson, "block_name");
                if (string.IsNullOrWhiteSpace(exportedPath) && string.IsNullOrWhiteSpace(blockName))
                    return null;

                return new ArtifactItemViewModel
                {
                    Key = "export:" + (!string.IsNullOrWhiteSpace(exportedPath) ? exportedPath : blockName),
                    Title = !string.IsNullOrWhiteSpace(exportedPath) ? Path.GetFileName(exportedPath) : blockName,
                    KindLabel = "PLC 导出",
                    FilePath = exportedPath ?? string.Empty,
                    Subtitle = !string.IsNullOrWhiteSpace(exportedPath) ? exportedPath : ("程序块：" + blockName),
                    TimeText = timeText
                };
            }

            if (name == "tia_import_block_sd" || name == "tia_import_scl_source" || name == "tia_import_block")
            {
                var block = TryReadJsonString(resultText, "targetBlockName");
                if (string.IsNullOrWhiteSpace(block))
                    block = TryReadJsonString(resultText, "fileName");
                if (string.IsNullOrWhiteSpace(block))
                    block = TryReadJsonString(argsJson, "block_name");
                if (string.IsNullOrWhiteSpace(block))
                    block = TryReadJsonString(argsJson, "source_name");
                if (string.IsNullOrWhiteSpace(block))
                    block = Path.GetFileNameWithoutExtension(TryReadJsonString(argsJson, "xml_path") ?? TryReadJsonString(argsJson, "s7dcl_path") ?? string.Empty);
                if (string.IsNullOrWhiteSpace(block))
                    return null;

                var plc = TryReadJsonString(resultText, "plc");
                return new ArtifactItemViewModel
                {
                    Key = "plcblock:" + plc + ":" + block,
                    Title = block,
                    KindLabel = name == "tia_import_block_sd" ? "LAD/SD 块" : (name == "tia_import_scl_source" ? "SCL 块" : "XML 块"),
                    FilePath = TryReadJsonString(argsJson, "s7dcl_path") ?? TryReadJsonString(argsJson, "scl_path") ?? TryReadJsonString(argsJson, "xml_path") ?? string.Empty,
                    Subtitle = string.IsNullOrWhiteSpace(plc) ? "已写入 TIA 项目" : $"已写入 {plc}",
                    TimeText = timeText
                };
            }

            return null;
        }

        private static string TryReadJsonString(string json, string propertyName)
        {
            if (string.IsNullOrWhiteSpace(json))
                return string.Empty;
            try
            {
                var trimmed = json.Trim();
                if (!trimmed.StartsWith("{", StringComparison.Ordinal))
                    return string.Empty;
                var obj = Newtonsoft.Json.Linq.JObject.Parse(trimmed);
                return (string)obj[propertyName] ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private void OpenArtifactFile(ArtifactItemViewModel item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.FilePath))
                return;
            try
            {
                if (File.Exists(item.FilePath) || Directory.Exists(item.FilePath))
                {
                    Process.Start(new ProcessStartInfo(item.FilePath) { UseShellExecute = true });
                }
            }
            catch
            {
                // 忽略打开文件失败
            }
        }

        private void OpenArtifactFolder(ArtifactItemViewModel item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.FilePath))
                return;
            try
            {
                if (File.Exists(item.FilePath))
                {
                    Process.Start("explorer.exe", $"/select,\"{item.FilePath}\"");
                }
                else if (Directory.Exists(item.FilePath))
                {
                    Process.Start(new ProcessStartInfo(item.FilePath) { UseShellExecute = true });
                }
            }
            catch
            {
                // 忽略打开目录失败
            }
        }

        private void SyncPendingRewindUi(SessionRuntimeState state)
        {
            if (state == null || !IsActiveSession(state.Session.Id))
                return;

            var pendingId = state.PendingRewindItemId ?? string.Empty;
            foreach (var node in HistoryNodes)
            {
                node.IsPendingRewindTarget = !string.IsNullOrEmpty(pendingId) &&
                                             string.Equals(node.ItemId, pendingId, StringComparison.Ordinal);
            }

            OnPropertyChanged(nameof(CurrentPendingRewindItemId));
            OnPropertyChanged(nameof(HasPendingRewind));
            OnPropertyChanged(nameof(PendingRewindBannerText));
            CommandManager.InvalidateRequerySuggested();
            PendingRewindChanged?.Invoke(state.Session.Id, pendingId);
        }

        public void RewindToUserMessage(string sessionId, string itemId)
        {
            StageRewindToUserMessage(sessionId, itemId);
        }

        public void StageRewindToUserMessage(string sessionId, string itemId)
        {
            if (string.IsNullOrWhiteSpace(sessionId) ||
                string.IsNullOrWhiteSpace(itemId) ||
                !IsActiveSession(sessionId))
            {
                return;
            }

            if (!_sessionStates.TryGetValue(sessionId, out var state) || state.IsRunning)
                return;

            EnsureItemsLoaded(state);

            var turnNumber = 0;
            ChatMessageViewModel targetVm = null;
            for (int i = 0; i < state.DisplayItems.Count; i++)
            {
                if (state.DisplayItems[i] is ChatMessageViewModel cm && cm.IsUser)
                {
                    turnNumber++;
                    if (string.Equals(cm.Id, itemId, StringComparison.Ordinal))
                    {
                        targetVm = cm;
                        break;
                    }
                }
            }
            if (targetVm == null)
                return;

            if (string.IsNullOrEmpty(state.PendingRewindItemId))
            {
                state.DraftBeforeRewind = InputText ?? string.Empty;
            }

            state.PendingRewindItemId = itemId;
            state.PendingRewindTurnNumber = turnNumber;
            InputText = targetVm.Message ?? string.Empty;

            SyncPendingRewindUi(state);
            ScrollToItemRequested?.Invoke(state.Session.Id, itemId);
            FocusComposerRequested?.Invoke();
        }

        public void CancelPendingRewind(string sessionId = null)
        {
            var targetId = string.IsNullOrWhiteSpace(sessionId) ? CurrentSessionId : sessionId;
            if (string.IsNullOrWhiteSpace(targetId) || !IsActiveSession(targetId))
                return;

            if (!_sessionStates.TryGetValue(targetId, out var state) ||
                string.IsNullOrEmpty(state.PendingRewindItemId))
            {
                return;
            }

            var restoredDraft = state.DraftBeforeRewind ?? string.Empty;
            state.PendingRewindItemId = string.Empty;
            state.PendingRewindTurnNumber = 0;
            state.DraftBeforeRewind = string.Empty;
            InputText = restoredDraft;

            SyncPendingRewindUi(state);
        }

        private void CommitPendingRewind(SessionRuntimeState state)
        {
            if (state == null || string.IsNullOrWhiteSpace(state.PendingRewindItemId))
                return;

            var itemId = state.PendingRewindItemId;
            var forkTurn = state.PendingRewindTurnNumber > 0 ? state.PendingRewindTurnNumber : 1;
            state.PendingRewindItemId = string.Empty;
            state.PendingRewindTurnNumber = 0;
            state.DraftBeforeRewind = string.Empty;

            EnsureItemsLoaded(state);

            var itemIdx = -1;
            for (int i = 0; i < state.DisplayItems.Count; i++)
            {
                if (state.DisplayItems[i] is ChatMessageViewModel cm &&
                    cm.IsUser &&
                    string.Equals(cm.Id, itemId, StringComparison.Ordinal))
                {
                    itemIdx = i;
                    break;
                }
            }

            if (itemIdx < 0)
            {
                SyncPendingRewindUi(state);
                return;
            }

            var targetVm = (ChatMessageViewModel)state.DisplayItems[itemIdx];
            var msgIdx = -1;
            lock (state.Session.SyncRoot)
            {
                for (int i = 0; i < state.Session.Messages.Count; i++)
                {
                    var m = state.Session.Messages[i];
                    if (ReferenceEquals(m, targetVm.Model))
                    {
                        msgIdx = i;
                        break;
                    }
                }
                if (msgIdx < 0 && targetVm.Model != null)
                {
                    for (int i = 0; i < state.Session.Messages.Count; i++)
                    {
                        var m = state.Session.Messages[i];
                        if (m != null &&
                            m.Role == AgentRole.User &&
                            string.Equals(m.Id, targetVm.Model.Id, StringComparison.Ordinal))
                        {
                            msgIdx = i;
                            break;
                        }
                    }
                }
                if (msgIdx >= 0)
                {
                    // 无损分叉：保留原分支完整时间线与上下文状态，在新分支上以 msgIdx 之前的前缀继续
                    state.Session.ForkBranchAt(msgIdx, forkTurn);
                }
            }

            if (msgIdx < 0)
            {
                SyncPendingRewindUi(state);
                return;
            }

            state.DisplayItems.RemoveRange(itemIdx, state.DisplayItems.Count - itemIdx);
            state.LastCheckpoint = null;
            state.RetryableUserItemId = string.Empty;

            if (IsActiveSession(state.Session.Id))
            {
                RetryableItemChanged?.Invoke(state.Session.Id, string.Empty);
                ChatMessages.Clear();
                foreach (var vm in state.DisplayItems)
                {
                    ChatMessages.Add(vm);
                }
                SessionRendered?.Invoke(state.Session.Id, ChatMessages);
                RefreshPlanFromSession(state.Session);
                RefreshHistoryNodes();
                SyncPendingRewindUi(state);
                NotifyUndoStateChanged();
            }
        }

        private void ApplyActiveModelContextLimit(AiSetting setting)
        {
            if (setting == null)
                return;

            var modelId = setting.ModelId ?? string.Empty;
            var providerReported = 0;
            if (setting.ModelContextLengths != null &&
                !string.IsNullOrWhiteSpace(modelId) &&
                setting.ModelContextLengths.TryGetValue(modelId, out var cached) &&
                cached > 0)
            {
                providerReported = cached;
            }

            bool fromProvider;
            var resolved = ModelContextCatalog.ResolveContextLength(modelId, providerReported, out fromProvider);
            _agentRunner.ContextManager.MaxContextTokens = resolved;
            _agentRunner.ContextManager.ReserveOutputTokens = Math.Min(8000, Math.Max(1000, resolved / 8));
            _isContextLimitFromProvider = fromProvider;
            RefreshContextUsage();

            if (!fromProvider &&
                _llmClient != null &&
                !string.IsNullOrWhiteSpace(setting.BaseUrl) &&
                !string.IsNullOrWhiteSpace(setting.ApiKey) &&
                !string.IsNullOrWhiteSpace(modelId))
            {
                var fetchKey = setting.BaseUrl.Trim().TrimEnd('/') + "|" + modelId;
                if (_fetchedContextKeys.Add(fetchKey))
                {
                    var _ = EnsureProviderModelContextsAsync(setting);
                }
            }
        }

        private async Task EnsureProviderModelContextsAsync(AiSetting snapshot)
        {
            try
            {
                var options = snapshot.ToLlmOptions();
                var infos = await _llmClient.GetModelInfosAsync(options);
                if (infos == null || infos.Length == 0)
                    return;

                var latest = _settingStore.Load();
                var dict = latest.ModelContextLengths != null
                    ? new Dictionary<string, int>(latest.ModelContextLengths, StringComparer.Ordinal)
                    : new Dictionary<string, int>(StringComparer.Ordinal);

                var changed = false;
                foreach (var info in infos)
                {
                    if (info.ContextLength <= 0)
                        continue;

                    if (!dict.TryGetValue(info.Id, out var prev) || prev != info.ContextLength)
                    {
                        dict[info.Id] = info.ContextLength;
                        changed = true;
                    }
                }

                if (!changed)
                    return;

                SaveActiveSettingUpdate(target =>
                {
                    target.ModelContextLengths = dict;
                });
            }
            catch
            {
                // 供应商不支持 /models 元数据或网络暂不可用时，保留回退值静默忽略
            }
        }

        private void SaveActiveSettingUpdate(Action<AiSetting> mutator)
        {
            var latest = _settingStore.Load();
            mutator(latest);

            if (latest.Providers != null && latest.Providers.Count > 0)
            {
                var activeProfile = latest.Providers.FirstOrDefault(p =>
                    !string.IsNullOrWhiteSpace(latest.ActiveProviderId) &&
                    string.Equals(p.Id, latest.ActiveProviderId, StringComparison.Ordinal))
                    ?? latest.Providers[0];

                activeProfile.BaseUrl = latest.BaseUrl;
                activeProfile.ApiKey = latest.ApiKey;
                activeProfile.ModelId = latest.ModelId;
                activeProfile.SelectedModels = latest.SelectedModels;
                activeProfile.ModelContextLengths = latest.ModelContextLengths;
                activeProfile.ReasoningEffort = latest.ReasoningEffort;
            }

            if (latest.TimeOutSeconds <= 0)
                latest.TimeOutSeconds = 120;

            _settingStore.Save(latest);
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

        private static string FormatTokenLimit(int tokens)
        {
            if (tokens >= 1000000)
            {
                var m = tokens / 1000000.0;
                return Math.Abs(m - Math.Round(m)) < 0.05 ? $"{Math.Round(m)}M" : $"{m:0.0}M";
            }
            if (tokens >= 1000)
            {
                return $"{Math.Round(tokens / 1000.0)}k";
            }
            return tokens.ToString();
        }

        private void ToggleContextPopup()
        {
            if (!IsContextPopupOpen)
            {
                RefreshContextUsage();
            }
            IsContextPopupOpen = !IsContextPopupOpen;
        }

        private void SelectContextPopupTab(object parameter)
        {
            if (parameter == null)
                return;

            if (int.TryParse(parameter.ToString(), out var tabIndex))
            {
                ContextPopupTabIndex = tabIndex == 1 ? 1 : 0;
            }
        }

        private static Geometry BuildRingArcGeometry(double percent)
        {
            var clamped = Math.Max(0.0, Math.Min(100.0, percent));
            if (clamped <= 0.1)
                return Geometry.Empty;

            const double cx = 9.0;
            const double cy = 9.0;
            const double r = 7.0;

            if (clamped >= 99.9)
            {
                var full = new EllipseGeometry(new Point(cx, cy), r, r);
                full.Freeze();
                return full;
            }

            var angleRad = (clamped / 100.0 * 360.0 - 90.0) * Math.PI / 180.0;
            var start = new Point(cx, cy - r);
            var end = new Point(cx + r * Math.Cos(angleRad), cy + r * Math.Sin(angleRad));
            var isLargeArc = clamped > 50.0;

            var figure = new PathFigure
            {
                StartPoint = start,
                IsClosed = false,
                IsFilled = false
            };
            figure.Segments.Add(new ArcSegment(
                end,
                new Size(r, r),
                0.0,
                isLargeArc,
                SweepDirection.Clockwise,
                true));

            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            geometry.Freeze();
            return geometry;
        }

        private void RefreshContextUsage()
        {
            var breakdown = _agentRunner.ContextManager.AnalyzeBreakdown(
                _currentSession,
                _agentRunner.Tools.GetDefinitions(),
                ModelName);
            var maxTokens = Math.Max(1, breakdown.MaxTokens);
            var maxLabel = FormatTokenLimit(maxTokens);
            var reserveTokens = Math.Min(maxTokens, Math.Max(0, breakdown.ReserveTokens));
            var sourceLabel = _isContextLimitFromProvider ? "供应商接口" : "模型默认";

            ContextPopupSourceLabel = sourceLabel;

            var lastPromptTokens = 0;
            var lastCompletionTokens = 0;
            var lastCacheRead = 0;
            var lastCacheWrite = 0;
            var lastReasoning = 0;
            long totalConsumed = 0;
            long totalInput = 0;
            long totalOutput = 0;
            long totalReasoning = 0;
            var hasAssistantReply = false;
            var isStale = false;

            if (_currentSession != null)
            {
                lock (_currentSession.SyncRoot)
                {
                    lastPromptTokens = _currentSession.LastPromptTokens;
                    lastCompletionTokens = _currentSession.LastCompletionTokens;
                    lastCacheRead = _currentSession.LastCacheReadTokens;
                    lastCacheWrite = _currentSession.LastCacheWriteTokens;
                    lastReasoning = _currentSession.LastReasoningTokens;
                    totalConsumed = _currentSession.TotalTokensConsumed;
                    totalInput = _currentSession.TotalInputTokens;
                    totalOutput = _currentSession.TotalOutputTokens;
                    totalReasoning = _currentSession.TotalReasoningTokens;
                    isStale = _currentSession.IsUsageStaleAfterMaintenance;
                    hasAssistantReply = _currentSession.Messages != null &&
                                        _currentSession.Messages.Any(m => m != null && m.Role == AgentRole.Assistant);
                }

                if (totalConsumed <= 0 &&
                    _sessionStates.TryGetValue(_currentSession.Id, out var runtimeState) &&
                    runtimeState.TurnTotalTokensReported > 0)
                {
                    totalConsumed = runtimeState.TurnTotalTokensReported;
                }
            }

            var hasProviderResponse = _currentSession != null &&
                                      (lastPromptTokens > 0 || totalConsumed > 0 || hasAssistantReply);

            var reservePct = reserveTokens * 100.0 / maxTokens;
            WindowReserveLegendText = FormatCompactTokens(reserveTokens);

            if (!hasProviderResponse)
            {
                ContextUsagePercent = 0;
                ContextRingArcGeometry = Geometry.Empty;
                ContextPercentLabel = "null";
                ContextUsageLevel = 0;
                ContextUsageText = "null";
                ContextWindowText = $"null / {maxLabel} tokens";
                ModelUsageSummaryText = "null";
                LastInputTokensText = "null";
                LastOutputTokensText = "null";
                TotalInputTokensText = "null";
                TotalOutputTokensText = "null";
                ContextTotalConsumedText = "null";
                WindowUsedLegendText = "null";
                WindowFreeLegendText = "null";
                WindowUsedGridLength = new GridLength(0, GridUnitType.Star);
                WindowFreeGridLength = new GridLength(Math.Max(0.0, 100.0 - reservePct), GridUnitType.Star);
                WindowReserveGridLength = new GridLength(reservePct, GridUnitType.Star);
                IsUsageStaleAfterMaintenance = false;
                HasCacheTelemetry = false;
                CacheSummaryText = string.Empty;
                HasReasoningTokens = false;
                ReasoningTokensText = string.Empty;
                ContextPopupSummary = $"尚未发起对话请求 · 已加载 {breakdown.ToolCount} 个工具/技能";
                ContextUsageToolTip = $"尚未发起请求（上下文：null · 窗口上限 {maxLabel} tokens）· 点击查看上下文与模型用量";

                ContextBreakdownItems.Clear();
                AddNullBreakdownRow("系统提示与规则");
                AddNullBreakdownRow("工具与技能定义");
                AddNullBreakdownRow("早期压缩摘要");
                AddNullBreakdownRow("用户消息（含图片）");
                AddNullBreakdownRow("助手回复与调用");
                AddNullBreakdownRow("工具返回结果");
                return;
            }

            IsUsageStaleAfterMaintenance = isStale;
            ContextPopupSummary =
                $"已裁剪 {breakdown.PrunedToolCount} 个冗余工具 · 已压缩 {breakdown.CompactionCount} 次 · 活跃 {breakdown.ActiveMessageCount} 条 · 已加载 {breakdown.ToolCount} 个工具/技能";

            var displayTokens = breakdown.UsedTokens;
            var percent = Math.Min(100.0, displayTokens * 100.0 / maxTokens);
            var usedPctClamped = Math.Min(100.0, Math.Max(0.0, displayTokens * 100.0 / maxTokens));
            var freePct = Math.Max(0.0, 100.0 - usedPctClamped - reservePct);

            ContextUsagePercent = percent;
            ContextRingArcGeometry = BuildRingArcGeometry(percent);
            ContextPercentLabel = percent >= 10.0
                ? percent.ToString("0", CultureInfo.InvariantCulture) + "%"
                : (percent > 0.0 ? percent.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "0%");
            ContextUsageLevel = displayTokens >= maxTokens - reserveTokens ? 2 : (percent >= 75.0 ? 1 : 0);

            WindowUsedGridLength = new GridLength(usedPctClamped, GridUnitType.Star);
            WindowFreeGridLength = new GridLength(freePct, GridUnitType.Star);
            WindowReserveGridLength = new GridLength(Math.Min(reservePct, Math.Max(0.0, 100.0 - usedPctClamped)), GridUnitType.Star);
            WindowUsedLegendText = (isStale ? "≈ " : string.Empty) + FormatCompactTokens(displayTokens);
            WindowFreeLegendText = FormatCompactTokens(breakdown.FreeTokens);

            // CacheMeter（Prompt Cache 命中率）
            if (!isStale && lastPromptTokens > 0 && (lastCacheRead > 0 || lastCacheWrite > 0))
            {
                var readShare = Math.Min(100.0, lastCacheRead * 100.0 / lastPromptTokens);
                var writeShare = Math.Min(Math.Max(0.0, 100.0 - readShare), lastCacheWrite * 100.0 / lastPromptTokens);
                var uncachedShare = Math.Max(0.0, 100.0 - readShare - writeShare);
                CacheReadGridLength = new GridLength(readShare, GridUnitType.Star);
                CacheWriteGridLength = new GridLength(writeShare, GridUnitType.Star);
                CacheUncachedGridLength = new GridLength(uncachedShare, GridUnitType.Star);
                CacheSummaryText = lastCacheWrite > 0
                    ? $"命中 {readShare.ToString("0.0", CultureInfo.InvariantCulture)}%（读取 {FormatCompactTokens(lastCacheRead)} · 写入 {FormatCompactTokens(lastCacheWrite)} tokens）"
                    : $"命中 {readShare.ToString("0.0", CultureInfo.InvariantCulture)}%（读取 {FormatCompactTokens(lastCacheRead)} tokens）";
                HasCacheTelemetry = true;
            }
            else
            {
                HasCacheTelemetry = false;
                CacheSummaryText = string.Empty;
            }

            // Reasoning tokens
            if (lastReasoning > 0 || totalReasoning > 0)
            {
                ReasoningTokensText = totalReasoning > 0
                    ? $"本次 {FormatCompactTokens(lastReasoning)} / 累计 {FormatCompactTokens((int)Math.Min(int.MaxValue, totalReasoning))} tokens"
                    : $"本次 {FormatCompactTokens(lastReasoning)} tokens";
                HasReasoningTokens = true;
            }
            else
            {
                HasReasoningTokens = false;
                ReasoningTokensText = string.Empty;
            }

            // 上下文体积（严格使用 B / KB / MB 单位，不与模型 tokens 混淆）
            var totalBytes = Math.Max(0L, breakdown.TotalContextBytes);
            ContextUsageText = FormatByteSize(totalBytes);

            // 上下文窗口容量（当前单次请求窗口占用）
            ContextWindowText = (isStale ? "≈ " : string.Empty) + $"{FormatCompactTokens(displayTokens)} / {maxLabel} tokens";

            // 模型用量（API 真实计费消耗，严格使用 tokens 单位）
            if (!isStale && lastPromptTokens > 0)
            {
                LastInputTokensText = FormatCompactTokens(lastPromptTokens) + " tokens";
                LastOutputTokensText = FormatCompactTokens(lastCompletionTokens) + " tokens";
                ModelUsageSummaryText = $"输入 {FormatCompactTokens(lastPromptTokens)} / 输出 {FormatCompactTokens(lastCompletionTokens)} tokens";
            }
            else if (isStale)
            {
                LastInputTokensText = "待下次请求刷新";
                LastOutputTokensText = "待下次请求刷新";
                ModelUsageSummaryText = "待下次请求刷新";
            }
            else
            {
                LastInputTokensText = "null";
                LastOutputTokensText = "null";
                ModelUsageSummaryText = "null";
            }

            TotalInputTokensText = totalInput > 0 ? FormatTotalTokens(totalInput) : "null";
            TotalOutputTokensText = totalOutput > 0 ? FormatTotalTokens(totalOutput) : "null";
            ContextTotalConsumedText = totalConsumed > 0 ? FormatTotalTokens(totalConsumed) : "null";

            ContextUsageToolTip = $"上下文窗口：{ContextWindowText}（{ContextPercentLabel}）· 体积 {ContextUsageText} · 累计消耗 {ContextTotalConsumedText} · 点击查看详情";

            ContextBreakdownItems.Clear();
            var denomBytes = Math.Max(1L, totalBytes);
            AddByteBreakdownRow("系统提示与规则", breakdown.SystemAndRulesBytes, denomBytes);
            AddByteBreakdownRow("工具与技能定义", breakdown.ToolsBytes, denomBytes);
            AddByteBreakdownRow("早期压缩摘要", breakdown.SummaryBytes, denomBytes);
            AddByteBreakdownRow("用户消息（含图片）", breakdown.UserMessageBytes, denomBytes);
            AddByteBreakdownRow("助手回复与调用", breakdown.AssistantMessageBytes, denomBytes);
            AddByteBreakdownRow("工具返回结果", breakdown.ToolResultBytes, denomBytes);
        }

        private static string FormatByteSize(long bytes)
        {
            if (bytes < 1024)
                return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            if (bytes < 1024L * 1024L)
                return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
        }

        private static string FormatCompactTokens(int tokens)
        {
            if (tokens >= 1000000)
                return (tokens / 1000000.0).ToString("0.00", CultureInfo.InvariantCulture) + "M";
            if (tokens >= 1000)
                return (tokens / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "k";
            return tokens.ToString(CultureInfo.InvariantCulture);
        }

        private static string FormatTotalTokens(long tokens)
        {
            if (tokens >= 1000000)
                return (tokens / 1000000.0).ToString("0.00", CultureInfo.InvariantCulture) + "M tokens";
            if (tokens >= 1000)
                return (tokens / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "k tokens";
            return tokens.ToString(CultureInfo.InvariantCulture) + " tokens";
        }

        private void AddNullBreakdownRow(string label)
        {
            ContextBreakdownItems.Add(new ContextBreakdownItemViewModel
            {
                Label = label,
                TokensText = "null",
                PercentText = "null",
                BarPercent = 0
            });
        }

        private void AddByteBreakdownRow(string label, long bytes, long totalBytes)
        {
            var pct = Math.Min(100.0, bytes * 100.0 / Math.Max(1L, totalBytes));
            ContextBreakdownItems.Add(new ContextBreakdownItemViewModel
            {
                Label = label,
                TokensText = FormatByteSize(bytes),
                PercentText = pct >= 0.1 ? pct.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "0%",
                BarPercent = pct
            });
        }

        private void SelectWorkspace()
        {
            if (_currentSession == null)
                return;

            using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "选择当前对话的工作区根目录";
                dialog.ShowNewFolderButton = true;
                string existing;
                lock (_currentSession.SyncRoot)
                {
                    existing = _currentSession.WorkspacePath;
                }
                if (!string.IsNullOrWhiteSpace(existing) && Directory.Exists(existing))
                {
                    dialog.SelectedPath = existing;
                }

                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK ||
                    string.IsNullOrWhiteSpace(dialog.SelectedPath))
                {
                    return;
                }

                lock (_currentSession.SyncRoot)
                {
                    _currentSession.WorkspacePath = dialog.SelectedPath.Trim();
                }
                _sessionStore.Save(_currentSession);
                RefreshWorkspaceDisplay();
                RefreshContextUsage();
            }
        }

        private void RefreshWorkspaceDisplay()
        {
            if (_currentSession == null)
            {
                CurrentWorkspaceText = "选择工作区";
                CurrentWorkspaceToolTip = "为当前对话绑定工作区根目录";
                return;
            }

            string path;
            lock (_currentSession.SyncRoot)
            {
                path = _currentSession.WorkspacePath;
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                CurrentWorkspaceText = "选择工作区";
                CurrentWorkspaceToolTip = "点击为当前对话绑定工作区根目录（工具支持相对路径并自动加载 PORTAL_AGENT.md）";
            }
            else
            {
                var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                CurrentWorkspaceText = string.IsNullOrWhiteSpace(name) ? path : name;
                CurrentWorkspaceToolTip = $"当前工作区：{path}（点击切换）";
            }
        }

        public string GetCurrentWorkspacePath()
        {
            if (_currentSession == null)
                return string.Empty;

            lock (_currentSession.SyncRoot)
            {
                return _currentSession.WorkspacePath ?? string.Empty;
            }
        }

        public void AppendBrowserReferenceToInput(string title, string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return;

            var label = string.IsNullOrWhiteSpace(title) ? url : title.Trim();
            var link = $"[{label}]({url.Trim()})";
            if (string.IsNullOrWhiteSpace(InputText))
            {
                InputText = "请参考该网页内容：" + link + "\n";
            }
            else
            {
                InputText = InputText.TrimEnd() + "\n" + link + "\n";
            }
            FocusComposerRequested?.Invoke();
        }

        public void AppendTerminalSnippetToInput(string snippet)
        {
            if (string.IsNullOrWhiteSpace(snippet))
                return;

            var block = "```text\n" + snippet.Trim() + "\n```";
            if (string.IsNullOrWhiteSpace(InputText))
            {
                InputText = "请帮我分析以下终端输出：\n" + block + "\n";
            }
            else
            {
                InputText = InputText.TrimEnd() + "\n\n" + block + "\n";
            }
            FocusComposerRequested?.Invoke();
        }

        private void RefreshPlanFromSession(ChatSession session)
        {
            List<PlanStep> snapshot;
            lock (session.SyncRoot)
            {
                snapshot = session.CurrentPlan != null
                    ? session.CurrentPlan.ToList()
                    : new List<PlanStep>();
            }
            ApplyPlanSteps(snapshot);
        }

        private void ApplyPlanSteps(IReadOnlyList<PlanStep> steps)
        {
            CurrentPlanSteps.Clear();
            if (steps != null)
            {
                foreach (var step in steps)
                {
                    if (step != null)
                        CurrentPlanSteps.Add(step);
                }
            }
            OnPropertyChanged(nameof(HasCurrentPlan));
            OnPropertyChanged(nameof(PlanProgressText));
            OnPropertyChanged(nameof(PlanProgressPercent));
        }

        private bool CanPruneCurrentSession()
        {
            if (_currentSession == null || HasPendingRewind)
                return false;
            if (_sessionStates.TryGetValue(_currentSession.Id, out var state) && state.IsRunning)
                return false;
            lock (_currentSession.SyncRoot)
            {
                if (_currentSession.Messages == null || _currentSession.Messages.Count == 0)
                    return false;
                Dictionary<string, string> tagMap;
                _agentRunner.ContextManager.ProjectActiveMessages(_currentSession, true, out tagMap);
                return tagMap.Count > 0;
            }
        }

        private async Task PruneCurrentSessionAsync()
        {
            var targetItem = SelectedSession;
            var targetSession = targetItem?.Model;
            if (targetItem == null || targetSession == null)
                return;

            var state = GetOrCreateState(targetSession);
            if (state.IsRunning)
                return;

            var setting = _settingStore.Load();
            if (string.IsNullOrWhiteSpace(setting.BaseUrl) ||
                string.IsNullOrWhiteSpace(setting.ApiKey) ||
                string.IsNullOrWhiteSpace(setting.ModelId))
            {
                return;
            }

            var llmOptions = setting.ToLlmOptions();
            var cts = new CancellationTokenSource();
            state.SendCts = cts;
            state.IsRunning = true;
            targetItem.IsRunning = true;
            SetSessionRunningStatus(targetItem, "正在智能裁剪冗余工具...");
            UpdateRunningIndicators();

            try
            {
                var prunedCount = await _agentRunner.PruneToolCallsAsync(llmOptions, targetSession, cts.Token);
                var note = prunedCount > 0
                    ? $"[已智能裁剪 {prunedCount} 个冗余工具调用，原始历史已保留]"
                    : "[已完成工具审视：当前全部工具调用仍需保留]";
                AddDisplayItem(state, new ChatMessageViewModel(AgentMessage.Assistant(note)));
                _sessionStore.Save(targetSession);
            }
            catch (OperationCanceledException)
            {
                AddDisplayItem(state, new ChatMessageViewModel(AgentMessage.Assistant("[已取消智能裁剪]")));
            }
            catch (Exception ex)
            {
                AddDisplayItem(state, new ChatMessageViewModel(AgentMessage.Assistant($"[智能裁剪失败：{ex.Message}]")));
            }
            finally
            {
                if (ReferenceEquals(state.SendCts, cts))
                    state.SendCts = null;
                cts.Dispose();
                state.IsRunning = false;
                targetItem.IsRunning = false;
                SetSessionRunningStatus(targetItem, string.Empty);
                UpdateRunningIndicators();
                if (IsActiveSession(targetSession.Id))
                    RefreshContextUsage();
            }
        }

        private bool CanCompactCurrentSession()
        {
            if (_currentSession == null || HasPendingRewind)
                return false;
            if (_sessionStates.TryGetValue(_currentSession.Id, out var state) && state.IsRunning)
                return false;
            return _agentRunner.ContextManager.FindCompactSplitIndex(_currentSession, manual: true) > 0;
        }

        private async Task CompactCurrentSessionAsync()
        {
            var targetItem = SelectedSession;
            var targetSession = targetItem?.Model;
            if (targetItem == null || targetSession == null)
                return;

            var state = GetOrCreateState(targetSession);
            if (state.IsRunning)
                return;

            var setting = _settingStore.Load();
            if (string.IsNullOrWhiteSpace(setting.BaseUrl) ||
                string.IsNullOrWhiteSpace(setting.ApiKey) ||
                string.IsNullOrWhiteSpace(setting.ModelId))
            {
                return;
            }

            var llmOptions = setting.ToLlmOptions();
            var cts = new CancellationTokenSource();
            state.SendCts = cts;
            state.IsRunning = true;
            targetItem.IsRunning = true;
            SetSessionRunningStatus(targetItem, "正在压缩上下文...");
            UpdateRunningIndicators();

            try
            {
                var compacted = await _agentRunner.CompactAsync(llmOptions, targetSession, cts.Token, manual: true);
                if (compacted)
                {
                    int summarizedCount;
                    lock (targetSession.SyncRoot)
                    {
                        summarizedCount = targetSession.SummarizedMessageCount;
                    }
                    AddDisplayItem(
                        state,
                        new ChatMessageViewModel(AgentMessage.Assistant($"[已手动压缩早期上下文，当前已归档 {summarizedCount} 条消息]")));
                    _sessionStore.Save(targetSession);
                }
            }
            catch (OperationCanceledException)
            {
                AddDisplayItem(state, new ChatMessageViewModel(AgentMessage.Assistant("[已取消手动压缩]")));
            }
            catch (Exception ex)
            {
                AddDisplayItem(state, new ChatMessageViewModel(AgentMessage.Assistant($"[手动压缩失败：{ex.Message}]")));
            }
            finally
            {
                if (ReferenceEquals(state.SendCts, cts))
                    state.SendCts = null;
                cts.Dispose();
                state.IsRunning = false;
                targetItem.IsRunning = false;
                SetSessionRunningStatus(targetItem, string.Empty);
                UpdateRunningIndicators();
                if (IsActiveSession(targetSession.Id))
                    RefreshContextUsage();
            }
        }

        #endregion
    }
}
