using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>Bounded, one-request-per-connection HTTP adapter for the Stream Deck Save action.</summary>
internal sealed class LocalCommandBridge(Func<string, CancellationToken, Task<int>> execute, Action<string>? log = null, int port = LocalCommandBridge.Port) : IDisposable
{
    internal const int Port = 17864;
    // The internal port override lets socket tests use an ephemeral port; the app always uses Port.
    private readonly TcpListener _listener = new(IPAddress.Loopback, port);
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;
    internal Task Completion => _loop ?? Task.CompletedTask;
    internal IPEndPoint LocalEndpoint => (IPEndPoint)_listener.LocalEndpoint;

    internal bool Start()
    {
        if (_loop != null || _stop.IsCancellationRequested) return false;
        try
        {
            _listener.Server.ExclusiveAddressUse = true;
            _listener.Start(4);
            _loop = Task.Run(RunAsync);
            return true;
        }
        catch (SocketException ex)
        {
            _listener.Stop();
            Log($"cannot listen on 127.0.0.1:{port}: {ex.SocketErrorCode}");
            return false;
        }
    }

    private void Log(string message) => (log ?? Console.Error.WriteLine)($"ODG Stream Deck: {message}");

    private async Task RunAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                client.NoDelay = true;
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                // Leave headroom below the plugin's 900 ms timeout. No unbounded client tasks.
                deadline.CancelAfter(700);
                var stream = client.GetStream();
                try
                {
                    var (status, commandId) = await ReadRequestAsync(stream, deadline.Token);
                    if (status == 200) status = await execute(commandId!, deadline.Token).WaitAsync(deadline.Token);
                    await ReplyAsync(stream, status, deadline.Token);
                }
                catch (OperationCanceledException) when (!_stop.IsCancellationRequested)
                {
                    // Cancel queued UI work; an already running save is never interrupted halfway.
                    using var replyDeadline = new CancellationTokenSource(50);
                    try { await ReplyAsync(stream, 409, replyDeadline.Token); }
                    catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
                }
                catch (IOException) { /* Client disconnected or sent an incomplete request. */ }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log($"request failed ({ex.GetType().Name})");
                    try { await ReplyAsync(stream, 500, deadline.Token); }
                    catch (Exception writeError) when (writeError is IOException or OperationCanceledException) { }
                }
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (SocketException) when (_stop.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (_stop.IsCancellationRequested) { }
        catch (Exception ex) { Log($"listener stopped ({ex.GetType().Name})"); }
        finally { _listener.Stop(); }
    }

    internal static async Task<(int Status, string? CommandId)> ReadRequestAsync(Stream stream, CancellationToken token)
    {
        // This deliberately accepts only Content-Length framing, not chunked HTTP or pipelining.
        var header = new byte[4096];
        var length = 0;
        while (length < header.Length)
        {
            if (await stream.ReadAsync(header.AsMemory(length, 1), token) == 0) return (400, null);
            length++;
            if (length >= 4 && header[length - 4] == 13 && header[length - 3] == 10 &&
                header[length - 2] == 13 && header[length - 1] == 10) break;
        }
        if (length == header.Length) return (400, null);
        var lines = Encoding.ASCII.GetString(header, 0, length - 4).Split("\r\n");
        var request = lines[0].Split(' ');
        if (request.Length != 3 || request[2] != "HTTP/1.1") return (400, null);
        if (request[1] != "/api/command") return (404, null);
        if (request[0] != "POST") return (400, null);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.AsSpan(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0 || !headers.TryAdd(line[..colon], line[(colon + 1)..].Trim())) return (400, null);
        }
        // Exact Host also prevents browser DNS rebinding; no CORS or browser-origin commands.
        if (!headers.TryGetValue("Host", out var host) || host != $"127.0.0.1:{Port}" ||
            headers.ContainsKey("Origin") || headers.ContainsKey("Transfer-Encoding") ||
            (headers.TryGetValue("Expect", out var expect) && !expect.Equals("100-continue", StringComparison.OrdinalIgnoreCase)) ||
            !headers.TryGetValue("Content-Type", out var type) ||
            !type.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase) ||
            !headers.TryGetValue("Content-Length", out var size) ||
            !int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out var bodyLength) ||
            bodyLength is <= 0 or > LocalSaveCommandHandler.MaxBodyBytes) return (400, null);
        // Windows PowerShell's Invoke-RestMethod waits for this before sending its body.
        if (headers.ContainsKey("Expect"))
            await stream.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), token);
        var body = new byte[bodyLength];
        var read = 0;
        while (read < body.Length)
        {
            var count = await stream.ReadAsync(body.AsMemory(read), token);
            if (count == 0) return (400, null);
            read += count;
        }
        return LocalSaveCommandHandler.TryParseCommand(body, out var commandId) ? (200, commandId) : (400, null);
    }

    private static Task ReplyAsync(Stream stream, int status, CancellationToken token)
    {
        var reason = status switch { 200 => "OK", 400 => "Bad Request", 404 => "Not Found", 409 => "Conflict", _ => "Internal Server Error" };
        var body = status == 200 ? "{\"ok\":true}" : "{\"ok\":false}";
        var response = $"HTTP/1.1 {status} {reason}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n{body}";
        return stream.WriteAsync(Encoding.ASCII.GetBytes(response), token).AsTask();
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested) return;
        _stop.Cancel();
        _listener.Stop();
    }
}
