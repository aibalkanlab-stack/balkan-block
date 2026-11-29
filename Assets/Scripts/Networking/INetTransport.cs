namespace BalkanBlock.Networking
{
    /// <summary>
    /// Datagram-like transport used by NetworkSession. Each message is delivered
    /// whole, with the peer id of the sender. Peer id 0 is always the host.
    /// </summary>
    public interface INetTransport
    {
        bool IsConnected { get; }
        ushort LocalPeerId { get; }

        bool TryReceive(out ushort peerId, out byte[] data, out int length);
        bool TryDequeuePeerLeft(out ushort peerId);
        bool TryDequeueClosed(out string reason);

        void Send(ushort peerId, byte[] data, int length);
        void ForgetPeer(ushort peerId);
        void Close();
    }
}
