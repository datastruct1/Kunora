using Agent.Core.LLM;
using Agent.Core.Models;
using Agent.Core.Tools;
using Agent.View.Base;
using Agent.View.Models;
using Agent.View.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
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

    public class SettingViewModel : ViewModelBase
    {
        private readonly ILlmClient _llm;
        private readonly AiSettingStore _store;
        private bool _isGetting;
        private bool _isSwitchingProvider;
        private ToolApprovalMode _approvalMode = ToolApprovalMode.AskEveryTime;

        public SettingViewModel(ILlmClient llm, AiSettingStore store)
        {
            _llm = llm ?? throw new ArgumentNullException(nameof(llm));
            _store = store ?? throw new ArgumentNullException(nameof(store));

            GetModelsCommand = new RelayCommand(async () => await GetModelsAsync(), () => !_isGetting);
            SaveCommand = new RelayCommand(Save);
            CancelCommand = new RelayCommand(Cancel);
            BackCommand = new RelayCommand(() => BackRequested?.Invoke(this, EventArgs.Empty));
            AddProviderCommand = new RelayCommand(AddProvider);
            RemoveProviderCommand = new RelayCommand(RemoveProvider, () => SelectedProvider != null && Providers.Count > 1);

            AvaliableModels = new ObservableCollection<string>();
            ModelOptions = new ObservableCollection<ModelOptionViewModel>();
            SelectedModels = new ObservableCollection<string>();
            Providers = new ObservableCollection<ProviderProfileViewModel>();
            AppearanceTheme.ThemeChanged += (s, e) => NotifyAppearanceChanged();
            RefreshFromStore();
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
            NotifyApprovalModeChanged();
            NotifyAppearanceChanged();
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
