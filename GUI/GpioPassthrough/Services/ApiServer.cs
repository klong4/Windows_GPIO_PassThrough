using System.Net;
using System.Text;
using System.Text.Json;

namespace GpioPassthrough.Services;

/// <summary>
/// HTTP API server for network access to GPIO controls.
/// </summary>
public class ApiServer : IDisposable
{
    private readonly HttpListener _listener;
    private readonly SerialService _serialService;
    private CancellationTokenSource? _cts;
    private Task? _listenerTask;
    private bool _disposed;
    private int _port;

    public event Action<string>? RequestReceived;
    public event Action<string>? ErrorOccurred;

    public bool IsRunning { get; private set; }
    public int Port => _port;

    public ApiServer(SerialService serialService)
    {
        _serialService = serialService;
        _listener = new HttpListener();
    }

    public void Start(int port = 5000)
    {
        if (IsRunning) return;

        _port = port;
        _listener.Prefixes.Clear();
        _listener.Prefixes.Add($"http://+:{port}/");

        try
        {
            _listener.Start();
            _cts = new CancellationTokenSource();
            _listenerTask = Task.Run(() => ListenAsync(_cts.Token));
            IsRunning = true;
            RequestReceived?.Invoke($"API server started on port {port}");
        }
        catch (HttpListenerException ex)
        {
            ErrorOccurred?.Invoke($"Failed to start API server: {ex.Message}. Try running as Administrator or use: netsh http add urlacl url=http://+:{port}/ user=Everyone");
        }
    }

    public void Stop()
    {
        if (!IsRunning) return;

        _cts?.Cancel();
        _listener.Stop();
        IsRunning = false;
        RequestReceived?.Invoke("API server stopped");
    }

