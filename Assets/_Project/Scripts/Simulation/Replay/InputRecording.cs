using System;
using System.Collections.Generic;
using System.IO;

namespace Knockbox.Simulation
{
    /// <summary>
    /// 경기 입력 기록(01-architecture.md 6절). 양쪽 입력, 맵, 모드, 설정 체크섬, 시작 상태를 만드는 값,
    /// 시작·최종 체크섬을 담는다. 재생 결과의 최종 체크섬이 기록 시점과 같아야 한다.
    /// 맵 순환 경기(버전 3)는 맵 이름을 쉼표로 이어 Arena에, 순환 상태를 Rotation에 담는다.
    /// </summary>
    public sealed class InputRecording
    {
        public const uint Magic = 0x5052424B; // "KBRP"
        /// <summary>4: CR-003(CP18). Mode 칸에 규칙(RuleSet.Format)을 쓰고 상태에 폼·에너지가 들어갔다. 3 이하 기록은 설정 체크섬이 달라 재생할 수 없다.</summary>
        /// <summary>8: 좌클릭 탭/홀드와 무기 투척. 프레임은 5부터 같은 4바이트다. 구 조작·무기 규칙은 설정 체크섬으로 구분한다.</summary>
        public const ushort FormatVersion = 8;
        /// <summary>제작기 물리 맵은 전체 지형·질량·시작 방식 해시를 쓰는 v9. 구 맵 기록은 v8로 유지한다.</summary>
        public const ushort PhysicsMapVersion = 9;
        /// <summary>
        /// 10: 방장 혼자 로비의 P1을 이어 간 온라인 로비 시작(2026-11-17, <see cref="LobbyCarry"/>). 이어 간 값이 있을 때만 쓰며
        /// 맵 해시 방식을 명시 칸으로 담는다. v4~v9 기록은 그대로 읽고 같은 시작 상태를 만든다.
        /// </summary>
        public const ushort LobbyCarryVersion = 10;
        public const ushort MatchCommandVersion = 11;
        public const ushort RoomRotationVersion = 12;
        bool hasCommands;
        public bool UsesGeometryChecksum { get; private set; }
        public ushort WrittenVersion => Rotation.UsesRoomDeck ? RoomRotationVersion : hasCommands ? MatchCommandVersion : Carry.Has ? LobbyCarryVersion : UsesGeometryChecksum ? PhysicsMapVersion : FormatVersion;
        const ushort WeaponsVersion = 7;
        const ushort ChargeVersion = 6;
        const ushort AimVersion = 5;
        const ushort NoAimVersion = 4;
        public const char ArenaSeparator = ',';

        readonly List<InputFrame> p1 = new List<InputFrame>();
        readonly List<InputFrame> p2 = new List<InputFrame>();

        public uint ConfigChecksum;
        public uint ArenaChecksum;
        public uint Seed;
        public Vec2 Spawn0;
        public Vec2 Spawn1;
        public MatchPhase StartPhase;
        public string Arena = "";
        public string Mode = "";
        public ArenaRotation Rotation;
        public uint InitialChecksum;
        /// <summary>로비 시작에서 이어 간 P1(없으면 Has 거짓). 시작 상태 체크섬에 포함된다.</summary>
        public LobbyCarry Carry;
        public bool HasFinalChecksum;
        public uint FinalChecksum;

        public int Count => p1.Count;
        public InputFrame GetP1(int index) => p1[index];
        public InputFrame GetP2(int index) => p2[index];

        public static InputRecording Begin(SimConfig config, ArenaDef arena, uint seed, Vec2 spawn0, Vec2 spawn1, MatchPhase startPhase, string mode) =>
            Begin(config, new[] { arena }, default, seed, spawn0, spawn1, startPhase, mode);

