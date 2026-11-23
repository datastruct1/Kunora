using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Agent.View.Models
{
    public class AiSetting
    {
        public string BaseUrl { get; set; } = string.Empty;
        public string ApiKey { get; set; } = string.Empty;
        public string ModelId{ get; set; } = string.Empty;
        public int TimeOutSeconds { get; set; } = 120;
    }
}
