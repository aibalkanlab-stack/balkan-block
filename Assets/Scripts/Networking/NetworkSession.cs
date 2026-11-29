using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using BalkanBlock.Combat;
using BalkanBlock.Core;
using UnityEngine;

namespace BalkanBlock.Networking
{
    public enum OnlineRole
    {
        Offline,
        Host,
        Client
    }

    [DisallowMultipleComponent]
    public sealed class NetworkSession : MonoBehaviour
    {
        public event Action<NetLobbyState> LobbyUpdated;
        public event Action<string> StatusChanged;
        public event Action<NetStartMatch> MatchStarted;
        public event Action MatchEnded;
        public event Action<NetSnapshot> SnapshotReceived;
        public event Action<NetEvent> EventReceived;
        public event Action<ushort> MemberLeft;
        public event Action Disconnected;

        public OnlineRole Role { get; private set; } = OnlineRole.Offline;
        public GameBootstrap Bootstrap { get; private set; }
        public ushort LocalPlayerId { get; private set; }
        public string RoomCode { get; private set; } = string.Empty;
        public string LocalName { get; private set; } = "Host";
        public int PingMilliseconds { get; private set; }
        public int RemoteCount => connections.Count;
        public bool MatchRunning { get; private set; }
        public bool MatchFinished { get; private set; }
        public bool AutoStartWhenClientJoins { get; set; }
        public IReadOnlyList<NetMember> Members => lobby.Members;
        public static bool IsPlatformSupported => Application.platform != RuntimePlatform.WebGLPlayer;
        public static bool IsCloudSupported => Application.platform != RuntimePlatform.WebGLPlayer;

        private sealed class Connection
        {
            public ushort TransportPeerId;
            public NetMember Member;
            public uint LastInputSequence;
            public uint AckEventId;
            public float LastSeen;
            public float RateWindowStart;
            public int InputsInWindow;
        }

        private readonly Dictionary<ushort, Connection> connections = new Dictionary<ushort, Connection>();
        private readonly Dictionary<ushort, float> helloTimes = new Dictionary<ushort, float>();
        private readonly List<NetEvent> eventHistory = new List<NetEvent>();
        private readonly Dictionary<uint, NetEvent> pendingEvents = new Dictionary<uint, NetEvent>();
        private NetLobbyState lobby = new NetLobbyState();
        private INetTransport transport;
        private ushort nextPlayerId = 1;
        private uint nextEventId = 1;
        private uint inputSequence;
        private uint lastSnapshotTick;
        private uint lastContiguousEventId;
        private float lobbyTimer;
        private float snapshotTimer;
        private float inputTimer;
        private float pingTimer;
        private float helloTimer;
        private float telemetryTimer;
        private float lastPacketTime;
        private long pingTimestamp;
        private bool accepted;
        private bool transportConnected;

        public void Initialize(GameBootstrap game)
        {
            Bootstrap = game;
        }

        public void Host(int port = 7777, string bindAddress = "0.0.0.0", string playerName = "Host", string roomCode = null)
        {
            if (!IsPlatformSupported)
            {
                SetStatus("ONLINE NIJE DOSTUPAN U WEBGL VERZIJI");
                return;
            }

            Leave(false);
            if (Bootstrap == null || port < 1024 || port > 65535)
            {
                return;
            }

            try
            {
                transport = UdpTransport.CreateHost(port, bindAddress);
            }
            catch (SocketException exception)
            {
                transport?.Close();
                transport = null;
                SetStatus($"PORT {port} JE ZAUZET");
                NetworkTelemetry.Log("host_failed", $"\"port\":{port},\"error\":\"{NetworkTelemetry.Number(exception.ErrorCode)}\"");
                return;
            }

            Role = OnlineRole.Host;
            LocalPlayerId = 0;
            LocalName = NetValidation.CleanName(playerName);
            RoomCode = NetValidation.CleanRoomCode(roomCode);
            MatchRunning = false;
            MatchFinished = false;
            accepted = true;
            lastPacketTime = Time.realtimeSinceStartup;
            lobby = new NetLobbyState
            {
                RoomCode = RoomCode,
                HostName = LocalName,
                Phase = NetMatchPhase.Lobby
            };
            RebuildLobbyMembers();
            SetStatus($"SOBA {RoomCode}  •  PORT {port}");
            NetworkTelemetry.Log("host_started", $"\"room\":\"{RoomCode}\",\"port\":{port},\"bind\":\"{bindAddress}\"");
        }

