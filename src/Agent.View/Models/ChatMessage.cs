using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Agent.View.Models
{
    public class ChatMessage
    {
        public bool IsUser {  get; set; }
        public string Message { get; set; }
        public DateTime SendAt { get; set; }
        
    }
}
