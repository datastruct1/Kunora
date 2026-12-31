using Agent.Core.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Agent.Core.Storage
{
    public sealed class JsonSessionStore : ISessionStore
    {
        private readonly string _sessionsDir;
        private readonly ConcurrentDictionary<string, object> _fileLocks =
            new ConcurrentDictionary<string, object>(StringComparer.Ordinal);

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

            string json;
            string sessionId;
            lock (session.SyncRoot)
            {
                session.SyncActiveBranchSnapshot();
                session.UpdatedAt = DateTime.Now;
                sessionId = session.Id;
                json = JsonConvert.SerializeObject(session, Formatting.Indented);
            }

            var filePath = GetPath(sessionId);
            var fileLock = _fileLocks.GetOrAdd(sessionId, _ => new object());
            lock (fileLock)
            {
                var tempPath = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(tempPath, json);
                    File.Copy(tempPath, filePath, true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                    {
                        try
                        {
                            File.Delete(tempPath);
                        }
                        catch
                        {
                            // 忽略临时文件清理失败
                        }
                    }
                }
            }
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

            var fileLock = _fileLocks.GetOrAdd(sessionId, _ => new object());
            lock (fileLock)
            {
                var filePath = GetPath(sessionId);
                if (File.Exists(filePath))
                    File.Delete(filePath);
            }
            _fileLocks.TryRemove(sessionId, out _);
        }

        private string GetPath(string sessionId)
        {
            return Path.Combine(_sessionsDir, sessionId + ".json");
        }
    }
}