        public void Join(string address, int port, string playerName, string roomCode, string classId)
        {
            if (!IsPlatformSupported)
            {
                SetStatus("ONLINE NIJE DOSTUPAN U WEBGL VERZIJI");
                return;
            }

            Leave(false);
            if (Bootstrap == null || port < 1024 || port > 65535)
            {
                return;
            }

            try
            {
                transport = UdpTransport.CreateClient(address, port);
            }
            catch (SocketException exception)
            {
                transport?.Close();
                transport = null;
                SetStatus("NEISPRAVNA IP ADRESA ILI KONEKCIJA NIJE MOGUĆA");
                NetworkTelemetry.Log("join_failed", $"\"error\":\"{NetworkTelemetry.Number(exception.ErrorCode)}\"");
                return;
            }

            Role = OnlineRole.Client;
            LocalPlayerId = 0;
            LocalName = NetValidation.CleanName(playerName);
            RoomCode = NetValidation.CleanRoomCode(roomCode);
            clientClassId = NetValidation.CleanClassId(classId);
            accepted = false;
            MatchRunning = false;
            MatchFinished = false;
            lastPacketTime = Time.realtimeSinceStartup;
            helloTimer = 0f;
            pendingEvents.Clear();
            lastContiguousEventId = 0;
            SetStatus($"POVEZIVANJE NA {address}:{port}...");
            NetworkTelemetry.Log("join_started", $"\"address\":\"{address}\",\"port\":{port},\"room\":\"{RoomCode}\"");
        }

        public void HostCloud(string roomCode, string playerName)
        {
            if (!IsCloudSupported)
            {
                SetStatus("ONLINE NIJE DOSTUPAN U WEBGL VERZIJI");
                return;
            }

            Leave(false);
            if (Bootstrap == null)
            {
                return;
            }

            string code = NetValidation.CleanRoomCode(CloudTransport.NormalizeRoomCode(roomCode));
            if (code.Length < 3)
            {
                SetStatus("KOD SOBE MORA IMA TI BAR 3 ZNAKA");
                return;
            }

            transport = new CloudTransport(true, code, playerName);
            transportConnected = transport.IsConnected;
            Role = OnlineRole.Host;
            LocalPlayerId = 0;
            LocalName = NetValidation.CleanName(playerName);
            RoomCode = code;
            MatchRunning = false;
            MatchFinished = false;
            accepted = true;
            lastPacketTime = Time.realtimeSinceStartup;
            lobby = new NetLobbyState
            {
                RoomCode = RoomCode,
                HostName = LocalName,
                Phase = NetMatchPhase.Lobby
            };
            RebuildLobbyMembers();
            SetStatus($"SOBA {RoomCode}  •  POVEZIVANJE NA CLOUD...");
            NetworkTelemetry.Log("cloud_host_started", $"\"room\":\"{RoomCode}\"");
        }

        public void JoinCloud(string roomCode, string playerName, string classId)
        {
            if (!IsCloudSupported)
            {
                SetStatus("ONLINE NIJE DOSTUPAN U WEBGL VERZIJI");
                return;
            }

            Leave(false);
            if (Bootstrap == null)
            {
                return;
            }

            string code = NetValidation.CleanRoomCode(CloudTransport.NormalizeRoomCode(roomCode));
            if (code.Length < 3)
            {
                SetStatus("KOD SOBE NIJE ISPRAVAN");
                return;
            }

            transport = new CloudTransport(false, code, playerName);
            transportConnected = transport.IsConnected;
            Role = OnlineRole.Client;
            LocalPlayerId = 0;
            LocalName = NetValidation.CleanName(playerName);
            RoomCode = code;
            clientClassId = NetValidation.CleanClassId(classId);
            accepted = false;
            MatchRunning = false;
            MatchFinished = false;
            lastPacketTime = Time.realtimeSinceStartup;
            helloTimer = 0f;
            pendingEvents.Clear();
            lastContiguousEventId = 0;
            SetStatus($"POVEZIVANJE NA SOBU {RoomCode}...");
            NetworkTelemetry.Log("cloud_join_started", $"\"room\":\"{RoomCode}\"");
        }

