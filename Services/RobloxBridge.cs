using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.IO;
using System.Threading;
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
    private readonly ConcurrentQueue<string> _queue = new();
    private readonly SemaphoreSlim _signal = new(0, int.MaxValue);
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
            _ = Task.Run(() => HandleAsync(ctx));
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx)
    {
        try
        {
            switch (ctx.Request.Url!.AbsolutePath)
            {
                case "/next":
                    LastPollUtc = DateTime.UtcNow;
                    if (!await _signal.WaitAsync(TimeSpan.FromSeconds(25)) || !_queue.TryDequeue(out string? code))
                    {
                        ctx.Response.StatusCode = 204;
                        break;
                    }
                    byte[] bytes = Encoding.UTF8.GetBytes(code);
                    ctx.Response.ContentType = "text/plain; charset=utf-8";
                    await ctx.Response.OutputStream.WriteAsync(bytes);
                    break;

                case "/log":
                    using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                        LogReceived?.Invoke(await reader.ReadToEndAsync());
                    break;
            }
        }
        finally
        {
            try { ctx.Response.Close(); } catch { /* cliente cortó */ }
        }
    }

    public void Push(string code)
    {
        _queue.Enqueue(code);
        _signal.Release();
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener.Close(); } catch { }
    }
}