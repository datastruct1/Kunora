using Agent.Core.Models;
using System;
using System.Collections.Generic;
using System.Threading;

namespace Agent.Core.Tools
{
    /// <summary>
    /// 当前异步调用链上的工具执行上下文（基于 AsyncLocal，多对话并发互不干扰）。
    /// </summary>
    public sealed class ToolExecutionContext
    {
        private static readonly AsyncLocal<ToolExecutionContext> _current =
            new AsyncLocal<ToolExecutionContext>();

        public static ToolExecutionContext Current => _current.Value;

        public string SessionId { get; }
        public string WorkspacePath { get; }
        public Action<IReadOnlyList<PlanStep>> OnPlanUpdated { get; }
        public FileCheckpointTracker CheckpointTracker { get; }
        public Action<string> OnToolOutputDelta { get; set; }

        public ToolExecutionContext(
            string sessionId,
            string workspacePath,
            Action<IReadOnlyList<PlanStep>> onPlanUpdated = null,
            FileCheckpointTracker checkpointTracker = null)
        {
            SessionId = sessionId ?? string.Empty;
            WorkspacePath = string.IsNullOrWhiteSpace(workspacePath)
                ? string.Empty
                : workspacePath.Trim();
            OnPlanUpdated = onPlanUpdated;
            CheckpointTracker = checkpointTracker;
        }

        public static IDisposable BeginScope(ToolExecutionContext context)
        {
            var previous = _current.Value;
            _current.Value = context;
            return new Scope(previous);
        }

        private sealed class Scope : IDisposable
        {
            private readonly ToolExecutionContext _previous;
            private bool _disposed;

            public Scope(ToolExecutionContext previous)
            {
                _previous = previous;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _current.Value = _previous;
            }
        }
    }
}