        private string clientClassId = "vojnik";

        public void BeginMatch()
        {
            bool ended = MatchFinished || Bootstrap?.Match?.Session?.Phase == MatchPhase.Ended;
            if (Role != OnlineRole.Host || (MatchRunning && !ended) || connections.Count == 0)
            {
                SetStatus(MatchRunning ? "MEČ JOŠ NIJE ZAVRŠEN" : "SAČEKAJ JOŠ JEDNOG IGRAČA");
                return;
            }

            MatchRunning = true;
            MatchFinished = false;
            NetStartMatch start = new NetStartMatch
            {
                RoomCode = RoomCode,
                Seed = unchecked((uint)Environment.TickCount),
                Duration = 180f,
                ScoreLimit = 20,
                Members = new List<NetMember>(lobby.Members)
            };
            byte[] packet = NetMessages.StartMatch(start);
            foreach (Connection connection in connections.Values)
            {
                Send(packet, connection.TransportPeerId);
            }

            MatchStarted?.Invoke(start);
            SetStatus($"ONLINE  •  {lobby.Members.Count} IGRAČA  •  {RoomCode}");
            NetworkTelemetry.Log("match_started", $"\"role\":\"host\",\"room\":\"{RoomCode}\",\"players\":{lobby.Members.Count}");
        }

        public void RequestRematch()
        {
            if (Role != OnlineRole.Client || !accepted || !MatchRunning || !MatchFinished || transport == null || !transport.IsConnected)
            {
                return;
            }

            Send(NetMessages.Rematch(), 0);
            SetStatus("ZAHTEV ZA NOVI MEČ JE POSLAT");
            NetworkTelemetry.Log("rematch_requested", $"\"room\":\"{RoomCode}\"");
        }

        public void SendLocalInput(NetInput input)
        {
            if (Role != OnlineRole.Client || !accepted || transport == null || !transport.IsConnected || !NetValidation.IsValidInput(input))
            {
                return;
            }

            input.Sequence = ++inputSequence;
            Send(NetMessages.Input(input), 0);
        }

        public void QueueHostEvent(NetEventKind kind, ushort ownerId = 0, ushort targetId = 0,
            Vector3 origin = default, Vector3 end = default, int weaponIndex = 0,
            bool headshot = false, string text = "")
        {
            if (Role != OnlineRole.Host || !MatchRunning)
            {
                return;
            }

            NetEvent netEvent = new NetEvent
            {
                Id = nextEventId++,
                Kind = kind,
                OwnerId = ownerId,
                TargetId = targetId,
                Origin = origin,
                End = end,
                WeaponIndex = (byte)Mathf.Clamp(weaponIndex, 0, 2),
                Headshot = headshot,
                Text = string.IsNullOrEmpty(text) ? string.Empty : text.Substring(0, Mathf.Min(120, text.Length))
            };
            eventHistory.Add(netEvent);
            if (eventHistory.Count > 256)
            {
                eventHistory.RemoveAt(0);
            }
        }

        public void Leave(bool notify = true)
        {
            if (transport != null && notify && Role == OnlineRole.Client)
            {
                Send(NetMessages.Leave(), 0);
            }

            transport?.Close();
            transport = null;
            transportConnected = false;
            helloTimes.Clear();
            connections.Clear();
            pendingEvents.Clear();
            eventHistory.Clear();
            nextPlayerId = 1;
            nextEventId = 1;
            inputSequence = 0;
            lastSnapshotTick = 0;
            lastContiguousEventId = 0;
            accepted = false;
            MatchRunning = false;
            MatchFinished = false;
            PingMilliseconds = 0;
            Role = OnlineRole.Offline;
            RoomCode = string.Empty;
            lobby = new NetLobbyState();
            if (notify)
            {
                SetStatus("OFFLINE");
                Disconnected?.Invoke();
                NetworkTelemetry.Log("session_left", "{}");
            }
        }

