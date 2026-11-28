using System;
using Knockbox.Simulation;

namespace Knockbox.Game.Online
{
    /// <summary>두 PC의 경기장 목록과 전체 지형을 비교한다. 검증값 계산은 프로토콜 9에서 도입한 방식이다.</summary>
    public static class OnlineMapManifest
    {
        public static uint Compute(ArenaDef[] arenas) => Compute(arenas, null);

        public static uint Compute(ArenaDef[] arenas, SimConfig config)
        {
            // Main appends results and lobby after the playable rotation. Both still participate in the hash.
            int rotationCount = arenas == null ? 0 : config == null ? arenas.Length : SimState.RotationCount(config, arenas);
            if(rotationCount < 1)
                throw new ArgumentException("온라인 경기에 사용할 경기장이 하나 이상 필요합니다.",nameof(arenas));
            var h=Hasher.Create();
            h.AddUInt(0x394D424B); // KBM9: do not alias the historical v8 map checksum.
            h.AddInt(arenas.Length);
            foreach(var arena in arenas)
            {
                if(arena==null)throw new ArgumentException("온라인 경기 맵이 비어 있습니다.",nameof(arenas));
                string name=arena.Name??"";
                h.AddInt(name.Length);
                foreach(char c in name)h.AddInt(c);
                h.AddUInt(arena.ComputeGeometryChecksum());
            }
            return h.Hash;
        }
    }
}
