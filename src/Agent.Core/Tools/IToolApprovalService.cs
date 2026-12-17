using Agent.Core.Models;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    public interface IToolApprovalService
    {
        Task<bool> ApprovalAsync(ToolCall toolCall, ToolRiskLevel toolRiskLevel, 
            CancellationToken token = default(CancellationToken));
    }
}