        private void Update()
        {
            if (Role == OnlineRole.Offline || transport == null)
            {
                return;
            }

            while (transport.TryDequeuePeerLeft(out ushort peerId))
            {
                RemoveConnectionByTransportPeer(peerId);
            }

            if (transport.TryDequeueClosed(out string closeReason))
            {
                SetStatus("VEZA JE PREKINUTA: " + closeReason);
                DisconnectClient(closeReason);
                return;
            }

            if (transport.IsConnected != transportConnected)
            {
                transportConnected = transport.IsConnected;
                if (transportConnected)
                {
                    lastPacketTime = Time.realtimeSinceStartup;
                    if (transport is CloudTransport)
                    {
                        SetStatus(Role == OnlineRole.Host
                            ? $"SOBA {RoomCode}  •  ONLINE  •  {lobby.Members.Count} IGRAČA"
                            : $"POVEZAN NA SOBU {RoomCode}  •  {LocalName}");
                    }
                }
            }

            ReceivePackets();
            float now = Time.realtimeSinceStartup;
            if (Role == OnlineRole.Host)
            {
                UpdateHost(now);
            }
            else
            {
                UpdateClient(now);
            }

            telemetryTimer -= Time.unscaledDeltaTime;
            if (telemetryTimer <= 0f)
            {
                telemetryTimer = 5f;
                NetworkTelemetry.Log("session_heartbeat",
                    $"\"role\":\"{(int)Role}\",\"players\":{RemoteCount + (Role == OnlineRole.Host ? 1 : 0)},\"rttMs\":{PingMilliseconds},\"match\":{MatchRunning}");
            }
        }

        private void UpdateHost(float now)
        {
            lobbyTimer -= Time.unscaledDeltaTime;
            if (!MatchRunning && lobbyTimer <= 0f)
            {
                lobbyTimer = 0.25f;
                BroadcastLobby();
            }

            if (MatchRunning)
            {
                snapshotTimer -= Time.unscaledDeltaTime;
                if (snapshotTimer <= 0f)
                {
                    snapshotTimer = 1f / NetLimits.SnapshotsPerSecond;
                    BroadcastSnapshot();
                }
            }

            List<ushort> expired = null;
            foreach (Connection connection in connections.Values)
            {
                if (now - connection.LastSeen < 10f)
                {
                    continue;
                }

                expired ??= new List<ushort>();
                expired.Add(connection.Member.Id);
            }

            if (expired != null)
            {
                foreach (ushort id in expired)
                {
                    if (connections.Remove(id, out Connection removed))
                    {
                        transport?.ForgetPeer(removed.TransportPeerId);
                        Bootstrap.OnOnlineMemberLeft(id);
                        MemberLeft?.Invoke(id);
                        RebuildLobbyMembers();
                        NetworkTelemetry.Log("member_timeout", $"\"playerId\":{id}");
                    }
                }
            }

            if (helloTimes.Count > 32)
            {
                List<ushort> stale = null;
                foreach (KeyValuePair<ushort, float> entry in helloTimes)
                {
                    if (now - entry.Value <= 5f)
                    {
                        continue;
                    }

                    stale ??= new List<ushort>();
                    stale.Add(entry.Key);
                }

                if (stale != null)
                {
                    foreach (ushort peerId in stale)
                    {
                        helloTimes.Remove(peerId);
                    }
                }
            }
        }

