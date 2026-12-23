using Agent.Core.Models;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.LLM
{
    public interface ILlmClient
    {
        Task<string[]> GetModelsAsync(LlmOptions options,
            CancellationToken cancellationToken = default(CancellationToken));
        Task<LlmModelInfo[]> GetModelInfosAsync(LlmOptions options,
            CancellationToken cancellationToken = default(CancellationToken));
        Task StreamChatAsync(LlmOptions options, LlmRequest request,
            IProgress<LlmStreamEvent> progress, CancellationToken cancellationToken = default(CancellationToken));
    }
}
