using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Networking;
using Windows.Networking.Sockets;
using Windows.Security.Credentials;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Certificates;
using Windows.Security.Cryptography.Core;
using Windows.Storage;

// The connection to the user's own server, with no interface.
//
// Why a plain StreamSocket and our own HTTP and WebSocket: the server's certificate is self-signed, so it has to be
// compared with the one seen at pairing BEFORE the token leaves the phone. On build 15063 a StreamSocket lets us do
// exactly that: the TLS handshake ends in ConnectAsync, Information.ServerCertificate is read, and not one byte of
// ours has been sent. HttpClient on 15063 has no validation callback (it came in 16299) and only shows the
// certificate after the request, token included, is gone. MessageWebSocket has a callback, but pairing and files
// are plain HTTPS and would still need this; one checked path is easier to trust than two.
// The errors ignored below are only those a self-signed certificate raises, on this socket alone; the fingerprint
// is what decides.
namespace Navegador
{
    enum RemoteFail { None, Unreachable, Certificate, Unauthorized, PairRefused, Replaced, Server }
    enum RemoteState { Offline, Connecting, Online }

    class RemoteException : Exception
    {
        public readonly RemoteFail Why;
        public RemoteException(RemoteFail why) : base(why.ToString()) { Why = why; }
    }

    class PairedServer { public ServerAddress Address; public string Token, Print; }

    // The token and the certificate's fingerprint stay in the phone's credential vault.
    static class RemoteStore
    {
        const string Resource = "MeuLabRemote", Consent = "remotoAviso";

        static void RemoveCredentials()
        {
            var vault = new PasswordVault();
            try { foreach (var c in vault.FindAllByResource(Resource)) vault.Remove(c); }
            catch (Exception) { }     // nothing kept
        }

        public static PairedServer Load()
        {
            try
            {
                var all = new PasswordVault().FindAllByResource(Resource);
                if (all.Count == 0) return null;
                var c = all[0];
                c.RetrievePassword();
                string[] p = c.Password.Split('|');
                var a = ServerAddress.Parse(c.UserName);
                if (a == null || p.Length != 2 || !PairCode.IsHex64(p[0]) || !PairCode.IsHex64(p[1])) return null;
                return new PairedServer { Address = a, Token = p[0], Print = p[1] };
            }
            catch (Exception) { return null; }
        }

        public static void Save(PairedServer s)
        {
            RemoveCredentials();
            new PasswordVault().Add(new PasswordCredential(Resource, s.Address.Key, s.Token + "|" + s.Print));
        }

        public static void Forget()
        {
            RemoveCredentials();
            ApplicationData.Current.LocalSettings.Values.Remove(Consent);
        }

        // The yes to "what goes to the server" is for one server.
        public static bool Agreed(ServerAddress a) { return ApplicationData.Current.LocalSettings.Values[Consent] as string == a.Key; }
        public static void Agree(ServerAddress a) { ApplicationData.Current.LocalSettings.Values[Consent] = a.Key; }
    }

    // One TLS connection whose certificate was looked at before anything was written.
    class RemoteLink : IDisposable
    {
        StreamSocket socket;
        public Stream In, Out;
        public string Print;

