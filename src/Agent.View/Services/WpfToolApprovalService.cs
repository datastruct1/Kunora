using Agent.Core.Models;
using Agent.Core.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Agent.View.Services
{
    public sealed class WpfToolApprovalService : IToolApprovalService
    {
        private readonly SemaphoreSlim _approvalGate = new SemaphoreSlim(1, 1);

        public async Task<bool> ApprovalAsync(
             ToolCall toolCall,
             ToolRiskLevel toolRiskLevel,
             CancellationToken token = default(CancellationToken))
        {
            if (toolCall == null)
                throw new ArgumentNullException(nameof(toolCall));

            token.ThrowIfCancellationRequested();

            var formattedArgs = FormatArguments(toolCall.ArgumentsJson);
            var title = toolRiskLevel == ToolRiskLevel.Dangerous
                ? "⚠️ 高危操作确认"
                : "确认写入操作";
            var icon = toolRiskLevel == ToolRiskLevel.Dangerous
                ? MessageBoxImage.Warning
                : MessageBoxImage.Question;

            var message =
                $"工具名称：{toolCall.Name}\n" +
                $"风险等级：{toolRiskLevel}\n\n" +
                $"调用参数：\n{formattedArgs}\n\n" +
                "是否允许执行？";

            await _approvalGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested)
                        return false;

                    var result = MessageBox.Show(
                        Application.Current.MainWindow,
                        message,
                        title,
                        MessageBoxButton.YesNo,
                        icon,
                        MessageBoxResult.No);
                    return result == MessageBoxResult.Yes;
                });
            }
            finally
            {
                _approvalGate.Release();
            }
        }

        private static string FormatArguments(string argsJson)
        {
            if (string.IsNullOrWhiteSpace(argsJson))
                return "(无参数)";

            string pretty;
            try
            {
                pretty = JToken.Parse(argsJson).ToString(Formatting.Indented);
            }
            catch
            {
                pretty = argsJson;
            }

            const int maxPreviewChars = 1000;
            return pretty.Length > maxPreviewChars
                ? pretty.Substring(0, maxPreviewChars) + "\n...(内容过长，已截断)"
                : pretty;
        }
    }
}
