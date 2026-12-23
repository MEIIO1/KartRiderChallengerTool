// 仅用于离线编译 ChallengerProgressMod.dll 的 Launcher 引用存根（运行时自动绑定 Launcher.exe 内真实的程序集）
using System;
using System.Collections.Generic;
using KartRider_PacketName;

namespace KartRider_PacketName
{
    public enum PacketName : uint
    {
        PqStartChallenger = 1002571460,
        PrStartChallenger = 1003620037,
        PqCompleteChallenger = 1372850159,
        PrCompleteChallenger = 1374095344,
        PqChallengerInfoPacket = 1633945754,
        PrChallengerInfoPacket = 1635322011
    }
}

namespace KartRider.IO.Packet
{
    public abstract class PacketBase : IDisposable
    {
        public abstract int Length { get; }
        public abstract int Position { get; set; }
        public virtual void Dispose() { }
        public abstract byte[] ToArray();
    }

    public class InPacket : PacketBase
    {
        public override int Length => 0;
        public override int Position { get; set; }
        public int Available => 0;
        public InPacket(byte[] packet) { }
        public byte ReadByte() => 0;
        public short ReadShort() => 0;
        public int ReadInt() => 0;
        public uint ReadUInt() => 0;
        public byte[] ReadBytes(int count) => Array.Empty<byte>();
        public override byte[] ToArray() => Array.Empty<byte>();
    }

    public class OutPacket : PacketBase
    {
        public override int Length => 0;
        public override int Position { get; set; }
        public OutPacket(int size = 64) { }
        public OutPacket(string rttiVal) { }
        public void WriteByte(byte value = 0) { }
        public void WriteShort(short value = 0) { }
        public void WriteInt(int value = 0) { }
        public override byte[] ToArray() => Array.Empty<byte>();
    }
}

namespace KartRider.Common.Network
{
    public class Session
    {
        public string Nickname { get; set; }
        public void Send(KartRider.IO.Packet.OutPacket pPacket) { }
    }
}

namespace KartRider
{
    public interface IMod
    {
        string Name { get; }
        string Version { get; }
        string Description { get; }
        bool IsDependencyMod => false;
        void OnInitialize();
        void OnUninitialize();
    }

    public class PacketContext
    {
        public Type ServerType { get; internal set; }
        public PacketName PacketName { get; internal set; }
        public KartRider.IO.Packet.InPacket Packet { get; internal set; }
        public byte[] RawData { get; internal set; }
        public object ClientInfo { get; internal set; }
        public object Server { get; internal set; }
        public bool Handled { get; set; }
    }

    public interface IPacketHandler
    {
        string Name { get; }
        int Priority { get; }
        HashSet<PacketName> TargetPackets { get; }
        bool HandlePacket(PacketContext context);
    }

    public class ClientSession : KartRider.Common.Network.Session { }

    public class SessionGroup
    {
        public ClientSession Client { get; set; }
    }
}
