using Agent.Core.LLM;
using Agent.Core.Models;
using Agent.View.Base;
using Agent.View.Models;
using Agent.View.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Input;

namespace Agent.View.ViewModels
{
    public class SettingViewModel : ViewModelBase
    {
        private readonly ILlmClient _llm;
        private readonly AiSettingStore _store;
        private readonly IViewService _view;
        private bool _isGetting;
        public SettingViewModel(ILlmClient llm, AiSettingStore store, IViewService view)
        {
            _llm = llm ?? throw new ArgumentNullException(nameof(llm));
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _view = view;


            GetModelsCommand = new RelayCommand(async 
                            () => await GetModelsAsync(), () => !_isGetting);
            SaveCommand = new RelayCommand(Save);
            CancelCommand = new RelayCommand(Cancel);




            AvaliableModels = new ObservableCollection<string>();

            var setting = store.Load();
            BaseUrl = setting.BaseUrl;
            ApiKey = setting.ApiKey;
            ModelId = setting.ModelId;

        }


        #region property
        private string _baseUrl;
        public string BaseUrl
        {
            get => _baseUrl;
            set => SetProperty(ref _baseUrl, value, nameof(BaseUrl));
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
                }
            }
        }
        private string _modelId;
        public string ModelId
        {
            get => _modelId;
            set => SetProperty(ref _modelId, value, nameof(ModelId));
        }
        private string _statusMessage;
        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(
                ref _statusMessage, value, nameof(StatusMessage));
        }
        public ObservableCollection<string> AvaliableModels { get; }
        public string ApiKeyMask => string.IsNullOrEmpty(ApiKey) ? string.Empty : "***************";
        #endregion

        #region command
        public ICommand GetModelsCommand { get; }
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
                var selectedModel = ModelId;
                var models = await _llm.GetModelsAsync(options);
                AvaliableModels.Clear();
                foreach (var m in models)
                    AvaliableModels.Add(m);
                StatusMessage = $"已获取{models.Length}个模型";
                if (!string.IsNullOrWhiteSpace(selectedModel) &&
                    AvaliableModels.Contains(selectedModel))
                {
                    ModelId = selectedModel;
                }
                else if (AvaliableModels.Count > 0)
                {
                    ModelId = AvaliableModels[0];
                }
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
        public ICommand SaveCommand { get; }
        private void Save()
        {
            try
            {
                _store.Save(new AiSetting
                {
                    BaseUrl = BaseUrl?.Trim() ?? string.Empty,
                    ApiKey = ApiKey?.Trim() ?? string.Empty,
                    ModelId = ModelId?.Trim() ?? string.Empty,
                    TimeOutSeconds = 120
                });
                StatusMessage = "设置已保存";
           
            }
            catch (Exception ex)
            {
                StatusMessage = "保存失败：" + ex.Message;
            }
        }
        public ICommand CancelCommand { get; }
        private void Cancel()
        {
            var setting = _store.Load();
            BaseUrl = setting.BaseUrl;
            ApiKey = setting.ApiKey;
            ModelId = setting.ModelId;
            StatusMessage = "已恢复上次保存的设置。";
            
        }
        #endregion

        #region function
      
        #endregion
    }
}
