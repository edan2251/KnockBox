using System;
using System.Collections.Generic;
using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Game.Maps
{
    [CreateAssetMenu(menuName="Knockbox/맵/등록 목록")]
    public sealed class MapCatalog : ScriptableObject
    {
        [SerializeField] List<MapDefinition> maps=new List<MapDefinition>();
        public IReadOnlyList<MapDefinition> Maps=>maps;
        public List<string> Validate(float bodySize=.72f)
        {
            var errors=new List<string>();var ids=new HashSet<string>(StringComparer.Ordinal);
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var map in maps)
            {
                if(map==null){errors.Add("등록 목록에 비어 있는 맵이 있습니다.");continue;}
                if(!ids.Add(map.Id)||!names.Add(map.MatchName))errors.Add("맵 내부 ID 또는 이름이 중복됩니다: "+map.Id);
                if(map.MatchName.IndexOf(InputRecording.ArenaSeparator)>=0)errors.Add("맵 내부 ID에 쉼표를 넣을 수 없습니다. 입력 기록의 맵 구분자입니다: "+map.Id);
                // 경기 맵만 순환한다(2026-11-16 CP4). 보상·로비·결과 공간 맵은 실행 단계에서도 막는다.
                if(map.Usage!=MapUsage.Match)errors.Add("경기 맵이 아닌 맵이 등록 목록에 있습니다("+map.Usage+"): "+map.Id);
                errors.AddRange(map.Validate(bodySize));
            }
            return errors;
        }
        /// <summary>Inspector 등록 순서와 무관한 고정 ID 순서. 경기 시작 시 정의를 판정 스냅샷으로 만든다.</summary>
        public ArenaDef[] CreateRotation(float bodySize=.72f)
        {
            var errors=Validate(bodySize);
            if(maps.Count==0)errors.Add("등록된 맵이 없습니다. 게임 맵 목록에 맵을 등록해주세요.");
            if(errors.Count>0)throw new InvalidOperationException(string.Join("\n",errors));
            var ordered=new List<MapDefinition>(maps);
            ordered.Sort((a,b)=>StringComparer.Ordinal.Compare(a.Id,b.Id));
            var arenas=new ArenaDef[ordered.Count];
            for(int i=0;i<arenas.Length;i++)arenas[i]=ordered[i].ToMatchArena();
            return arenas;
        }
        public MapDefinition Find(string matchName)
        {
            MapDefinition found=null;
            foreach(var map in maps)if(map!=null && map.MatchName==matchName)
            {
                if(found!=null)throw new InvalidOperationException("중복 등록된 맵: "+matchName);
                found=map;
            }
            return found;
        }
#if UNITY_EDITOR
        public void Register(MapDefinition map)
        {
            if(map==null)throw new ArgumentNullException(nameof(map));
            if(map.Usage!=MapUsage.Match)throw new InvalidOperationException("경기 맵만 등록할 수 있습니다. 지금 용도: "+map.Usage);
            foreach(var existing in maps)
            {
                if(existing==map)return;
                if(existing!=null&&(existing.Id==map.Id||existing.MatchName==map.MatchName))throw new InvalidOperationException("맵 내부 ID 또는 이름이 중복됩니다: "+map.Id);
            }
            if(map.MatchName.IndexOf(InputRecording.ArenaSeparator)>=0)throw new InvalidOperationException("맵 내부 ID에는 쉼표를 넣을 수 없습니다.");
            if(map.Validate().Count!=0)throw new InvalidOperationException(string.Join("\n",map.Validate()));
            maps.Add(map);
        }

        public void Unregister(MapDefinition map)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            if (!maps.Contains(map)) return;
            if (!maps.Exists(other => other != null && other != map && other.Usage == MapUsage.Match))
                throw new InvalidOperationException("마지막 경기 맵입니다. 다른 경기장을 먼저 등록하세요.");
            maps.RemoveAll(entry => entry == map);
        }
#endif
    }
}
