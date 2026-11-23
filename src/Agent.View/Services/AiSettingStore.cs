using Agent.View.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Agent.View.Services
{
    public sealed class AiSettingStore
    {
        private readonly string _filePath;
        public AiSetting current { set; private get; }
        public AiSettingStore()
        {
            var dir = Path.Combine(Environment.GetFolderPath
                (Environment.SpecialFolder.LocalApplicationData), "PortalAgent");
            Directory.CreateDirectory(dir);
            _filePath = Path.Combine(dir, "ai-settings.json");
        }
        public AiSetting Load()
        {
            if (!File.Exists(_filePath))
                return new AiSetting();
            try
            {
                var json = File.ReadAllText(_filePath);
                return JsonConvert.DeserializeObject<AiSetting>(json) ?? new AiSetting();
            }
            catch
            {
                return new AiSetting();
            }
        }
        public event EventHandler ActiveSettingChanged;
        public void Save(AiSetting setting)
        {
            if (setting == null)
                throw new ArgumentNullException(nameof(setting));
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath));
            var json = JsonConvert.SerializeObject(setting, Formatting.Indented);
            File.WriteAllText(_filePath, json);
            ActiveSettingChanged?.Invoke(this, EventArgs.Empty);
        }


    }
}
