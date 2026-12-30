using System.Net;
using System.Text;
using DownKyi.Core.Aria2cNet.Client.Entity;
using Newtonsoft.Json;

namespace DownKyi.Core.Aria2cNet.Client;

/// <summary>
/// http://aria2.github.io/manual/en/html/aria2c.html#methods
/// </summary>
public sealed partial class AriaClient
{
    private const string JSONRPC = "2.0";
    private static readonly AriaRpcHttpTransport HttpTransport = new();
    private readonly Func<Uri, string, CancellationToken, Task<string?>> _requestAsync;
    private readonly Uri _rpcUri;
    private readonly string _token;

    public Uri WebSocketUri => new UriBuilder(_rpcUri)
    {
        Scheme = string.Equals(_rpcUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            ? "wss"
            : "ws"
    }.Uri;

    public AriaClient(
        string host,
        int listenPort,
        string token)
        : this(
            host,
            listenPort,
            token,
            static (url, parameters, cancellationToken) =>
                HttpTransport.RequestAsync(url, parameters, cancellationToken))
    {
    }

    internal AriaClient(
        string host,
        int listenPort,
        string token,
        Func<Uri, string, Task<string?>> requestAsync)
        : this(
            host,
            listenPort,
            token,
            (url, parameters, _) => requestAsync(url, parameters))
    {
        ArgumentNullException.ThrowIfNull(requestAsync);
    }

    internal AriaClient(
        string host,
        int listenPort,
        string token,
        Func<Uri, string, CancellationToken, Task<string?>> requestAsync)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentOutOfRangeException.ThrowIfLessThan(listenPort, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(listenPort, 65535);
        if (!Uri.TryCreate(host, UriKind.Absolute, out var hostUri)
            || (!string.Equals(hostUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(hostUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("The aria2 RPC host must be an absolute HTTP or HTTPS URI.", nameof(host));
        }

        if (string.Equals(hostUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !hostUri.IsLoopback)
        {
            throw new ArgumentException(
                "Remote aria2 RPC endpoints must use HTTPS.",
                nameof(host));
        }

        if (!string.IsNullOrEmpty(hostUri.UserInfo))
        {
            throw new ArgumentException(
                "The aria2 RPC host must not contain user information.",
                nameof(host));
        }

        _rpcUri = new UriBuilder(hostUri)
        {
            Port = listenPort,
            Path = "jsonrpc",
            Query = string.Empty,
            Fragment = string.Empty
        }.Uri;
        ArgumentNullException.ThrowIfNull(token);
        if (token.Length > 0 && string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException(
                "The aria2 RPC secret must be empty or contain a non-whitespace value.",
                nameof(token));
        }

        if (token.Any(char.IsControl))
        {
            throw new ArgumentException(
                "The aria2 RPC secret contains a control character.",
                nameof(token));
        }

        _token = token;
        _requestAsync = requestAsync ?? throw new ArgumentNullException(nameof(requestAsync));
    }

    /// <summary>
    /// 发送http请求，并将返回的json反序列化
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="ariaSend"></param>
    /// <returns></returns>
    private async Task<T> GetRpcResponseAsync<T>(
        AriaSendData ariaSend,
        CancellationToken cancellationToken = default)
        where T : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_token.Length == 0
            && ariaSend.Params.Count > 0
            && ariaSend.Params[0] is string firstParameter
            && string.Equals(firstParameter, "token:", StringComparison.Ordinal))
        {
            ariaSend.Params = ariaSend.Params.Skip(1).ToArray();
        }

        // 去掉null
        var jsonSetting = new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore };
        // 转换为json字符串
        string sendJson = JsonConvert.SerializeObject(ariaSend, Formatting.Indented, jsonSetting);
        // 向服务器请求数据
        var result = await _requestAsync(
            _rpcUri,
            sendJson,
            cancellationToken).ConfigureAwait(false);
        if (result == null)
        {
            throw new HttpRequestException("aria2 RPC retry attempts were exhausted.");
        }

        return DeserializeRpcResponse<T>(result);
    }

    internal static T DeserializeRpcResponse<T>(string response)
        where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(response);
        var aria = JsonConvert.DeserializeObject<T>(response);
        return aria ?? throw new JsonSerializationException("aria2 RPC returned an empty JSON value.");
    }

}

internal sealed class AriaRpcHttpTransport : IDisposable
{
    private readonly SocketsHttpHandler _directHandler = new() { AllowAutoRedirect = false, UseProxy = false };
    private readonly SocketsHttpHandler _proxiedHandler = new() { AllowAutoRedirect = false, UseProxy = true };
    private readonly HttpMessageInvoker _directClient;
    private readonly HttpMessageInvoker _proxiedClient;
    private readonly TimeSpan _requestTimeout;

    public AriaRpcHttpTransport(IWebProxy? proxy = null, TimeSpan? requestTimeout = null)
    {
        _requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(100);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_requestTimeout, TimeSpan.Zero);
        _proxiedHandler.Proxy = proxy;
        _directClient = new HttpMessageInvoker(_directHandler, disposeHandler: false);
        try
        {
            _proxiedClient = new HttpMessageInvoker(_proxiedHandler, disposeHandler: false);
        }
        catch
        {
            _directClient.Dispose();
            _directHandler.Dispose();
            _proxiedHandler.Dispose();
            throw;
        }
    }

    public async Task<string?> RequestAsync(
        Uri url,
        string parameters,
        CancellationToken cancellationToken)
    {
        // Keep the existing RPC deadline while owning separate local/remote connection pools.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_requestTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(parameters, Encoding.UTF8, "application/json")
        };
        var client = url.IsLoopback ? _directClient : _proxiedClient;
        try
        {
            using var response = await client.SendAsync(
                request,
                deadline.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                var body = await response.Content.ReadAsStringAsync(deadline.Token).ConfigureAwait(false);
                return ReadErrorResponse(parameters, body);
            }

            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (
            deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("aria2 RPC request exceeded its deadline.", exception);
        }
    }

    // aria2 sends method errors (including stale GIDs) as HTTP 400. Only a correlated
    // error envelope may enter the same typed response path as HTTP 200.
    internal static string ReadErrorResponse(string parameters, string body)
    {
        try
        {
            var options = new System.Text.Json.JsonDocumentOptions { AllowDuplicateProperties = false };
            using var request = System.Text.Json.JsonDocument.Parse(parameters, options);
            using var response = System.Text.Json.JsonDocument.Parse(body, options);
            var root = response.RootElement;
            if (request.RootElement.TryGetProperty("id", out var id)
                && !string.IsNullOrEmpty(id.GetString())
                && root.TryGetProperty("id", out var echoed) && echoed.ValueEquals(id.GetString())
                && root.TryGetProperty("jsonrpc", out var version) && version.ValueEquals("2.0")
                && !root.TryGetProperty("result", out _)
                && root.TryGetProperty("error", out var error)
                && error.TryGetProperty("code", out var code) && code.TryGetInt32(out _)
                && error.TryGetProperty("message", out var message)
                && message.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                return body;
            }
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidOperationException)
        {
            throw InvalidResponse();
        }

        throw InvalidResponse();

        static HttpRequestException InvalidResponse() =>
            new("aria2 RPC returned an invalid HTTP 400 response.", null, HttpStatusCode.BadRequest);
    }

    public void Dispose()
    {
        _directClient.Dispose();
        _proxiedClient.Dispose();
        _directHandler.Dispose();
        _proxiedHandler.Dispose();
    }
}
