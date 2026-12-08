using System;

namespace Knockbox.Simulation
{
    /// <summary>
    /// 없어진 지형 조각 자리 비트 집합(공유 맵 정의가 충돌에서 건너뛸 자리). 상태가 아니라 TerrainState에서 매 Step 다시 만든다.
    /// 상태 해시 방문기는 32비트 값만 받으므로 32비트 열여섯 개로 둔다(최대 512자리).
    /// </summary>
    [Serializable]
    public struct TerrainMask
    {
        public const int Capacity = 512;
        public uint M00, M01, M02, M03, M04, M05, M06, M07, M08, M09, M10, M11, M12, M13, M14, M15;

        public readonly bool Get(int cell)
        {
            if ((uint)cell >= Capacity) return false;
            return (Word(cell >> 5) & (1u << (cell & 31))) != 0;
        }

        public void Set(int cell)
        {
            if ((uint)cell >= Capacity) return;
            uint bit = 1u << (cell & 31);
            switch (cell >> 5)
            {
                case 0: M00 |= bit; break;
                case 1: M01 |= bit; break;
                case 2: M02 |= bit; break;
                case 3: M03 |= bit; break;
                case 4: M04 |= bit; break;
                case 5: M05 |= bit; break;
                case 6: M06 |= bit; break;
                case 7: M07 |= bit; break;
                case 8: M08 |= bit; break;
                case 9: M09 |= bit; break;
                case 10: M10 |= bit; break;
                case 11: M11 |= bit; break;
                case 12: M12 |= bit; break;
                case 13: M13 |= bit; break;
                case 14: M14 |= bit; break;
                default: M15 |= bit; break;
            }
        }

        public readonly uint Word(int index)
        {
            switch (index)
            {
                case 0: return M00;
                case 1: return M01;
                case 2: return M02;
                case 3: return M03;
                case 4: return M04;
                case 5: return M05;
                case 6: return M06;
                case 7: return M07;
                case 8: return M08;
                case 9: return M09;
                case 10: return M10;
                case 11: return M11;
                case 12: return M12;
                case 13: return M13;
                case 14: return M14;
                default: return M15;
            }
        }

        public readonly bool Equals(in TerrainMask other)
        {
            for (int i = 0; i < 16; i++)
                if (Word(i) != other.Word(i)) return false;
            return true;
        }
    }

    /// <summary>
    /// 파편 상태: 없음(몸은 경기장 밖에 쉬어 있음), 구조물 물리로 굴러다님(집을 수 있음), 선수가 듦, 부서져 날아감(구조물 물리, 느려지면 Loose),
    /// 던지려고 휘두름(예전 기록은 고정 선딜), 던진 투사체(구조물 물리 밖에서 거의 일직선, 처음 닿으면 가루).
    /// </summary>
    public static class FragmentMode
    {
        public const int None = 0;
        public const int Loose = 1;
        public const int Held = 2;
        public const int Flying = 3;
        public const int Windup = 4;
        public const int Shot = 5;

        /// <summary>선수 손에 있는(든·당기는) 상태.</summary>
        public static bool InHand(int mode) => mode == Held || mode == Windup;
    }

    /// <summary>
    /// 상태의 좌표는 정수로 줄여 저장한다(2026-11-25): 경기장 좌표는 1/128칸(±256칸), 파편 몸 기준 꼭짓점은 1/256칸(±128칸).
    /// 두 PC는 같은 정수에서 같은 소수 계산을 하므로 결정론은 그대로다. 줄이기 전 값으로 계산하지 않고, 저장한 정수에서 다시 만든 값만 쓴다.
    /// </summary>
    public static class TerrainFixed
    {
        public const float World = 128f;
        public const float Local = 256f;
        public static short ToWorld(float v) => (short)SimMath.Clamp(SimMath.RoundToInt(v * World), short.MinValue, short.MaxValue);
        public static float FromWorld(short v) => v * (1f / World);
        public static short ToLocal(float v) => (short)SimMath.Clamp(SimMath.RoundToInt(v * Local), short.MinValue, short.MaxValue);
        public static float FromLocal(short v) => v * (1f / Local);
        public static Vec2 Snap(Vec2 p) => new Vec2(FromWorld(ToWorld(p.X)), FromWorld(ToWorld(p.Y)));
    }

