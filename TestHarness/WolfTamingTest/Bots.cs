// Test-only: in-process, packet-level bot players for the 1.22.7 dedicated server.
// Only public members of VintagestoryLib.dll are used (no reflection, no Harmony). Never ship this.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Common;
using Vintagestory.Server;

namespace WolfTamingTest
{
    /// <summary>Server->bot half of the fake socket. The server calls these from several threads.</summary>
    public sealed class BotConnection : NetConnection
    {
        private readonly IPEndPoint ep;
        public readonly BotNetServer Net;
        public readonly string Label;
        public Action<int> OnServerPacket;                       // called with Packet_Server.Id (any thread!)
        public System.Func<int, bool> WantRaw;                          // return true to also get a parsed copy of that packet id
        public Action<Packet_Server> OnServerPacketParsed;
        public readonly ConcurrentDictionary<int, int> ServerPacketCounts = new ConcurrentDictionary<int, int>();
        public long BytesFromServer;
        public int CompressedPacketsSkipped;
        public volatile bool Closed;

        public BotConnection(BotNetServer net, string label, int fakePort)
        {
            Net = net; Label = label;
            ep = new IPEndPoint(IPAddress.Loopback, fakePort);   // 127.0.0.1 => ConnectedClient.IsLocalConnection = true (whitelist bypass)
        }

        public override IPEndPoint RemoteEndPoint() => ep;

        // ServerMain.SendPacket(int clientId, byte[] packetBytes): raw payload, maybe zstd-compressed (>5120 bytes && Config.CompressPackets)
        public override EnumSendResult Send(byte[] data, bool compressed = false)
        {
            Record(data, 0, data.Length, compressed);
            return EnumSendResult.Ok;
        }

        // ServerMain.SendPacket(int clientId, BoxedPacket box)
        public override EnumSendResult HiPerformanceSend(BoxedPacket box, ILogger logger, bool compressionAllowed)
        {
            box.LengthSent = box.Length;
            Record(box.buffer, 0, box.Length, false);
            return EnumSendResult.Ok;
        }

        // ServerMain.BroadcastArbitraryPacket prepares ONCE on the first client's socket and reuses the array for all
        // clients, so stay byte-compatible with TcpNetConnection: 4 spare length bytes in front, never compressed.
        public override byte[] PreparePacketForSending(BoxedPacket box, bool compressionAllowed, out bool compressed)
        {
            compressed = false;
            int len = box.Length;
            byte[] arr = new byte[len + 4];
            Array.Copy(box.buffer, 0, arr, 4, len);
            box.LengthSent = len;
            return arr;
        }

        public override EnumSendResult SendPreparedPacket(byte[] packet, bool compressed, ILogger logger)
        {
            Record(packet, 4, packet.Length - 4, compressed);
            return EnumSendResult.Ok;
        }

        public override bool EqualsConnection(NetConnection connection) => ReferenceEquals(this, connection);
        public override void Shutdown() { Closed = true; }
        public override void Close() { Closed = true; }

        private void Record(byte[] buf, int offset, int len, bool compressed)
        {
            Interlocked.Add(ref BytesFromServer, len);
            if (compressed) { Interlocked.Increment(ref CompressedPacketsSkipped); return; }
            int id = PeekServerPacketId(buf, offset, len);
            ServerPacketCounts.AddOrUpdate(id, 1, (k, v) => v + 1);
            if (WantRaw != null && OnServerPacketParsed != null && WantRaw(id))
            {
                byte[] copy = new byte[len];
                Array.Copy(buf, offset, copy, 0, len);
                var sp = new Packet_Server();
                Packet_ServerSerializer.DeserializeBuffer(copy, len, sp);     // public; same call the real client uses
                OnServerPacketParsed(sp);
            }
            OnServerPacket?.Invoke(id);
        }

