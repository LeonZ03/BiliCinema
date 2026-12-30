using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using DownKyi.Core.BiliApi;

namespace DownKyi.Services.Download;

// Only for idempotent API reads. Never retry file writes or task transitions here.
internal static class DownloadApiRequest
{
    public static async Task<T> ReadAsync<T>(Func<Task<T>> read, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await read().ConfigureAwait(false);
            }
            catch (Exception exception) when (attempt < 3 && !cancellationToken.IsCancellationRequested
                && IsTransient(exception))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200 * attempt), cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private static bool IsTransient(Exception exception) => exception switch
    {
        HttpRequestException http => !TlsFailureClassifier.TryClassify(http, out _)
            && http.StatusCode is null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
                or >= HttpStatusCode.InternalServerError,
        BilibiliApiResponseException api => api.Code is null or -500 or -503 or -504,
        IOException or OperationCanceledException or TimeoutException => true,
        _ => false
    };
}
