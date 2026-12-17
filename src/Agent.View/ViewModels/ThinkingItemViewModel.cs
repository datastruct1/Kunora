using System;

namespace Agent.View.ViewModels
{
    /// <summary>
    /// 可折叠“思考过程”气泡 ViewModel（对应模型的 reasoning_content 流）。
    /// </summary>
    public class ThinkingItemViewModel : ChatItemViewModel
    {
        private string _content = string.Empty;
        private bool _isThinking = true;
        private bool _isExpanded;

        public ThinkingItemViewModel()
        {
            SendAt = DateTime.Now;
        }

        public string Content
        {
            get => _content;
            private set
            {
                if (SetProperty(ref _content, value, nameof(Content)))
                {
                    OnPropertyChanged(nameof(HeaderSummary));
                }
            }
        }

        public bool IsThinking
        {
            get => _isThinking;
            private set
            {
                if (SetProperty(ref _isThinking, value, nameof(IsThinking)))
                {
                    OnPropertyChanged(nameof(HeaderSummary));
                }
            }
        }

        public bool IsExpanded
        {
            get => _isExpanded;
            set => SetProperty(ref _isExpanded, value, nameof(IsExpanded));
        }

        public string HeaderSummary => IsThinking
            ? "正在思考..."
            : $"已完成思考（{Content.Length} 字）";

        public void Append(string delta)
        {
            if (string.IsNullOrEmpty(delta))
                return;
            Content += delta;
        }

        public void Finish()
        {
            IsThinking = false;
        }
    }
}
