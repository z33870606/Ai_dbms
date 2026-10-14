using System.Net.WebSockets;

namespace TableMint.WebApi.Runtime;

/// <summary>
/// 開發時把工作台頁面轉給 Vite。瀏覽器仍開 API 的網址，介面改動不必重建映像。
/// /api、/health、/swagger、/openapi 繼續由這個程式處理。
/// </summary>
public sealed class ViteDevServerProxy
{
    private static readonly string[] BackendPrefixes =
    [
        "/api",
        "/health",
        "/swagger",
        "/openapi",
    ];

    private static readonly HashSet<string> HopByHop = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection",
        "Keep-Alive",
        "Proxy-Connection",
        "Transfer-Encoding",
        "Upgrade",
        "TE",
        "Trailer",
        "Host",
    };

    private readonly RequestDelegate _next;
    private readonly Uri _origin;
    private readonly HttpClient _http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = System.Net.DecompressionMethods.None,
    })
    {
        Timeout = TimeSpan.FromMinutes(2),
    };

    public ViteDevServerProxy(RequestDelegate next, string origin)
    {
        _next = next;
        _origin = new Uri(origin.TrimEnd('/') + "/");
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (IsBackendPath(context.Request.Path))
        {
            await _next(context);
            return;
        }

        try
        {
            if (context.WebSockets.IsWebSocketRequest)
            {
                await ProxyWebSocketAsync(context);
                return;
            }

            await ProxyHttpAsync(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // 瀏覽器已中斷。
        }
        catch (Exception exception) when (exception is HttpRequestException or WebSocketException)
        {
            if (context.Response.HasStarted)
            {
                throw;
            }

            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync("介面開發伺服器尚未就緒。請稍候再重新整理。");
        }
    }

    internal static bool IsBackendPath(PathString path)
    {
        var value = path.Value ?? "";
        return BackendPrefixes.Any(prefix =>
            value.Equals(prefix, StringComparison.OrdinalIgnoreCase)
            || value.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase));
    }

    private Uri TargetOf(HttpRequest request, string scheme)
    {
        // 設定 Scheme 會把 Port 重設成該協定的預設埠，所以埠必須在最後寫回。
        var builder = new UriBuilder(_origin)
        {
            Path = request.Path.Value ?? "/",
            Query = request.QueryString.Value?.TrimStart('?') ?? "",
        };
        var port = _origin.Port;
        builder.Scheme = scheme;
        builder.Port = port;
        return builder.Uri;
    }

    private async Task ProxyHttpAsync(HttpContext context)
    {
        var target = TargetOf(context.Request, _origin.Scheme);
        using var message = new HttpRequestMessage(new HttpMethod(context.Request.Method), target);
        if (context.Request.ContentLength is > 0 || HasBody(context.Request.Method))
        {
            message.Content = new StreamContent(context.Request.Body);
        }

        foreach (var header in context.Request.Headers)
        {
            if (HopByHop.Contains(header.Key))
            {
                continue;
            }

            if (!message.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray()))
            {
                message.Content?.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
            }
        }

        using var response = await _http.SendAsync(
            message,
            HttpCompletionOption.ResponseHeadersRead,
            context.RequestAborted);
        context.Response.StatusCode = (int)response.StatusCode;
        CopyHeaders(context, response.Headers);
        CopyHeaders(context, response.Content.Headers);
        await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
    }

    private void CopyHeaders(HttpContext context, IEnumerable<KeyValuePair<string, IEnumerable<string>>> headers)
    {
        foreach (var header in headers)
        {
            if (HopByHop.Contains(header.Key))
            {
                continue;
            }

            var values = header.Value.ToArray();
            if (header.Key.Equals("Location", StringComparison.OrdinalIgnoreCase))
            {
                values = values.Select(value => RewriteLocation(context, value)).ToArray();
            }

            context.Response.Headers[header.Key] = values;
        }
    }

    private string RewriteLocation(HttpContext context, string location)
    {
        var internalOrigin = _origin.GetLeftPart(UriPartial.Authority);
        if (!location.StartsWith(internalOrigin, StringComparison.OrdinalIgnoreCase))
        {
            return location;
        }

        var publicOrigin = $"{context.Request.Scheme}://{context.Request.Host}";
        return publicOrigin + location[internalOrigin.Length..];
    }

    private async Task ProxyWebSocketAsync(HttpContext context)
    {
        var scheme = _origin.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
        using var upstream = new ClientWebSocket();
        foreach (var protocol in context.WebSockets.WebSocketRequestedProtocols)
        {
            upstream.Options.AddSubProtocol(protocol);
        }

        await upstream.ConnectAsync(TargetOf(context.Request, scheme), context.RequestAborted);
        using var browser = await context.WebSockets.AcceptWebSocketAsync(upstream.SubProtocol);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        var browserToVite = PumpAsync(browser, upstream, cancel.Token);
        var viteToBrowser = PumpAsync(upstream, browser, cancel.Token);
        await Task.WhenAny(browserToVite, viteToBrowser);
        cancel.Cancel();
        await Task.WhenAll(SwallowCancel(browserToVite), SwallowCancel(viteToBrowser));
    }

    private static async Task PumpAsync(WebSocket source, WebSocket destination, CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        while (source.State == WebSocketState.Open && destination.State == WebSocketState.Open)
        {
            var result = await source.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                if (destination.State == WebSocketState.Open)
                {
                    await destination.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                }

                return;
            }

            await destination.SendAsync(
                buffer.AsMemory(0, result.Count),
                result.MessageType,
                result.EndOfMessage,
                cancellationToken);
        }
    }

    private static async Task SwallowCancel(Task task)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
            // 其中一端已結束。
        }
        catch (WebSocketException)
        {
            // 其中一端已關閉。
        }
    }

    private static bool HasBody(string method)
    {
        return HttpMethods.IsPost(method)
            || HttpMethods.IsPut(method)
            || HttpMethods.IsPatch(method);
    }
}
