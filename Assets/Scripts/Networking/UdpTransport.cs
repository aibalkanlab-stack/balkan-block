using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace BalkanBlock.Networking
{
    /// <summary>
    /// Direct UDP transport used for LAN play. The host assigns a small peer id
    /// to every endpoint it hears from; clients always talk to peer id 0.
    /// </summary>
    public sealed class UdpTransport : INetTransport
    {
        private const int MaxTrackedPeers = 32;

        private readonly bool isHost;
        private readonly Socket socket;
        private readonly IPEndPoint hostEndpoint;
        private readonly byte[] receiveBuffer = new byte[NetLimits.MaxDatagramBytes];
        private readonly Dictionary<IPEndPoint, ushort> endpointToPeer = new Dictionary<IPEndPoint, ushort>();
        private readonly Dictionary<ushort, IPEndPoint> peerToEndpoint = new Dictionary<ushort, IPEndPoint>();
        private ushort nextPeerId = 1;
        private bool closed;

        private UdpTransport(Socket socket, bool isHost, IPEndPoint hostEndpoint)
        {
            this.socket = socket;
            this.isHost = isHost;
            this.hostEndpoint = hostEndpoint;
        }

        public bool IsConnected => !closed && socket != null;
        public ushort LocalPeerId => 0;

        public static UdpTransport CreateHost(int port, string bindAddress)
        {
            IPAddress address;
            if (!IPAddress.TryParse(bindAddress, out address))
            {
                address = IPAddress.Any;
            }

            Socket socket = new Socket(address.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Blocking = false;
                socket.Bind(new IPEndPoint(address, port));
            }
            catch
            {
                socket.Close();
                throw;
            }

            return new UdpTransport(socket, true, null);
        }

        public static UdpTransport CreateClient(string address, int port)
        {
            IPAddress parsed;
            if (!IPAddress.TryParse(address, out parsed))
            {
                if (string.Equals(address, "localhost", StringComparison.OrdinalIgnoreCase))
                {
                    parsed = IPAddress.Loopback;
                }
                else
                {
                    throw new SocketException((int)SocketError.HostNotFound);
                }
            }

            Socket socket = new Socket(parsed.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Blocking = false;
                socket.Bind(new IPEndPoint(parsed.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0));
            }
            catch
            {
                socket.Close();
                throw;
            }

            return new UdpTransport(socket, false, new IPEndPoint(parsed, port));
        }

        public bool TryReceive(out ushort peerId, out byte[] data, out int length)
        {
            peerId = 0;
            data = null;
            length = 0;

            if (!IsConnected)
            {
                return false;
            }

            try
            {
                EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                int received = socket.ReceiveFrom(receiveBuffer, ref remote);
                IPEndPoint endpoint = (IPEndPoint)remote;

                if (!isHost)
                {
                    if (hostEndpoint == null || !hostEndpoint.Equals(endpoint))
                    {
                        return false;
                    }

                    data = receiveBuffer;
                    length = received;
                    return true;
                }

                if (!endpointToPeer.TryGetValue(endpoint, out peerId))
                {
                    if (peerToEndpoint.Count >= MaxTrackedPeers)
                    {
                        return false;
                    }

                    peerId = nextPeerId++;
                    endpointToPeer[endpoint] = peerId;
                    peerToEndpoint[peerId] = endpoint;
                }

                data = receiveBuffer;
                length = received;
                return true;
            }
            catch (SocketException exception) when (exception.SocketErrorCode == SocketError.WouldBlock
                || exception.SocketErrorCode == SocketError.Interrupted)
            {
                return false;
            }
            catch (SocketException)
            {
                Close();
                return false;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }

        public bool TryDequeuePeerLeft(out ushort peerId)
        {
            peerId = 0;
            return false;
        }

        public bool TryDequeueClosed(out string reason)
        {
            reason = null;
            return false;
        }

        public void Send(ushort peerId, byte[] data, int length)
        {
            if (!IsConnected || data == null || length <= 0)
            {
                return;
            }

            try
            {
                if (isHost)
                {
                    if (peerToEndpoint.TryGetValue(peerId, out IPEndPoint endpoint))
                    {
                        socket.SendTo(data, 0, length, SocketFlags.None, endpoint);
                    }
                }
                else if (peerId == 0 && hostEndpoint != null)
                {
                    socket.SendTo(data, 0, length, SocketFlags.None, hostEndpoint);
                }
            }
            catch (SocketException exception) when (exception.SocketErrorCode == SocketError.WouldBlock)
            {
            }
            catch (SocketException)
            {
                Close();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void ForgetPeer(ushort peerId)
        {
            if (!isHost)
            {
                return;
            }

            if (peerToEndpoint.Remove(peerId, out IPEndPoint endpoint))
            {
                endpointToPeer.Remove(endpoint);
            }
        }

        public void Close()
        {
            if (closed)
            {
                return;
            }

            closed = true;
            try
            {
                socket.Close();
            }
            catch (ObjectDisposedException)
            {
            }

            endpointToPeer.Clear();
            peerToEndpoint.Clear();
        }
    }
}
