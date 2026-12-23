using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;

namespace Agent.View.ViewModels
{
    /// <summary>
    /// 可折叠“工具调用”气泡 ViewModel，展示工具名、执行状态、入参 JSON 与返回结果。
    /// </summary>
    public class ToolCallItemViewModel : ChatItemViewModel
    {
        private string _result = string.Empty;
        private bool _isRunning = true;
        private bool _isError;
        private bool _isExpanded;

        public ToolCallItemViewModel(string toolName, string argumentsJson, DateTime? timestamp = null)
        {
            ToolName = string.IsNullOrWhiteSpace(toolName) ? "unknown_tool" : toolName;
            ArgumentsJson = FormatJson(argumentsJson);
            SendAt = timestamp ?? DateTime.Now;
        }

        public string ToolName { get; }

        public string ArgumentsJson { get; }

        public string Result
        {
            get => _result;
            private set => SetProperty(ref _result, value, nameof(Result));
        }

        public bool IsRunning
        {
            get => _isRunning;
            private set
            {
                if (SetProperty(ref _isRunning, value, nameof(IsRunning)))
                {
                    OnPropertyChanged(nameof(StatusText));
                }
            }
        }

        public bool IsError
        {
            get => _isError;
            private set
            {
                if (SetProperty(ref _isError, value, nameof(IsError)))
                {
                    OnPropertyChanged(nameof(StatusText));
                }
            }
        }

        public bool IsExpanded
        {
            get => _isExpanded;
            set => SetProperty(ref _isExpanded, value, nameof(IsExpanded));
        }

        public string StatusText => IsRunning
            ? "执行中..."
            : (IsError ? "执行失败" : "已完成");

        public void AppendLiveOutput(string chunk)
        {
            if (string.IsNullOrEmpty(chunk))
                return;

            const int maxLiveChars = 12000;
            if (_result.Length >= maxLiveChars)
                return;

            if (_result.Length + chunk.Length > maxLiveChars)
            {
                var remaining = maxLiveChars - _result.Length;
                Result = _result + chunk.Substring(0, remaining) + "\n...[实时输出过长，余下内容省略]";
            }
            else
            {
                Result = _result + chunk;
            }
        }

        public void Complete(string result)
        {
            var text = result ?? string.Empty;
            Result = text;
            IsError = text.StartsWith("错误", StringComparison.Ordinal);
            IsRunning = false;
        }

        private static string FormatJson(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "{}";

            try
            {
                var token = JToken.Parse(raw);
                return token.ToString(Formatting.Indented);
            }
            catch
            {
                return raw;
            }
        }
    }
}