        public static InputRecording Begin(SimConfig config, ArenaDef[] arenas, in ArenaRotation rotation, uint seed, Vec2 spawn0, Vec2 spawn1, MatchPhase startPhase, string mode,
            LobbyCarry carry = default)
        {
            if (carry.Has && startPhase != MatchPhase.Lobby)
                throw new ArgumentException("로비 이어 가기는 로비에서 시작한 기록에만 쓸 수 있습니다.", nameof(carry));
            var names = new string[arenas.Length];
            for (int i = 0; i < arenas.Length; i++)
                names[i] = arenas[i].Name ?? "";
            var rec = new InputRecording
            {
                ConfigChecksum = config.ComputeChecksum(),
                UsesGeometryChecksum = Array.Exists(arenas, a => a.RequiresExtendedMapChecksum),
                ArenaChecksum = Array.Exists(arenas, a => a.RequiresExtendedMapChecksum)
                    ? ComputeGeometryChecksum(arenas) : ComputeArenaChecksum(arenas),
                Seed = seed,
                Spawn0 = spawn0,
                Spawn1 = spawn1,
                StartPhase = startPhase,
                Arena = string.Join(ArenaSeparator.ToString(), names),
                Mode = mode ?? "",
                Rotation = rotation,
                Carry = carry,
            };
            rec.InitialChecksum = rec.BuildState(config, arenas).ComputeChecksum();
            return rec;
        }

        /// <summary>기록에 담긴 맵 이름들(순환 순서 그대로).</summary>
        public string[] ArenaNames => Arena.Split(ArenaSeparator);

        /// <summary>맵 하나면 그 맵의 체크섬, 순환이면 맵 체크섬들을 이은 해시.</summary>
        public static uint ComputeArenaChecksum(ArenaDef[] arenas)
        {
            if (arenas.Length == 1)
                return arenas[0].ComputeChecksum();
            var h = Hasher.Create();
            h.AddInt(arenas.Length);
            for (int i = 0; i < arenas.Length; i++)
                h.AddUInt(arenas[i].ComputeChecksum());
            return h.Hash;
        }

        /// <summary>v8 이하의 해시는 통과 설정을 담지 못한다. 그 기록을 새 통과 맵에 잘못 적용하지 않는다.</summary>
        public bool CanVerifyPlayerCollision(ArenaDef[] arenas) => UsesGeometryChecksum || !Array.Exists(arenas, a => a.HasPlayerPassThroughProps || a.HasAuthoredRopes || a.HasConvexTerrain || a.HasPropGraph);

        public uint ExpectedArenaChecksum(ArenaDef[] arenas) => UsesGeometryChecksum
            ? ComputeGeometryChecksum(arenas) : ComputeArenaChecksum(arenas);

        public static uint ComputeGeometryChecksum(ArenaDef[] arenas)
        {
            var h = Hasher.Create(); h.AddUInt(0x394D524B); h.AddInt(arenas.Length);
            foreach (var arena in arenas)
            {
                string name = arena.Name ?? ""; h.AddInt(name.Length);
                foreach (char c in name) h.AddInt(c);
                h.AddUInt(arena.ComputeGeometryChecksum());
            }
            return h.Hash;
        }

        /// <summary>검사 없이 기록의 시작 상태를 만든다(설정이 달라도 재생해 보는 디버그 재생용).</summary>
        public SimState BuildState(SimConfig config, ArenaDef[] arenas)
        {
            int count = SimState.RotationCount(config, arenas);
            if (Rotation.Count > 1 && Rotation.Count != count || Rotation.UsesRoomDeck &&
                (Rotation.Count < 2 || Rotation.Slot < 0 || Rotation.Slot >= count || Rotation.Current >= count))
                throw new InvalidOperationException("기록의 경기장 순서가 맵 목록과 일치하지 않습니다.");
            // 로비에서 시작한 온라인 기록(2026-11-16): 시작 상태는 설정·맵·시드로 다시 만든다(로비 맵의 낙하 자리).
            if (StartPhase == MatchPhase.Lobby)
            {
                var lobby = SimState.CreateLobby(config, arenas, Seed, Rotation);
                Carry.Apply(config, arenas, ref lobby);
                return lobby;
            }
            var state = SimState.CreateRound(config, arenas[Rotation.Current], Seed, Spawn0, Spawn1, StartPhase);
            state.Match.Rotation = Rotation;
            return state;
        }

        public void Append(in InputFrame a, in InputFrame b)
        {
            hasCommands |= a.Command != MatchCommand.None || b.Command != MatchCommand.None;
            p1.Add(a);
            p2.Add(b);
        }