        private void UpdateClient(float now)
        {
            inputTimer -= Time.unscaledDeltaTime;
            if (accepted && MatchRunning && inputTimer <= 0f)
            {
                inputTimer = 1f / NetLimits.InputsPerSecond;
                SendLocalInput(Bootstrap.CreateNetworkInput());
            }

            pingTimer -= Time.unscaledDeltaTime;
            if (pingTimer <= 0f)
            {
                pingTimer = 1f;
                pingTimestamp = Stopwatch.GetTimestamp();
                Send(NetMessages.Ping(pingTimestamp), 0);
            }

            if (!accepted)
            {
                helloTimer -= Time.unscaledDeltaTime;
                if (helloTimer <= 0f)
                {
                    helloTimer = 0.5f;
                    Send(NetMessages.Hello(new NetHello
                    {
                        Name = LocalName,
                        ClassId = clientClassId,
                        RoomCode = RoomCode
                    }), 0);
                }

                if (now - lastPacketTime > 12f)
                {
                    SetStatus("SERVER NIJE DOSTUPAN");
                    DisconnectClient("connection_timeout");
                }
            }
            else if (MatchRunning && now - lastPacketTime > 10f)
            {
                SetStatus("VEZA SA SERVEROM JE IZUBLJENA");
                DisconnectClient("snapshot_timeout");
            }
        }

        private void ReceivePackets()
        {
            for (int i = 0; i < 64; i++)
            {
                if (!transport.TryReceive(out ushort peerId, out byte[] data, out int length))
                {
                    return;
                }

                if (!NetCodec.TryDecode(data, length, out NetPacket packet))
                {
                    NetworkTelemetry.Log("packet_rejected", "\"reason\":\"checksum_or_format\"");
                    continue;
                }

                try
                {
                    if (Role == OnlineRole.Host)
                    {
                        HandleHostPacket(packet, peerId);
                    }
                    else
                    {
                        HandleClientPacket(packet);
                    }
                }
                catch (Exception exception) when (exception is EndOfStreamException || exception is InvalidDataException)
                {
                    NetworkTelemetry.Log("packet_rejected", "\"reason\":\"truncated_payload\"");
                }
            }
        }

        private void HandleHostPacket(NetPacket packet, ushort peerId)
        {
            float now = Time.realtimeSinceStartup;
            ushort activeId = FindConnectionId(peerId);
            if (activeId != 0 && connections.TryGetValue(activeId, out Connection activeConnection))
            {
                activeConnection.LastSeen = now;
            }

            switch (packet.Type)
            {
                case NetPacketType.Hello:
                    HandleHello(packet, peerId, now);
                    break;
                case NetPacketType.Input:
                    if (!connections.TryGetValue(FindConnectionId(peerId), out Connection inputConnection))
                    {
                        return;
                    }

                    if (!TryConsumeInput(inputConnection, packet.Reader, now))
                    {
                        return;
                    }

                    NetInput input = NetMessages.ReadInput(packet.Reader);
                    Bootstrap.ApplyRemoteInput(inputConnection.Member.Id, input);
                    break;
                case NetPacketType.Rematch:
                    if (connections.ContainsKey(FindConnectionId(peerId)) && MatchRunning && MatchFinished)
                    {
                        NetworkTelemetry.Log("rematch_accepted", $"\"room\":\"{RoomCode}\"");
                        BeginMatch();
                    }
                    break;
                case NetPacketType.EventAck:
                    if (connections.TryGetValue(FindConnectionId(peerId), out Connection ackConnection))
                    {
                        uint ack = NetMessages.ReadEventAck(packet.Reader);
                        if (ack <= nextEventId - 1)
                        {
                            ackConnection.AckEventId = Math.Max(ackConnection.AckEventId, ack);
                        }
                    }
                    break;
                case NetPacketType.Leave:
                    if (connections.Remove(FindConnectionId(peerId), out Connection left))
                    {
                        transport?.ForgetPeer(left.TransportPeerId);
                        Bootstrap.OnOnlineMemberLeft(left.Member.Id);
                        MemberLeft?.Invoke(left.Member.Id);
                        RebuildLobbyMembers();
                        NetworkTelemetry.Log("member_left", $"\"playerId\":{left.Member.Id}");
                    }
                    break;
                case NetPacketType.Ping:
                    Send(NetMessages.Pong(NetMessages.ReadPing(packet.Reader)), peerId);
                    break;
                case NetPacketType.Pong:
                    break;
            }
        }

