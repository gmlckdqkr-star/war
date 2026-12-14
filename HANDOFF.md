# 인수인계 — 다른 계정에서 이어서 개발하기

이 저장소(github.com/gmlckdqkr-star/war)만 있으면 다른 Claude 계정·다른 PC에서 그대로 이어갈 수 있게 정리한 문서입니다.
**먼저 `docs/PROJECT_HISTORY.md`(사용자 원 요구, 결정 이력, 검증 원칙, 폐기한 방법)를 읽을 것.** 게임 설계·검증 결과의 원본은 `unity/GATE*.md`이고, 이 문서는 "어디에 무엇이 있고 어떻게 돌리는가"만 다룹니다.

## 1. 지금 상태 (관문 3 기준)

- **게임**: Unity 6 (6000.6.9f1, URP) 3D 공성 방어 + 성장. 프로젝트 폴더 `unity/WarProto`, 씬 `Assets/Scenes/LordBanner.unity`.
- **구조**: 웨이브 사이 2~3분 실시간 준비(위에서 보는 시점: 건설·훈련·배치·영주 성장, 성 밖 생산 건물 4종을 노리는 약탈대) → 타이머 0 → 영주 시점 웨이브(하단 분대 카드로만 지휘) → 보상 → 다시 준비. 10웨이브 = 1장, 5·10웨이브 보스(트롤 족장, 드래곤).
- **적**: 판타지(오크·고블린·트롤·해골·하피·드래곤). 아군은 저판타지 실사풍 병과(성 단계별 해금).
- **언어**: 기본 한국어, 준비 화면 오른쪽 위 버튼으로 English 전환(저장됨).
- **저장**: 기기 로컬 JSON(`realm.json`, Application.persistentDataPath). 재시작하면 이어서.

### 브랜치

