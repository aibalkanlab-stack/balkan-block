using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace BalkanBlock.Networking
{
    public enum NetPacketType : byte
    {
        Hello = 1,
        Accepted = 2,
        Rejected = 3,
        LobbyState = 4,
        StartMatch = 5,
        Input = 6,
        Snapshot = 7,
        EventAck = 8,
        Leave = 9,
        Ping = 10,
        Pong = 11,
        Rematch = 12
    }

    public enum NetMatchPhase : byte
    {
        Lobby,
        Playing,
        Ended
    }

    [Flags]
    public enum NetInputFlags : uint
    {
        None = 0,
        JumpPressed = 1 << 0,
        JumpHeld = 1 << 1,
        Sprint = 1 << 2,
        Crouch = 1 << 3,
        SlidePressed = 1 << 4,
        FireHeld = 1 << 5,
        FirePressed = 1 << 6,
        ReloadPressed = 1 << 7,
        GrenadePressed = 1 << 8,
        AimHeld = 1 << 9
    }

    public enum NetEventKind : byte
    {
        Shot = 1,
        GrenadeThrow = 2,
        GrenadeExplode = 3,
        Kill = 4,
        Pickup = 5,
        Toast = 6
    }

    public static class NetLimits
    {
        public const ushort ProtocolVersion = 1;
        public const int MaxDatagramBytes = 8192;
        public const int MaxPlayers = 8;
        public const int InputsPerSecond = 30;
        public const int SnapshotsPerSecond = 20;
        public const int MaxEventsPerSnapshot = 32;
        public const int MaxStringBytes = 128;
        public const uint AllowedInputFlags = (1u << 10) - 1;
    }

    public sealed class NetHello
    {
        public string Name;
        public string ClassId;
        public string RoomCode;
    }

    public sealed class NetAccept
    {
        public ushort PlayerId;
        public string RoomCode;
        public string HostName;
    }

    public sealed class NetReject
    {
        public string Reason;
    }

    public sealed class NetMember
    {
        public ushort Id;
        public string Name;
        public string ClassId;
        public bool Ready;
    }

    public sealed class NetLobbyState
    {
        public string RoomCode;
        public string HostName;
        public NetMatchPhase Phase;
        public List<NetMember> Members = new List<NetMember>();
    }

    public sealed class NetStartMatch
    {
        public string RoomCode;
        public uint Seed;
        public float Duration;
        public int ScoreLimit;
        public List<NetMember> Members = new List<NetMember>();
    }

    public sealed class NetInput
    {
        public uint Sequence;
        public Vector2 Move;
        public float Yaw;
        public float Pitch;
        public NetInputFlags Flags;
        public sbyte WeaponDelta;

        public static NetInput Empty => new NetInput();
    }

    public sealed class NetPlayerState
    {
        public ushort Id;
        public string Name;
        public string ClassId;
        public Vector3 Position;
        public Vector3 Velocity;
        public float Yaw;
        public float Pitch;
        public float Health;
        public float MaxHealth;
        public bool Alive;
        public byte WeaponIndex;
        public ushort Ammo;
        public ushort Reserve;
        public float ReloadRemaining;
        public byte Grenades;
        public int Kills;
        public int Deaths;
        public int Coins;
        public int Streak;
        public float RespawnRemaining;
    }

    public sealed class NetEvent
    {
        public uint Id;
        public NetEventKind Kind;
        public ushort OwnerId;
        public ushort TargetId;
        public Vector3 Origin;
        public Vector3 End;
        public byte WeaponIndex;
        public bool Headshot;
        public string Text;
    }

    public sealed class NetSnapshot
    {
        public uint Tick;
        public uint EventId;
        public float TimeRemaining;
        public NetMatchPhase Phase;
        public string WinnerId;
        public byte[] DestroyedMask = Array.Empty<byte>();
        public byte PickupMask;
        public List<NetPlayerState> Players = new List<NetPlayerState>();
        public readonly List<NetEvent> Events = new List<NetEvent>();
    }

    public sealed class NetPacket
    {
        public readonly NetPacketType Type;
        public readonly BinaryReader Reader;

        public NetPacket(NetPacketType type, BinaryReader reader)
        {
            Type = type;
            Reader = reader;
        }
    }

    public static class NetValidation
    {
        public static string CleanName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "Igrac";
            }

            StringBuilder result = new StringBuilder(16);
            foreach (char character in value.Trim())
            {
                if (char.IsControl(character) || character == '<' || character == '>')
                {
                    continue;
                }

                result.Append(character);
                if (result.Length >= 16)
                {
                    break;
                }
            }

            return result.Length == 0 ? "Igrac" : result.ToString();
        }

        public static string CleanRoomCode(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "BALKAN";
            }

            StringBuilder result = new StringBuilder(12);
            foreach (char character in value.ToUpperInvariant())
            {
                if (!char.IsLetterOrDigit(character))
                {
                    continue;
                }

                result.Append(character);
                if (result.Length >= 12)
                {
                    break;
                }
            }

            return result.Length < 4 ? "BALKAN" : result.ToString();
        }

        public static string CleanClassId(string value)
        {
            return value == "izvidjac" || value == "zastitnik" ? value : "vojnik";
        }

        public static bool IsValidInput(NetInput input)
        {
            if (input == null || !IsFinite(input.Move.x) || !IsFinite(input.Move.y)
                || !IsFinite(input.Yaw) || !IsFinite(input.Pitch))
            {
                return false;
            }

            return input.Move.sqrMagnitude <= 1.44f && Mathf.Abs(input.Pitch) <= 89f
                && ((uint)input.Flags & ~NetLimits.AllowedInputFlags) == 0;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }

    public static class NetCodec
    {
        private const uint Magic = 0x4B4C4242;
        private const int HeaderBytes = 7;

        public static byte[] Encode(NetPacketType type, Action<BinaryWriter> writePayload)
        {
            using (MemoryStream stream = new MemoryStream(NetLimits.MaxDatagramBytes))
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(Magic);
                writer.Write(NetLimits.ProtocolVersion);
                writer.Write((byte)type);
                writePayload(writer);
                writer.Flush();
                byte[] bytes = stream.ToArray();
                if (bytes.Length > NetLimits.MaxDatagramBytes)
                {
                    throw new InvalidDataException("Mrezni paket prelazi dozvoljenu velicinu.");
                }

                uint checksum = Checksum(bytes, 0, bytes.Length);
                using (MemoryStream framed = new MemoryStream(bytes.Length + sizeof(uint)))
                using (BinaryWriter frameWriter = new BinaryWriter(framed, Encoding.UTF8, true))
                {
                    frameWriter.Write(bytes);
                    frameWriter.Write(checksum);
                    return framed.ToArray();
                }
            }
        }

        public static bool TryDecode(byte[] bytes, int length, out NetPacket packet)
        {
            packet = null;
            if (bytes == null || length < HeaderBytes + sizeof(uint) || length > NetLimits.MaxDatagramBytes || length > bytes.Length)
            {
                return false;
            }

            int payloadLength = length - sizeof(uint);
            uint expected = BitConverter.ToUInt32(bytes, payloadLength);
            if (expected != Checksum(bytes, 0, payloadLength))
            {
                return false;
            }

            NetPacketType type;
            using (BinaryReader reader = new BinaryReader(new MemoryStream(bytes, 0, payloadLength, false), Encoding.UTF8))
            {
                if (reader.ReadUInt32() != Magic || reader.ReadUInt16() != NetLimits.ProtocolVersion)
                {
                    return false;
                }

                type = (NetPacketType)reader.ReadByte();
                if (!Enum.IsDefined(typeof(NetPacketType), type))
                {
                    return false;
                }
            }

            MemoryStream payload = new MemoryStream(bytes, HeaderBytes, payloadLength - HeaderBytes, false);
            packet = new NetPacket(type, new BinaryReader(payload, Encoding.UTF8));
            return true;
        }

        private static uint Checksum(byte[] bytes, int offset, int count)
        {
            uint hash = 2166136261u;
            for (int i = offset; i < offset + count; i++)
            {
                hash ^= bytes[i];
                hash *= 16777619u;
            }

            return hash;
        }
    }

    public static class NetMessages
    {
        public static byte[] Hello(NetHello hello)
        {
            return NetCodec.Encode(NetPacketType.Hello, writer =>
            {
                WriteString(writer, hello.Name);
                WriteString(writer, hello.ClassId);
                WriteString(writer, hello.RoomCode);
            });
        }

        public static byte[] Rematch()
        {
            return NetCodec.Encode(NetPacketType.Rematch, writer => { });
        }

        public static NetHello ReadHello(BinaryReader reader)
        {
            return new NetHello
            {
                Name = NetValidation.CleanName(ReadString(reader)),
                ClassId = NetValidation.CleanClassId(ReadString(reader)),
                RoomCode = NetValidation.CleanRoomCode(ReadString(reader))
            };
        }

        public static byte[] Accepted(NetAccept accept)
        {
            return NetCodec.Encode(NetPacketType.Accepted, writer =>
            {
                writer.Write(accept.PlayerId);
                WriteString(writer, accept.RoomCode);
                WriteString(writer, accept.HostName);
            });
        }

        public static NetAccept ReadAccepted(BinaryReader reader)
        {
            return new NetAccept
            {
                PlayerId = reader.ReadUInt16(),
                RoomCode = ReadString(reader),
                HostName = ReadString(reader)
            };
        }

        public static byte[] Rejected(string reason)
        {
            return NetCodec.Encode(NetPacketType.Rejected, writer => WriteString(writer, reason));
        }

        public static string ReadRejected(BinaryReader reader)
        {
            return ReadString(reader);
        }

        public static byte[] LobbyState(NetLobbyState state)
        {
            return NetCodec.Encode(NetPacketType.LobbyState, writer =>
            {
                WriteString(writer, state.RoomCode);
                WriteString(writer, state.HostName);
                writer.Write((byte)state.Phase);
                writer.Write((byte)state.Members.Count);
                foreach (NetMember member in state.Members)
                {
                    WriteMember(writer, member);
                }
            });
        }

        public static NetLobbyState ReadLobbyState(BinaryReader reader)
        {
            NetLobbyState state = new NetLobbyState
            {
                RoomCode = ReadString(reader),
                HostName = ReadString(reader),
                Phase = (NetMatchPhase)reader.ReadByte()
            };
            int count = reader.ReadByte();
            for (int i = 0; i < count; i++)
            {
                state.Members.Add(ReadMember(reader));
            }

            return state;
        }

        public static byte[] StartMatch(NetStartMatch start)
        {
            return NetCodec.Encode(NetPacketType.StartMatch, writer =>
            {
                WriteString(writer, start.RoomCode);
                writer.Write(start.Seed);
                writer.Write(start.Duration);
                writer.Write(start.ScoreLimit);
                writer.Write((byte)start.Members.Count);
                foreach (NetMember member in start.Members)
                {
                    WriteMember(writer, member);
                }
            });
        }

        public static NetStartMatch ReadStartMatch(BinaryReader reader)
        {
            NetStartMatch start = new NetStartMatch
            {
                RoomCode = ReadString(reader),
                Seed = reader.ReadUInt32(),
                Duration = reader.ReadSingle(),
                ScoreLimit = reader.ReadInt32()
            };
            int count = reader.ReadByte();
            for (int i = 0; i < count; i++)
            {
                start.Members.Add(ReadMember(reader));
            }

            return start;
        }

        public static byte[] Input(NetInput input)
        {
            return NetCodec.Encode(NetPacketType.Input, writer =>
            {
                writer.Write(input.Sequence);
                writer.Write(input.Move.x);
                writer.Write(input.Move.y);
                writer.Write(input.Yaw);
                writer.Write(input.Pitch);
                writer.Write((uint)input.Flags);
                writer.Write(input.WeaponDelta);
            });
        }

        public static NetInput ReadInput(BinaryReader reader)
        {
            return new NetInput
            {
                Sequence = reader.ReadUInt32(),
                Move = new Vector2(reader.ReadSingle(), reader.ReadSingle()),
                Yaw = reader.ReadSingle(),
                Pitch = reader.ReadSingle(),
                Flags = (NetInputFlags)reader.ReadUInt32(),
                WeaponDelta = reader.ReadSByte()
            };
        }

        public static byte[] Snapshot(NetSnapshot snapshot)
        {
            return NetCodec.Encode(NetPacketType.Snapshot, writer =>
            {
                writer.Write(snapshot.Tick);
                writer.Write(snapshot.EventId);
                writer.Write(snapshot.TimeRemaining);
                writer.Write((byte)snapshot.Phase);
                WriteString(writer, snapshot.WinnerId);
                writer.Write((byte)snapshot.DestroyedMask.Length);
                writer.Write(snapshot.DestroyedMask);
                writer.Write(snapshot.PickupMask);
                writer.Write((byte)snapshot.Players.Count);
                foreach (NetPlayerState player in snapshot.Players)
                {
                    WritePlayer(writer, player);
                }

                writer.Write((byte)snapshot.Events.Count);
                foreach (NetEvent netEvent in snapshot.Events)
                {
                    WriteEvent(writer, netEvent);
                }
            });
        }

        public static NetSnapshot ReadSnapshot(BinaryReader reader)
        {
            NetSnapshot snapshot = new NetSnapshot
            {
                Tick = reader.ReadUInt32(),
                EventId = reader.ReadUInt32(),
                TimeRemaining = reader.ReadSingle(),
                Phase = (NetMatchPhase)reader.ReadByte(),
                WinnerId = ReadString(reader)
            };
            int destroyedBytes = reader.ReadByte();
            snapshot.DestroyedMask = reader.ReadBytes(destroyedBytes);
            snapshot.PickupMask = reader.ReadByte();
            int playerCount = reader.ReadByte();
            for (int i = 0; i < playerCount; i++)
            {
                snapshot.Players.Add(ReadPlayer(reader));
            }

            int eventCount = reader.ReadByte();
            for (int i = 0; i < eventCount; i++)
            {
                snapshot.Events.Add(ReadEvent(reader));
            }

            return snapshot;
        }

        public static byte[] EventAck(uint eventId)
        {
            return NetCodec.Encode(NetPacketType.EventAck, writer => writer.Write(eventId));
        }

        public static uint ReadEventAck(BinaryReader reader)
        {
            return reader.ReadUInt32();
        }

        public static byte[] Ping(long timestamp)
        {
            return NetCodec.Encode(NetPacketType.Ping, writer => writer.Write(timestamp));
        }

        public static long ReadPing(BinaryReader reader)
        {
            return reader.ReadInt64();
        }

        public static byte[] Pong(long timestamp)
        {
            return NetCodec.Encode(NetPacketType.Pong, writer => writer.Write(timestamp));
        }

        public static long ReadPong(BinaryReader reader)
        {
            return reader.ReadInt64();
        }

        public static byte[] Leave()
        {
            return NetCodec.Encode(NetPacketType.Leave, _ => { });
        }

        public static void WriteMember(BinaryWriter writer, NetMember member)
        {
            writer.Write(member.Id);
            WriteString(writer, member.Name);
            WriteString(writer, member.ClassId);
            writer.Write(member.Ready);
        }

        public static NetMember ReadMember(BinaryReader reader)
        {
            return new NetMember
            {
                Id = reader.ReadUInt16(),
                Name = NetValidation.CleanName(ReadString(reader)),
                ClassId = NetValidation.CleanClassId(ReadString(reader)),
                Ready = reader.ReadBoolean()
            };
        }

        private static void WritePlayer(BinaryWriter writer, NetPlayerState player)
        {
            writer.Write(player.Id);
            WriteString(writer, player.Name);
            WriteString(writer, player.ClassId);
            WriteVector(writer, player.Position);
            WriteVector(writer, player.Velocity);
            writer.Write(player.Yaw);
            writer.Write(player.Pitch);
            writer.Write(player.Health);
            writer.Write(player.MaxHealth);
            writer.Write(player.Alive);
            writer.Write(player.WeaponIndex);
            writer.Write(player.Ammo);
            writer.Write(player.Reserve);
            writer.Write(player.ReloadRemaining);
            writer.Write(player.Grenades);
            writer.Write(player.Kills);
            writer.Write(player.Deaths);
            writer.Write(player.Coins);
            writer.Write(player.Streak);
            writer.Write(player.RespawnRemaining);
        }

        private static NetPlayerState ReadPlayer(BinaryReader reader)
        {
            return new NetPlayerState
            {
                Id = reader.ReadUInt16(),
                Name = NetValidation.CleanName(ReadString(reader)),
                ClassId = NetValidation.CleanClassId(ReadString(reader)),
                Position = ReadVector(reader),
                Velocity = ReadVector(reader),
                Yaw = reader.ReadSingle(),
                Pitch = reader.ReadSingle(),
                Health = reader.ReadSingle(),
                MaxHealth = reader.ReadSingle(),
                Alive = reader.ReadBoolean(),
                WeaponIndex = reader.ReadByte(),
                Ammo = reader.ReadUInt16(),
                Reserve = reader.ReadUInt16(),
                ReloadRemaining = reader.ReadSingle(),
                Grenades = reader.ReadByte(),
                Kills = reader.ReadInt32(),
                Deaths = reader.ReadInt32(),
                Coins = reader.ReadInt32(),
                Streak = reader.ReadInt32(),
                RespawnRemaining = reader.ReadSingle()
            };
        }

        private static void WriteEvent(BinaryWriter writer, NetEvent netEvent)
        {
            writer.Write(netEvent.Id);
            writer.Write((byte)netEvent.Kind);
            writer.Write(netEvent.OwnerId);
            writer.Write(netEvent.TargetId);
            WriteVector(writer, netEvent.Origin);
            WriteVector(writer, netEvent.End);
            writer.Write(netEvent.WeaponIndex);
            writer.Write(netEvent.Headshot);
            WriteString(writer, netEvent.Text);
        }

        private static NetEvent ReadEvent(BinaryReader reader)
        {
            return new NetEvent
            {
                Id = reader.ReadUInt32(),
                Kind = (NetEventKind)reader.ReadByte(),
                OwnerId = reader.ReadUInt16(),
                TargetId = reader.ReadUInt16(),
                Origin = ReadVector(reader),
                End = ReadVector(reader),
                WeaponIndex = reader.ReadByte(),
                Headshot = reader.ReadBoolean(),
                Text = ReadString(reader)
            };
        }

        private static void WriteString(BinaryWriter writer, string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            if (bytes.Length > NetLimits.MaxStringBytes)
            {
                Array.Resize(ref bytes, NetLimits.MaxStringBytes);
            }

            writer.Write((byte)bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadString(BinaryReader reader)
        {
            int length = reader.ReadByte();
            if (length > NetLimits.MaxStringBytes)
            {
                throw new InvalidDataException("Neispravna duzina stringa.");
            }

            return Encoding.UTF8.GetString(reader.ReadBytes(length));
        }

        private static void WriteVector(BinaryWriter writer, Vector3 value)
        {
            writer.Write(value.x);
            writer.Write(value.y);
            writer.Write(value.z);
        }

        private static Vector3 ReadVector(BinaryReader reader)
        {
            return new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }
    }
}