        private bool TryConsumeInput(Connection connection, System.IO.BinaryReader reader, float now)
        {
            if (reader.BaseStream.Position + 25 > reader.BaseStream.Length)
            {
                return false;
            }

            if (now - connection.RateWindowStart >= 1f)
            {
                connection.RateWindowStart = now;
                connection.InputsInWindow = 0;
            }

            connection.InputsInWindow++;
            return connection.InputsInWindow <= NetLimits.InputsPerSecond + 12;
        }

        private void HandleHello(NetPacket packet, ushort peerId, float now)
        {
            if (helloTimes.TryGetValue(peerId, out float lastHello) && now - lastHello < 0.2f)
            {
                return;
            }

            helloTimes[peerId] = now;
            NetHello hello = NetMessages.ReadHello(packet.Reader);
            if (hello.RoomCode != RoomCode)
            {
                Send(NetMessages.Rejected("POGRESAN KOD SOBE"), peerId);
                return;
            }

            ushort existingId = FindConnectionId(peerId);
            if (existingId != 0 && connections.TryGetValue(existingId, out Connection existing))
            {
                Send(NetMessages.Accepted(new NetAccept
                {
                    PlayerId = existingId,
                    RoomCode = RoomCode,
                    HostName = LocalName
                }), peerId);
                return;
            }

            if (connections.Count >= NetLimits.MaxPlayers - 1)
            {
                Send(NetMessages.Rejected("SOBA JE PUNA"), peerId);
                return;
            }

            while (nextPlayerId < NetLimits.MaxPlayers && connections.ContainsKey(nextPlayerId))
            {
                nextPlayerId++;
            }

            if (nextPlayerId >= NetLimits.MaxPlayers)
            {
                nextPlayerId = 1;
                while (connections.ContainsKey(nextPlayerId))
                {
                    nextPlayerId++;
                }
            }

            Connection connection = new Connection
            {
                TransportPeerId = peerId,
                Member = new NetMember
                {
                    Id = nextPlayerId,
                    Name = hello.Name,
                    ClassId = hello.ClassId,
                    Ready = true
                },
                LastSeen = now,
                RateWindowStart = now
            };
            connections.Add(nextPlayerId, connection);
            Send(NetMessages.Accepted(new NetAccept
            {
                PlayerId = nextPlayerId,
                RoomCode = RoomCode,
                HostName = LocalName
            }), peerId);
            NetworkTelemetry.Log("member_joined", $"\"playerId\":{nextPlayerId},\"name\":\"{hello.Name}\",\"class\":\"{hello.ClassId}\"");
            nextPlayerId++;
            RebuildLobbyMembers();
            BroadcastLobby();
            SetStatus($"IGRAČ PRISTUPIO  •  {lobby.Members.Count}/8");
            if (AutoStartWhenClientJoins && !MatchRunning)
            {
                BeginMatch();
            }
        }