        /// <summary>Packet_ServerSerializer.Serialize writes Id FIRST as key(90,varint)=0xD0 0x05 + varint, and omits it when Id==1.</summary>
        public static int PeekServerPacketId(byte[] d, int o, int len)
        {
            if (len >= 3 && d[o] == 0xD0 && d[o + 1] == 0x05)
            {
                int v = 0, shift = 0;
                for (int i = o + 2; i < o + len && shift < 35; i++)
                {
                    int b = d[i];
                    v |= (b & 0x7F) << shift;
                    if (b < 128) return v;
                    shift += 7;
                }
                return -1;
            }
            return 1; // Packet_ServerIdEnum.ServerIdentification (default value, not serialized)
        }
    }

    /// <summary>
    /// A NetServer the engine polls exactly like its TcpNetServer: ServerMain.PacketParsingLoop() iterates
    /// ServerMain.MainSockets[] (slot 0 = "dummy/singleplayer" slot, unused on a dedicated server; slot 1 = TCP).
    /// </summary>
    public sealed class BotNetServer : NetServer
    {
        private readonly ConcurrentQueue<NetIncomingMessage> inbox = new ConcurrentQueue<NetIncomingMessage>();
        private int nextPort = 50000;

        public override string LocalEndpoint => "wtt-bots";
        public override void SetIpAndPort(string ip, int port) { }
        public override void Start() { }
        public override void Dispose() { }
        public override NetIncomingMessage ReadMessage() => inbox.TryDequeue(out var m) ? m : null;

        public BotConnection Connect(string label)
        {
            var c = new BotConnection(this, label, Interlocked.Increment(ref nextPort));
            inbox.Enqueue(new NetIncomingMessage { Type = NetworkMessageType.Connect, SenderConnection = c });
            return c;
        }

        /// <summary>Goes through Packet_ClientSerializer -> bytes -> ServerMain.ParseClientPacket_offthread -> real handler.</summary>
        public void Send(BotConnection c, Packet_Client p)
        {
            byte[] bytes = Packet_ClientSerializer.SerializeToBytes(p);
            inbox.Enqueue(new NetIncomingMessage { Type = NetworkMessageType.Data, SenderConnection = c, message = bytes, messageLength = bytes.Length });
        }

        public void Disconnect(BotConnection c)
        {
            inbox.Enqueue(new NetIncomingMessage { Type = NetworkMessageType.Disconnect, SenderConnection = c });
        }
    }

    /// <summary>One fake player = one fake TCP client doing the real 1.22.7 handshake.</summary>
    public sealed class Bot
    {
        public readonly string Name;
        public readonly string Uid;
        public readonly BotConnection Conn;
        private readonly BotNetServer net;
        public readonly List<string> Trace = new List<string>();
        public int ViewDistance = 64;

        public Bot(BotNetServer net, string name, string uid)
        {
            this.net = net; Name = name; Uid = uid;
            Conn = net.Connect(name);
            Conn.OnServerPacket = OnServerPacket;
            Conn.WantRaw = id => id == Packet_ServerIdEnum.NetworkChannels || id == Packet_ServerIdEnum.DisconnectPlayer || id == Packet_ServerIdEnum.ChatLine || id == Packet_ServerIdEnum.IngameError;
            Conn.OnServerPacketParsed = OnParsed;
            // Real client: ClientMain.Connect() sends Packet_Client{Id=33} (LoginTokenQuery) right after the TCP connect.
            Send(new Packet_Client { Id = Packet_ClientIdEnum.LoginTokenQuery });
        }

        /// <summary>ConnectedClient created by ServerMain.ProcessNetMessage(Connect) (public property NetConnection.client).</summary>
        public ConnectedClient Client => Conn.client;
        public ServerPlayer Player => Conn.client?.Player;
        public EntityPlayer Entity => Conn.client?.Entityplayer;
        public bool Playing => Conn.client != null && Conn.client.State == EnumClientState.Playing;

        public void Send(Packet_Client p) => net.Send(Conn, p);

        /// <summary>channel name -> id, learned from Packet_Server 56 (NetworkChannels) exactly like a real client.</summary>
        public readonly ConcurrentDictionary<string, int> ChannelIds = new ConcurrentDictionary<string, int>();
        public readonly ConcurrentQueue<string> ChatLog = new ConcurrentQueue<string>();
        public volatile string DisconnectReason;