        // pin null: pairing, where the fingerprint is only proved afterwards with the code.
        public static async Task<RemoteLink> Open(ServerAddress a, string pin)
        {
            var link = new RemoteLink { socket = new StreamSocket() };
            try
            {
                var ignore = link.socket.Control.IgnorableServerCertificateErrors;
                ignore.Add(ChainValidationResult.Untrusted);
                ignore.Add(ChainValidationResult.InvalidName);
                ignore.Add(ChainValidationResult.IncompleteChain);
                ignore.Add(ChainValidationResult.Expired);
                link.socket.Control.NoDelay = true;
                using (var limit = new CancellationTokenSource(15000))
                    await link.socket.ConnectAsync(new HostName(a.Host), a.Port.ToString(), SocketProtectionLevel.Tls12).AsTask(limit.Token);
                var cert = link.socket.Information.ServerCertificate;
                if (cert == null) throw new RemoteException(RemoteFail.Certificate);
                var hash = HashAlgorithmProvider.OpenAlgorithm(HashAlgorithmNames.Sha256).HashData(cert.GetCertificateBlob());
                link.Print = CryptographicBuffer.EncodeToHexString(hash).ToLowerInvariant();
                if (pin != null && !PairCode.Same(pin, link.Print)) throw new RemoteException(RemoteFail.Certificate);
                link.In = link.socket.InputStream.AsStreamForRead();
                link.Out = link.socket.OutputStream.AsStreamForWrite();
                return link;
            }
            catch (RemoteException) { link.Dispose(); throw; }
            catch (Exception) { link.Dispose(); throw new RemoteException(RemoteFail.Unreachable); }
        }

        public async Task Write(byte[] data)
        {
            await Out.WriteAsync(data, 0, data.Length);
            await Out.FlushAsync();
        }

        public void Dispose()
        {
            var s = socket;
            socket = null;
            try { if (s != null) s.Dispose(); }
            catch (Exception) { }
        }
    }

    // Use from the interface thread; the events arrive on it.
    class RemoteClient
    {
        const int MaxMessage = 16 << 20;
        public readonly PairedServer Server;
        public RemoteState State { get; private set; }
        public event Action<RemoteState, RemoteFail> StateChanged;
        public event Action<Dictionary<string, object>> Message;
        public Func<byte[], Task> Frame;      // the next message is read only after the picture is drawn

        CancellationTokenSource run;
        RemoteLink link;
        SemaphoreSlim gate = new SemaphoreSlim(1, 1);

        public RemoteClient(PairedServer server) { Server = server; }

        static byte[] RandomBytes(uint n) { return CryptographicBuffer.GenerateRandom(n).ToArray(); }

        static string Sign(string code, string text)
        {
            var alg = MacAlgorithmProvider.OpenAlgorithm(MacAlgorithmNames.HmacSha256);
            var key = alg.CreateKey(CryptographicBuffer.ConvertStringToBinary(code, BinaryStringEncoding.Utf8));
            var mac = CryptographicEngine.Sign(key, CryptographicBuffer.ConvertStringToBinary(text, BinaryStringEncoding.Utf8));
            return CryptographicBuffer.EncodeToHexString(mac).ToLowerInvariant();
        }

        // Keeps the server only after it has proved that it knows the code over the same certificate we see.
        public static async Task<PairedServer> Pair(ServerAddress a, string code, string deviceName)
        {
            using (var l = await RemoteLink.Open(a, null))
            using (var limit = new CancellationTokenSource(20000))
            using (limit.Token.Register(l.Dispose))
            {
                try
                {
                    var body = Encoding.UTF8.GetBytes(Json.Write(new Dictionary<string, object> { { "proof", Sign(code, PairCode.ClientText(l.Print)) }, { "name", deviceName } }));
                    await l.Write(Http.Request("POST", "/pair", a.Key, null, body.Length, "Content-Type: application/json", "Connection: close"));
                    await l.Write(body);
                    var head = await Http.ReadHead(l.In);
                    if (head.Status == 403) throw new RemoteException(RemoteFail.PairRefused);
                    if (head.Status != 200) throw new RemoteException(RemoteFail.Server);
                    var buffer = new MemoryStream();
                    await Http.ReadBody(l.In, head, buffer, 4096);
                    var reply = Json.Object(Encoding.UTF8.GetString(buffer.ToArray()));
                    if (reply == null) throw new RemoteException(RemoteFail.Server);
                    if (!PairCode.Same(Json.Str(reply, "proof"), Sign(code, PairCode.ServerText(l.Print)))) throw new RemoteException(RemoteFail.Certificate);
                    string token = Json.Str(reply, "token");
                    if (!PairCode.IsHex64(token)) throw new RemoteException(RemoteFail.Server);
                    var server = new PairedServer { Address = a, Token = token, Print = l.Print };
                    RemoteStore.Save(server);
                    return server;
                }
                catch (RemoteException) { throw; }
                catch (Exception) { throw new RemoteException(RemoteFail.Unreachable); }
            }
        }