        public void Finish(uint finalChecksum)
        {
            FinalChecksum = finalChecksum;
            HasFinalChecksum = true;
        }

        /// <summary>기록의 시작 상태를 다시 만든다. 설정이나 시작 상태가 기록과 다르면 예외.</summary>
        public SimState CreateInitialState(SimConfig config, ArenaDef arena) => CreateInitialState(config, new[] { arena });

        public SimState CreateInitialState(SimConfig config, ArenaDef[] arenas)
        {
            uint configChecksum = config.ComputeChecksum();
            if (configChecksum != ConfigChecksum)
                throw new InvalidOperationException($"설정 체크섬이 기록과 다름: {ConfigChecksum:X8} → {configChecksum:X8}");
            if (!CanVerifyPlayerCollision(arenas))
                throw new InvalidOperationException("이 구 기록은 새 기둥·로프 설정을 검증할 수 없습니다. 기록 당시 맵이 필요합니다.");
            uint arenaChecksum = ExpectedArenaChecksum(arenas);
            if (arenaChecksum != ArenaChecksum)
                throw new InvalidOperationException($"맵 체크섬이 기록과 다름({Arena} → {arenas[0].Name}…): {ArenaChecksum:X8} → {arenaChecksum:X8}");
            var state = BuildState(config, arenas);
            uint initial = state.ComputeChecksum();
            if (initial != InitialChecksum)
                throw new InvalidOperationException($"시작 상태 체크섬이 기록과 다름: {InitialChecksum:X8} → {initial:X8}");
            return state;
        }

        /// <summary>새 SimWorld에서 처음부터 끝까지 재생하고 최종 체크섬을 돌려준다.</summary>
        public uint Replay(SimConfig config, ArenaDef arena) => Replay(config, new[] { arena });

        public uint Replay(SimConfig config, ArenaDef[] arenas)
        {
            var world = new SimWorld(config, arenas, CreateInitialState(config, arenas));
            for (int i = 0; i < p1.Count; i++)
                world.Step(p1[i], p2[i]);
            return world.ComputeChecksum();
        }

