# KnockBox 문서 안내

팀원이 자주 보는 안내와 현재 개발 기준만 남겼습니다. 지난 설계·작업 기록·캡처는 [별도 보관](ai_docs/HISTORY.md)하며 모두 읽을 필요는 없습니다.

## 팀 작업

1. [프로젝트 실행 환경](team/SETUP.md)

   기존 저장소를 Unity 6000.3.23f1로 여는 순서와 Main 실행입니다.

2. [Unity 팀 작업 안내](team/TEAM_WORKFLOW.md)

   실제 UI·설정·프리팹과 맵 제작·저장·시험 방법입니다.

3. [맵 제작 사용 안내](team/MAP_AUTHORING.md)

   지형·상자·기둥·연결 상자 생성, 로프 연결, 저장과 미등록 시험 순서입니다.

   [경기 맵 설계 기준](team/MAP_DESIGN.md)은 경기 맵 10종의 핵심 재미 분석·설계 규칙·치수입니다.

4. [아트 작업 안내](team/ART_WORKFLOW.md)

   현재 리소스 위치와 새 아트 추가·연결·검수 기준입니다.

5. [플레이 검수 안내](team/PLAYTEST.md)

   현재 조작·경기 흐름과 로컬 테스트 방법입니다.

6. [프로젝트 폴더 안내](team/PROJECT_FOLDERS.md)

   실제 작업 씬과 사용 중인 설정 폴더의 용도입니다.

7. [공통 커밋 규칙](team/COMMIT_RULES.md)

   앞으로 사용할 접두어와 제목·본문 양식입니다.

8. [에셋 권리 안내](licenses/ASSET_RIGHTS.md)

   외부 자료의 출처·필수 고지·공유 제외 대상입니다.

9. [Photon Fusion 설정](ai_docs/ONLINE_MULTIPLAYER.md#기본-접속과-새-pc-설정)

   온라인 구현 문서의 접속 설정 절입니다. 새 개발 PC의 App ID 설정과 같은 빌드로 접속하는 조건을 확인합니다.

10. [Windows 빌드와 시연](team/BUILD_GUIDE.md)

    Unity의 빌드 메뉴, 실행 폴더 전달, 온라인 준비와 시연 전 확인 순서입니다.

## 개발 기준

[현행 개발 명세](ai_docs/CURRENT_DEV_SPEC.md)

현재 코드의 입력·전투·피해 규칙·카드·맵·설정·온라인 구조입니다.

[현재 진행 현황](ai_docs/progress/PROGRESS.md)

현재 구현과 남은 검수·미검증·다음 작업입니다.

[개발·AI 안내](ai_docs/README.md)

작업 규칙과 온라인 코드 지도, AI 참고 순서를 찾습니다.

[온라인 멀티플레이 구현 기준](ai_docs/ONLINE_MULTIPLAYER.md)

서버를 수정하는 AI와 개발자를 위한 현재 Host/Client 구조, 입력 지연 정책, 코드 지도, 예측·확정 경계와 카드 확장 계약입니다.

## 보관과 문서 관리

[과거 기록 보관](ai_docs/HISTORY.md)

프로젝트 밖에 보존한 과거 기록과 캡처의 위치·목록·해시·복구 절차입니다. Git 사본만으로 복구되는 자료가 아니므로 별도 관리합니다.

사용법은 team의 해당 문서를 보완합니다. 현재 구현이 바뀌면 현행 개발 명세와 PROGRESS를 갱신합니다. 같은 규칙을 여러 파일에 복제하지 않고 WORKING_RULES와 COMMIT_RULES를 참조합니다.

새 기록은 필요한 결과·실패·미확인만 짧게 남깁니다. 완료된 큰 로그·캡처는 별도 보관 정책을 따릅니다. 제목은 짧은 명사형, 목록은 제목·링크 다음에 설명을 붙입니다.
