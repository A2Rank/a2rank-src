using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Aion2Meter.Core;

namespace Aion2Meter.App;

/// <summary>
/// The connection to the party cooldown relay (docs/PARTY_COOLDOWN.md): TLS to our server with the pinned certificate, one JSON object per line.
/// It sends who I am and who is in my party, and my casts; it gives the casts of others to <see cref="CastReceived"/> (on a background thread). It reconnects by itself while started.
/// </summary>
internal sealed class RelayClient : IDisposable
{
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private StreamWriter? _writer;
    private string _me = "";
    private string[] _party = [];
    private int _failures;
    private string _dev = "";

    /// <summary>The server does not know my developer token (the code was taken away): the feature must be locked again.</summary>
    public event Action? DevRefused;

    /// <summary>The sender (a character id of my party) and the cast.</summary>
    public event Action<string, RelayCast>? CastReceived;

    public bool Running => _cts is not null;
    public bool Connected { get; private set; }

    /// <summary>Starts (or restarts, when I am another character) the connection; the party is sent as soon as it is connected.</summary>
    public void Start(string me, IEnumerable<string> party, string devToken)
    {
        lock (_gate)
        {
            _dev = devToken;
            var next = party.ToArray();
            if (_cts is not null && _me == me)
            {
                if (!next.SequenceEqual(_party)) { _party = next; Send(PartyLine()); }
                return;
            }
            _party = next;
            Stop();
            if (!DataUploader.Configured) return;
            _me = me;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _ = Task.Run(() => Run(me, token));
        }
    }

    public void SetParty(IEnumerable<string> party)
    {
        lock (_gate)
        {
            var next = party.ToArray();
            if (next.SequenceEqual(_party)) return;
            _party = next;
            Send(PartyLine());
        }
    }

    public void SendCast(RelayCast cast) => Send("{\"cast\":" + cast.ToJson() + "}");

    public void Stop()
    {
        lock (_gate)
        {
            // (the cancel runs the closing of the connection inline: done on a pool thread, the UI thread would wait 100-350 ms for it; logs 2026-12-13..15)
            if (_cts is { } old) _ = Task.Run(old.Cancel);   // (not disposed: the loop may still look at its token)
            _cts = null;
            _writer = null;
            Connected = false;
            _me = "";
        }
    }

    public void Dispose() => Stop();

