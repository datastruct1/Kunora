using Agent.Core.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Agent.Core.Storage
{
    public sealed class JsonSessionStore : ISessionStore
    {
        private readonly string _sessionsDir;

        public JsonSessionStore()
        {
            var root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PortalAgent");
            _sessionsDir = Path.Combine(root, "sessions");
            Directory.CreateDirectory(_sessionsDir);
        }

        public void Save(ChatSession session)
        {
            if (session == null)
                throw new ArgumentNullException(nameof(session));

            Directory.CreateDirectory(_sessionsDir);
            session.UpdatedAt = DateTime.Now;

            var filePath = GetPath(session.Id);
            var json = JsonConvert.SerializeObject(session, Formatting.Indented);
            File.WriteAllText(filePath, json);
        }

        public ChatSession LoadLatest()
        {
            return ListAll().FirstOrDefault();
        }

        public IReadOnlyList<ChatSession> ListAll()
        {
            if (!Directory.Exists(_sessionsDir))
                return new List<ChatSession>();

            var result = new List<ChatSession>();
            foreach (var file in Directory.GetFiles(_sessionsDir, "*.json"))
            {
                try
                {
                    var json = File.ReadAllText(file);
                    var session = JsonConvert.DeserializeObject<ChatSession>(json);
                    if (session != null)
                        result.Add(session);
                }
                catch
                {
                    // 忽略损坏的单个会话文件，不影响程序启动
                }
            }

            return result
                .OrderByDescending(s => s.UpdatedAt)
                .ToList();
        }

        public void Delete(string sessionId)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
                return;

            var filePath = GetPath(sessionId);
            if (File.Exists(filePath))
                File.Delete(filePath);
        }

        private string GetPath(string sessionId)
        {
            return Path.Combine(_sessionsDir, sessionId + ".json");
        }
    }
}