        private void OnParsed(Packet_Server sp)
        {
            switch (sp.Id)
            {
                case Packet_ServerIdEnum.NetworkChannels:
                    for (int i = 0; i < sp.NetworkChannels.ChannelIdsCount; i++) ChannelIds[sp.NetworkChannels.ChannelNames[i]] = sp.NetworkChannels.ChannelIds[i];
                    break;
                case Packet_ServerIdEnum.DisconnectPlayer: DisconnectReason = sp.DisconnectPlayer?.DisconnectReason ?? ""; break;
                case Packet_ServerIdEnum.ChatLine: ChatLog.Enqueue(sp.Chatline?.Message); break;
                case Packet_ServerIdEnum.IngameError: ChatLog.Enqueue("[ingameerror] " + sp.IngameError?.Code + " " + sp.IngameError?.Message); break;
            }
        }

        /// <summary>
        /// Mod network channel message client->server (Packet_Client Id 23). messageId = index of the type in the
        /// channel's RegisterMessageType order (NetworkChannelBase.messageTypes is internal; both sides register in the same order).
        /// </summary>
        public void SendCustom<T>(string channelName, int messageId, T message)
        {
            byte[] data;
            using (var ms = new System.IO.MemoryStream()) { ProtoBuf.Serializer.Serialize(ms, message); data = ms.ToArray(); }
            Send(new Packet_Client { Id = Packet_ClientIdEnum.CustomPacket, CustomPacket = new Packet_CustomPacket { ChannelId = ChannelIds[channelName], MessageId = messageId, Data = data } });
        }

        public void SetToolMode(int mode)
            => Send(new Packet_Client { Id = Packet_ClientIdEnum.SetToolMode, ToolMode = new Packet_ToolMode { Mode = mode, Face = BlockFacing.UP.Index } });

        // Runs on whatever thread the server sends from. Only enqueues => thread-safe.
        private void OnServerPacket(int id)
        {
            switch (id)
            {
                case Packet_ServerIdEnum.TokenAnswer:          // 77: reply to our 33
                    lock (Trace) Trace.Add("<-77 TokenAnswer; ->34 RequestPositionTCP; ->1 Identification");
                    Send(new Packet_Client { Id = Packet_ClientIdEnum.RequestPositionTCP });   // like clientsettings forceUdpOverTcp: no UDP needed
                    Send(new Packet_Client
                    {
                        Id = Packet_ClientIdEnum.PlayerIdentification,
                        Identification = new Packet_ClientIdentification
                        {
                            Playername = Name,
                            PlayerUID = Uid,
                            MpToken = "bot",
                            MdProtocolVersion = GameVersion.ShortGameVersion,
                            NetworkVersion = GameVersion.NetworkVersion,       // "1.22.6" on game 1.22.7
                            ShortGameVersion = GameVersion.ShortGameVersion,   // "1.22.7"
                            ViewDistance = ViewDistance,
                            RenderMetaBlocks = 0
                        }
                    });
                    break;
                case Packet_ServerIdEnum.ServerReady:          // 73: player entity is spawned
                    lock (Trace) Trace.Add("<-73 ServerReady; ->11 RequestJoin");
                    Send(new Packet_Client { Id = Packet_ClientIdEnum.RequestJoin, RequestJoin = new Packet_ClientRequestJoin { Language = "en" } });
                    break;
                case Packet_ServerIdEnum.LevelFinalize:        // 6: end of HandleRequestJoin
                    lock (Trace) Trace.Add("<-6 LevelFinalize; ->26 ClientLoaded; ->29 ClientPlaying");
                    Send(new Packet_Client { Id = Packet_ClientIdEnum.ClientLoaded });
                    Send(new Packet_Client { Id = Packet_ClientIdEnum.ClientPlaying, ClientPlaying = new Packet_ClientPlaying() });
                    break;
                case Packet_ServerIdEnum.Ping:                 // 2: must answer or we get kicked after ClientConnectionTimeout
                    Send(new Packet_Client { Id = Packet_ClientIdEnum.PingReply, PingReply = new Packet_ClientPingReply() });
                    break;
                case Packet_ServerIdEnum.DisconnectPlayer:     // 9
                    lock (Trace) Trace.Add("<-9 DisconnectPlayer");
                    break;
            }
        }