    /// <summary>Asks the server whether the developer code is right; the answer is a token the app keeps instead of the code.</summary>
    public static async Task<(string? Token, string Error)> Unlock(string code)
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(DataUploader.RelayHost, DataUploader.RelayPort, limit.Token);
            using var tls = new SslStream(tcp.GetStream(), false, (_, certificate, _, _) => DataUploader.RelayPinMatches(certificate));
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = DataUploader.RelayHost }, limit.Token);
            var utf8 = new UTF8Encoding(false);
            var writer = new StreamWriter(tls, utf8) { NewLine = "\n" };
            using var reader = new StreamReader(tls, utf8);
            await writer.WriteLineAsync(JsonSerializer.Serialize(new Dictionary<string, object> { ["hello"] = 1, ["unlock"] = 1, ["key"] = DataUploader.AppKey, ["code"] = code }).AsMemory(), limit.Token);
            await writer.FlushAsync(limit.Token);
            using var doc = JsonDocument.Parse(await reader.ReadLineAsync(limit.Token) ?? "{}");
            if (doc.RootElement.TryGetProperty("token", out var token) && token.GetString() is { Length: > 0 } value) return (value, "");
            return (null, doc.RootElement.TryGetProperty("err", out var err) ? err.GetString() ?? "?" : "no answer");
        }
        catch (Exception ex) { return (null, "connect: " + ex.GetType().Name); }
    }

    /// <summary>Sends one file (already compressed) to the developer packet store of the server.</summary>
    /// <returns>An empty text when the server took it, else why not.</returns>
    public static async Task<string> UploadPackets(string name, byte[] data, string who, string devToken)
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(DataUploader.RelayHost, DataUploader.RelayPort, limit.Token);
            using var tls = new SslStream(tcp.GetStream(), false, (_, certificate, _, _) => DataUploader.RelayPinMatches(certificate));
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = DataUploader.RelayHost }, limit.Token);
            var utf8 = new UTF8Encoding(false);
            string hello = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["hello"] = 1, ["key"] = DataUploader.AppKey, ["app"] = DataUploader.AppVersion, ["me"] = who, ["dev"] = devToken,
                ["packets"] = 1, ["name"] = name, ["size"] = data.Length,
            });
            await tls.WriteAsync(utf8.GetBytes(hello + "\n"), limit.Token);
            await tls.WriteAsync(data, limit.Token);
            await tls.FlushAsync(limit.Token);
            using var reader = new StreamReader(tls, utf8);
            using var doc = JsonDocument.Parse(await reader.ReadLineAsync(limit.Token) ?? "{}");
            if (doc.RootElement.TryGetProperty("ok", out _)) return "";
            return doc.RootElement.TryGetProperty("err", out var err) ? err.GetString() ?? "?" : "no answer";
        }
        catch (Exception ex) { return "connect: " + ex.GetType().Name; }
    }

    private string PartyLine() => JsonSerializer.Serialize(new Dictionary<string, object> { ["party"] = _party });

    private void Send(string line)
    {
        StreamWriter? writer;
        lock (_gate) writer = _writer;
        if (writer is null) return;
        try { lock (writer) { writer.WriteLine(line); writer.Flush(); } }
        catch (Exception) { /* the read loop notices the broken connection and reconnects */ }
    }

    private async Task Run(string me, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await Session(me, token);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                Log.Write("relay: " + ex.GetType().Name + (ex.Message.Length > 0 ? ": " + ex.Message : ""));
            }
            lock (_gate) { Connected = false; _writer = null; }
            _failures++;
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Min(60, 2 << Math.Min(_failures, 5))) + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 1500)), token); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task Session(string me, CancellationToken token)
    {
        using var tcp = new TcpClient();
        using (var connecting = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            connecting.CancelAfter(TimeSpan.FromSeconds(10));
            await tcp.ConnectAsync(DataUploader.RelayHost, DataUploader.RelayPort, connecting.Token);
        }
        using var tls = new SslStream(tcp.GetStream(), false, (_, certificate, _, _) => DataUploader.RelayPinMatches(certificate));
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = DataUploader.RelayHost }, token);
        var utf8 = new UTF8Encoding(false);
        var writer = new StreamWriter(tls, utf8) { NewLine = "\n", AutoFlush = false };
        using var reader = new StreamReader(tls, utf8);

        string hello = JsonSerializer.Serialize(new Dictionary<string, object> { ["hello"] = 1, ["key"] = DataUploader.AppKey, ["app"] = DataUploader.AppVersion, ["me"] = me, ["dev"] = _dev });
        await writer.WriteLineAsync(hello.AsMemory(), token);
        await writer.FlushAsync(token);
        string? answer = await ReadLine(reader, token, TimeSpan.FromSeconds(10));
        using (var doc = JsonDocument.Parse(answer ?? "{}"))
        {
            if (!doc.RootElement.TryGetProperty("ok", out _))
            {
                string why = doc.RootElement.TryGetProperty("err", out var e) ? e.GetString() ?? "?" : "no answer";
                if (why == "update") DataUploader.NoteUpdateRequired();
                if (why == "dev") DevRefused?.Invoke();
                throw new IOException("refused: " + why);
            }
        }
        _failures = 0;
        lock (_gate) { _writer = writer; Connected = true; Send(PartyLine()); }
        Log.Write("relay: connected");

        using var ping = new PeriodicTimer(TimeSpan.FromSeconds(30));
        var pinger = Task.Run(async () => { while (await ping.WaitForNextTickAsync(token)) Send("{\"p\":1}"); }, token);
        try
        {
            while (true)
            {
                string? line = await ReadLine(reader, token, TimeSpan.FromSeconds(100));   // the relay answers every ping: silence means a dead connection
                if (line is null) break;
                Handle(line);
            }
        }
        finally { ping.Dispose(); }
        Log.Write("relay: connection closed");
    }

    private static async Task<string?> ReadLine(StreamReader reader, CancellationToken token, TimeSpan timeout)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout);
        try { return await reader.ReadLineAsync(limit.Token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException("no answer from the relay"); }
    }

    private void Handle(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("from", out var from) || !root.TryGetProperty("cast", out var cast)) return;
            if (from.GetString() is { } sender && RelayCast.Parse(cast) is { } parsed) CastReceived?.Invoke(sender, parsed);
        }
        catch (JsonException) { }
    }
}