        public void Start()
        {
            Stop();
            run = new CancellationTokenSource();
            Run(run.Token);
        }

        public void Stop()
        {
            var r = run;
            run = null;
            if (r == null) return;
            r.Cancel();
            var l = link;
            link = null;
            if (l != null) Close(l);
            Set(RemoteState.Offline, RemoteFail.None);
        }

        // A goodbye if the line is free, then the socket goes either way.
        async void Close(RemoteLink l)
        {
            try
            {
                var bye = Say(l, 8, new byte[] { 3, 232 });
                await Task.WhenAny(bye, Task.Delay(500));
            }
            catch (Exception) { }
            l.Dispose();
        }

        void Set(RemoteState s, RemoteFail why)
        {
            State = s;
            var h = StateChanged;
            if (h != null) h(s, why);
        }

        async Task Say(RemoteLink l, int op, byte[] data)
        {
            var g = gate;
            await g.WaitAsync();
            try { await l.Write(WsReader.Encode(op, data, RandomBytes(4))); }
            finally { g.Release(); }
        }

        // Dropped when there is no connection: nothing typed is kept to be sent later.
        public async void Send(string json)
        {
            var l = link;
            if (l == null || State != RemoteState.Online) return;
            try { await Say(l, 1, Encoding.UTF8.GetBytes(json)); }
            catch (Exception) { l.Dispose(); }     // the reading side notices and reconnects
        }

