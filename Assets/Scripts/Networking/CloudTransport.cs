using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BalkanBlock.Networking
{
    /// <summary>
    /// WebSocket transport for the Cloudflare relay. The relay forwards binary
    /// frames between the host (peer 0) and up to seven clients. Game packets
    /// themselves are unchanged from LAN play.
    /// </summary>
    public sealed class CloudTransport : INetTransport
    {
        public const string DefaultRelayUrl = "https://balkan-block-relay.aibalkanlab.workers.dev";

        private const int ReceiveBufferBytes = NetLimits.MaxDatagramBytes + 2;

        private readonly bool isHost;
        private readonly string roomCode;
        private readonly string playerName;
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private readonly ConcurrentQueue<Frame> incoming = new ConcurrentQueue<Frame>();
        private readonly ConcurrentQueue<ushort> peerLeft = new ConcurrentQueue<ushort>();
        private readonly ConcurrentQueue<string> closed = new ConcurrentQueue<string>();
        private readonly ConcurrentQueue<byte[]> outgoing = new ConcurrentQueue<byte[]>();

        private ClientWebSocket socket;
        private ushort localPeerId;
        private volatile bool welcomeReceived;
        private volatile bool closedEnqueued;
        private string failureReason = "";

        private struct Frame
        {
            public ushort PeerId;
            public byte[] Data;

            public Frame(ushort peerId, byte[] data)
            {
                PeerId = peerId;
                Data = data;
            }
        }

        public CloudTransport(bool host, string code, string name)
        {
            isHost = host;
            roomCode = code;
            playerName = name ?? "Igrac";
            _ = ConnectAsync();
        }

        public bool IsConnected
        {
            get
            {
                ClientWebSocket current = Volatile.Read(ref socket);
                return !closedEnqueued && welcomeReceived && current != null && current.State == WebSocketState.Open;
            }
        }
        public ushort LocalPeerId => localPeerId;
        public string FailureReason => failureReason;

        public static string NormalizeRoomCode(string code)
        {
            StringBuilder builder = new StringBuilder();
            if (string.IsNullOrEmpty(code))
            {
                return string.Empty;
            }

            foreach (char character in code.ToUpperInvariant())
            {
                if ((character >= 'A' && character <= 'Z') || (character >= '0' && character <= '9'))
                {
                    builder.Append(character);
                    if (builder.Length == 12)
                    {
                        break;
                    }
                }
            }

            return builder.ToString();
        }

        private async Task ConnectAsync()
        {
            try
            {
                string token = "";
                if (isHost)
                {
                    token = await CreateRoomAsync();
                    if (string.IsNullOrEmpty(token))
                    {
                        return;
                    }
                }

                string url = BuildWebSocketUrl(token);
                ClientWebSocket client = new ClientWebSocket();
                client.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                await client.ConnectAsync(new Uri(url), cancellation.Token);
                ClientWebSocket previous = Interlocked.CompareExchange(ref socket, client, null);
                if (previous != null)
                {
                    client.Dispose();
                    return;
                }

                if (closedEnqueued)
                {
                    Interlocked.Exchange(ref socket, null);
                    client.Dispose();
                    return;
                }

                _ = ReceiveLoopAsync(client);
                _ = SendLoopAsync(client);
            }
            catch (Exception exception)
            {
                Fail(DescribeException(exception));
            }
        }

        private async Task<string> CreateRoomAsync()
        {
            using (HttpClient client = new HttpClient())
            {
                client.Timeout = TimeSpan.FromSeconds(12);
                string body = "{\"code\":\"" + roomCode.Replace("\\", "").Replace("\"", "") + "\"}";
                using (StringContent content = new StringContent(body, Encoding.UTF8, "application/json"))
                using (HttpResponseMessage response = await client.PostAsync(DefaultRelayUrl + "/rooms", content, cancellation.Token))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        Fail("Soba je zauzeta ili kod nije ispravan.");
                        return "";
                    }

                    string json = await response.Content.ReadAsStringAsync();
                    string tokenFromServer = ReadJsonString(json, "token");
                    if (string.IsNullOrEmpty(tokenFromServer))
                    {
                        Fail("Relay nije vratio token za sobu.");
                        return "";
                    }

                    return tokenFromServer;
                }
            }
        }

        private string BuildWebSocketUrl(string token)
        {
            Uri baseUri = new Uri(DefaultRelayUrl);
            string scheme = baseUri.Scheme == "https" ? "wss" : "ws";
            string url = scheme + "://" + baseUri.Authority + "/room/" + Uri.EscapeDataString(roomCode);
            url += isHost ? "?role=host&token=" + Uri.EscapeDataString(token)
                : "?role=client&name=" + Uri.EscapeDataString(playerName);
            return url;
        }

        private async Task ReceiveLoopAsync(ClientWebSocket client)
        {
            byte[] buffer = new byte[ReceiveBufferBytes];
            try
            {
                while (!cancellation.IsCancellationRequested)
                {
                    using (MemoryStream message = new MemoryStream())
                    {
                        WebSocketReceiveResult result;
                        do
                        {
                            result = await client.ReceiveAsync(new ArraySegment<byte>(buffer), cancellation.Token);
                            if (result.MessageType == WebSocketMessageType.Close)
                            {
                                Fail("host_left");
                                return;
                            }

                            message.Write(buffer, 0, result.Count);
                        }
                        while (!result.EndOfMessage);

                        byte[] data = message.ToArray();
                        if (result.MessageType == WebSocketMessageType.Text)
                        {
                            HandleText(data);
                        }
                        else if (welcomeReceived)
                        {
                            HandleBinary(data);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                if (!cancellation.IsCancellationRequested)
                {
                    Fail(DescribeException(exception));
                }
            }
        }

        private void HandleText(byte[] data)
        {
            string json = Encoding.UTF8.GetString(data);
            string type = ReadJsonString(json, "type");
            int peerId = ReadJsonInt(json, "peerId");

            switch (type)
            {
                case "welcome":
                    if (peerId >= 0 && peerId <= 7)
                    {
                        localPeerId = (ushort)peerId;
                    }

                    welcomeReceived = true;
                    break;
                case "peer_left":
                    if (peerId > 0 && peerId <= 7)
                    {
                        peerLeft.Enqueue((ushort)peerId);
                    }

                    break;
                case "host_left":
                    Fail("host_left");
                    break;
            }
        }

        private static string ReadJsonString(string json, string key)
        {
            string pattern = "\"" + key + "\"";
            int index = json.IndexOf(pattern, StringComparison.Ordinal);
            if (index < 0)
            {
                return "";
            }

            int colon = json.IndexOf(':', index + pattern.Length);
            if (colon < 0)
            {
                return "";
            }

            int start = json.IndexOf('"', colon + 1);
            if (start < 0)
            {
                return "";
            }

            int end = json.IndexOf('"', start + 1);
            if (end <= start)
            {
                return "";
            }

            return json.Substring(start + 1, end - start - 1);
        }

        private static int ReadJsonInt(string json, string key)
        {
            string pattern = "\"" + key + "\"";
            int index = json.IndexOf(pattern, StringComparison.Ordinal);
            if (index < 0)
            {
                return -1;
            }

            int colon = json.IndexOf(':', index + pattern.Length);
            if (colon < 0)
            {
                return -1;
            }

            int position = colon + 1;
            while (position < json.Length && char.IsWhiteSpace(json[position]))
            {
                position++;
            }

            int start = position;
            while (position < json.Length && char.IsDigit(json[position]))
            {
                position++;
            }

            return start == position || !int.TryParse(json.Substring(start, position - start), out int value) ? -1 : value;
        }

        private void HandleBinary(byte[] data)
        {
            if (isHost)
            {
                if (data.Length < 3)
                {
                    return;
                }

                ushort sender = (ushort)(data[0] | (data[1] << 8));
                byte[] payload = new byte[data.Length - 2];
                Buffer.BlockCopy(data, 2, payload, 0, payload.Length);
                incoming.Enqueue(new Frame(sender, payload));
            }
            else
            {
                incoming.Enqueue(new Frame(0, data));
            }
        }

        private async Task SendLoopAsync(ClientWebSocket client)
        {
            try
            {
                while (!cancellation.IsCancellationRequested)
                {
                    if (!outgoing.TryDequeue(out byte[] data))
                    {
                        await Task.Delay(4, cancellation.Token);
                        continue;
                    }

                    await client.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Binary, true, cancellation.Token);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                if (!cancellation.IsCancellationRequested)
                {
                    Fail(DescribeException(exception));
                }
            }
        }

        public bool TryReceive(out ushort peerId, out byte[] data, out int length)
        {
            peerId = 0;
            data = null;
            length = 0;
            if (!IsConnected || !incoming.TryDequeue(out Frame frame))
            {
                return false;
            }

            peerId = frame.PeerId;
            data = frame.Data;
            length = frame.Data.Length;
            return true;
        }

        public bool TryDequeuePeerLeft(out ushort peerId)
        {
            return peerLeft.TryDequeue(out peerId);
        }

        public bool TryDequeueClosed(out string reason)
        {
            if (!closed.TryDequeue(out reason))
            {
                reason = null;
                return false;
            }

            return true;
        }

        public void Send(ushort peerId, byte[] data, int length)
        {
            if (!IsConnected || data == null || length <= 0)
            {
                return;
            }

            byte[] frame;
            if (isHost)
            {
                frame = new byte[length + 2];
                frame[0] = (byte)(peerId & 0xff);
                frame[1] = (byte)((peerId >> 8) & 0xff);
                Buffer.BlockCopy(data, 0, frame, 2, length);
            }
            else
            {
                if (peerId != 0)
                {
                    return;
                }

                frame = new byte[length];
                Buffer.BlockCopy(data, 0, frame, 0, length);
            }

            outgoing.Enqueue(frame);
        }

        public void ForgetPeer(ushort peerId)
        {
        }

        public void Close()
        {
            if (closedEnqueued)
            {
                return;
            }

            closedEnqueued = true;
            try
            {
                cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            ClientWebSocket current = Interlocked.Exchange(ref socket, null);
            if (current != null)
            {
                try
                {
                    current.Abort();
                }
                catch (Exception)
                {
                }

                try
                {
                    current.Dispose();
                }
                catch (Exception)
                {
                }
            }

            while (outgoing.TryDequeue(out byte[] ignored))
            {
            }

            while (incoming.TryDequeue(out Frame ignoredFrame))
            {
            }
        }

        private void Fail(string reason)
        {
            failureReason = reason ?? "connection_failed";
            if (closedEnqueued)
            {
                return;
            }

            closed.Enqueue(failureReason);
            Close();
        }

        private static string DescribeException(Exception exception)
        {
            if (exception is HttpRequestException)
            {
                return "Relay server nije dostupan.";
            }

            if (exception is WebSocketException)
            {
                return "WebSocket konekcija nije uspjela.";
            }

            if (exception is TimeoutException)
            {
                return "Povezivanje je isteklo.";
            }

            return "Mrežna greška: " + exception.GetType().Name;
        }
    }
}
