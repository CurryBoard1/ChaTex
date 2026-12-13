using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace ChaTex.Services;

/// <summary>
/// Puente local hacia Roblox. ChaTex encola scripts y un loader que corre
/// dentro del cliente los retira por long-poll y devuelve la salida por /log.
/// </summary>
public sealed class RobloxBridge : IDisposable
{
    public const int DefaultPort = 8734;

    private readonly HttpListener _listener = new();
    private readonly Channel<string> _channel = Channel.CreateUnbounded<string>();
    private CancellationTokenSource? _cts;

    public int Port { get; }
    public DateTime LastPollUtc { get; private set; } = DateTime.MinValue;
    public event Action<string>? LogReceived;

    public RobloxBridge(int port = DefaultPort) => Port = port;

    public void Start()
    {
        _listener.Prefixes.Add($"http://localhost:{Port}/");
        _listener.Start();
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => LoopAsync(_cts.Token));
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); }
            catch { break; }
            _ = Task.Run(() => HandleAsync(ctx, ct));
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        try
        {
            switch (ctx.Request.Url!.AbsolutePath)
            {
                case "/next":
                    LastPollUtc = DateTime.UtcNow;
                    string? code = await WaitForScriptAsync(ct);
                    if (code is null)
                    {
                        ctx.Response.StatusCode = 204;
                        break;
                    }
                    byte[] bytes = Encoding.UTF8.GetBytes(code);
                    ctx.Response.ContentType = "text/plain; charset=utf-8";
                    await ctx.Response.OutputStream.WriteAsync(bytes, CancellationToken.None);
                    break;

                case "/log":
                    using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                        LogReceived?.Invoke(await reader.ReadToEndAsync());
                    break;
            }
        }
        catch
        {
            try { ctx.Response.StatusCode = 500; } catch { /* ya cerrado */ }
        }
        finally
        {
            try { ctx.Response.Close(); } catch { /* cliente cortó */ }
        }
    }

    private async Task<string?> WaitForScriptAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));

        try
        {
            return await _channel.Reader.ReadAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    public void Push(string code) => _channel.Writer.TryWrite(code);

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener.Close(); } catch { }
    }
}