        async void Run(CancellationToken stop)
        {
            int wait = 1;
            while (!stop.IsCancellationRequested)
            {
                var why = RemoteFail.Unreachable;
                RemoteLink l = null;
                try
                {
                    Set(RemoteState.Connecting, RemoteFail.None);
                    l = await RemoteLink.Open(Server.Address, Server.Print);
                    if (stop.IsCancellationRequested) { l.Dispose(); return; }
                    var line = l;
                    long last = DateTime.UtcNow.Ticks;
                    // The server pings every 30 s: silence for much longer means the line is dead.
                    using (new Timer(_ => { if (DateTime.UtcNow.Ticks - Interlocked.Read(ref last) > TimeSpan.TicksPerSecond * 75) line.Dispose(); }, null, 15000, 15000))
                    {
                        string key = Convert.ToBase64String(RandomBytes(16));
                        await l.Write(Http.Request("GET", "/ws", Server.Address.Key, Server.Token, -1,
                            "Upgrade: websocket", "Connection: Upgrade", "Sec-WebSocket-Version: 13", "Sec-WebSocket-Key: " + key));
                        var head = await Http.ReadHead(l.In);
                        if (stop.IsCancellationRequested) return;
                        if (head.Status == 401) throw new RemoteException(RemoteFail.Unauthorized);
                        var sha = HashAlgorithmProvider.OpenAlgorithm(HashAlgorithmNames.Sha1)
                            .HashData(CryptographicBuffer.ConvertStringToBinary(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11", BinaryStringEncoding.Utf8));
                        if (head.Status != 101 || head["Sec-WebSocket-Accept"] != CryptographicBuffer.EncodeToBase64String(sha)) throw new RemoteException(RemoteFail.Server);
                        gate = new SemaphoreSlim(1, 1);
                        link = l;
                        Set(RemoteState.Online, RemoteFail.None);
                        Log.Write("remoto: conectado");
                        var reader = new WsReader(l.In, MaxMessage);
                        while (!stop.IsCancellationRequested)
                        {
                            var m = await reader.Read();
                            if (stop.IsCancellationRequested) return;
                            Interlocked.Exchange(ref last, DateTime.UtcNow.Ticks);
                            wait = 1;
                            if (m.Op == 1)
                            {
                                var d = Json.Object(Encoding.UTF8.GetString(m.Data));
                                var h = Message;
                                if (d != null && h != null) h(d);
                            }
                            else if (m.Op == 2) { if (Frame != null) await Frame(m.Data); Interlocked.Exchange(ref last, DateTime.UtcNow.Ticks); }
                            else if (m.Op == 9) await Say(l, 10, m.Data);
                            else if (m.Op == 8)
                            {
                                int code = m.Data.Length >= 2 ? m.Data[0] << 8 | m.Data[1] : 1005;
                                if (code == 4000) throw new RemoteException(RemoteFail.Replaced);
                                why = code == 1011 ? RemoteFail.Server : RemoteFail.Unreachable;
                                await Say(l, 8, m.Data);
                                break;
                            }
                        }
                    }
                }
                catch (RemoteException e) { why = e.Why; }
                catch (Exception) { }
                finally
                {
                    if (l != null) l.Dispose();
                    if (link == l) link = null;
                }
                if (stop.IsCancellationRequested) return;
                Log.Write("remoto: desligado, " + why);
                Set(RemoteState.Offline, why);
                // These need the person: trying again would not help, or would fight another phone.
                if (why == RemoteFail.Certificate || why == RemoteFail.Unauthorized || why == RemoteFail.Replaced) return;
                try { await Task.Delay(wait * 1000, stop); }
                catch (OperationCanceledException) { return; }
                wait = Math.Min(30, wait * 2);
            }
        }

        // ---- files: each on its own checked connection ----

        public async Task Download(string id, Stream to)
        {
            using (var l = await RemoteLink.Open(Server.Address, Server.Print))
            {
                await l.Write(Http.Request("GET", "/file/" + Uri.EscapeDataString(id), Server.Address.Key, Server.Token, -1, "Connection: close"));
                var head = await Http.ReadHead(l.In);
                if (head.Status != 200) throw new RemoteException(head.Status == 401 ? RemoteFail.Unauthorized : RemoteFail.Server);
                await Http.ReadBody(l.In, head, to, long.MaxValue);
                await to.FlushAsync();
            }
        }

        public async Task DeleteFile(string id)
        {
            using (var l = await RemoteLink.Open(Server.Address, Server.Print))
            {
                await l.Write(Http.Request("DELETE", "/file/" + Uri.EscapeDataString(id), Server.Address.Key, Server.Token, 0, "Connection: close"));
                await Http.ReadHead(l.In);
            }
        }

        // The id the server gave to the file, for the "files" message.
        public async Task<string> Upload(string name, Stream from)
        {
            using (var l = await RemoteLink.Open(Server.Address, Server.Print))
            {
                long left = from.Length;
                await l.Write(Http.Request("POST", "/upload?name=" + Uri.EscapeDataString(name), Server.Address.Key, Server.Token, left, "Connection: close"));
                var buffer = new byte[32768];
                while (left > 0)
                {
                    int n = await from.ReadAsync(buffer, 0, (int)Math.Min(buffer.Length, left));
                    if (n <= 0) throw new EndOfStreamException();
                    await l.Out.WriteAsync(buffer, 0, n);
                    await l.Out.FlushAsync();
                    left -= n;
                }
                var head = await Http.ReadHead(l.In);
                if (head.Status != 200) throw new RemoteException(RemoteFail.Server);
                var body = new MemoryStream();
                await Http.ReadBody(l.In, head, body, 4096);
                var reply = Json.Object(Encoding.UTF8.GetString(body.ToArray()));
                if (reply == null || Json.Str(reply, "id").Length == 0) throw new RemoteException(RemoteFail.Server);
                return Json.Str(reply, "id");
            }
        }
    }
}
