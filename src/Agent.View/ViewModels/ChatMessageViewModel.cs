using Agent.View.Base;
using Agent.View.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Agent.View.ViewModels
{
    public class ChatMessageViewModel:OnProperty
    {
        private readonly ChatMessage _chat;

        public ChatMessageViewModel(ChatMessage chat)
        {
            _chat = chat ?? throw new ArgumentNullException(nameof(chat));
        }
        public bool IsUser => _chat.IsUser;
        public DateTime SendAt => _chat.SendAt;
        public string Message
        {
            get { return _chat.Message; }
            set
            {
                if (_chat.Message == value)
                    return;
                _chat.Message = value;
                OnPropertyChanged(nameof(Message));
            }
        }
    }
}
