using Agent.View.Base;
using System;

namespace Agent.View.ViewModels
{
    /// <summary>
    /// 对话流条目的公共基类，用于统一放入 ChatMessages 并按子类类型匹配不同气泡模板。
    /// </summary>
    public abstract class ChatItemViewModel : OnProperty
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public virtual DateTime SendAt { get; protected set; } = DateTime.Now;
    }
}
