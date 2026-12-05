using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BalkanBlock.Networking;
using NUnit.Framework;

namespace BalkanBlock.Tests
{
    public sealed class CloudTransportTests
    {
        [Test]
        public void CloseReturnsPromptlyWhenServerDoesNotCompleteCloseHandshake()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            ClientWebSocket socket = new ClientWebSocket();
            Task serverTask = null;
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                serverTask = Task.Run(() => ServeWithoutCloseResponse(listener));
                socket.ConnectAsync(new Uri("ws://127.0.0.1:" + port + "/"), CancellationToken.None).GetAwaiter().GetResult();

                CloudTransport transport = (CloudTransport)FormatterServices.GetUninitializedObject(typeof(CloudTransport));
                SetField(transport, "cancellation", new CancellationTokenSource());
                SetField(transport, "socket", socket);
                SetField(transport, "outgoing", new ConcurrentQueue<byte[]>());
                Type frameType = typeof(CloudTransport).GetNestedType("Frame", BindingFlags.NonPublic);
                SetField(transport, "incoming", Activator.CreateInstance(typeof(ConcurrentQueue<>).MakeGenericType(frameType)));

                Task closeTask = Task.Run(() => transport.Close());
                bool completed = closeTask.Wait(TimeSpan.FromSeconds(2));
                if (!completed)
                {
                    socket.Abort();
                    closeTask.Wait(TimeSpan.FromSeconds(2));
                }

                Assert.That(completed, Is.True, "CloudTransport.Close blocked on the WebSocket close handshake.");
            }
            finally
            {
                socket.Abort();
                listener.Stop();
                if (serverTask != null)
                {
                    serverTask.Wait(TimeSpan.FromSeconds(2));
                }
            }
        }

        private static void ServeWithoutCloseResponse(TcpListener listener)
        {
            using (TcpClient client = listener.AcceptTcpClient())
            using (NetworkStream stream = client.GetStream())
            {
                StringBuilder headers = new StringBuilder();
                byte[] one = new byte[1];
                while (!headers.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
                {
                    if (stream.Read(one, 0, 1) == 0)
                    {
                        return;
                    }

                    headers.Append((char)one[0]);
                }

                string key = null;
                foreach (string line in headers.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None))
                {
                    if (line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))
                    {
                        key = line.Substring(line.IndexOf(':') + 1).Trim();
                        break;
                    }
                }

                if (key == null)
                {
                    return;
                }

                string accept = Convert.ToBase64String(SHA1.Create().ComputeHash(
                    Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                byte[] response = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 101 Switching Protocols\r\n" +
                    "Upgrade: websocket\r\n" +
                    "Connection: Upgrade\r\n" +
                    "Sec-WebSocket-Accept: " + accept + "\r\n\r\n");
                stream.Write(response, 0, response.Length);

                byte[] buffer = new byte[1024];
                while (stream.Read(buffer, 0, buffer.Length) != 0)
                {
                }
            }
        }

        private static void SetField(object target, string name, object value)
        {
            FieldInfo field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            field.SetValue(target, value);
        }
    }
}
