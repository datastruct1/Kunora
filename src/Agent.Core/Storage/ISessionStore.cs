using Agent.Core.Models;
using System.Collections.Generic;

namespace Agent.Core.Storage
{
    public interface ISessionStore
    {
        void Save(ChatSession session);
        ChatSession LoadLatest();
        IReadOnlyList<ChatSession> ListAll();
        void Delete(string sessionId);
    }
}