    private async Task ListenAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener.IsListening)
        {
            try
            {
                var context = await _listener.GetContextAsync().WaitAsync(ct);
                _ = Task.Run(() => HandleRequestAsync(context), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke($"Listener error: {ex.Message}");
            }
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext context)
    {
        var request = context.Request;
        var response = context.Response;

        // Add CORS headers
        response.Headers.Add("Access-Control-Allow-Origin", "*");
        response.Headers.Add("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
        response.Headers.Add("Access-Control-Allow-Headers", "Content-Type");

        if (request.HttpMethod == "OPTIONS")
        {
            response.StatusCode = 200;
            response.Close();
            return;
        }

        var path = request.Url?.AbsolutePath.ToLower() ?? "/";
        RequestReceived?.Invoke($"API: {request.HttpMethod} {path}");

        try
        {
            var result = await ProcessRequestAsync(request.HttpMethod, path, request);
            await SendJsonResponseAsync(response, result.statusCode, result.body);
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke($"Request error: {ex.Message}");
            await SendJsonResponseAsync(response, 500, new { error = ex.Message });
        }
    }

    private async Task<(int statusCode, object body)> ProcessRequestAsync(string method, string path, HttpListenerRequest request)
    {
        // Check if serial is connected
        if (!_serialService.IsConnected && path != "/status" && path != "/")
        {
            return (503, new { error = "Device not connected" });
        }

        return path switch
        {
            "/" or "/status" => (200, new
            {
                status = "ok",
                connected = _serialService.IsConnected,
                endpoints = new[]
                {
                    "GET  /status - API and connection status",
                    "GET  /pins - Get all pin states",
                    "POST /mode/download - Set download mode (BOOT0=HIGH, BOOT1=LOW)",
                    "POST /mode/normal - Set normal mode (BOOT0=LOW, BOOT1=LOW)",
                    "POST /reset - Pulse reset line",
                    "POST /pin/boot0/{state} - Set BOOT0 (state: high/low or 1/0)",
                    "POST /pin/boot1/{state} - Set BOOT1 (state: high/low or 1/0)",
                    "POST /pin/reset/{state} - Set RESET (state: high/low or 1/0)"
                }
            }),

            "/pins" => await GetPinsAsync(),

            "/mode/download" when method == "POST" => await SetModeAsync("download"),
            "/mode/normal" when method == "POST" => await SetModeAsync("normal"),

            "/reset" when method == "POST" => await PulseResetAsync(),

            _ when path.StartsWith("/pin/") && method == "POST" => await SetPinAsync(path),

            _ => (404, new { error = "Endpoint not found" })
        };
    }

    private async Task<(int, object)> GetPinsAsync()
    {
        var tcs = new TaskCompletionSource<string>();
        void handler(string data)
        {
            if (data.Contains("\"boot0\"") && data.Contains("\"boot1\""))
                tcs.TrySetResult(data);
        }

        _serialService.DataReceived += handler;
        _serialService.SendCommand("{\"cmd\":\"get\",\"pin\":\"all\"}");

        try
        {
            var result = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
            return (200, JsonSerializer.Deserialize<object>(result)!);
        }
        catch (TimeoutException)
        {
            return (504, new { error = "Device timeout" });
        }
        finally
        {
            _serialService.DataReceived -= handler;
        }
    }

    private async Task<(int, object)> SetModeAsync(string mode)
    {
        var tcs = new TaskCompletionSource<string>();
        void handler(string data)
        {
            if (data.Contains($"\"mode\":\"{mode}\""))
                tcs.TrySetResult(data);
        }

        _serialService.DataReceived += handler;
        _serialService.SendCommand($"{{\"cmd\":\"mode\",\"mode\":\"{mode}\"}}");

        try
        {
            var result = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
            return (200, JsonSerializer.Deserialize<object>(result)!);
        }
        catch (TimeoutException)
        {
            return (504, new { error = "Device timeout" });
        }
        finally
        {
            _serialService.DataReceived -= handler;
        }
    }

    private async Task<(int, object)> PulseResetAsync()
    {
        var tcs = new TaskCompletionSource<string>();
        void handler(string data)
        {
            if (data.Contains("\"reset_pulse\""))
                tcs.TrySetResult(data);
        }

        _serialService.DataReceived += handler;
        _serialService.SendCommand("{\"cmd\":\"reset\"}");

        try
        {
            var result = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
            return (200, JsonSerializer.Deserialize<object>(result)!);
        }
        catch (TimeoutException)
        {
            return (504, new { error = "Device timeout" });
        }
        finally
        {
            _serialService.DataReceived -= handler;
        }
    }

    private async Task<(int, object)> SetPinAsync(string path)
    {
        // Parse /pin/{name}/{state}
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3)
            return (400, new { error = "Invalid path. Use /pin/{boot0|boot1|reset}/{high|low|1|0}" });

        var pinName = parts[1].ToLower();
        var stateStr = parts[2].ToLower();

        if (pinName != "boot0" && pinName != "boot1" && pinName != "reset")
            return (400, new { error = "Invalid pin. Use boot0, boot1, or reset" });

        bool state = stateStr switch
        {
            "high" or "1" or "true" => true,
            "low" or "0" or "false" => false,
            _ => throw new ArgumentException("Invalid state. Use high/low or 1/0")
        };

        var tcs = new TaskCompletionSource<string>();
        void handler(string data)
        {
            if (data.Contains($"\"pin\":\"{pinName}\""))
                tcs.TrySetResult(data);
        }

        _serialService.DataReceived += handler;
        _serialService.SendCommand($"{{\"cmd\":\"set\",\"pin\":\"{pinName}\",\"state\":{state.ToString().ToLower()}}}");

        try
        {
            var result = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
            return (200, JsonSerializer.Deserialize<object>(result)!);
        }
        catch (TimeoutException)
        {
            return (504, new { error = "Device timeout" });
        }
        finally
        {
            _serialService.DataReceived -= handler;
        }
    }

    private async Task SendJsonResponseAsync(HttpListenerResponse response, int statusCode, object body)
    {
        response.StatusCode = statusCode;
        response.ContentType = "application/json";

        var json = JsonSerializer.Serialize(body, new JsonSerializerOptions { WriteIndented = true });
        var buffer = Encoding.UTF8.GetBytes(json);

        response.ContentLength64 = buffer.Length;
        await response.OutputStream.WriteAsync(buffer);
        response.Close();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _listener.Close();
        _cts?.Dispose();
        GC.SuppressFinalize(this);
    }
}
