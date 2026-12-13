# Gate A — 대규모 공성전 그레이박스 (Unity 6000.6.9f1, URP)

프로젝트: `unity/WarProto` · 씬: `Assets/Scenes/Battle.unity` (월드는 실행 시 생성)

## 구성
- `Assets/Scripts/WarDefs.cs` — 데이터 타입, 병종 능력치·상성, 지형 높이, 성벽 충돌, 성벽 층 이동(사다리·계단·성문)
- `Assets/Scripts/BattleSim.cs` — Burst/Jobs 시뮬레이션: 공간 격자(카운팅 정렬), 유닛 잡(대형 슬롯·분리·교전·이동), 화살 잡(탄도 + 실제 명중 판정, 방패·성가퀴), 적용 잡(피해·사망·화살 생성·사다리 1인 직렬화), 분대 사기·명령, 공격측 AI, 테스트용 수비 봇
- `Assets/Scripts/BattleView.cs` — 지형·성 생성(2×1.5×3m 성벽 블록, 원형 탑 5, 성문, 본관), 절차적 인스턴싱 렌더(`Graphics.RenderMeshPrimitives`, 캡슐 + 박스 파츠), 카메라, 터치·마우스 조작, 분대 바, HUD, 스크립트 데모·벤치마크
- `Assets/Shaders/WarInstanced.shader`, `WarFlat.shader` — 아트 없는 단색 조명 셰이더
- `Assets/Editor/WarEditor.cs` — 씬 생성, Android/Windows 빌드, 헤드리스 밸런스 테스트

## 조작
- 터치: 탭 = 분대 선택(아군) / 공격(적) / 이동(지면). 선택 상태에서 한 손가락 드래그 = 드래그 길이만큼 진형을 펼쳐 이동(방향 = 드래그의 법선). 선택이 없으면 한 손가락 드래그 = 카메라 이동. 두 손가락: 핀치 = 줌, 비틀기 = 회전, 위아래로 함께 드래그 = 기울기
- 분대 바: 탭할 때마다 선택에 추가/해제, BOX(드래그 박스 선택), ALL, CLEAR
- 마우스: 좌클릭 = 선택, 좌드래그 = 박스 선택, 우클릭 = 이동/공격, 우드래그 = 진형 이동, 휠 = 줌, 가운데 버튼 = 이동, WASD/QE/RF = 이동/회전/기울기

## 검증 결과 (이 PC에서 직접 실행)
| 항목 | 결과 |
|---|---|
| batchmode 컴파일 | 오류 0 |
| 헤드리스, 수비 무입력 | 공격측 승리 t=185s (수비 611→22) — 의도대로 패배 |
| 헤드리스, 수비 봇 | **공격측 승리 t=447s** (공격 2041→1309, 수비 611→35) — 봇으로 이기는 목표 미달 |
| 에디터 플레이모드 FPS, 2,652 유닛 | 평균 172 fps, 시뮬 0.94 ms (RTX 2060 SUPER, 616×546, 프레임 제한 해제) |
| 에디터 플레이모드 FPS, 3,532 유닛 | 평균 159 fps, 시뮬 1.35 ms |
| Android APK (IL2CPP, ARM64, Vulkan) | batchmode 빌드 성공, 29.6 MB, 5분 11초 (폰 설치·실행은 미검증) |
| 30초 세로 영상 | `media/gateA_30s.mp4` (540×960, 30fps, 4.3 MB) — Windows 빌드에서 게임 내 프레임 캡처 + ffmpeg (Unity Recorder 미사용) |

원본 로그: `gateA_simtest.txt`, `gateA_fps_2652.txt`, `gateA_fps_3532.txt`

## 남은 문제
- 수비 봇이 이기지 못함. 공격측 궁수에 의한 수비측 소모와 사다리 정상 근접전이 크게 작용. 사다리 처리량 제한, 성벽 보너스, 사기 조정은 이미 적용함
- 실제 폰에서의 FPS·조작감은 아직 측정하지 않음
- 렌더러는 Vulkan(StructuredBuffer)이 필요해 Android 그래픽 API를 Vulkan 하나로 설정함
- 성벽 블록은 정적 콜라이더 상태. 무너지는 처리는 다음 단계
