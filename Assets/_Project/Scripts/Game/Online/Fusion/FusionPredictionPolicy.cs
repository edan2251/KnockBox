using System;
using System.Globalization;
using Fusion;
using Knockbox.Simulation;

namespace Knockbox.Game.Online
{
    /// <summary>모든 Fusion 접속에 쓰는 고정 정책. 60Hz와 SDK 최소 입력 지연(0틱)을 한 곳에서 관리한다.</summary>
    public static class FusionPredictionPolicy
    {
        /// <summary>
        /// SDK 최소 입력 지연. 2026-11-17 측정: 3틱(또는 1틱)이 왕복 지연보다 길면 Client 예측 시각이 받은 Host 상태 뒤로 밀려
        /// 상태가 올 때만 2~3틱씩 진행(빠른 연결에서 P2 화면 표시 시간 정지 60%대)했다. 0틱에서 정지가 사라지고 내 입력이 같은 프레임에 반영된다.
        /// </summary>
        public const int DelayTicks = 0;

        public static string ConnectionVersion(string version)
        {
            if (string.IsNullOrWhiteSpace(version))
                throw new FusionSetupException("Photon 게임 버전을 설정해주세요.");
            // hover1: 카드 선택 호버 RPC가 있는 빌드끼리만 접속한다(RPC 목록이 다르면 서로 맞지 않는다).
            // hold144: 카드 선택 확정 대기가 144틱인 설정끼리만 접속한다(설정 체크섬이 다르면 같은 경기를 진행할 수 없다).
            // carry2: 확정 입력 첫 묶음에 혼자 로비의 P1 이어 가기가 들어가고(묶음 형식 v2), 이어 간 P1이 공유 첫 틱부터 움직이는 빌드끼리만 접속한다.
            // exit72: 로비에서 둘 다 준비하면 72틱 퇴장 전환(LobbyExit) 뒤 1라운드로 가는 빌드끼리만 접속한다(2026-11-19).
            // results1: 결과 공간에서 두 선수가 처음부터 자기 자리에 서고 결과 발표 동안 잠기는(결과 공간 전용 잠금·물리) 빌드끼리만 접속한다(2026-11-20).
            // results2: 결과 공간 점수가 실제 물리 숫자 발판(깎은 조각 모양 접촉, 점수와 다른 숫자 몸은 없앰)인 빌드끼리만 접속한다(2026-11-20).
            // results3: 숫자 발판이 낙하 시작 속도를 받고(PropDef.ReleaseSpeed) 줄이 실제 획에 붙는 빌드끼리만 접속한다(2026-11-20).
            // draft1: 경기 시작 선택·선수별 카드 뽑기(등급 가중치·중복 속성)·보유 5장이 있는 빌드끼리만 접속한다(2026-12-05, 설정 체크섬이 다름).
            // grab2: 헛잡기 후 이동·상대와 파편을 같은 기준으로 고르는 잡기가 있는 빌드끼리만 접속한다(2026-12-06, 설정 체크섬이 다름. 스냅숏 크기는 그대로).
            // cards1: 파워업 카드 8종(카드 목록 1003~, 카드별 최대 장수, 거대화 최대 체력)이 있는 빌드끼리만 접속한다(2026-12-08, 설정 체크섬이 다름. 스냅숏 크기는 그대로).
            // name1: 닉네임을 표시 전용 RPC(Rpc_PlayerName)로 주고받는 빌드끼리만 접속한다(2026-11-21, 판정·기록과 무관).
            return $"{version.Trim()}-prediction1-snapshot{FusionWorldSnapshot.ByteCount}-tick60-delay{DelayTicks}-hover1-hold{CardCollectionRules.LongPickHoldTicks}-carry2-exit{CardCollectionRules.LobbyExitTicks}-results3-name1-end1-rotation2-draft1-grab2-cards1";
        }

        public static NetworkProjectConfig CreateConfig(NetworkProjectConfig source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            // 공개 API로 접속 전용 사본을 만든다. SDK 공유 에셋과 런타임 프리팹 등록은 보존한다.
            var config = NetworkProjectConfig.Deserialize(NetworkProjectConfig.Serialize(source));
            config.PrefabTable = source.PrefabTable;
            config.DoNotSetForecastDisabledProxyRigidbodiesToKinematic = source.DoNotSetForecastDisabledProxyRigidbodiesToKinematic;
            config.Simulation.TickRateSelection = new TickRate.Selection
            {
                Client = SimConfig.TickRate, ClientSendInterval = 1,
                ServerTickInterval = 1, ServerSendInterval = 1,
            };
            config.TimeSync.InputDelaySettings = TimeSyncConfiguration.Selection.Custom;
            config.TimeSync.MinimumInputDelay = DelayTicks;
            config.TimeSync.MinimumInputDelayUnit = TimeSyncConfiguration.Unit.Ticks;
            config.TimeSync.ClientsCanAddInputDelayToLimitResims = false;
            // SimWorld has coupled two-player/prop state. Always resimulate the whole object.
            config.ClientsOnlyRollbackUpdatedObjects = false;
#if UNITY_EDITOR
            // Allows the automated two-peer test in one editor; Player still uses the source peer mode.
            config.PeerMode = NetworkProjectConfig.PeerModes.Multiple;
#endif
            string condition = ReplayCheck.StringArg("-netsim");
            if (!string.IsNullOrEmpty(condition))
            {
                var parts = condition.Split(',');
                if (parts.Length != 2 || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float ms)
                    || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float loss)
                    || ms < 0 || ms > 1000 || loss < 0 || loss > 50)
                    throw new FusionSetupException("망 시험 인수는 편도ms,손실%(0~50) 형식입니다.");
                config.NetworkConditions.Enabled = true;
                config.NetworkConditions.DelayMin = config.NetworkConditions.DelayMax = ms / 1000f;
                config.NetworkConditions.AdditionalJitter = ms / 4000f;
                config.NetworkConditions.LossChanceMin = config.NetworkConditions.LossChanceMax = loss / 100f;
            }
            return config;
        }
    }
}
