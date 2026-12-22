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
    }
}
