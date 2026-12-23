using Agent.Core.Models;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    public enum ToolApprovalMode
    {
        AskEveryTime = 0,
        FullAuto = 1
    }

    public enum ToolApprovalAction
    {
        AllowOnce,
        AllowForSession,
        Deny
    }

    public sealed class ToolApprovalRequest
    {
        public string SessionId { get; set; } = string.Empty;
        public string SessionTitle { get; set; } = string.Empty;
        public ToolCall ToolCall { get; set; }
        public ToolRiskLevel RiskLevel { get; set; }
        public string PreviewTitle { get; set; } = string.Empty;
        public string PreviewContent { get; set; } = string.Empty;
        public bool IsOutsideWorkspace { get; set; }
        public string TargetPath { get; set; } = string.Empty;
    }

    public sealed class ToolApprovalDecision
    {
        public ToolApprovalAction Action { get; set; }
        public string Feedback { get; set; } = string.Empty;

        public static ToolApprovalDecision AllowOnce()
        {
            return new ToolApprovalDecision { Action = ToolApprovalAction.AllowOnce };
        }

        public static ToolApprovalDecision AllowForSession()
        {
            return new ToolApprovalDecision { Action = ToolApprovalAction.AllowForSession };
        }

        public static ToolApprovalDecision Deny(string feedback = null)
        {
            return new ToolApprovalDecision
            {
                Action = ToolApprovalAction.Deny,
                Feedback = feedback ?? string.Empty
            };
        }
    }

    public interface IToolApprovalService
    {
        Task<ToolApprovalDecision> ApproveAsync(
            ToolApprovalRequest request,
            CancellationToken cancellationToken = default(CancellationToken));
    }
}
