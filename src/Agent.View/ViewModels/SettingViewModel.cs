using Agent.Core.LLM;
using Agent.Core.Models;
using Agent.Core.Skills;
using Agent.Core.Tools;
using Agent.View.Base;
using Agent.View.Models;
using Agent.View.Services;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace Agent.View.ViewModels
{
    public class ModelOptionViewModel : OnProperty
    {
        public string ModelId { get; set; } = string.Empty;

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value, nameof(IsSelected));
        }
    }

    public class ProviderProfileViewModel : OnProperty
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        private string _name = "新供应商";
        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value, nameof(Name));
        }

        private string _baseUrl = string.Empty;
        public string BaseUrl
        {
            get => _baseUrl;
            set => SetProperty(ref _baseUrl, value, nameof(BaseUrl));
        }

        private string _apiKey = string.Empty;
        public string ApiKey
        {
            get => _apiKey;
            set => SetProperty(ref _apiKey, value, nameof(ApiKey));
        }

        private string _modelId = string.Empty;
        public string ModelId
        {
            get => _modelId;
            set
            {
                if (SetProperty(ref _modelId, value, nameof(ModelId)))
                {
                    OnPropertyChanged(nameof(DisplayModel));
                }
            }
        }

        public List<string> SelectedModels { get; set; } = new List<string>();
        public Dictionary<string, int> ModelContextLengths { get; set; } =
            new Dictionary<string, int>(StringComparer.Ordinal);

        public void NotifyModelsChanged()
        {
            OnPropertyChanged(nameof(DisplayModel));
        }

        private bool _isActive;
        public bool IsActive
        {
            get => _isActive;
            set => SetProperty(ref _isActive, value, nameof(IsActive));
        }

        public string DisplayModel
        {
            get
            {
                if (SelectedModels != null && SelectedModels.Count > 1)
                {
                    return !string.IsNullOrWhiteSpace(ModelId)
                        ? $"{ModelId} (+{SelectedModels.Count - 1})"
                        : $"已选 {SelectedModels.Count} 个模型";
                }
                if (!string.IsNullOrWhiteSpace(ModelId))
                    return ModelId;
                if (SelectedModels != null && SelectedModels.Count == 1)
                    return SelectedModels[0];
                return "未选择模型";
            }
        }

        private string _reasoningEffort = string.Empty;
        public string ReasoningEffort
        {
            get => _reasoningEffort;
            set => SetProperty(ref _reasoningEffort, value, nameof(ReasoningEffort));
        }
    }

    public sealed class ToolItemViewModel : OnProperty
    {
        private readonly Action<ToolItemViewModel> _onToggle;

        public ToolItemViewModel(RegisteredToolInfo info, Action<ToolItemViewModel> onToggle)
        {
            _onToggle = onToggle;
            Name = info.Name;
            Description = info.Description;
            Source = info.Source;
            IsMcp = info.IsMcp;
            RiskLevel = info.RiskLevel;
            _isEnabled = info.IsEnabled;
        }

        public string Name { get; }
        public string Description { get; }
        public string Source { get; }
        public bool IsMcp { get; }
        public ToolRiskLevel RiskLevel { get; }

        public string RiskLabel
        {
            get
            {
                switch (RiskLevel)
                {
                    case ToolRiskLevel.Dangerous: return "高危";
                    case ToolRiskLevel.Write: return "写入";
                    default: return "只读";
                }
            }
        }

        private bool _isEnabled;
        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (SetProperty(ref _isEnabled, value, nameof(IsEnabled)))
                {
                    _onToggle?.Invoke(this);
                }
            }
        }
    }

    public sealed class McpServerItemViewModel : OnProperty
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public bool Enabled { get; set; }
        public bool IsRunning { get; set; }
        public int ToolCount { get; set; }
        public string StatusText { get; set; } = string.Empty;
        public string InstalledVersionText { get; set; } = string.Empty;
        public string Command { get; set; } = string.Empty;
        public string Arguments { get; set; } = string.Empty;
        public string WorkingDir { get; set; } = string.Empty;
        public string UpdateRepo { get; set; } = string.Empty;
        public string AssetPrefix { get; set; } = string.Empty;
        public string ExecutableName { get; set; } = string.Empty;

        public string RunningBadge => IsRunning ? $"运行中 · {ToolCount} 工具" : (Enabled ? "未运行" : "已禁用");
    }

    public sealed class SkillItemViewModel : OnProperty
    {
        private readonly Action<SkillItemViewModel> _onToggle;

        public SkillItemViewModel(AgentSkill skill, Action<SkillItemViewModel> onToggle)
        {
            _onToggle = onToggle;
            Id = skill.Id;
            Name = skill.Name;
            Description = skill.Description;
            Content = skill.Content;
            FilePath = skill.FilePath;
            _isEnabled = skill.IsEnabled;
        }

        public string Id { get; }
        public string Name { get; }
        public string Description { get; }
        public string Content { get; }
        public string FilePath { get; }

        private bool _isEnabled;
        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (SetProperty(ref _isEnabled, value, nameof(IsEnabled)))
                {
                    _onToggle?.Invoke(this);
                }
            }
        }
    }

    public class SettingViewModel : ViewModelBase
    {
        private readonly ILlmClient _llm;
        private readonly AiSettingStore _store;
        private readonly AppUpdateService _updateService;
        private readonly ToolRegistry _toolRegistry;
        private readonly McpManagerService _mcpManager;
        private readonly SkillManager _skillManager;
        private bool _isGetting;
        private bool _isSwitchingProvider;
        private bool _isLoadingMcpForm;
        private bool _isLoadingSkillForm;
        private ToolApprovalMode _approvalMode = ToolApprovalMode.AskEveryTime;
        private UpdateCheckResult _lastUpdateCheck;
        private bool _silentCheckTriggered;

        public SettingViewModel(
            ILlmClient llm,
            AiSettingStore store,
            AppUpdateService updateService,
            ToolRegistry toolRegistry,
            McpManagerService mcpManager,
            SkillManager skillManager)
        {
            _llm = llm ?? throw new ArgumentNullException(nameof(llm));
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _updateService = updateService ?? throw new ArgumentNullException(nameof(updateService));
            _toolRegistry = toolRegistry ?? throw new ArgumentNullException(nameof(toolRegistry));
            _mcpManager = mcpManager ?? throw new ArgumentNullException(nameof(mcpManager));
            _skillManager = skillManager ?? throw new ArgumentNullException(nameof(skillManager));

            GetModelsCommand = new RelayCommand(async () => await GetModelsAsync(), () => !_isGetting);
            SaveCommand = new RelayCommand(Save);
            CancelCommand = new RelayCommand(Cancel);
            BackCommand = new RelayCommand(() => BackRequested?.Invoke(this, EventArgs.Empty));
            AddProviderCommand = new RelayCommand(AddProvider);
            RemoveProviderCommand = new RelayCommand(RemoveProvider, () => SelectedProvider != null && Providers.Count > 1);

            CheckUpdateCommand = new RelayCommand(async () => await CheckForUpdatesAsync(silent: false), () => !IsCheckingUpdate && !IsUpdating);
            UpdateKAgentCommand = new RelayCommand(async () => await UpdateKAgentAsync(), () => CanUpdateKAgent);
            OpenReleasesPageCommand = new RelayCommand(OpenReleasesPage);
            OpenAuthorLinkCommand = new RelayCommand(() => OpenExternalUrl("https://github.com/datastruct1"));
            OpenRepoLinkCommand = new RelayCommand(() => OpenExternalUrl("https://github.com/datastruct1/Kunora"));

            AddMcpServerCommand = new RelayCommand(AddNewMcpServer);
            AddSiemensMcpPresetCommand = new RelayCommand(AddSiemensMcpPreset);
            BrowseMcpCommandCommand = new RelayCommand(BrowseMcpCommand);
            SaveMcpServerCommand = new RelayCommand(async () => await SaveSelectedMcpServerAsync(), () => SelectedMcpServer != null && !IsMcpBusy);
            DeleteMcpServerCommand = new RelayCommand(DeleteSelectedMcpServer, () => SelectedMcpServer != null && !IsMcpBusy);
            ToggleMcpRunCommand = new RelayCommand(async () => await ToggleSelectedMcpRunAsync(), () => SelectedMcpServer != null && !IsMcpBusy);
            ReloadMcpServerCommand = new RelayCommand(async () => await ReloadSelectedMcpServerAsync(), () => SelectedMcpServer != null && !IsMcpBusy);
            UpdateSelectedMcpCommand = new RelayCommand(async () => await UpdateSelectedMcpAsync(), () => CanUpdateSelectedMcp);
            OpenMcpFolderCommand = new RelayCommand(OpenMcpFolder);

            AddSkillCommand = new RelayCommand(AddNewSkill);
            ImportSkillFileCommand = new RelayCommand(ImportSkillFile);
            AddSiemensSkillTemplateCommand = new RelayCommand(AddSiemensSkillTemplate);
            SaveSkillCommand = new RelayCommand(SaveSelectedSkill, () => SelectedSkill != null);
            DeleteSkillCommand = new RelayCommand(DeleteSelectedSkill, () => SelectedSkill != null);
            OpenSkillsFolderCommand = new RelayCommand(OpenSkillsFolder);

            AvaliableModels = new ObservableCollection<string>();
            ModelOptions = new ObservableCollection<ModelOptionViewModel>();
            SelectedModels = new ObservableCollection<string>();
            Providers = new ObservableCollection<ProviderProfileViewModel>();
            FilteredTools = new ObservableCollection<ToolItemViewModel>();
            McpServers = new ObservableCollection<McpServerItemViewModel>();
            Skills = new ObservableCollection<SkillItemViewModel>();

            AppearanceTheme.ThemeChanged += (s, e) => NotifyAppearanceChanged();
            _toolRegistry.ToolsChanged += OnToolsRegistryChanged;
            _mcpManager.StateChanged += OnMcpManagerStateChanged;
            _skillManager.SkillsChanged += OnSkillsManagerChanged;

            RefreshFromStore();
            RefreshVersionInfo();
            RefreshToolsList();
            RefreshMcpServersList();
            RefreshSkillsList();
        }

        public event EventHandler BackRequested;

        public ObservableCollection<ProviderProfileViewModel> Providers { get; }
        public ObservableCollection<ModelOptionViewModel> ModelOptions { get; }
        public ObservableCollection<string> SelectedModels { get; }

        public string SelectedModelsSummary => SelectedModels.Count == 0
            ? "未选择"
            : $"已选 {SelectedModels.Count} 个";

        public bool HasModelOptions => ModelOptions.Count > 0;

        public void RefreshFromStore()
        {
            var setting = _store.Load();
            var savedProviders = setting.Providers;

            if (savedProviders != null && savedProviders.Count > 0)
            {
                Providers.Clear();
                foreach (var p in savedProviders)
                {
                    if (p == null)
                        continue;

                    var id = string.IsNullOrWhiteSpace(p.Id) ? Guid.NewGuid().ToString("N") : p.Id;
                    Providers.Add(new ProviderProfileViewModel
                    {
                        Id = id,
                        Name = string.IsNullOrWhiteSpace(p.Name) ? "未命名供应商" : p.Name,
                        BaseUrl = p.BaseUrl ?? string.Empty,
                        ApiKey = p.ApiKey ?? string.Empty,
                        ModelId = p.ModelId ?? string.Empty,
                        SelectedModels = ResolveSelectedModels(p.SelectedModels, p.ModelId),
                        ModelContextLengths = CopyContextLengths(p.ModelContextLengths),
                        ReasoningEffort = p.ReasoningEffort ?? string.Empty,
                        IsActive = string.Equals(id, setting.ActiveProviderId, StringComparison.Ordinal)
                    });
                }

                if (Providers.Count > 0 && !Providers.Any(p => p.IsActive))
                {
                    Providers[0].IsActive = true;
                }
            }
            else if (Providers.Count == 0)
            {
                var initialSelected = ResolveSelectedModels(setting.SelectedModels, setting.ModelId);
                Providers.Add(new ProviderProfileViewModel
                {
                    Name = "默认供应商",
                    BaseUrl = setting.BaseUrl ?? string.Empty,
                    ApiKey = setting.ApiKey ?? string.Empty,
                    ModelId = setting.ModelId ?? string.Empty,
                    SelectedModels = initialSelected,
                    ModelContextLengths = CopyContextLengths(setting.ModelContextLengths),
                    ReasoningEffort = setting.ReasoningEffort ?? string.Empty,
                    IsActive = true
                });
            }
            else
            {
                var initialSelected = ResolveSelectedModels(setting.SelectedModels, setting.ModelId);
                var active = Providers.FirstOrDefault(p => p.IsActive) ?? Providers[0];
                active.BaseUrl = setting.BaseUrl ?? string.Empty;
                active.ApiKey = setting.ApiKey ?? string.Empty;
                active.ModelId = setting.ModelId ?? string.Empty;
                active.SelectedModels = initialSelected;
                active.ModelContextLengths = CopyContextLengths(setting.ModelContextLengths);
                active.ReasoningEffort = setting.ReasoningEffort ?? string.Empty;
                active.NotifyModelsChanged();
            }

            if (Providers.Count == 0)
            {
                Providers.Add(new ProviderProfileViewModel { Name = "默认供应商", IsActive = true });
            }

            var target = Providers.FirstOrDefault(p => p.IsActive) ?? Providers[0];
            _selectedProvider = null;
            SelectedProvider = target;
            StatusMessage = string.Empty;

            ToolApprovalMode parsedMode;
            _approvalMode = Enum.TryParse(setting.ApprovalMode, true, out parsedMode)
                ? parsedMode
                : ToolApprovalMode.AskEveryTime;
            _updateMirrorUrl = setting.UpdateMirrorUrl ?? string.Empty;
            OnPropertyChanged(nameof(UpdateMirrorUrl));
            NotifyApprovalModeChanged();
            NotifyAppearanceChanged();
            RefreshVersionInfo();
            RefreshToolsList();
            RefreshMcpServersList();
            RefreshSkillsList();
        }

        #region appearance
        public bool IsLightMode
        {
            get => AppearanceTheme.ColorMode == ThemeColorMode.Light;
            set
            {
                if (value && AppearanceTheme.ColorMode != ThemeColorMode.Light)
                {
                    AppearanceTheme.SetAppearance(ThemeColorMode.Light, AppearanceTheme.VisualStyle);
                    NotifyAppearanceChanged();
                }
            }
        }

        public bool IsDarkMode
        {
            get => AppearanceTheme.ColorMode == ThemeColorMode.Dark;
            set
            {
                if (value && AppearanceTheme.ColorMode != ThemeColorMode.Dark)
                {
                    AppearanceTheme.SetAppearance(ThemeColorMode.Dark, AppearanceTheme.VisualStyle);
                    NotifyAppearanceChanged();
                }
            }
        }

        public bool IsSystemMode
        {
            get => AppearanceTheme.ColorMode == ThemeColorMode.System;
            set
            {
                if (value && AppearanceTheme.ColorMode != ThemeColorMode.System)
                {
                    AppearanceTheme.SetAppearance(ThemeColorMode.System, AppearanceTheme.VisualStyle);
                    NotifyAppearanceChanged();
                }
            }
        }

        public bool IsDefaultStyle
        {
            get => AppearanceTheme.VisualStyle == UiVisualStyle.Default;
            set
            {
                if (value && AppearanceTheme.VisualStyle != UiVisualStyle.Default)
                {
                    AppearanceTheme.SetAppearance(AppearanceTheme.ColorMode, UiVisualStyle.Default);
                    NotifyAppearanceChanged();
                }
            }
        }

        public bool IsFluentStyle
        {
            get => AppearanceTheme.VisualStyle == UiVisualStyle.Win11Fluent;
            set
            {
                if (value && AppearanceTheme.VisualStyle != UiVisualStyle.Win11Fluent)
                {
                    AppearanceTheme.SetAppearance(AppearanceTheme.ColorMode, UiVisualStyle.Win11Fluent);
                    NotifyAppearanceChanged();
                }
            }
        }

        public string CurrentAppearanceSummary => AppearanceTheme.GetSummary();

        private void NotifyAppearanceChanged()
        {
            OnPropertyChanged(nameof(IsLightMode));
            OnPropertyChanged(nameof(IsDarkMode));
            OnPropertyChanged(nameof(IsSystemMode));
            OnPropertyChanged(nameof(IsDefaultStyle));
            OnPropertyChanged(nameof(IsFluentStyle));
            OnPropertyChanged(nameof(CurrentAppearanceSummary));
        }
        #endregion

        #region approval policy
        public bool IsAskApprovalMode
        {
            get => _approvalMode == ToolApprovalMode.AskEveryTime;
            set
            {
                if (value)
                {
                    SetApprovalMode(ToolApprovalMode.AskEveryTime);
                }
            }
        }

        public bool IsFullAutoApprovalMode
        {
            get => _approvalMode == ToolApprovalMode.FullAuto;
            set
            {
                if (value)
                {
                    SetApprovalMode(ToolApprovalMode.FullAuto);
                }
            }
        }

        public string CurrentApprovalModeSummary =>
            _approvalMode == ToolApprovalMode.FullAuto
                ? "完全授权（自动放行所有写入与命令工具）"
                : "本次授权（写入与高危操作每次确认）";

        private void SetApprovalMode(ToolApprovalMode mode)
        {
            if (_approvalMode == mode)
                return;

            _approvalMode = mode;
            NotifyApprovalModeChanged();

            var latest = _store.Load();
            latest.ApprovalMode = mode.ToString();
            _store.Save(latest);
        }

        private void NotifyApprovalModeChanged()
        {
            OnPropertyChanged(nameof(IsAskApprovalMode));
            OnPropertyChanged(nameof(IsFullAutoApprovalMode));
            OnPropertyChanged(nameof(CurrentApprovalModeSummary));
        }
        #endregion

        #region tools catalog
        public ObservableCollection<ToolItemViewModel> FilteredTools { get; }

        private string _toolSearchText = string.Empty;
        public string ToolSearchText
        {
            get => _toolSearchText;
            set
            {
                if (SetProperty(ref _toolSearchText, value ?? string.Empty, nameof(ToolSearchText)))
                {
                    RefreshToolsList();
                }
            }
        }

        private string _toolsSummaryText = string.Empty;
        public string ToolsSummaryText
        {
            get => _toolsSummaryText;
            private set => SetProperty(ref _toolsSummaryText, value ?? string.Empty, nameof(ToolsSummaryText));
        }

        private void OnToolsRegistryChanged(object sender, EventArgs e)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null)
                return;
            dispatcher.BeginInvoke(new Action(RefreshToolsList));
        }

        public void RefreshToolsList()
        {
            var all = _toolRegistry.GetAllTools();
            var builtInCount = all.Count(t => !t.IsMcp);
            var mcpCount = all.Count(t => t.IsMcp);
            var enabledCount = all.Count(t => t.IsEnabled);
            ToolsSummaryText = $"共 {all.Count} 个工具（内置 {builtInCount} · MCP {mcpCount} · 已启用 {enabledCount}）";

            var query = (_toolSearchText ?? string.Empty).Trim();
            FilteredTools.Clear();
            foreach (var info in all)
            {
                if (!string.IsNullOrEmpty(query) &&
                    info.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                    info.Description.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                    info.Source.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                FilteredTools.Add(new ToolItemViewModel(info, OnToolItemToggled));
            }
        }

        private void OnToolItemToggled(ToolItemViewModel item)
        {
            if (item == null)
                return;
            _toolRegistry.SetEnabled(item.Name, item.IsEnabled);
            var latest = _store.Load();
            latest.DisabledTools = _toolRegistry.GetDisabledToolNames().ToList();
            _store.Save(latest);
        }
        #endregion

        #region mcp servers
        public ObservableCollection<McpServerItemViewModel> McpServers { get; }

        private McpServerItemViewModel _selectedMcpServer;
        public McpServerItemViewModel SelectedMcpServer
        {
            get => _selectedMcpServer;
            set
            {
                if (SetProperty(ref _selectedMcpServer, value, nameof(SelectedMcpServer)))
                {
                    LoadMcpForm(value);
                    OnPropertyChanged(nameof(HasSelectedMcpServer));
                    OnPropertyChanged(nameof(McpToggleRunButtonText));
                    OnPropertyChanged(nameof(CanUpdateSelectedMcp));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public bool HasSelectedMcpServer => SelectedMcpServer != null;
        public string McpToggleRunButtonText => SelectedMcpServer != null && SelectedMcpServer.IsRunning ? "停止服务" : "启动服务";
        public bool CanUpdateSelectedMcp => !IsMcpBusy && SelectedMcpServer != null && !string.IsNullOrWhiteSpace(McpUpdateRepo);

        private string _mcpName = string.Empty;
        public string McpName
        {
            get => _mcpName;
            set => SetProperty(ref _mcpName, value ?? string.Empty, nameof(McpName));
        }

        private string _mcpDescription = string.Empty;
        public string McpDescription
        {
            get => _mcpDescription;
            set => SetProperty(ref _mcpDescription, value ?? string.Empty, nameof(McpDescription));
        }

        private bool _mcpEnabled = true;
        public bool McpEnabled
        {
            get => _mcpEnabled;
            set => SetProperty(ref _mcpEnabled, value, nameof(McpEnabled));
        }

        private string _mcpCommand = string.Empty;
        public string McpCommand
        {
            get => _mcpCommand;
            set => SetProperty(ref _mcpCommand, value ?? string.Empty, nameof(McpCommand));
        }

        private string _mcpArguments = string.Empty;
        public string McpArguments
        {
            get => _mcpArguments;
            set => SetProperty(ref _mcpArguments, value ?? string.Empty, nameof(McpArguments));
        }

        private string _mcpWorkingDir = string.Empty;
        public string McpWorkingDir
        {
            get => _mcpWorkingDir;
            set => SetProperty(ref _mcpWorkingDir, value ?? string.Empty, nameof(McpWorkingDir));
        }

        private string _mcpUpdateRepo = string.Empty;
        public string McpUpdateRepo
        {
            get => _mcpUpdateRepo;
            set
            {
                if (SetProperty(ref _mcpUpdateRepo, value ?? string.Empty, nameof(McpUpdateRepo)))
                {
                    OnPropertyChanged(nameof(CanUpdateSelectedMcp));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        private string _mcpAssetPrefix = string.Empty;
        public string McpAssetPrefix
        {
            get => _mcpAssetPrefix;
            set => SetProperty(ref _mcpAssetPrefix, value ?? string.Empty, nameof(McpAssetPrefix));
        }

        private string _mcpExecutableName = string.Empty;
        public string McpExecutableName
        {
            get => _mcpExecutableName;
            set => SetProperty(ref _mcpExecutableName, value ?? string.Empty, nameof(McpExecutableName));
        }

        private bool _isMcpBusy;
        public bool IsMcpBusy
        {
            get => _isMcpBusy;
            private set
            {
                if (SetProperty(ref _isMcpBusy, value, nameof(IsMcpBusy)))
                {
                    OnPropertyChanged(nameof(CanUpdateSelectedMcp));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        private double _mcpUpdateProgressPercent;
        public double McpUpdateProgressPercent
        {
            get => _mcpUpdateProgressPercent;
            private set => SetProperty(ref _mcpUpdateProgressPercent, value, nameof(McpUpdateProgressPercent));
        }

        private string _mcpStatusMessage = "支持添加任意标准 stdio MCP 服务；各 MCP 的更新独立于 Kunora 本体。";
        public string McpStatusMessage
        {
            get => _mcpStatusMessage;
            private set => SetProperty(ref _mcpStatusMessage, value ?? string.Empty, nameof(McpStatusMessage));
        }

        public ICommand AddMcpServerCommand { get; }
        public ICommand AddSiemensMcpPresetCommand { get; }
        public ICommand BrowseMcpCommandCommand { get; }
        public ICommand SaveMcpServerCommand { get; }
        public ICommand DeleteMcpServerCommand { get; }
        public ICommand ToggleMcpRunCommand { get; }
        public ICommand ReloadMcpServerCommand { get; }
        public ICommand UpdateSelectedMcpCommand { get; }
        public ICommand OpenMcpFolderCommand { get; }

        private void OnMcpManagerStateChanged(object sender, EventArgs e)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null)
                return;
            dispatcher.BeginInvoke(new Action(() => RefreshMcpServersList()));
        }

        public void RefreshMcpServersList(string selectId = null)
        {
            var targetId = selectId ?? SelectedMcpServer?.Id;
            var snapshots = _mcpManager.GetSnapshots();

            McpServers.Clear();
            foreach (var snap in snapshots)
            {
                McpServers.Add(new McpServerItemViewModel
                {
                    Id = snap.Profile.Id,
                    Name = snap.Profile.Name,
                    Description = snap.Profile.Description,
                    Enabled = snap.Profile.Enabled,
                    IsRunning = snap.IsRunning,
                    ToolCount = snap.ToolCount,
                    StatusText = snap.StatusText,
                    InstalledVersionText = snap.InstalledVersionText,
                    Command = snap.Profile.Command,
                    Arguments = snap.Profile.Arguments,
                    WorkingDir = snap.Profile.WorkingDir,
                    UpdateRepo = snap.Profile.UpdateRepo,
                    AssetPrefix = snap.Profile.AssetPrefix,
                    ExecutableName = snap.Profile.ExecutableName
                });
            }

            var next = !string.IsNullOrWhiteSpace(targetId)
                ? McpServers.FirstOrDefault(m => string.Equals(m.Id, targetId, StringComparison.OrdinalIgnoreCase))
                : McpServers.FirstOrDefault();

            if (!_isLoadingMcpForm)
            {
                SelectedMcpServer = next ?? McpServers.FirstOrDefault();
            }
            OnPropertyChanged(nameof(McpToggleRunButtonText));
        }

        private void LoadMcpForm(McpServerItemViewModel item)
        {
            _isLoadingMcpForm = true;
            try
            {
                McpName = item?.Name ?? string.Empty;
                McpDescription = item?.Description ?? string.Empty;
                McpEnabled = item?.Enabled ?? true;
                McpCommand = item?.Command ?? string.Empty;
                McpArguments = item?.Arguments ?? string.Empty;
                McpWorkingDir = item?.WorkingDir ?? string.Empty;
                McpUpdateRepo = item?.UpdateRepo ?? string.Empty;
                McpAssetPrefix = item?.AssetPrefix ?? string.Empty;
                McpExecutableName = item?.ExecutableName ?? string.Empty;
            }
            finally
            {
                _isLoadingMcpForm = false;
            }
        }

        private void AddNewMcpServer()
        {
            var profile = new McpServerProfile
            {
                Name = $"mcp-server-{McpServers.Count + 1}",
                Description = "自定义 stdio MCP 服务",
                Enabled = true
            };
            _mcpManager.SaveProfile(profile);
            RefreshMcpServersList(profile.Id);
            McpStatusMessage = "已新建 MCP 服务项，请填写启动命令（或独立更新仓库）后点击「保存并应用」。";
        }

        private void AddSiemensMcpPreset()
        {
            var existing = McpServers.FirstOrDefault(m =>
                string.Equals(m.Id, "siemens-tia", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.Name, "siemens-tia", StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                SelectedMcpServer = existing;
                McpStatusMessage = "已存在 siemens-tia 配置；可直接点击「独立通道热更新/安装」拉取最新独立开源版。";
                return;
            }

            var preset = McpManagerService.CreateSiemensTiaPreset();
            _mcpManager.SaveProfile(preset);
            RefreshMcpServersList(preset.Id);
            McpStatusMessage = string.IsNullOrWhiteSpace(preset.Command)
                ? "已添加西门子 TIA MCP 预设（独立仓库 datastruct1/Siemens.Tia.McpServer），点击「独立通道热更新/安装」即可免重启在线安装。"
                : "已添加西门子 TIA MCP 预设并关联本地程序，点击「启动服务」即可挂载工具。";
        }

        private void BrowseMcpCommand()
        {
            var dlg = new OpenFileDialog
            {
                Title = "选择 MCP 服务可执行文件",
                Filter = "可执行程序 (*.exe;*.cmd;*.bat)|*.exe;*.cmd;*.bat|所有文件 (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                McpCommand = dlg.FileName;
                if (string.IsNullOrWhiteSpace(McpWorkingDir))
                    McpWorkingDir = Path.GetDirectoryName(dlg.FileName) ?? string.Empty;
                if (string.IsNullOrWhiteSpace(McpExecutableName))
                    McpExecutableName = Path.GetFileName(dlg.FileName);
            }
        }

        private async Task SaveSelectedMcpServerAsync()
        {
            if (SelectedMcpServer == null || IsMcpBusy)
                return;

            var id = SelectedMcpServer.Id;
            var profile = new McpServerProfile
            {
                Id = id,
                Name = string.IsNullOrWhiteSpace(McpName) ? "mcp-server" : McpName.Trim(),
                Description = McpDescription.Trim(),
                Enabled = McpEnabled,
                Command = McpCommand.Trim(),
                Arguments = McpArguments.Trim(),
                WorkingDir = McpWorkingDir.Trim(),
                UpdateRepo = McpUpdateRepo.Trim(),
                AssetPrefix = McpAssetPrefix.Trim(),
                ExecutableName = McpExecutableName.Trim()
            };

            IsMcpBusy = true;
            try
            {
                _mcpManager.SaveProfile(profile);
                if (profile.Enabled && !string.IsNullOrWhiteSpace(profile.Command))
                {
                    McpStatusMessage = $"正在保存并重启「{profile.Name}」...";
                    var outcome = await _mcpManager.StartServerAsync(id);
                    McpStatusMessage = outcome.Item1
                        ? $"已保存并启动「{profile.Name}」，共挂载 {outcome.Item3} 个工具。"
                        : $"已保存配置，但启动失败：{outcome.Item2}";
                }
                else
                {
                    _mcpManager.StopServer(id);
                    McpStatusMessage = $"已保存「{profile.Name}」配置。";
                }
                RefreshMcpServersList(id);
            }
            finally
            {
                IsMcpBusy = false;
            }
        }

        private void DeleteSelectedMcpServer()
        {
            if (SelectedMcpServer == null || IsMcpBusy)
                return;

            var name = SelectedMcpServer.Name;
            _mcpManager.DeleteProfile(SelectedMcpServer.Id);
            RefreshMcpServersList();
            McpStatusMessage = $"已删除 MCP 服务「{name}」并卸载其工具。";
        }

        private async Task ToggleSelectedMcpRunAsync()
        {
            if (SelectedMcpServer == null || IsMcpBusy)
                return;

            var id = SelectedMcpServer.Id;
            var name = SelectedMcpServer.Name;
            IsMcpBusy = true;
            try
            {
                if (SelectedMcpServer.IsRunning)
                {
                    _mcpManager.StopServer(id);
                    McpStatusMessage = $"已停止 MCP 服务「{name}」。";
                }
                else
                {
                    McpStatusMessage = $"正在启动「{name}」...";
                    var outcome = await _mcpManager.StartServerAsync(id);
                    McpStatusMessage = outcome.Item1
                        ? $"「{name}」已启动，共挂载 {outcome.Item3} 个工具。"
                        : $"启动「{name}」失败：{outcome.Item2}";
                }
                RefreshMcpServersList(id);
            }
            finally
            {
                IsMcpBusy = false;
            }
        }

        private async Task ReloadSelectedMcpServerAsync()
        {
            if (SelectedMcpServer == null || IsMcpBusy)
                return;

            var id = SelectedMcpServer.Id;
            var name = SelectedMcpServer.Name;
            IsMcpBusy = true;
            try
            {
                McpStatusMessage = $"正在热重载「{name}」...";
                var outcome = await _mcpManager.StartServerAsync(id);
                McpStatusMessage = outcome.Item1
                    ? $"「{name}」已热重载，共挂载 {outcome.Item3} 个工具。"
                    : $"重载「{name}」失败：{outcome.Item2}";
                RefreshMcpServersList(id);
            }
            finally
            {
                IsMcpBusy = false;
            }
        }

        private async Task UpdateSelectedMcpAsync()
        {
            if (SelectedMcpServer == null || IsMcpBusy)
                return;

            // 先把当前表单中的 UpdateRepo / AssetPrefix 等同步保存
            var id = SelectedMcpServer.Id;
            var profile = _mcpManager.GetProfile(id) ?? new McpServerProfile { Id = id };
            profile.Name = string.IsNullOrWhiteSpace(McpName) ? profile.Name : McpName.Trim();
            profile.Description = McpDescription.Trim();
            profile.Enabled = McpEnabled;
            profile.Command = McpCommand.Trim();
            profile.Arguments = McpArguments.Trim();
            profile.WorkingDir = McpWorkingDir.Trim();
            profile.UpdateRepo = McpUpdateRepo.Trim();
            profile.AssetPrefix = McpAssetPrefix.Trim();
            profile.ExecutableName = McpExecutableName.Trim();
            _mcpManager.SaveProfile(profile);

            IsMcpBusy = true;
            McpUpdateProgressPercent = 0;
            try
            {
                var progress = new Progress<UpdateProgress>(p =>
                {
                    McpUpdateProgressPercent = p.Percent;
                    McpStatusMessage = p.Message;
                });

                var outcome = await _mcpManager.UpdateServerFromChannelAsync(id, UpdateMirrorUrl, progress);
                McpStatusMessage = outcome.Item2;
                RefreshMcpServersList(id);
            }
            finally
            {
                IsMcpBusy = false;
            }
        }

        private void OpenMcpFolder()
        {
            try
            {
                Directory.CreateDirectory(_mcpManager.ManagedMcpRootDirectory);
                Process.Start(new ProcessStartInfo(_mcpManager.ManagedMcpRootDirectory) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                McpStatusMessage = "无法打开 MCP 目录：" + ex.Message;
            }
        }
        #endregion

        #region skills
        public ObservableCollection<SkillItemViewModel> Skills { get; }

        private SkillItemViewModel _selectedSkill;
        public SkillItemViewModel SelectedSkill
        {
            get => _selectedSkill;
            set
            {
                if (SetProperty(ref _selectedSkill, value, nameof(SelectedSkill)))
                {
                    LoadSkillForm(value);
                    OnPropertyChanged(nameof(HasSelectedSkill));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public bool HasSelectedSkill => SelectedSkill != null;

        private string _skillName = string.Empty;
        public string SkillName
        {
            get => _skillName;
            set => SetProperty(ref _skillName, value ?? string.Empty, nameof(SkillName));
        }

        private string _skillDescription = string.Empty;
        public string SkillDescription
        {
            get => _skillDescription;
            set => SetProperty(ref _skillDescription, value ?? string.Empty, nameof(SkillDescription));
        }

        private string _skillContent = string.Empty;
        public string SkillContent
        {
            get => _skillContent;
            set => SetProperty(ref _skillContent, value ?? string.Empty, nameof(SkillContent));
        }

        private bool _skillIsEnabled = true;
        public bool SkillIsEnabled
        {
            get => _skillIsEnabled;
            set => SetProperty(ref _skillIsEnabled, value, nameof(SkillIsEnabled));
        }

        private string _skillsStatusMessage = "启用的技能（Skills）会在每次对话时自动注入系统提示词，赋予通用 Agent 领域规范。";
        public string SkillsStatusMessage
        {
            get => _skillsStatusMessage;
            private set => SetProperty(ref _skillsStatusMessage, value ?? string.Empty, nameof(SkillsStatusMessage));
        }

        public ICommand AddSkillCommand { get; }
        public ICommand ImportSkillFileCommand { get; }
        public ICommand AddSiemensSkillTemplateCommand { get; }
        public ICommand SaveSkillCommand { get; }
        public ICommand DeleteSkillCommand { get; }
        public ICommand OpenSkillsFolderCommand { get; }

        private void OnSkillsManagerChanged(object sender, EventArgs e)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null)
                return;
            dispatcher.BeginInvoke(new Action(() => RefreshSkillsList()));
        }

        public void RefreshSkillsList(string selectId = null)
        {
            var targetId = selectId ?? SelectedSkill?.Id;
            var all = _skillManager.GetAll();
            Skills.Clear();
            foreach (var s in all)
            {
                Skills.Add(new SkillItemViewModel(s, OnSkillItemToggled));
            }

            var next = !string.IsNullOrWhiteSpace(targetId)
                ? Skills.FirstOrDefault(x => string.Equals(x.Id, targetId, StringComparison.OrdinalIgnoreCase))
                : Skills.FirstOrDefault();

            if (!_isLoadingSkillForm)
            {
                SelectedSkill = next ?? Skills.FirstOrDefault();
            }
        }

        private void OnSkillItemToggled(SkillItemViewModel item)
        {
            if (item == null)
                return;
            _skillManager.SetEnabled(item.Id, item.IsEnabled);
            if (SelectedSkill != null && string.Equals(SelectedSkill.Id, item.Id, StringComparison.OrdinalIgnoreCase))
            {
                _skillIsEnabled = item.IsEnabled;
                OnPropertyChanged(nameof(SkillIsEnabled));
            }
            SkillsStatusMessage = item.IsEnabled
                ? $"已启用技能「{item.Name}」，下次发送消息即生效。"
                : $"已禁用技能「{item.Name}」。";
        }

        private void LoadSkillForm(SkillItemViewModel item)
        {
            _isLoadingSkillForm = true;
            try
            {
                SkillName = item?.Name ?? string.Empty;
                SkillDescription = item?.Description ?? string.Empty;
                SkillContent = item?.Content ?? string.Empty;
                SkillIsEnabled = item?.IsEnabled ?? true;
            }
            finally
            {
                _isLoadingSkillForm = false;
            }
        }

        private void AddNewSkill()
        {
            var saved = _skillManager.SaveSkill(new AgentSkill
            {
                Name = $"自定义技能 {Skills.Count + 1}",
                Description = "描述该技能适用的场景与约束",
                Content = "在这里填写领域规范、代码约定或工作流步骤（支持 Markdown）。",
                IsEnabled = true
            });
            RefreshSkillsList(saved.Id);
            SkillsStatusMessage = $"已创建技能「{saved.Name}」。";
        }

        private void AddSiemensSkillTemplate()
        {
            var saved = _skillManager.SaveSkill(SkillManager.CreateSiemensTiaTemplateSkill(enabled: true));
            RefreshSkillsList(saved.Id);
            SkillsStatusMessage = $"已导入并启用「{saved.Name}」（含 SCL / SIMATIC SD .s7dcl 与 S7-1200/1500 避坑铁律）。";
        }

        private void ImportSkillFile()
        {
            var dlg = new OpenFileDialog
            {
                Title = "导入 Markdown 技能文件",
                Filter = "Markdown 文件 (*.md)|*.md|所有文件 (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true)
                return;

            try
            {
                var imported = _skillManager.ImportMarkdownFile(dlg.FileName);
                RefreshSkillsList(imported.Id);
                SkillsStatusMessage = $"已导入技能「{imported.Name}」。";
            }
            catch (Exception ex)
            {
                SkillsStatusMessage = "导入技能失败：" + ex.Message;
            }
        }

        private void SaveSelectedSkill()
        {
            if (SelectedSkill == null)
                return;

            var saved = _skillManager.SaveSkill(new AgentSkill
            {
                Id = SelectedSkill.Id,
                FilePath = SelectedSkill.FilePath,
                Name = SkillName,
                Description = SkillDescription,
                Content = SkillContent,
                IsEnabled = SkillIsEnabled
            });
            RefreshSkillsList(saved.Id);
            SkillsStatusMessage = $"已保存技能「{saved.Name}」，下次对话立即生效。";
        }

        private void DeleteSelectedSkill()
        {
            if (SelectedSkill == null)
                return;

            var name = SelectedSkill.Name;
            _skillManager.DeleteSkill(SelectedSkill.Id);
            RefreshSkillsList();
            SkillsStatusMessage = $"已删除技能「{name}」。";
        }

        private void OpenSkillsFolder()
        {
            try
            {
                Directory.CreateDirectory(_skillManager.SkillsDirectory);
                Process.Start(new ProcessStartInfo(_skillManager.SkillsDirectory) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                SkillsStatusMessage = "无法打开技能目录：" + ex.Message;
            }
        }
        #endregion

        #region app update (KAgent 独立软件更新通道)
        private string _updateMirrorUrl = string.Empty;
        public string UpdateMirrorUrl
        {
            get => _updateMirrorUrl;
            set => SetProperty(ref _updateMirrorUrl, value ?? string.Empty, nameof(UpdateMirrorUrl));
        }

        private bool _isCheckingUpdate;
        public bool IsCheckingUpdate
        {
            get => _isCheckingUpdate;
            private set
            {
                if (SetProperty(ref _isCheckingUpdate, value, nameof(IsCheckingUpdate)))
                {
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        private bool _isUpdating;
        public bool IsUpdating
        {
            get => _isUpdating;
            private set
            {
                if (SetProperty(ref _isUpdating, value, nameof(IsUpdating)))
                {
                    OnPropertyChanged(nameof(CanUpdateKAgent));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        private double _updateProgressPercent;
        public double UpdateProgressPercent
        {
            get => _updateProgressPercent;
            private set => SetProperty(ref _updateProgressPercent, value, nameof(UpdateProgressPercent));
        }

        private string _updateStatusMessage = "点击「检查更新」获取 Kunora 最新版本（MCP 服务更新已独立至「MCP 服务」页）。";
        public string UpdateStatusMessage
        {
            get => _updateStatusMessage;
            private set => SetProperty(ref _updateStatusMessage, value ?? string.Empty, nameof(UpdateStatusMessage));
        }

        private string _latestVersionText = "尚未检查";
        public string LatestVersionText
        {
            get => _latestVersionText;
            private set => SetProperty(ref _latestVersionText, value ?? string.Empty, nameof(LatestVersionText));
        }

        private string _updateReleaseNotes = string.Empty;
        public string UpdateReleaseNotes
        {
            get => _updateReleaseNotes;
            private set
            {
                if (SetProperty(ref _updateReleaseNotes, value ?? string.Empty, nameof(UpdateReleaseNotes)))
                {
                    OnPropertyChanged(nameof(HasReleaseNotes));
                }
            }
        }

        public bool HasReleaseNotes => !string.IsNullOrWhiteSpace(UpdateReleaseNotes);
        public string CurrentKAgentVersionText => _updateService.GetCurrentKAgentVersionText();
        public string KAgentUpdateRepoText => AppUpdateService.KAgentRepo;

        public bool HasAvailableUpdate => _lastUpdateCheck != null && _lastUpdateCheck.HasKAgentUpdate;

        public string UpdateBadgeText =>
            HasAvailableUpdate && !string.IsNullOrWhiteSpace(_lastUpdateCheck.LatestTag)
                ? "更新 " + _lastUpdateCheck.LatestTag
                : string.Empty;

        public bool CanUpdateKAgent =>
            !IsUpdating &&
            _lastUpdateCheck != null &&
            _lastUpdateCheck.HasKAgentUpdate;

        public string KAgentUpdateButtonText =>
            _lastUpdateCheck != null && _lastUpdateCheck.HasKAgentUpdate
                ? $"更新 Kunora ({_lastUpdateCheck.LatestTag}) 并重启"
                : "更新 Kunora 并重启";

        public ICommand CheckUpdateCommand { get; }
        public ICommand UpdateKAgentCommand { get; }
        public ICommand OpenReleasesPageCommand { get; }
        public ICommand OpenAuthorLinkCommand { get; }
        public ICommand OpenRepoLinkCommand { get; }

        public void TriggerSilentUpdateCheck()
        {
            if (_silentCheckTriggered)
                return;
            _silentCheckTriggered = true;

            var _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(3000).ConfigureAwait(false);
                    var dispatcher = Application.Current?.Dispatcher;
                    if (dispatcher != null)
                    {
                        await dispatcher.InvokeAsync(() => CheckForUpdatesAsync(silent: true));
                    }
                }
                catch
                {
                    // 静默检查忽略异常
                }
            });
        }

        private void RefreshVersionInfo()
        {
            OnPropertyChanged(nameof(CurrentKAgentVersionText));
            if (_lastUpdateCheck != null && _lastUpdateCheck.Success)
            {
                _lastUpdateCheck.CurrentKAgentVersion = _updateService.GetCurrentKAgentVersion();
            }
            NotifyUpdateStateChanged();
        }

        private void NotifyUpdateStateChanged()
        {
            OnPropertyChanged(nameof(HasAvailableUpdate));
            OnPropertyChanged(nameof(UpdateBadgeText));
            OnPropertyChanged(nameof(CanUpdateKAgent));
            OnPropertyChanged(nameof(KAgentUpdateButtonText));
            CommandManager.InvalidateRequerySuggested();
        }

        private void PersistUpdateMirrorUrl()
        {
            var trimmed = (_updateMirrorUrl ?? string.Empty).Trim();
            var latest = _store.Load();
            if (!string.Equals(latest.UpdateMirrorUrl ?? string.Empty, trimmed, StringComparison.Ordinal))
            {
                latest.UpdateMirrorUrl = trimmed;
                _store.Save(latest);
            }
        }

        private async Task CheckForUpdatesAsync(bool silent)
        {
            if (IsCheckingUpdate || IsUpdating)
                return;

            if (!silent)
            {
                PersistUpdateMirrorUrl();
                UpdateStatusMessage = "正在检查 Kunora 最新版本...";
            }

            IsCheckingUpdate = true;
            try
            {
                var result = await _updateService.CheckForUpdatesAsync();
                _lastUpdateCheck = result;

                if (!result.Success)
                {
                    if (!silent)
                    {
                        UpdateStatusMessage = result.ErrorMessage;
                    }
                    return;
                }

                var dateSuffix = result.PublishedAt.HasValue
                    ? $" ({result.PublishedAt.Value:yyyy-MM-dd HH:mm})"
                    : string.Empty;
                LatestVersionText = result.LatestTag + dateSuffix;
                UpdateReleaseNotes = CleanMarkdownForPlainDisplay(result.ReleaseNotes);

                if (result.HasKAgentUpdate)
                {
                    UpdateStatusMessage = $"发现 Kunora 新版本 {result.LatestTag}，点击下方按钮一键更新并重启。";
                }
                else
                {
                    UpdateStatusMessage = $"Kunora 已是最新版本（{result.LatestTag}）。";
                }
            }
            finally
            {
                IsCheckingUpdate = false;
                RefreshVersionInfo();
            }
        }

        private async Task UpdateKAgentAsync()
        {
            if (_lastUpdateCheck == null || !_lastUpdateCheck.HasKAgentUpdate || IsUpdating)
                return;

            PersistUpdateMirrorUrl();
            IsUpdating = true;
            UpdateProgressPercent = 0;
            try
            {
                var progress = new Progress<UpdateProgress>(p =>
                {
                    UpdateProgressPercent = p.Percent;
                    UpdateStatusMessage = p.Message;
                });

                var outcome = await _updateService.ApplyKAgentUpdateAndRestartAsync(
                    _lastUpdateCheck,
                    UpdateMirrorUrl,
                    progress);

                UpdateStatusMessage = outcome.Item2;
                if (!outcome.Item1)
                {
                    IsUpdating = false;
                }
            }
            catch (Exception ex)
            {
                UpdateStatusMessage = "更新失败：" + ex.Message;
                IsUpdating = false;
            }
        }

        private void OpenReleasesPage()
        {
            var url = !string.IsNullOrWhiteSpace(_lastUpdateCheck?.ReleaseUrl)
                ? _lastUpdateCheck.ReleaseUrl
                : AppUpdateService.KAgentReleasesPageUrl;
            OpenExternalUrl(url);
        }

        private void OpenExternalUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                UpdateStatusMessage = "无法打开浏览器：" + ex.Message;
            }
        }

        private static string CleanMarkdownForPlainDisplay(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            var text = raw.Replace("\r\n", "\n");
            // 去除原始 Markdown 星号、井号标题与反引号，避免界面直接露出 *** / ** / ###
            text = System.Text.RegularExpressions.Regex.Replace(text, @"^\s*#{1,6}\s*", string.Empty, System.Text.RegularExpressions.RegexOptions.Multiline);
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\*{1,3}([^*\n]+)\*{1,3}", "$1");
            text = text.Replace("**", string.Empty).Replace("***", string.Empty).Replace("`", string.Empty);
            return text.Trim();
        }
        #endregion

        #region property
        private int _selectedSectionIndex;
        public int SelectedSectionIndex
        {
            get => _selectedSectionIndex;
            set => SetProperty(ref _selectedSectionIndex, value, nameof(SelectedSectionIndex));
        }

        private ProviderProfileViewModel _selectedProvider;
        public ProviderProfileViewModel SelectedProvider
        {
            get => _selectedProvider;
            set
            {
                if (SetProperty(ref _selectedProvider, value, nameof(SelectedProvider)))
                {
                    LoadProviderToForm(value);
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        private string _providerName;
        public string ProviderName
        {
            get => _providerName;
            set
            {
                if (SetProperty(ref _providerName, value, nameof(ProviderName)) &&
                    !_isSwitchingProvider && _selectedProvider != null)
                {
                    _selectedProvider.Name = string.IsNullOrWhiteSpace(value) ? "未命名供应商" : value;
                }
            }
        }

        private string _baseUrl;
        public string BaseUrl
        {
            get => _baseUrl;
            set
            {
                if (SetProperty(ref _baseUrl, value, nameof(BaseUrl)) &&
                    !_isSwitchingProvider && _selectedProvider != null)
                {
                    _selectedProvider.BaseUrl = value ?? string.Empty;
                }
            }
        }

        private string _apiKey;
        public string ApiKey
        {
            get => _apiKey;
            set
            {
                if (SetProperty(ref _apiKey, value, nameof(ApiKey)))
                {
                    OnPropertyChanged(nameof(ApiKeyMask));
                    if (!_isSwitchingProvider && _selectedProvider != null)
                    {
                        _selectedProvider.ApiKey = value ?? string.Empty;
                    }
                }
            }
        }

        private string _modelId;
        public string ModelId
        {
            get => _modelId;
            set
            {
                if (SetProperty(ref _modelId, value, nameof(ModelId)) &&
                    !_isSwitchingProvider && _selectedProvider != null)
                {
                    _selectedProvider.ModelId = value ?? string.Empty;
                }
            }
        }

        private string _statusMessage;
        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(ref _statusMessage, value, nameof(StatusMessage));
        }

        public ObservableCollection<string> AvaliableModels { get; }
        public IReadOnlyList<string> ReasoningEffortOptions { get; } = new[] { "默认", "低", "中", "高" };

        private string _selectedReasoningEffort = "默认";
        public string SelectedReasoningEffort
        {
            get => _selectedReasoningEffort;
            set
            {
                var normalized = string.IsNullOrWhiteSpace(value) ? "默认" : value;
                if (SetProperty(ref _selectedReasoningEffort, normalized, nameof(SelectedReasoningEffort)) &&
                    !_isSwitchingProvider && _selectedProvider != null)
                {
                    _selectedProvider.ReasoningEffort = FromReasoningDisplay(normalized);
                }
            }
        }

        public string ApiKeyMask => string.IsNullOrEmpty(ApiKey) ? string.Empty : "***************";
        #endregion

        #region command
        public ICommand GetModelsCommand { get; }
        public ICommand SaveCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand BackCommand { get; }
        public ICommand AddProviderCommand { get; }
        public ICommand RemoveProviderCommand { get; }

        private async Task GetModelsAsync()
        {
            if (_isGetting) return;
            _isGetting = true;
            CommandManager.InvalidateRequerySuggested();
            try
            {
                StatusMessage = "正在获取模型……";
                var options = new LlmOptions
                {
                    ApiKey = ApiKey,
                    BaseUrl = BaseUrl
                };
                var previousDefault = ModelId;
                var previousSelected = SelectedModels.ToList();

                var modelInfos = await _llm.GetModelInfosAsync(options);
                var models = modelInfos.Select(m => m.Id).ToArray();
                var ctxCount = 0;

                if (_selectedProvider != null)
                {
                    if (_selectedProvider.ModelContextLengths == null)
                        _selectedProvider.ModelContextLengths = new Dictionary<string, int>(StringComparer.Ordinal);

                    foreach (var info in modelInfos)
                    {
                        if (info.ContextLength > 0)
                        {
                            _selectedProvider.ModelContextLengths[info.Id] = info.ContextLength;
                            ctxCount++;
                        }
                    }
                }

                AvaliableModels.Clear();
                foreach (var m in models)
                    AvaliableModels.Add(m);

                var nextSelected = previousSelected
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();

                if (nextSelected.Count == 0 && models.Length > 0)
                {
                    if (!string.IsNullOrWhiteSpace(previousDefault) && models.Contains(previousDefault))
                        nextSelected.Add(previousDefault);
                    else
                        nextSelected.Add(models[0]);
                }

                RebuildModelOptions(models, nextSelected);

                if (!string.IsNullOrWhiteSpace(previousDefault) && SelectedModels.Contains(previousDefault))
                {
                    ModelId = previousDefault;
                }
                else
                {
                    ModelId = SelectedModels.FirstOrDefault() ?? string.Empty;
                }

                if (_selectedProvider != null)
                {
                    _selectedProvider.SelectedModels = SelectedModels.ToList();
                    _selectedProvider.ModelId = ModelId ?? string.Empty;
                    _selectedProvider.NotifyModelsChanged();
                }

                StatusMessage = ctxCount > 0
                    ? $"已获取 {models.Length} 个模型（其中 {ctxCount} 个含供应商真实上下文长度），请勾选需要启用的模型。"
                    : $"已获取 {models.Length} 个模型，请勾选需要启用的模型。";
            }
            catch (OperationCanceledException)
            {
                StatusMessage = "请求已取消或超时，请检查网络和 API 地址。";
            }
            catch (Exception ex)
            {
                StatusMessage = ex.Message;
            }
            finally
            {
                _isGetting = false;
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private void AddProvider()
        {
            var profile = new ProviderProfileViewModel
            {
                Name = $"自定义供应商 {Providers.Count + 1}",
                BaseUrl = string.Empty,
                ApiKey = string.Empty,
                ModelId = string.Empty,
                SelectedModels = new List<string>(),
                IsActive = false
            };
            Providers.Add(profile);
            SelectedProvider = profile;
            StatusMessage = "已新建供应商配置，填写后点击「保存配置」即可启用。";
        }

        private void RemoveProvider()
        {
            if (SelectedProvider == null || Providers.Count <= 1)
                return;

            var removed = SelectedProvider;
            var wasActive = removed.IsActive;
            Providers.Remove(removed);

            var next = Providers.FirstOrDefault(p => p.IsActive) ?? Providers[0];
            if (wasActive && next != null)
            {
                next.IsActive = true;
            }
            SelectedProvider = next;
            PersistProvidersSnapshot();
            StatusMessage = $"已移除「{removed.Name}」。";
        }

        private void PersistProvidersSnapshot()
        {
            var active = Providers.FirstOrDefault(p => p.IsActive) ?? Providers.FirstOrDefault();
            if (active == null)
                return;

            _store.Save(BuildSettingSnapshot(active));
        }

        private AiSetting BuildSettingSnapshot(ProviderProfileViewModel active)
        {
            var savedModels = ResolveSelectedModels(active.SelectedModels, active.ModelId);
            return new AiSetting
            {
                BaseUrl = active.BaseUrl ?? string.Empty,
                ApiKey = active.ApiKey ?? string.Empty,
                ModelId = active.ModelId ?? string.Empty,
                SelectedModels = savedModels,
                ModelContextLengths = CopyContextLengths(active.ModelContextLengths),
                ReasoningEffort = active.ReasoningEffort ?? string.Empty,
                TimeOutSeconds = 120,
                ApprovalMode = _approvalMode.ToString(),
                UpdateMirrorUrl = (_updateMirrorUrl ?? string.Empty).Trim(),
                DisabledTools = _toolRegistry.GetDisabledToolNames().ToList(),
                ActiveProviderId = active.Id ?? string.Empty,
                Providers = Providers.Select(p => new AiProviderProfileSetting
                {
                    Id = string.IsNullOrWhiteSpace(p.Id) ? Guid.NewGuid().ToString("N") : p.Id,
                    Name = string.IsNullOrWhiteSpace(p.Name) ? "未命名供应商" : p.Name.Trim(),
                    BaseUrl = p.BaseUrl ?? string.Empty,
                    ApiKey = p.ApiKey ?? string.Empty,
                    ModelId = p.ModelId ?? string.Empty,
                    SelectedModels = ResolveSelectedModels(p.SelectedModels, p.ModelId),
                    ModelContextLengths = CopyContextLengths(p.ModelContextLengths),
                    ReasoningEffort = p.ReasoningEffort ?? string.Empty
                }).ToList()
            };
        }

        private void Save()
        {
            try
            {
                var trimmedUrl = BaseUrl?.Trim() ?? string.Empty;
                var trimmedKey = ApiKey?.Trim() ?? string.Empty;
                var savedModels = SelectedModels
                    .Where(m => !string.IsNullOrWhiteSpace(m))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();

                var trimmedModel = ModelId?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(trimmedModel) && savedModels.Count > 0)
                {
                    trimmedModel = savedModels[0];
                    ModelId = trimmedModel;
                }
                else if (!string.IsNullOrWhiteSpace(trimmedModel) && !savedModels.Contains(trimmedModel))
                {
                    savedModels.Insert(0, trimmedModel);
                }

                if (SelectedProvider != null)
                {
                    foreach (var p in Providers)
                        p.IsActive = false;

                    SelectedProvider.Name = string.IsNullOrWhiteSpace(ProviderName)
                        ? "未命名供应商"
                        : ProviderName.Trim();
                    SelectedProvider.BaseUrl = trimmedUrl;
                    SelectedProvider.ApiKey = trimmedKey;
                    SelectedProvider.ModelId = trimmedModel;
                    SelectedProvider.SelectedModels = savedModels;
                    SelectedProvider.ReasoningEffort = FromReasoningDisplay(SelectedReasoningEffort);
                    SelectedProvider.IsActive = true;
                    SelectedProvider.NotifyModelsChanged();
                }

                var activeProfile = SelectedProvider ?? Providers.FirstOrDefault();
                if (activeProfile != null)
                {
                    _store.Save(BuildSettingSnapshot(activeProfile));
                }

                var activeName = activeProfile?.Name ?? "默认供应商";
                StatusMessage = $"已保存并启用「{activeName}」（共 {savedModels.Count} 个模型，已保存 {Providers.Count} 个供应商）";
            }
            catch (Exception ex)
            {
                StatusMessage = "保存失败：" + ex.Message;
            }
        }

        private void Cancel()
        {
            var setting = _store.Load();
            var active = Providers.FirstOrDefault(p => p.IsActive) ?? Providers.FirstOrDefault();
            if (active != null)
            {
                active.BaseUrl = setting.BaseUrl ?? string.Empty;
                active.ApiKey = setting.ApiKey ?? string.Empty;
                active.ModelId = setting.ModelId ?? string.Empty;
                active.SelectedModels = ResolveSelectedModels(setting.SelectedModels, setting.ModelId);
                active.ReasoningEffort = setting.ReasoningEffort ?? string.Empty;
                active.NotifyModelsChanged();
                _selectedProvider = null;
                SelectedProvider = active;
            }
            StatusMessage = "已恢复上次保存的设置。";
        }
        #endregion

        #region function
        private void LoadProviderToForm(ProviderProfileViewModel provider)
        {
            _isSwitchingProvider = true;
            try
            {
                if (provider == null)
                {
                    ProviderName = string.Empty;
                    BaseUrl = string.Empty;
                    ApiKey = string.Empty;
                    ModelId = string.Empty;
                    SelectedReasoningEffort = "默认";
                    RebuildModelOptions(Array.Empty<string>(), Array.Empty<string>());
                    return;
                }

                ProviderName = provider.Name;
                BaseUrl = provider.BaseUrl;
                ApiKey = provider.ApiKey;

                var providerSelected = ResolveSelectedModels(provider.SelectedModels, provider.ModelId);
                var pool = AvaliableModels.Concat(providerSelected).ToList();
                RebuildModelOptions(pool, providerSelected);

                ModelId = !string.IsNullOrWhiteSpace(provider.ModelId)
                    ? provider.ModelId
                    : SelectedModels.FirstOrDefault() ?? string.Empty;
                SelectedReasoningEffort = ToReasoningDisplay(provider.ReasoningEffort);
            }
            finally
            {
                _isSwitchingProvider = false;
            }
        }

        private void RebuildModelOptions(IEnumerable<string> availableModelIds, IEnumerable<string> selectedModelIds)
        {
            foreach (var oldOpt in ModelOptions)
                oldOpt.PropertyChanged -= OnModelOptionPropertyChanged;

            ModelOptions.Clear();
            SelectedModels.Clear();

            var selectedSet = new HashSet<string>(
                (selectedModelIds ?? Enumerable.Empty<string>()).Where(s => !string.IsNullOrWhiteSpace(s)),
                StringComparer.Ordinal);

            var allIds = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in (availableModelIds ?? Enumerable.Empty<string>()).Concat(selectedSet))
            {
                if (!string.IsNullOrWhiteSpace(id) && seen.Add(id))
                    allIds.Add(id);
            }

            foreach (var id in allIds)
            {
                var isSelected = selectedSet.Contains(id);
                var opt = new ModelOptionViewModel
                {
                    ModelId = id,
                    IsSelected = isSelected
                };
                opt.PropertyChanged += OnModelOptionPropertyChanged;
                ModelOptions.Add(opt);

                if (isSelected)
                    SelectedModels.Add(id);
            }

            OnPropertyChanged(nameof(HasModelOptions));
            OnPropertyChanged(nameof(SelectedModelsSummary));
        }

        private void OnModelOptionPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(ModelOptionViewModel.IsSelected))
                return;

            var opt = sender as ModelOptionViewModel;
            if (opt == null || string.IsNullOrWhiteSpace(opt.ModelId))
                return;

            if (opt.IsSelected)
            {
                if (!SelectedModels.Contains(opt.ModelId))
                    SelectedModels.Add(opt.ModelId);
            }
            else
            {
                SelectedModels.Remove(opt.ModelId);
            }

            if (_selectedProvider != null)
            {
                _selectedProvider.SelectedModels = SelectedModels.ToList();
                _selectedProvider.NotifyModelsChanged();
            }

            if (SelectedModels.Count == 0)
            {
                ModelId = string.Empty;
            }
            else if (string.IsNullOrWhiteSpace(ModelId) || !SelectedModels.Contains(ModelId))
            {
                ModelId = SelectedModels[0];
            }

            OnPropertyChanged(nameof(SelectedModelsSummary));
        }

        private static Dictionary<string, int> CopyContextLengths(Dictionary<string, int> source)
        {
            var copy = new Dictionary<string, int>(StringComparer.Ordinal);
            if (source != null)
            {
                foreach (var kv in source)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value > 0)
                        copy[kv.Key] = kv.Value;
                }
            }
            return copy;
        }

        private static List<string> ResolveSelectedModels(IEnumerable<string> selectedModels, string modelId)
        {
            var list = (selectedModels ?? Enumerable.Empty<string>())
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (!string.IsNullOrWhiteSpace(modelId) && !list.Contains(modelId))
            {
                list.Insert(0, modelId);
            }

            return list;
        }

        public static string ToReasoningDisplay(string code)
        {
            switch (code?.Trim().ToLowerInvariant())
            {
                case "low": return "低";
                case "medium": return "中";
                case "high": return "高";
                default: return "默认";
            }
        }

        public static string FromReasoningDisplay(string display)
        {
            switch (display?.Trim())
            {
                case "低": return "low";
                case "中": return "medium";
                case "高": return "high";
                default: return string.Empty;
            }
        }
        #endregion
    }
}
