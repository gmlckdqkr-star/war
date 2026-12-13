# 메타 레이어: 주기적 위협 · 로컬 저장 · 수익 구조

전투 사이(인터미션)에 돌아가는 독립 모듈. 전투 코드(`BattleSim` 등)는 건드리지 않았다.
코드: `WarProto/Assets/Scripts/Meta/` (어셈블리 `GG.Meta`, UnityEngine 참조 없음) + 유니티 연결부 `Scripts/MetaBridge.cs`.
테스트: `MetaTests/` (Unity 밖, .NET Standard 2.1 + C# 9 = Unity 6과 같은 API·언어 수준으로 컴파일).

## 1. 주기적 위협 (`Threats.cs`, `Campaign.cs`)

| 위협 | 선택지 (마지막 열 = 금화·식량이 들지 않는 선택) | 막아주는 건물 |
|---|---|---|
| 역병 | 격리 봉쇄 / 떠돌이 의원(80%+, 실패 시 금화만 날림) / 기도하며 버팀(몇 전투 동안 병사 감소) | 의무실 |
| 대화재 | 주민 물동이(주민·식량 손실) / 병사 투입(화상 부상) / 집 헐어 방화대(금화·민심) | 저수조 |
| 지진 | 석공 총동원(금화) / 주민 부역(민심) / 그대로 둠(다음 전투 성벽 약화) | 석공소 |
| 기근 | 배급 절반(사기·민심) / 상단 곡물(금화) / 군마 도축(다음 전투 뿔나팔 기병 감소) | 곡물창고 |
| 민란 | 무력 진압(부상·사기) / 세금 감면(금화) / 성주 연설(도박, 실패 시 다음 전투 성문 약화) | 망루 |

규칙 (모두 테스트로 확인):
- 처음 2승까지는 위협 없음. 인터미션당 최대 1개. 같은 위협 연속 금지. 조용한 인터미션은 최대 3번 연속(그다음은 반드시 발생).
- 성 상태가 위협을 부른다: 부상병 많으면 역병, 식량 적으면 기근, 민심 나쁘면 민란.
- 심각도 1~3: 장이 오를수록 커지고, 해당 건물 레벨이 높을수록 작아짐 (4장 화재 평균 2.29 → 저수조 3레벨 1.30).
- 위협과 도박 결과는 위협이 뜰 때 시드로 고정되어 저장됨 → 앱을 꺼도 같은 위협, 다시 불러와도 결과가 안 바뀜(세이브 스컴 불가).
- 결과는 전투로 넘어간다: `Campaign.GetBattleSetup()` → 병력, 시작 사기, 성벽 %, 성문 HP 배율, 뿔나팔 기병 배율, 화살 배율. 한 번 쓰면 초기화.

전투 연결 방법 (메인 전투 스레드가 붙일 곳):
```csharp
var setup = MetaBridge.Campaign.GetBattleSetup();   // 전투 시작 전: 병력·성벽·배율 적용
// ... 전투 ...
MetaBridge.Campaign.EndBattle(new BattleReport { Won = won, DefendersKilled = k, DefendersWounded = w, WallDamagePct = d });
MetaBridge.Checkpoint();
if (MetaBridge.Campaign.Data.Pending.Active) { /* 위협 카드 표시: PendingChoices() */ }
MetaBridge.Campaign.ResolvePending(i); MetaBridge.Checkpoint();
MetaBridge.Campaign.Build(ThreatKind.Fire);         // 성 성장 화면에서 건물 올리기 (150/600/1350 금화)
```

## 2. 로컬 저장 (`SaveData.cs`, `SaveStore.cs`)
- 서버·계정 없음. `persistentDataPath/gg/` 에 `save.dat` + 백업 `save.bak1`, `save.bak2`.
- 쓰기 순서: 새 파일(tmp, 디스크 flush) → 백업 돌리기 → 교체. 저장마다 순번 + CRC-32. 불러올 때 멀쩡한 것 중 순번이 가장 높은 걸 고름.
- 깨진 파일: 백업으로 자동 복구. 전부 깨지면 `save.corrupt`로 보관하고 새 게임 (문의 대응용 증거 보존).
- 더 새 버전 앱이 쓴 저장은 절대 덮어쓰지 않음(앱 다운그레이드 대비). 버전 올릴 때는 `SaveData.Migrate`에 한 단계 추가.
- 디스크 가득: 저장 실패만 보고하고 게임은 계속, 이전 저장은 그대로.
- 폰 교체: `SaveStore.Export()` → `GG1.`로 시작하는 약 480자 코드, `Import()`는 오타·변조 시 null.
- 저장 시점: 전투 종료, 위협 선택, 구매, 앱이 백그라운드로 갈 때(`MetaBridge`가 자동).

## 3. 수익 구조 (`Store.cs`)
- 1~2장 무료, 3장부터 `gg.full_campaign` 1회 구매. 꾸미기 `gg.cosmetic_banners`, `gg.cosmetic_castle_sandstone`(능력치 변화 없음, 테스트로 확인). 묶음 `gg.complete_edition`.
- 광고 없음, 소모성 상품 없음, 타이머·확률형 없음 → 스토어 "구매 복원"만으로 새 폰에서 복구, 우리 서버 불필요.
- 운영 부담을 줄이는 선택: 소유권은 추가만 하고 회수하지 않음(오프라인·스토어 오류로 결제자가 잠기는 문의 방지; 환불 악용은 감수). 결제 중 앱이 죽어도 시작 시 복원으로 정리.
- 실제 결제: `IStore` 구현 하나만 붙이면 됨(Unity IAP 또는 Google Play Billing). 지금은 `StubStore`. Play Console 계정·상품 등록 후 연결 (계정은 사용자 몫).
- 가격 제안(미검증, 출시 전 재조사): 전체 해금 ₩6,900~9,900, 꾸미기 ₩1,500~2,500, 완전판 ₩11,000 전후.

## 4. 검증 (2026-12-13, `meta_tests.txt`)
- 20개 테스트 통과. 실행: `cd unity/MetaTests && dotnet run --project Runner` (밸런스 표: 뒤에 아무 인자).
- 정전 시뮬레이션 28가지(기존 저장 0~3개 × 파일 단계 7곳에서 중단, 반쯤 쓴 파일 포함): 항상 직전 또는 새 저장이 열림.
- 1,000 캠페인 × 30승 반복: 값 범위 이탈 0, 위협 빈도 승리당 0.46, 최장 공백 3.
- 선택이 의미 있는지(30승 후 병력 중앙값): 위협 끔 194 / 무시·무투자 118 / 건물 투자·금화 지불 197.
- 테스트가 실제로 잡는지 확인: 저장 순서를 일부러 망가뜨리면 2개 실패, 도박 결과를 매번 새로 굴리면 2개 실패.
- 미검증: Unity 에디터 실제 컴파일(UnityEngine API 부분은 스텁으로만 컴파일 확인), 실기기 파일시스템, 실제 스토어 결제.
- 밸런스 숫자의 전투 손실은 가정값(전투당 3~10% 전사). 실제 전투 결과를 붙인 뒤 다시 맞춰야 함.
