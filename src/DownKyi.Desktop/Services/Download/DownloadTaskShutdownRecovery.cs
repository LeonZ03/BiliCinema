using System;
using System.Threading;
using System.Threading.Tasks;
using DownKyi.Application.Downloads;
using DownKyi.Domain.Downloads;

namespace DownKyi.Services.Download;

internal sealed class DownloadTaskShutdownRecovery
{
    private readonly IDownloadTaskApplicationService _tasks;
    private readonly DownloadTaskStateWriter _stateWriter;
    private readonly DownloadRepairRequest? _repair;

    public DownloadTaskShutdownRecovery(
        IDownloadTaskApplicationService tasks,
        DownloadTaskStateWriter stateWriter,
        DownloadRepairRequest? repair = null)
    {
        _tasks = tasks ?? throw new ArgumentNullException(nameof(tasks));
        _stateWriter = stateWriter ?? throw new ArgumentNullException(nameof(stateWriter));
        _repair = repair;
    }

    public async Task PersistAsync()
    {
        var tasks = await _tasks.GetUnfinishedAsync(CancellationToken.None).ConfigureAwait(false);
        foreach (var task in tasks)
        {
            if (task.Phase is DownloadPhase.Downloading or DownloadPhase.Pausing
                && (_repair == null || _repair.Includes(task)))
            {
                await _stateWriter.RecoverInterruptedAsync(task.Id, CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
    }
}
