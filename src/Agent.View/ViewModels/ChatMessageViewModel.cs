using Agent.Core.Models;
using System;

namespace Agent.View.ViewModels
{
    public class ChatMessageViewModel : ChatItemViewModel
    {
        private readonly AgentMessage _message;

        public ChatMessageViewModel(AgentMessage message)
        {
            _message = message ?? throw new ArgumentNullException(nameof(message));
        }

        public AgentMessage Model => _message;
        public AgentRole Role => _message.Role;
        public bool IsUser => _message.Role == AgentRole.User;
        public override DateTime SendAt => _message.Timestamp;

        private bool _isStreaming;
        public bool IsStreaming
        {
            get => _isStreaming;
            set
            {
                if (_isStreaming == value)
                    return;
                _isStreaming = value;
                OnPropertyChanged(nameof(IsStreaming));
            }
        }

        public string Message
        {
            get => _message.Content;
            set
            {
                if (_message.Content == value)
                    return;
                _message.Content = value;
                OnPropertyChanged(nameof(Message));
            }
        }

        public double DurationSeconds
        {
            get => _message.DurationSeconds;
            set
            {
                if (Math.Abs(_message.DurationSeconds - value) < 0.001)
                    return;
                _message.DurationSeconds = value;
                OnPropertyChanged(nameof(DurationSeconds));
            }
        }

        public double TokensPerSecond
        {
            get => _message.TokensPerSecond;
            set
            {
                if (Math.Abs(_message.TokensPerSecond - value) < 0.001)
                    return;
                _message.TokensPerSecond = value;
                OnPropertyChanged(nameof(TokensPerSecond));
            }
        }

        public double? CacheHitPercent
        {
            get => _message.CacheHitPercent;
            set
            {
                if (_message.CacheHitPercent == value)
                    return;
                _message.CacheHitPercent = value;
                OnPropertyChanged(nameof(CacheHitPercent));
            }
        }
    }
}