        private void HandleClientPacket(NetPacket packet)
        {
            lastPacketTime = Time.realtimeSinceStartup;
            switch (packet.Type)
            {
                case NetPacketType.Accepted:
                    NetAccept accept = NetMessages.ReadAccepted(packet.Reader);
                    if (accept.RoomCode != RoomCode || accept.PlayerId == 0 || accept.PlayerId >= NetLimits.MaxPlayers)
                    {
                        DisconnectClient("invalid_welcome");
                        break;
                    }

                    LocalPlayerId = accept.PlayerId;
                    accepted = true;
                    SetStatus($"POVEZAN  •  {accept.HostName}  •  {RoomCode}");
                    NetworkTelemetry.Log("connected", $"\"playerId\":{LocalPlayerId},\"host\":\"{accept.HostName}\"");
                    break;
                case NetPacketType.Rejected:
                    SetStatus(NetMessages.ReadRejected(packet.Reader));
                    DisconnectClient("rejected");
                    break;
                case NetPacketType.LobbyState:
                    NetLobbyState state = NetMessages.ReadLobbyState(packet.Reader);
                    if (state.RoomCode != RoomCode || state.Members.Count > NetLimits.MaxPlayers)
                    {
                        break;
                    }

                    lobby = state;
                    LobbyUpdated?.Invoke(state);
                    if (state.Phase != NetMatchPhase.Lobby && !MatchRunning)
                    {
                        SetStatus("MEČ JE U TOKU");
                    }
                    break;
                case NetPacketType.StartMatch:
                    NetStartMatch start = NetMessages.ReadStartMatch(packet.Reader);
                    if (start.RoomCode != RoomCode || start.Members.Count < 2 || start.Members.Count > NetLimits.MaxPlayers)
                    {
                        DisconnectClient("invalid_match_start");
                        break;
                    }

                    MatchRunning = true;
                    MatchFinished = false;
                    lobby = new NetLobbyState
                    {
                        RoomCode = RoomCode,
                        HostName = start.Members[0].Name,
                        Phase = NetMatchPhase.Playing,
                        Members = start.Members
                    };
                    MatchStarted?.Invoke(start);
                    SetStatus($"ONLINE  •  {start.Members.Count} IGRAČA");
                    NetworkTelemetry.Log("match_started", $"\"role\":\"client\",\"room\":\"{RoomCode}\",\"players\":{start.Members.Count}");
                    break;
                case NetPacketType.Snapshot:
                    NetSnapshot snapshot = NetMessages.ReadSnapshot(packet.Reader);
                    if (!IsValidSnapshot(snapshot) || snapshot.Tick <= lastSnapshotTick)
                    {
                        break;
                    }

                    lastSnapshotTick = snapshot.Tick;
                    if (snapshot.Phase == NetMatchPhase.Ended && !MatchFinished)
                    {
                        MatchFinished = true;
                        MatchEnded?.Invoke();
                    }
                    MergeReliableEvents(snapshot.Events);
                    Bootstrap.ApplyNetworkSnapshot(snapshot);
                    SnapshotReceived?.Invoke(snapshot);
                    Send(NetMessages.EventAck(lastContiguousEventId), 0);
                    break;
                case NetPacketType.Pong:
                    long timestamp = NetMessages.ReadPong(packet.Reader);
                    if (timestamp == pingTimestamp)
                    {
                        PingMilliseconds = Mathf.RoundToInt((float)((Stopwatch.GetTimestamp() - timestamp) * 1000d / Stopwatch.Frequency));
                    }
                    break;
                case NetPacketType.Ping:
                    Send(NetMessages.Pong(NetMessages.ReadPing(packet.Reader)), 0);
                    break;
            }
        }

        private static bool IsValidSnapshot(NetSnapshot snapshot)
        {
            if (snapshot.Players.Count < 2 || snapshot.Players.Count > NetLimits.MaxPlayers
                || snapshot.Events.Count > NetLimits.MaxEventsPerSnapshot
                || !Enum.IsDefined(typeof(NetMatchPhase), snapshot.Phase)
                || float.IsNaN(snapshot.TimeRemaining) || float.IsInfinity(snapshot.TimeRemaining))
            {
                return false;
            }

            foreach (NetPlayerState player in snapshot.Players)
            {
                if (player.Id >= NetLimits.MaxPlayers || !IsFinite(player.Position) || !IsFinite(player.Velocity)
                    || !IsFinite(player.Yaw) || !IsFinite(player.Pitch) || Mathf.Abs(player.Pitch) > 89f
                    || !IsFinite(player.Health) || !IsFinite(player.MaxHealth) || player.MaxHealth < 1f
                    || player.Health < -0.01f || player.Health > player.MaxHealth + 0.01f
                    || player.WeaponIndex >= Balance.Weapons.Count)
                {
                    return false;
                }
            }

            foreach (NetEvent netEvent in snapshot.Events)
            {
                if (!Enum.IsDefined(typeof(NetEventKind), netEvent.Kind) || !IsFinite(netEvent.Origin) || !IsFinite(netEvent.End))
                {
                    return false;
                }
            }

            return true;
        }

        private void MergeReliableEvents(List<NetEvent> events)
        {
            foreach (NetEvent netEvent in events)
            {
                if (netEvent.Id <= lastContiguousEventId || pendingEvents.ContainsKey(netEvent.Id))
                {
                    continue;
                }

                pendingEvents.Add(netEvent.Id, netEvent);
            }

            while (pendingEvents.TryGetValue(lastContiguousEventId + 1, out NetEvent next))
            {
                pendingEvents.Remove(next.Id);
                lastContiguousEventId = next.Id;
                EventReceived?.Invoke(next);
            }
        }