        // ------------------------------------------------------------------ client actions (all real packets)

        public void Chat(string message, int groupId = 0)          // GlobalConstants.GeneralChatGroup == 0
            => Send(new Packet_Client { Id = Packet_ClientIdEnum.ChatLine, Chatline = new Packet_ChatLine { Message = message, Groupid = groupId } });

        public void SelectHotbarSlot(int slot)
            => Send(new Packet_Client { Id = Packet_ClientIdEnum.SelectedHotbarSlot, SelectedHotbarSlot = new Packet_SelectedHotbarSlot { SlotNumber = slot } });

        /// <summary>Key state as the client reports it (EnumEntityAction.CtrlKey / ShiftKey / Sneak / Sprint ...).</summary>
        public void Key(EnumEntityAction key, bool down)
            => Send(new Packet_Client { Id = Packet_ClientIdEnum.MoveKeyChange, MoveKeyChange = new Packet_MoveKeyChange { Key = (int)key, Down = down ? 1 : 0 } });

        /// <summary>mouseButton 0 = left/attack, 1 = right/interact (see ClientMain.TryAttackEntity / SystemMouseInWorldInteractions).</summary>
        public void EntityInteraction(Entity target, int mouseButton, int selectionBoxIndex = 0, Vec3d hitPos = null)
        {
            hitPos = hitPos ?? new Vec3d(0, target.SelectionBox.Y2 / 2, 0);
            Send(new Packet_Client
            {
                Id = Packet_ClientIdEnum.EntityInteraction,
                EntityInteraction = new Packet_EntityInteraction
                {
                    EntityId = target.EntityId,
                    MouseButton = mouseButton,
                    SelectionBoxIndex = selectionBoxIndex,
                    OnBlockFace = BlockFacing.NORTH.Index,
                    HitX = CollectibleNet.SerializeDouble(hitPos.X),
                    HitY = CollectibleNet.SerializeDouble(hitPos.Y),
                    HitZ = CollectibleNet.SerializeDouble(hitPos.Z)
                }
            });
        }

        /// <summary>Held item use (packet 25). useType: HeldItemInteract (RMB) or HeldItemAttack (LMB).</summary>
        public void HandInteraction(EnumHandInteractNw state, EnumHandInteract useType, Entity onEntity = null, int slot = -1, bool firstEvent = true, int usingCount = 0)
        {
            var p = new Packet_ClientHandInteraction
            {
                SlotId = slot >= 0 ? slot : Player.InventoryManager.ActiveHotbarSlotNumber,
                MouseButton = 2,                                   // server ignores anything but 2
                EnumHandInteract = (int)state,
                UseType = (int)useType,
                UsingCount = usingCount,
                FirstEvent = firstEvent ? 1 : 0,
                OnBlockFace = BlockFacing.NORTH.Index
            };
            if (onEntity != null)
            {
                p.OnEntityId = onEntity.EntityId;
                p.HitX = CollectibleNet.SerializeDoublePrecise(0);
                p.HitY = CollectibleNet.SerializeDoublePrecise(onEntity.SelectionBox.Y2 / 2);
                p.HitZ = CollectibleNet.SerializeDoublePrecise(0);
            }
            Send(new Packet_Client { Id = Packet_ClientIdEnum.HandInteraction, HandInteraction = p });
        }