        public byte[] ToBytes()
        {
            using var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream))
            {
                w.Write(Magic);
                w.Write(WrittenVersion);
                w.Write(ConfigChecksum);
                w.Write(ArenaChecksum);
                w.Write(Seed);
                w.Write(BitConverter.SingleToInt32Bits(Spawn0.X));
                w.Write(BitConverter.SingleToInt32Bits(Spawn0.Y));
                w.Write(BitConverter.SingleToInt32Bits(Spawn1.X));
                w.Write(BitConverter.SingleToInt32Bits(Spawn1.Y));
                w.Write((byte)StartPhase);
                w.Write(Arena);
                w.Write(Mode);
                w.Write(InitialChecksum);
                w.Write(HasFinalChecksum);
                w.Write(FinalChecksum);
                w.Write(Rotation.Seed);
                w.Write(Rotation.Order);
                w.Write(Rotation.Count);
                w.Write(Rotation.Slot);
                w.Write(Rotation.Cycle);
                if (WrittenVersion >= LobbyCarryVersion)
                {
                    w.Write(UsesGeometryChecksum);
                    var carry = new byte[LobbyCarry.Size];
                    Carry.Write(carry, 0);
                    w.Write(carry);
                }
                if (WrittenVersion == RoomRotationVersion) w.Write(hasCommands);
                w.Write(p1.Count);
                int size = hasCommands ? InputFrame.CommandSize : InputFrame.Size;
                var buffer = new byte[size * 2];
                for (int i = 0; i < p1.Count; i++)
                {
                    if (hasCommands) { p1[i].WriteCommand(buffer, 0); p2[i].WriteCommand(buffer, size); }
                    else { p1[i].Write(buffer, 0); p2[i].Write(buffer, size); }
                    w.Write(buffer);
                }
            }
            return stream.ToArray();
        }

        public static InputRecording FromBytes(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            using var r = new BinaryReader(stream);
            if (r.ReadUInt32() != Magic)
                throw new InvalidDataException("입력 기록 파일이 아님");
            ushort version = r.ReadUInt16();
            if (version != RoomRotationVersion && version != MatchCommandVersion && version != LobbyCarryVersion && version != PhysicsMapVersion && version != FormatVersion && version != WeaponsVersion && version != ChargeVersion && version != AimVersion && version != NoAimVersion)
                throw new InvalidDataException(version < NoAimVersion
                    ? $"CR-003(폼 전투) 전의 입력 기록(버전 {version})은 호환되지 않음"
                    : $"지원하지 않는 입력 기록 버전: {version}");

            var rec = new InputRecording
            {
                UsesGeometryChecksum = version >= PhysicsMapVersion,
                ConfigChecksum = r.ReadUInt32(),
                ArenaChecksum = r.ReadUInt32(),
                Seed = r.ReadUInt32(),
                Spawn0 = new Vec2(BitConverter.Int32BitsToSingle(r.ReadInt32()), BitConverter.Int32BitsToSingle(r.ReadInt32())),
                Spawn1 = new Vec2(BitConverter.Int32BitsToSingle(r.ReadInt32()), BitConverter.Int32BitsToSingle(r.ReadInt32())),
                StartPhase = (MatchPhase)r.ReadByte(),
                Arena = r.ReadString(),
                Mode = r.ReadString(),
                InitialChecksum = r.ReadUInt32(),
                HasFinalChecksum = r.ReadBoolean(),
                FinalChecksum = r.ReadUInt32(),
            };
            {
                rec.Rotation = new ArenaRotation
                {
                    Seed = r.ReadUInt32(),
                    Order = r.ReadUInt32(),
                    Count = r.ReadInt32(),
                    Slot = r.ReadInt32(),
                    Cycle = r.ReadInt32(),
                };
            }
            if (version >= LobbyCarryVersion)
            {
                rec.UsesGeometryChecksum = r.ReadBoolean();
                byte[] carry = r.ReadBytes(LobbyCarry.Size);
                if (carry.Length != LobbyCarry.Size)
                    throw new InvalidDataException("입력 기록이 중간에 끊김");
                rec.Carry = LobbyCarry.Read(carry, 0);
                if (version == LobbyCarryVersion && (!rec.Carry.Has || rec.StartPhase != MatchPhase.Lobby)
                    || rec.Carry.Has && rec.StartPhase != MatchPhase.Lobby)
                    throw new InvalidDataException("v10 입력 기록에는 로비 시작과 이어 간 P1 값이 있어야 함");
            }
            if ((version == RoomRotationVersion) != rec.Rotation.UsesRoomDeck)
                throw new InvalidDataException("기록 버전과 경기장 순서 형식이 일치하지 않습니다.");
            bool commands = version == RoomRotationVersion ? r.ReadBoolean() : version >= MatchCommandVersion;
            int count = r.ReadInt32();
            if (count < 0)
                throw new InvalidDataException($"잘못된 프레임 수: {count}");
            bool aim = version >= AimVersion;
            int size = commands ? InputFrame.CommandSize : aim ? InputFrame.Size : InputFrame.LegacySize;
            for (int i = 0; i < count; i++)
            {
                byte[] buffer = r.ReadBytes(size * 2);
                if (buffer.Length != size * 2)
                    throw new InvalidDataException("입력 기록이 중간에 끊김");
                // 구기록에는 없던 비트를 새 차징 입력으로 조용히 재해석하지 않는다.
                if (version < ChargeVersion && ((buffer[2] | buffer[size + 2]) & (byte)InputButtons.Charge) != 0)
                    throw new InvalidDataException($"입력 기록 버전 {version}에 지원하지 않는 Charge 버튼이 있음");
                rec.Append(
                    commands ? InputFrame.ReadCommand(buffer, 0) : aim ? InputFrame.Read(buffer, 0) : InputFrame.ReadLegacy(buffer, 0),
                    commands ? InputFrame.ReadCommand(buffer, size) : aim ? InputFrame.Read(buffer, size) : InputFrame.ReadLegacy(buffer, size));
            }
            return rec;
        }
    }
}