        private void BroadcastLobby()
        {
            if (transport == null)
            {
                return;
            }

            byte[] packet = NetMessages.LobbyState(lobby);
            foreach (Connection connection in connections.Values)
            {
                Send(packet, connection.TransportPeerId);
            }

            LobbyUpdated?.Invoke(lobby);
        }

        private void BroadcastSnapshot()
        {
            if (Bootstrap == null || Bootstrap.Match?.Session == null)
            {
                return;
            }

            NetSnapshot world = Bootstrap.CreateNetworkSnapshot(++lastSnapshotTick);
            if (world.Phase == NetMatchPhase.Ended && !MatchFinished)
            {
                MatchFinished = true;
                MatchEnded?.Invoke();
            }
            foreach (Connection connection in connections.Values)
            {
                NetSnapshot snapshot = new NetSnapshot
                {
                    Tick = world.Tick,
                    EventId = nextEventId - 1,
                    TimeRemaining = world.TimeRemaining,
                    Phase = world.Phase,
                    WinnerId = world.WinnerId,
                    DestroyedMask = world.DestroyedMask,
                    PickupMask = world.PickupMask,
                    Players = new List<NetPlayerState>(world.Players)
                };
                foreach (NetEvent netEvent in eventHistory)
                {
                    if (netEvent.Id <= connection.AckEventId)
                    {
                        continue;
                    }

                    snapshot.Events.Add(netEvent);
                    if (snapshot.Events.Count >= NetLimits.MaxEventsPerSnapshot)
                    {
                        break;
                    }
                }

                Send(NetMessages.Snapshot(snapshot), connection.TransportPeerId);
            }
        }

        private void RebuildLobbyMembers()
        {
            lobby.RoomCode = RoomCode;
            lobby.HostName = LocalName;
            lobby.Phase = MatchRunning ? NetMatchPhase.Playing : NetMatchPhase.Lobby;
            lobby.Members.Clear();
            lobby.Members.Add(new NetMember
            {
                Id = 0,
                Name = LocalName,
                ClassId = Bootstrap?.SelectedClass.Id ?? "vojnik",
                Ready = true
            });
            List<NetMember> remote = new List<NetMember>(connections.Values.Count);
            foreach (Connection connection in connections.Values)
            {
                remote.Add(connection.Member);
            }

            remote.Sort((left, right) => left.Id.CompareTo(right.Id));
            lobby.Members.AddRange(remote);
        }

        private ushort FindConnectionId(ushort peerId)
        {
            foreach (Connection connection in connections.Values)
            {
                if (connection.TransportPeerId == peerId)
                {
                    return connection.Member.Id;
                }
            }

            return 0;
        }

        private void RemoveConnectionByTransportPeer(ushort peerId)
        {
            ushort id = FindConnectionId(peerId);
            if (id == 0 || !connections.Remove(id, out Connection removed))
            {
                transport?.ForgetPeer(peerId);
                return;
            }

            transport?.ForgetPeer(peerId);
            Bootstrap.OnOnlineMemberLeft(removed.Member.Id);
            MemberLeft?.Invoke(removed.Member.Id);
            RebuildLobbyMembers();
            NetworkTelemetry.Log("member_left", $"\"playerId\":{removed.Member.Id}");
        }

        private void Send(byte[] packet, ushort peerId)
        {
            if (transport == null || !transport.IsConnected || packet == null)
            {
                return;
            }

            transport.Send(peerId, packet, packet.Length);
        }

        private void DisconnectClient(string reason)
        {
            NetworkTelemetry.Log("disconnected", $"\"reason\":\"{reason}\"");
            Bootstrap.OnOnlineDisconnected(reason);
            Leave(false);
            SetStatus("OFFLINE");
        }

        private void SetStatus(string status)
        {
            StatusChanged?.Invoke(status);
            Bootstrap?.SetNetworkStatus(status);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private void OnDestroy()
        {
            Leave(false);
        }
    }
}