| 브랜치 | 내용 |
|---|---|
| `claude/project-thread-4gn47l` | **작업 브랜치(최신)**. PR #2 |
| `claude/project-thread-0zwiqe` | 별도 작업(PR #4: `Assets/Scripts/Army/`, `unity/ArmyTests/`) — 건드리지 않음 |
| `apk-drop`, `apk-drop-gate1`, `apk-drop-gate1b`, `apk-drop-gate1c`, `apk-drop-gate2`, `apk-drop-gate2b`, `apk-drop-gate3` | 관문별 안드로이드 APK만 담은 고아 브랜치. **덮어쓰지 말 것**(새 관문은 새 브랜치) |

## 2. 필요한 도구 (새 PC)

1. Git, Node.js(18+), GitHub 로그인(`gh auth login`)
2. Unity Hub → **Unity 6000.6.9f1** + Android Build Support(OpenJDK·SDK·NDK 포함)
3. Blender 5.x(모델을 다시 만들 때만)
4. ffmpeg(영상 인코딩할 때만)
5. 클론: `git clone https://github.com/gmlckdqkr-star/war && cd war && git checkout claude/project-thread-4gn47l`
6. 처음 Unity로 `unity/WarProto`를 열면 `Library/` 캐시를 새로 만듭니다(수십 분, 약 6 GB). 이 폴더는 깃에 없고 지워도 다시 생깁니다.

## 3. 명령 (PowerShell 또는 Git Bash, 저장소 루트에서)

`$U` = Unity.exe 경로(예: `C:\Program Files\Unity\Hub\Editor\6000.6.9f1\Editor\Unity.exe`). 모든 배치는 먼저 컴파일하므로 돌아가는 동안 Assets를 고치지 마세요.

| 목적 | 명령 |
|---|---|
| 씬 다시 구성(모델 갱신 뒤) | `$U -batchmode -nographics -projectPath unity/WarProto -executeMethod WarEditor.SetupLordScene -logFile setup.log` |
| 관문 3 봇 검증(10웨이브) | `... -executeMethod WarEditor.RealmTest -warSeeds 10 -warPolicies 01234 -warOut unity/gate3_realm_test.txt` |
| 관문 3 상성 표 | `... -executeMethod WarEditor.FantasyCounterTest -warSeeds 5 -warOut unity/gate3_counter_test.txt` |
| 단일 전투 회귀(관문 1~2) | `... -executeMethod WarEditor.LordTest -warSeeds 10 -warModes 012 -warOut unity/x.txt` |
| 윈도우 빌드 | `$U -batchmode -projectPath unity/WarProto -executeMethod WarEditor.BuildWindows -logFile b.log` → `unity/WarProto/Build/Win/WarProto.exe` |
| 안드로이드 빌드 | `... -executeMethod WarEditor.BuildAndroid` → `unity/WarProto/Build/Android/WarProto.apk` |
| fps(드래곤 10웨이브) | `WarProto.exe -warDemo lordfps -warWave 10 -warFF 66 -warOut fps.txt -screen-width 1280 -screen-height 720 -screen-fullscreen 0` |
| 60초 영상 프레임 | `WarProto.exe -warDemo gate3 -warRecord <폴더> -screen-width 1600 -screen-height 720 -screen-fullscreen 0` → `ffmpeg -framerate 30 -i <폴더>/f%04d.jpg -frames:v 1800 -c:v libx264 -crf 24 -pix_fmt yuv420p media/gate3_60s.mp4` |
| 한글 글꼴 다시 만들기(Loc.cs 수정 뒤) | `node unity/tools/loc_chars.js` → `node unity/tools/make_font.js <NotoSansKR 원본.ttf> unity/tools/loc_chars.txt unity/WarProto/Assets/Resources/Fonts/NotoSansKR-UI.ttf` (원본: github.com/google/fonts `ofl/notosanskr`) |
| 블렌더 모델 | `blender -b --factory-startup -P unity/blender/make_models.py -- unity/WarProto/Assets/Models/WarModels.fbx` |
| APK 배포(고아 브랜치) | `B=$(git hash-object -w <apk>); T=$(printf "100644 blob %s\tWarProto.apk\n" $B \| git mktree); C=$(git commit-tree $T -m "..."); git push origin $C:refs/heads/apk-drop-<새이름>` |

## 4. 코드 지도 (`unity/WarProto/Assets/Scripts`)

- 시뮬(순수 C#, Burst 잡): `BattleSim.cs`(유닛·분대·사기), `WarDefs.cs`(병과 `Tp`, 능력치 `S()`, 상성 `Mult()`), `BattleSiege.cs`(성벽·성문·공성), `BattleCrews.cs`(기름·노포·공병·성벽 사격), `BattleLord.cs`(영주 전투: 3방향 위협, 봇), `BattleGeneral.cs`(함성·깃발·챔피언·특성), **`BattleFantasy.cs`(관문 3 적 행동, 준비 단계 약탈대, 드래곤)**
- 성장: `Campaign.cs`(저장 구조 `CampaignState`), `LordCampaign.cs`(건물·병력 비용), **`Realm.cs`(관문 3 경제: 생산·약탈·비용·봇)**
- 화면: `BattleView*.cs`. **`BattleViewRealm.cs`(준비 화면·타이머·출격)**, `BattleViewDay.cs`(성 꾸미기·부대 패널), `BattleViewLord.cs`(영주 HUD·효과), `BattleViewTactic.cs`(위에서 보는 시점), `BattleViewGate3Rec.cs`(60초 영상)
- 한글: `Loc.cs`(영어→한국어 표, 패턴 먼저), 글꼴 `Resources/Fonts/NotoSansKR-UI.ttf`(부분 글꼴)
- 검증: `Assets/Editor/WarEditor.cs`(RealmTest, FantasyCounterTest, LordTest, LordCampaignTest, CounterTest, 빌드)

## 5. 작업 규칙(지금까지 지킨 것)

- 필요 없는 파일은 PC에 남기지 않고 깃허브에 저장. 빌드·녹화 프레임·임시 파일은 쓰고 나서 지움(Library 캐시는 유지).
- 커밋 메시지 영어, 문서·보고 한국어. 결과 수치는 실제 실행 결과만 기록(봇 테스트 결과 파일을 함께 커밋).
- `apk-drop*` 브랜치 강제 푸시·덮어쓰기 금지. `Assets/Scripts/Army/`, `unity/ArmyTests/` 수정 금지(별도 PR).

## 6. 이 PC에서 지워도 되는 것

`C:\Users\USER\war-unity\` 아래:

| 폴더 | 크기 | 지워도 되나 |
|---|---|---|
| `war\unity\WarProto\Library` | 약 6.4 GB | **예.** Unity 캐시. 다시 열면 재생성(오래 걸림). 이 PC에서 더 개발하지 않으면 지우세요 |
| `war\unity\WarProto\Temp`, `Logs`, `Build`, `obj` | 작음 | 예(현재 없음) |
| `war\node_modules` (있다면) | — | 예. `npm install`로 재생성 |
| `war` 전체 | 약 0.3 GB(+Library) | 예. 모든 커밋이 깃허브에 푸시되어 있음(fe86feb 이후 문서 커밋 포함). 다른 PC는 클론해서 이어감 |
| `C:\Users\USER\AppData\LocalLow\GG\WarProto`, `...\LocalLow\DefaultCompany\WarProto` | 수 KB | 예. 게임 로그·이전 캠페인 저장 파일 |
| Unity 6000.6.9f1 에디터(`D:\6000.6.9f1`), Blender | 수 GB | 이 PC에서 개발을 안 하면 예(다른 PC에 새로 설치) |

## 7. 다음에 손볼 곳 (관문 3 검증에서 나온 것)

- 끓는 기름이 언데드를 영구히 태우지 못함(기름은 성벽 발치·사다리에만 부어짐) → 언데드가 죽는 위치에도 닿게.
- 마당 궁수가 하피 상대로 손해(성벽 화력 감소가 더 큼) → 하피 피해 배율 또는 마당 배치 방식 조정.
- 트롤 상대 노포 효과가 작음.
- 자세한 수치: `unity/GATE3.md`, `unity/gate3_*.txt`.

## 8. 복붙용 프롬프트 (새 계정의 Claude에게)

```
GitHub 저장소 gmlckdqkr-star/war 의 브랜치 claude/project-thread-4gn47l 에서 이어서 개발해줘.
먼저 HANDOFF.md, docs/PROJECT_HISTORY.md, unity/GATE3.md, unity/GATE2.md 를 읽고 현재 상태를 파악해.
게임: Unity 6000.6.9f1 프로젝트 unity/WarProto (3D 공성 방어 + 성장, 판타지 적, 한국어 기본).
규칙:
- 필요 없는 파일은 내 PC에 남기지 말고 깃허브에 저장. 빌드/프레임/임시파일은 쓰고 지워.
- apk-drop* 브랜치는 덮어쓰지 말고 새 관문은 새 apk-drop-<이름> 브랜치로.
- unity/WarProto/Assets/Scripts/Army/ 와 unity/ArmyTests/ 는 건드리지 마.
- 수치(봇 승률, fps)는 실제로 돌린 결과만 쓰고, 결과 파일을 커밋해.
- 보고는 한국어로, 결론 먼저. 확인됨/추론/미검증 구분, 실행 안 한 건 완료라고 하지 마.
- 판정 1순위는 내가 폰으로 해 본 느낌. 봇 수치는 보조.
- 아트(이미지)·사운드·유료 에셋은 게임성 테스트 통과 전엔 묻지도 넣지도 마.
- PC 작업은 Claude 앱의 Remote Control(내 PC 폴더 C:\Users\USER\war-unity)로 해.
다음 할 일: HANDOFF.md 7절의 보완점부터, 그다음 (여기에 새 지시를 적으세요. 예: "관문 4: 2장(새 지형·새 적) + 사운드")
```
