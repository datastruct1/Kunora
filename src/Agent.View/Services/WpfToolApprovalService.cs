using Agent.Core.Tools;
using Agent.View.Views;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Agent.View.Services
{
    public sealed class WpfToolApprovalService : IToolApprovalService
    {
        private readonly SemaphoreSlim _approvalGate = new SemaphoreSlim(1, 1);

        public async Task<ToolApprovalDecision> ApproveAsync(
            ToolApprovalRequest request,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            cancellationToken.ThrowIfCancellationRequested();

            await _approvalGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (cancellationToken.IsCancellationRequested)
                        return ToolApprovalDecision.Deny();

                    var dialog = new ToolApprovalDialog(request);
                    if (Application.Current.MainWindow != null && Application.Current.MainWindow.IsLoaded)
                    {
                        dialog.Owner = Application.Current.MainWindow;
                    }

                    dialog.ShowDialog();
                    return dialog.Decision ?? ToolApprovalDecision.Deny();
                });
            }
            finally
            {
                _approvalGate.Release();
            }
        }
    }
}