        /// <summary>
        /// Position update exactly as a TCP-fallback client sends it: Packet_Client{Id=35, UdpPacket{Id=2, EntityPosition}}.
        /// Rejected by the server if more than 128 blocks from the current server pos (EntityPosExtensions.SetFromPacket).
        /// </summary>
        public void SendPosition(double x, double y, double z, float yaw = 0, float pitch = 0)
        {
            var e = Entity;
            Send(new Packet_Client
            {
                Id = Packet_ClientIdEnum.UdpPacket,
                UdpPacket = new Packet_UdpPacket
                {
                    Id = 2,
                    EntityPosition = new Packet_EntityPosition
                    {
                        EntityId = e.EntityId,
                        X = CollectibleNet.SerializeDoublePrecise(x),
                        Y = CollectibleNet.SerializeDoublePrecise(y),
                        Z = CollectibleNet.SerializeDoublePrecise(z),
                        Yaw = CollectibleNet.SerializeFloatPrecise(yaw),
                        Pitch = CollectibleNet.SerializeFloatPrecise(pitch),
                        HeadYaw = CollectibleNet.SerializeFloatPrecise(yaw),
                        HeadPitch = CollectibleNet.SerializeFloatPrecise(pitch),
                        BodyYaw = CollectibleNet.SerializeFloatPrecise(yaw),
                        PositionVersion = e.WatchedAttributes.GetInt("positionVersionNumber"),
                        Controls = e.Controls.ToInt()
                    }
                }
            });
        }

        /// <summary>
        /// Turn the bot's view so the SERVER-side raytrace (ServerSystemEntitySimulation.OnServerTick ->
        /// RayTraceForSelection(player): origin Pos+LocalEyePos, dir = (-cosP*sinY, sinP, -cosP*cosY) * PickingRange)
        /// selects whatever is at 'target'. After ~1 tick player.CurrentEntitySelection is the server-computed selection.
        /// </summary>
        public void LookAt(Vec3d target)
        {
            var e = Entity;
            Vec3d eye = e.Pos.XYZ.Add(e.LocalEyePos);
            Vec3d d = target.SubCopy(eye.X, eye.Y, eye.Z).Normalize();
            float pitch = (float)Math.Asin(d.Y);
            float yaw = (float)Math.Atan2(-d.X, -d.Z);
            SendPosition(e.Pos.X, e.Pos.Y, e.Pos.Z, yaw, pitch);
        }

        public void Respawn()
            => Send(new Packet_Client { Id = Packet_ClientIdEnum.SpecialKey, SpecialKey_ = new Packet_ClientSpecialKey { Key_ = 0 } });

        public void InvOpenClose(string inventoryId, bool open)
            => Send(new Packet_Client { Id = Packet_ClientIdEnum.InvOpenClose, InvOpenedClosed = new Packet_InvOpenClose { InventoryId = inventoryId, Opened = open ? 1 : 0 } });

        /// <summary>Client->server entity packet (Packet_Client Id 31) => Entity.OnReceivedClientPacket(player, packetid, data).</summary>
        public void EntityPacket(Entity e, int packetId, byte[] data = null)
            => Send(new Packet_Client { Id = Packet_ClientIdEnum.EntityPacket, EntityPacket = new Packet_EntityPacket { EntityId = e.EntityId, Packetid = packetId, Data = data } });

        /// <summary>The inner packet a GUI would produce for "move N items from slot to slot" (Packet_Client Id 8).</summary>
        public Packet_Client MoveItemPacket(IInventory src, int srcSlot, IInventory dst, int dstSlot, int quantity)
            => new Packet_Client
            {
                Id = Packet_ClientIdEnum.MoveItemstack,
                MoveItemstack = new Packet_MoveItemstack
                {
                    SourceInventoryId = src.InventoryID, SourceSlot = srcSlot, SourceLastChanged = ((InventoryBase)src).LastChanged,
                    TargetInventoryId = dst.InventoryID, TargetSlot = dstSlot, TargetLastChanged = ((InventoryBase)dst).LastChanged,
                    Quantity = quantity, MouseButton = (int)EnumMouseButton.Left, Modifiers = 0, Priority = (int)EnumMergePriority.AutoMerge
                }
            };

        public void Leave()
        {
            Send(new Packet_Client { Id = Packet_ClientIdEnum.Leave, Leave = new Packet_ClientLeave { Reason = 0 } });
        }
    }
}