    /// <summary>조각을 자른 선 하나: A→B의 왼쪽을 남긴다(반시계 다각형의 안쪽).</summary>
    [Serializable]
    public struct TerrainCut
    {
        public short AX, AY, BX, BY;

        public static TerrainCut KeepLeft(Vec2 a, Vec2 b) => new TerrainCut
        {
            AX = TerrainFixed.ToWorld(a.X), AY = TerrainFixed.ToWorld(a.Y),
            BX = TerrainFixed.ToWorld(b.X), BY = TerrainFixed.ToWorld(b.Y),
        };

        public readonly Vec2 A => new Vec2(TerrainFixed.FromWorld(AX), TerrainFixed.FromWorld(AY));
        public readonly Vec2 B => new Vec2(TerrainFixed.FromWorld(BX), TerrainFixed.FromWorld(BY));

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(AX), AX); v.Value(nameof(AY), AY);
            v.Value(nameof(BX), BX); v.Value(nameof(BY), BY);
        }
    }

    /// <summary>
    /// 파괴되는 지형 조각 하나(리워크 3단계, 2026-11-26 다각형 저장). 꼭짓점이 없으면(VertexCount 0) 맵의 원래 지형(Source) 그대로이고,
    /// 잘리면 지금 모양을 반시계 볼록 다각형 꼭짓점(최대 여덟, 1/128칸)으로 바로 저장한다. 자른 선 목록이 아니라 모양을 저장하므로
    /// 몇 번이든 다시 깨질 수 있다(2026-11-26 이전에는 자른 선 넷이 차면 더 깨지지 않았다).
    /// Fatigue는 이 조각이 받은 충격의 누적(0.05칸 단위)으로, 같은 조각의 새 금이 그만큼 길게 시작한다(흩어 때려도 조금씩 약해진다).
    /// </summary>
    [Serializable]
    public struct TerrainPiece
    {
        public const int MaxVertices = 8;
        /// <summary>맵의 파괴 지형 번호. −1이면 빈 자리.</summary>
        public short Source;
        public byte VertexCount;
        public byte Fatigue;
        public short V0X, V0Y, V1X, V1Y, V2X, V2Y, V3X, V3Y, V4X, V4Y, V5X, V5Y, V6X, V6Y, V7X, V7Y;

        public readonly bool Alive => Source >= 0;
        public static TerrainPiece Empty => new TerrainPiece { Source = -1 };

        public readonly Vec2 Vertex(int i)
        {
            switch (i)
            {
                case 0: return new Vec2(TerrainFixed.FromWorld(V0X), TerrainFixed.FromWorld(V0Y));
                case 1: return new Vec2(TerrainFixed.FromWorld(V1X), TerrainFixed.FromWorld(V1Y));
                case 2: return new Vec2(TerrainFixed.FromWorld(V2X), TerrainFixed.FromWorld(V2Y));
                case 3: return new Vec2(TerrainFixed.FromWorld(V3X), TerrainFixed.FromWorld(V3Y));
                case 4: return new Vec2(TerrainFixed.FromWorld(V4X), TerrainFixed.FromWorld(V4Y));
                case 5: return new Vec2(TerrainFixed.FromWorld(V5X), TerrainFixed.FromWorld(V5Y));
                case 6: return new Vec2(TerrainFixed.FromWorld(V6X), TerrainFixed.FromWorld(V6Y));
                default: return new Vec2(TerrainFixed.FromWorld(V7X), TerrainFixed.FromWorld(V7Y));
            }
        }

        public void SetVertex(int i, Vec2 p)
        {
            short x = TerrainFixed.ToWorld(p.X), y = TerrainFixed.ToWorld(p.Y);
            switch (i)
            {
                case 0: V0X = x; V0Y = y; break;
                case 1: V1X = x; V1Y = y; break;
                case 2: V2X = x; V2Y = y; break;
                case 3: V3X = x; V3Y = y; break;
                case 4: V4X = x; V4Y = y; break;
                case 5: V5X = x; V5Y = y; break;
                case 6: V6X = x; V6Y = y; break;
                default: V7X = x; V7Y = y; break;
            }
        }

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(Source), Source);
            v.Value(nameof(VertexCount), VertexCount);
            v.Value(nameof(Fatigue), Fatigue);
            v.Value(nameof(V0X), V0X); v.Value(nameof(V0Y), V0Y); v.Value(nameof(V1X), V1X); v.Value(nameof(V1Y), V1Y);
            v.Value(nameof(V2X), V2X); v.Value(nameof(V2Y), V2Y); v.Value(nameof(V3X), V3X); v.Value(nameof(V3Y), V3Y);
            v.Value(nameof(V4X), V4X); v.Value(nameof(V4Y), V4Y); v.Value(nameof(V5X), V5X); v.Value(nameof(V5Y), V5Y);
            v.Value(nameof(V6X), V6X); v.Value(nameof(V6Y), V6Y); v.Value(nameof(V7X), V7X); v.Value(nameof(V7Y), V7Y);
        }
    }

    /// <summary>
    /// 맞은 자리 하나의 방사형 금(2026-11-25). 맞은 점에서 갈래(Rays) 여러 개가 Dir 쪽으로 부채꼴로 퍼지고, 길이는 Reach에 갈래별 비율을 곱한다.
    /// 갈래 방향·비율은 Seed로 정해져 판정과 그림이 같은 금을 쓴다. 같은 자리를 다시 맞으면 Reach가 늘어나 금이 길어지고,
    /// 두 이웃 갈래 사이 쐐기 전체가 금 길이 안에 들어오면 그 쐐기가 떨어진다(이미 보이던 금으로만 갈라진다).
    /// </summary>
    [Serializable]
    public struct TerrainImpact
    {
        /// <summary>맵의 파괴 지형 번호. −1이면 빈 기록.</summary>
        public short Source;
        public short X, Y;
        /// <summary>부채꼴 가운데 방향(7.5° 단위 0..47)·갈래 수·반 폭(7.5° 단위)·모양 번호.</summary>
        public byte Dir, Rays, Spread, Seed;
        /// <summary>금 길이(1/128칸).</summary>
        public ushort Reach;
        /// <summary>마지막으로 커진 틱(연출의 퍼짐·오래된 기록 교체).</summary>
        public int Tick;

        public readonly bool Alive => Source >= 0;
        public static TerrainImpact Empty => new TerrainImpact { Source = -1 };
        public readonly Vec2 Apex => new Vec2(TerrainFixed.FromWorld(X), TerrainFixed.FromWorld(Y));
        public readonly float ReachLength => Reach * (1f / TerrainFixed.World);

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(Source), Source);
            v.Value(nameof(X), X); v.Value(nameof(Y), Y);
            v.Value(nameof(Dir), Dir); v.Value(nameof(Rays), Rays); v.Value(nameof(Spread), Spread); v.Value(nameof(Seed), Seed);
            v.Value(nameof(Reach), Reach);
            v.Value(nameof(Tick), Tick);
        }
    }

    /// <summary>
    /// 떨어져 나온 조각 하나. 물리 몸은 ArenaDef.FragmentBody에 있고 손에 든 동안의 위치와 조준은 조각에 둔다.
    /// 모양은 몸 기준 볼록 다각형(꼭짓점 최대 여섯, 1/256칸)이며, 구조물 물리는 그것을 감싸는 상자로, 캐릭터 충돌은 다각형 그대로 판정한다.
    /// </summary>
    [Serializable]
    public struct TerrainFragment
    {
        public const byte BoxTint = 4;
        public const int MaxVertices = 6;
        public byte Mode;
        /// <summary>든(Held)·던진(Flying) 선수, 없으면 −1.</summary>
        public sbyte Holder;
        public byte VertexCount;
        /// <summary>조각 색: 0 지형, 1 P1 점수 숫자, 2 P2 점수 숫자, 3 콜론 같은 중립 글자(2026-11-26 결과 화면 점수 깨기).</summary>
        public byte Tint;
        /// <summary>지금 상태로 지난 틱(오래된 조각부터 부서진다).</summary>
        public short Ticks;
        public short V0X, V0Y, V1X, V1Y, V2X, V2Y, V3X, V3Y, V4X, V4Y, V5X, V5Y;
        /// <summary>
        /// AimDirections로 저장한 현재 방향과 목표 방향. 던지기를 누르면 목표 방향을 고정한다. 0은 회전 상태 없음.
        /// 던진 뒤(Shot)에는 둘 다 0이고 조준에 쓰지 않는다. 유성화 + 관통 투척(2026-12-08)일 때만 날아가는 동안 TargetAim에
        /// 뚫은 지형 덩어리 수와 마지막 덩어리를 담는다(TerrainDestruction.PackShotPierce, 비행이 끝나면 0).
        /// </summary>
        public byte CarryAim, TargetAim;
        public Vec2 CarryPosition;

        public readonly Vec2 Vertex(int i)
        {
            switch (i)
            {
                case 0: return new Vec2(TerrainFixed.FromLocal(V0X), TerrainFixed.FromLocal(V0Y));
                case 1: return new Vec2(TerrainFixed.FromLocal(V1X), TerrainFixed.FromLocal(V1Y));
                case 2: return new Vec2(TerrainFixed.FromLocal(V2X), TerrainFixed.FromLocal(V2Y));
                case 3: return new Vec2(TerrainFixed.FromLocal(V3X), TerrainFixed.FromLocal(V3Y));
                case 4: return new Vec2(TerrainFixed.FromLocal(V4X), TerrainFixed.FromLocal(V4Y));
                default: return new Vec2(TerrainFixed.FromLocal(V5X), TerrainFixed.FromLocal(V5Y));
            }
        }

        public void SetVertex(int i, Vec2 p)
        {
            short x = TerrainFixed.ToLocal(p.X), y = TerrainFixed.ToLocal(p.Y);
            switch (i)
            {
                case 0: V0X = x; V0Y = y; break;
                case 1: V1X = x; V1Y = y; break;
                case 2: V2X = x; V2Y = y; break;
                case 3: V3X = x; V3Y = y; break;
                case 4: V4X = x; V4Y = y; break;
                default: V5X = x; V5Y = y; break;
            }
        }

        /// <summary>모양 해시(공유 맵 정의의 몸 모양을 다시 만들지 정한다).</summary>
        public readonly uint ShapeKey()
        {
            uint h = (2166136261u ^ VertexCount) * 16777619u;
            for (int i = 0; i < VertexCount; i++)
            {
                var p = Vertex(i);
                h = (h ^ (uint)SimMath.RoundToInt(p.X * TerrainFixed.Local)) * 16777619u;
                h = (h ^ (uint)SimMath.RoundToInt(p.Y * TerrainFixed.Local)) * 16777619u;
            }
            return h | 1u;
        }

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(Mode), Mode);
            v.Value(nameof(Holder), Holder);
            v.Value(nameof(VertexCount), VertexCount);
            v.Value(nameof(Tint), Tint);
            v.Value(nameof(Ticks), Ticks);
            // 이전 기록의 기본 블록은 생략하고, 복원된 상태에 값이 하나라도 있으면 전부 해시한다.
            if (CarryAim != 0 || TargetAim != 0 || !CarryPosition.Equals(Vec2.Zero))
            {
                v.Value(nameof(CarryAim), CarryAim);
                v.Value(nameof(TargetAim), TargetAim);
                v.Value("CarryPosition.X", CarryPosition.X);
                v.Value("CarryPosition.Y", CarryPosition.Y);
            }
            v.Value(nameof(V0X), V0X); v.Value(nameof(V0Y), V0Y); v.Value(nameof(V1X), V1X); v.Value(nameof(V1Y), V1Y);
            v.Value(nameof(V2X), V2X); v.Value(nameof(V2Y), V2Y); v.Value(nameof(V3X), V3X); v.Value(nameof(V3Y), V3Y);
            v.Value(nameof(V4X), V4X); v.Value(nameof(V4Y), V4Y); v.Value(nameof(V5X), V5X); v.Value(nameof(V5Y), V5Y);
        }
    }

    /// <summary>
    /// 경기장 부분 파괴 상태(리워크 3단계, 2026-11-25 방사형 금·물리 조각). 라운드가 시작되면 맵의 처음 모양(조각마다 원래 지형, 금·파편 없음)으로 돌아온다.
    /// 파괴 지형이 있는 맵에서만 켜지고(Enabled), 꺼진 상태는 상태 해시에 들어가지 않아 예전 기록의 체크섬이 그대로다.
    /// 상태는 참조로만 넘기므로(ISimStepper·스냅숏) 크기 상한은 Mono의 값 인자 제한과 상관없다. 그래도 되감기 복사와 전송량을 위해 정수로 줄여 둔다.
    /// </summary>
    [Serializable]
    public struct TerrainState
    {
        public const int PieceCapacity = 40;
        public const int ImpactCapacity = 12;
        public const int FragmentCapacity = 8;
        public bool Enabled;
        /// <summary>선수 0·1이 다시 지형을 깰 수 있을 때까지 남은 틱(벽에 붙어 미는 동안 매 틱 깨지지 않게).</summary>
        public byte Cooldown0, Cooldown1;
        public TerrainPiece P00, P01, P02, P03, P04, P05, P06, P07, P08, P09, P10, P11,
            P12, P13, P14, P15, P16, P17, P18, P19, P20, P21, P22, P23,
            P24, P25, P26, P27, P28, P29, P30, P31, P32, P33, P34, P35, P36, P37, P38, P39;
        public TerrainImpact I00, I01, I02, I03, I04, I05, I06, I07, I08, I09, I10, I11;
        public TerrainFragment F0, F1, F2, F3, F4, F5, F6, F7;

        // 이름은 리터럴로 돌려준다(체크섬 방문마다 문자열을 만들지 않는다).
        static string PieceName(int i)
        {
            switch (i)
            {
                case 0: return "P00";
                case 1: return "P01";
                case 2: return "P02";
                case 3: return "P03";
                case 4: return "P04";
                case 5: return "P05";
                case 6: return "P06";
                case 7: return "P07";
                case 8: return "P08";
                case 9: return "P09";
                case 10: return "P10";
                case 11: return "P11";
                case 12: return "P12";
                case 13: return "P13";
                case 14: return "P14";
                case 15: return "P15";
                case 16: return "P16";
                case 17: return "P17";
                case 18: return "P18";
                case 19: return "P19";
                case 20: return "P20";
                case 21: return "P21";
                case 22: return "P22";
                case 23: return "P23";
                case 24: return "P24";
                case 25: return "P25";
                case 26: return "P26";
                case 27: return "P27";
                case 28: return "P28";
                case 29: return "P29";
                case 30: return "P30";
                case 31: return "P31";
                case 32: return "P32";
                case 33: return "P33";
                case 34: return "P34";
                case 35: return "P35";
                case 36: return "P36";
                case 37: return "P37";
                case 38: return "P38";
                default: return "P39";
            }
        }

        static string ImpactName(int i)
        {
            switch (i)
            {
                case 0: return "I00"; case 1: return "I01"; case 2: return "I02"; case 3: return "I03";
                case 4: return "I04"; case 5: return "I05"; case 6: return "I06"; case 7: return "I07";
                case 8: return "I08"; case 9: return "I09"; case 10: return "I10"; default: return "I11";
            }
        }

        static string FragmentName(int i)
        {
            switch (i)
            {
                case 0: return "F0"; case 1: return "F1"; case 2: return "F2"; case 3: return "F3";
                case 4: return "F4"; case 5: return "F5"; case 6: return "F6"; default: return "F7";
            }
        }

        public readonly TerrainPiece GetPiece(int i)
        {
            switch (i)
            {
                case 0: return P00;
                case 1: return P01;
                case 2: return P02;
                case 3: return P03;
                case 4: return P04;
                case 5: return P05;
                case 6: return P06;
                case 7: return P07;
                case 8: return P08;
                case 9: return P09;
                case 10: return P10;
                case 11: return P11;
                case 12: return P12;
                case 13: return P13;
                case 14: return P14;
                case 15: return P15;
                case 16: return P16;
                case 17: return P17;
                case 18: return P18;
                case 19: return P19;
                case 20: return P20;
                case 21: return P21;
                case 22: return P22;
                case 23: return P23;
                case 24: return P24;
                case 25: return P25;
                case 26: return P26;
                case 27: return P27;
                case 28: return P28;
                case 29: return P29;
                case 30: return P30;
                case 31: return P31;
                case 32: return P32;
                case 33: return P33;
                case 34: return P34;
                case 35: return P35;
                case 36: return P36;
                case 37: return P37;
                case 38: return P38;
                default: return P39;
            }
        }

        public void SetPiece(int i, in TerrainPiece p)
        {
            switch (i)
            {
                case 0: P00 = p; break;
                case 1: P01 = p; break;
                case 2: P02 = p; break;
                case 3: P03 = p; break;
                case 4: P04 = p; break;
                case 5: P05 = p; break;
                case 6: P06 = p; break;
                case 7: P07 = p; break;
                case 8: P08 = p; break;
                case 9: P09 = p; break;
                case 10: P10 = p; break;
                case 11: P11 = p; break;
                case 12: P12 = p; break;
                case 13: P13 = p; break;
                case 14: P14 = p; break;
                case 15: P15 = p; break;
                case 16: P16 = p; break;
                case 17: P17 = p; break;
                case 18: P18 = p; break;
                case 19: P19 = p; break;
                case 20: P20 = p; break;
                case 21: P21 = p; break;
                case 22: P22 = p; break;
                case 23: P23 = p; break;
                case 24: P24 = p; break;
                case 25: P25 = p; break;
                case 26: P26 = p; break;
                case 27: P27 = p; break;
                case 28: P28 = p; break;
                case 29: P29 = p; break;
                case 30: P30 = p; break;
                case 31: P31 = p; break;
                case 32: P32 = p; break;
                case 33: P33 = p; break;
                case 34: P34 = p; break;
                case 35: P35 = p; break;
                case 36: P36 = p; break;
                case 37: P37 = p; break;
                case 38: P38 = p; break;
                default: P39 = p; break;
            }
        }

        public readonly TerrainImpact GetImpact(int i)
        {
            switch (i)
            {
                case 0: return I00; case 1: return I01; case 2: return I02; case 3: return I03;
                case 4: return I04; case 5: return I05; case 6: return I06; case 7: return I07;
                case 8: return I08; case 9: return I09; case 10: return I10; default: return I11;
            }
        }

        public void SetImpact(int i, in TerrainImpact p)
        {
            switch (i)
            {
                case 0: I00 = p; break; case 1: I01 = p; break; case 2: I02 = p; break; case 3: I03 = p; break;
                case 4: I04 = p; break; case 5: I05 = p; break; case 6: I06 = p; break; case 7: I07 = p; break;
                case 8: I08 = p; break; case 9: I09 = p; break; case 10: I10 = p; break; default: I11 = p; break;
            }
        }

        public readonly TerrainFragment GetFragment(int i)
        {
            switch (i)
            {
                case 0: return F0; case 1: return F1; case 2: return F2; case 3: return F3;
                case 4: return F4; case 5: return F5; case 6: return F6; default: return F7;
            }
        }

        public void SetFragment(int i, in TerrainFragment f)
        {
            switch (i)
            {
                case 0: F0 = f; break; case 1: F1 = f; break; case 2: F2 = f; break; case 3: F3 = f; break;
                case 4: F4 = f; break; case 5: F5 = f; break; case 6: F6 = f; break; default: F7 = f; break;
            }
        }

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(Enabled), Enabled);
            v.Value(nameof(Cooldown0), Cooldown0);
            v.Value(nameof(Cooldown1), Cooldown1);
            for (int i = 0; i < PieceCapacity; i++) { v.Begin(PieceName(i)); GetPiece(i).Visit(ref v); v.End(); }
            for (int i = 0; i < ImpactCapacity; i++) { v.Begin(ImpactName(i)); GetImpact(i).Visit(ref v); v.End(); }
            for (int i = 0; i < FragmentCapacity; i++) { v.Begin(FragmentName(i)); GetFragment(i).Visit(ref v); v.End(); }
            // 보로노이 칸(2026-11-26 시안): 칸을 쓰지 않는 경기(모든 값 0)는 예전과 같은 해시.
            for (int i = 0; i < CellWords; i++)
            {
                uint w = CellWord(i);
                if (w != 0) v.Value(CellWordName(i), w);
            }
        }

        // 보로노이 칸 손상(2026-11-26 시안) ------------------------------------------------------------
        // 칸마다 2비트: 0 멀쩡, 3 떨어져 나감. 칸 모양은 맵 정의(ArenaDef 칸)에 있고 상태에는 손상만 둔다.
        // 1(금)은 2026-11-26 개편으로 쓰지 않는다(숨은 상태 없이 센 충격은 매번 칸을 떼어 냄). 2비트 칸과 상태 크기는 그대로 둔다.

        public const int CellCapacity = 256;
        public const int CellRemoved = 3;
        const int CellWords = CellCapacity / 16;
        public uint C0, C1, C2, C3, C4, C5, C6, C7, C8, C9, C10, C11, C12, C13, C14, C15;

        static string CellWordName(int i)
        {
            switch (i)
            {
                case 0: return "C0";
                case 1: return "C1";
                case 2: return "C2";
                case 3: return "C3";
                case 4: return "C4";
                case 5: return "C5";
                case 6: return "C6";
                case 7: return "C7";
                case 8: return "C8";
                case 9: return "C9";
                case 10: return "C10";
                case 11: return "C11";
                case 12: return "C12";
                case 13: return "C13";
                case 14: return "C14";
                default: return "C15";
            }
        }

        public readonly uint CellWord(int i)
        {
            switch (i)
            {
                case 0: return C0;
                case 1: return C1;
                case 2: return C2;
                case 3: return C3;
                case 4: return C4;
                case 5: return C5;
                case 6: return C6;
                case 7: return C7;
                case 8: return C8;
                case 9: return C9;
                case 10: return C10;
                case 11: return C11;
                case 12: return C12;
                case 13: return C13;
                case 14: return C14;
                default: return C15;
            }
        }

        void SetCellWord(int i, uint w)
        {
            switch (i)
            {
                case 0: C0 = w; break;
                case 1: C1 = w; break;
                case 2: C2 = w; break;
                case 3: C3 = w; break;
                case 4: C4 = w; break;
                case 5: C5 = w; break;
                case 6: C6 = w; break;
                case 7: C7 = w; break;
                case 8: C8 = w; break;
                case 9: C9 = w; break;
                case 10: C10 = w; break;
                case 11: C11 = w; break;
                case 12: C12 = w; break;
                case 13: C13 = w; break;
                case 14: C14 = w; break;
                default: C15 = w; break;
            }
        }

        /// <summary>칸 손상 단계(0 멀쩡 … 3 떨어져 나감). 범위 밖은 0.</summary>
        public readonly int GetCell(int cell)
        {
            if ((uint)cell >= CellCapacity) return 0;
            return (int)((CellWord(cell >> 4) >> ((cell & 15) * 2)) & 3u);
        }

        public void SetCell(int cell, int stage)
        {
            if ((uint)cell >= CellCapacity) return;
            int shift = (cell & 15) * 2;
            uint w = CellWord(cell >> 4) & ~(3u << shift);
            SetCellWord(cell >> 4, w | ((uint)SimMath.Clamp(stage, 0, 3) << shift));
        }

        public void ClearCells()
        {
            for (int i = 0; i < CellWords; i++) SetCellWord(i, 0u);
        }
    }
}
