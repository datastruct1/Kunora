using Agent.Core.Models;
using Agent.View.Base;
using System;

namespace Agent.View.ViewModels
{
    public class ChatMessageViewModel : OnProperty
    {
        private readonly AgentMessage _message;

        public ChatMessageViewModel(AgentMessage message)
        {
            _message = message ?? throw new ArgumentNullException(nameof(message));
        }

        public AgentMessage Model => _message;
        public AgentRole Role => _message.Role;
        public bool IsUser => _message.Role == AgentRole.User;
        public DateTime SendAt => _message.Timestamp;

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
