# C. 기술 QA 레드팀 보고 (정확성·저장·일시정지·입력·성능·호환·보안·빌드)

대상: /home/claude/war/release-html (dist/index.html 85KB 재빌드 후 검사). 스크래치 스크립트는 /tmp/qa/*.mjs. 게임 파일은 수정하지 않음.
기존 `node tests/e2e.mjs /tmp/qa_e2e`: 9건 전부 PASS (레이아웃 4크기, 입력 반응, 앱 전환 일시정지/이어하기, 큰 전투 16.7ms). 아래는 e2e가 놓친 것 위주.

## 검토 표

| # | 분야 | 판정 | 심각도 | 근거(file:line, 재현, 수치) | 고칠 점 |
|---|------|------|--------|------------------------------|---------|
| 1 | 구형 WebView/Safari API 호환 (canvas roundRect) | 문제 | 치명 | src/render.js:148,186,381,508 이 `ctx.roundRect`를 가드 없이 호출. roundRect는 Safari 16+/Chrome 99+. 재현: `delete CanvasRenderingContext2D.prototype.roundRect` 후 시작 -> `TypeError: o.roundRect is not a function`, 시뮬 시간 0.0167에서 영구 정지(1초 뒤에도 동일). iOS 15 이하, 구형 안드로이드 WebView는 첫 프레임에 멈춤 | roundRect 폴리필(arcTo 기반) 또는 `ctx.roundRect ? ... : rect` 가드 |
| 2 | 렌더/루프 예외 격리 | 문제 | 중대 | src/main.js:564-592 `frame()`이 try/catch 없이 맨 끝에서 `requestAnimationFrame(frame)` 재등록(591). 어느 한 곳에서 예외가 나면 루프가 영구 사망(#1이 실증). 오류 보고/복구 UI 없음 | frame 본문을 try/catch로 감싸고 rAF를 먼저(또는 finally에서) 재등록, 연속 오류 시 안내 화면+저장 유지 |
| 3 | 손상된 저장 - 이어하기 키(RKEY) 형태 검증 | 문제 | 중대 | src/sim.js:946 `load()`는 JSON.parse만 함. 재현: RKEY=`{"mapIndex":99,"night":1,"enemies":[]}` -> main.js:333 `MAPS[cont.mapIndex].name`에서 TypeError, 타이틀 화면이 비어 있고(버튼 0개) rAF도 시작 안 됨(boot 중 예외) -> 앱 벽돌. 업데이트로 맵이 바뀐 구버전 저장에서도 같은 일이 생김. (`{}`/`[]`/깨진 JSON은 try/catch로 통과) | load 후 mapIndex 범위·필수 필드(plots,units,keep,lord,stats) 검증, 실패 시 RKEY/CKEY 삭제. titleScreen 전체를 안전 래핑 |
| 4 | 손상된 저장 - 프로필(PKEY) 형태 검증 | 문제 | 중대 | main.js:33 얕은 병합만 함. 재현: `{"maps":null}` -> mapOpen/Object.values에서 TypeError(빈 타이틀 벽돌). `{"maps":{"meadow":null}}` -> `rec.stars` TypeError(벽돌). 나머지(null, last:null, xp:"abc", hints:null 등)는 통과 | maps/last/hints/set 각각 객체인지 검사 후 기본값 대체, rec 필드 숫자 강제 |
| 5 | 저장소 차단/가득 참 | 통과 | - | localStorage getter가 throw / setItem이 QuotaExceeded throw 모두 타이틀 정상, 오류 0 (main.js:7-11 try/catch). 단 저장 실패는 사용자에게 알리지 않아 진행 소실을 모름 | (선택) 저장 실패 1회 안내 |
| 6 | 저장 크기·주기·부하 | 통과 | - | 40분 시뮬 봇 3개 맵: 저장 JSON 30KB(meadow)/61KB(forest)/95KB(ash). 5초마다 stringify(95KB) 부담 작음. localStorage 5MB 대비 여유 | - |
| 7 | 장시간 상태 누적 (배열·fx·shots) | 통과 | - | 봇 시뮬 맵당 최대 23분: 최대 적 48, 아군 352, 투사체 70, spawnQ 188(밤 끝에 비워짐), 저장 결과 NaN 없음. fx는 render.js:469에서 400개 상한, st.events는 매 프레임 비움(main.js:582). 아군/적 사망 처리됨. 한 맵 완주 후 id(nextId)만 2195까지 증가 | - |
| 8 | 시뮬 속도·프레임 한계 | 통과 | - | ash 23분 분량을 58초에 시뮬(약 24배속, 렌더 제외). 프레임당 최대 8스텝(main.js:572)으로 폭주 방지, 2배속 저사양 시 acc 폐기(느려질 뿐 멈추지 않음) | - |
| 9 | 결정성 (같은 시드) | 통과 | - | newRun 3개 맵 동일 시드 2회 결과 문자열 완전 일치. sim.js는 Math.random/Date 미사용(시드 RNG st.rs). 렌더 fx만 Math.random(영향 없음) | - |
| 10 | 저장-불러오기 후 진행 동일성 | 문제 | 경미 | /tmp/qa/det.mjs: 낮/밤 경계 3분할 지점은 동일하나, 140초(밤 도중) 저장-불러오기 후 300초 시점 금화 1.25 vs 5.25, 영주 x 40.17 vs 44.98로 갈라짐. 원인은 sim.js:949-950 `_t=null, rt=0` 재타깃 초기화. 설계상 불가피하나 "이 밤 다시"(낮 체크포인트)에는 영향 없음 | 허용 가능. 정확 이어하기를 원하면 _t/rt도 저장 |
| 11 | 새로고침/강제종료 후 이어하기 | 통과 | - | 밤 도중 reload -> '이어하기 · 푸른 들판 1밤' 노출, 이어하기 후 phase night, t 0.88->1.18 이어짐, 오류 0. 단 첫 판 튜토리얼 중이면 가이드가 처음("화면을 누른 채 끌어서…")부터 다시 뜸(main.js:329, G 상태 미저장) | 경미: 이어하기 시 st 상태로 가이드 단계 추정 또는 튜토리얼 중 저장 시 G.step 포함 |
| 12 | 앱 전환/백그라운드 일시정지 | 통과 | - | visibilitychange/blur -> pause()+autosave (main.js:297-299), pagehide 저장. 복귀 후 dt는 0.1초로 클램프(main.js:566)되어 점프 없음. e2e도 통과 | - |
| 13 | 승패 연출 중(1.2초) 나가기 | 문제 | 경미 | main.js:588-589 setTimeout(endRun,1200)를 취소하지 않음. 재현: 패배 직후 1.2초 안에 일시정지->나가기 -> 타이틀이 뜬 뒤 1.6초에 결과 화면("성이 무너졌습니다")이 타이틀 위로 덮이고 XP 지급. 그 사이 일시정지 화면이 열리는 것도 가능 | endRun 타이머 id 저장, pause/quit/titleScreen에서 취소 또는 phase!=='won'/'lost'&&inRun 확인 |
| 14 | 패배 후 새벽/패배 처리와 재도전 | 통과 | - | 시뮬로 패배(58초) -> 1.8초 후 결과 화면 bRetry/bMaps, '이 밤 다시' -> 낮 1일차 정상 복원, RKEY 삭제 확인(패배 시 null). 오류 0 | - |
| 15 | 건설 카드 DOM 재생성으로 탭 유실 | 문제 | 중대 | main.js:158-176 key에 `Math.floor(st.gold)` 포함 -> 금화가 1 오를 때마다 #cards를 innerHTML로 전부 교체. 재현: 카드 mousedown 후 금화 +1 -> mouseup: 건설 0건(대조군 1건). 밤의 처치 금화/농가 수입이 계속 들어와 손가락이 눌린 사이 카드가 교체되면 클릭이 사라짐(모바일에서 "눌렀는데 안 됨"). 같은 원인으로 철거 확인 상태(armed)가 금화 +1에 풀림(재현: armed true -> false) | key에서 gold 제거(ok/cost 변화만 반영), 카드는 제자리 갱신. 철거 armed 상태는 plot/kind 기준으로 유지 |
| 16 | 연타(밤 시작 10회) | 통과 | - | nightBtn 10회 연속 click -> phase night, night 1 (doNight 가드 main.js:121), 오류 0 | - |
| 17 | 밤 전환/밤 중 카드 탭 | 통과 | - | 밤에 모든 카드 click -> 오류 0, 가드는 sim command 쪽(건설 불가 시 tip). 기능 정상 | - |
| 18 | 가이드 중 철거/건너뛰기 | 통과 | - | guideCheck(main.js:233-)는 앞 단계 상태를 되돌려 보지 않고(plot/barracks/farm 각각 자동 전진 조건, 돈 부족도 전진) 막히는 단계 없음. 경미: 튜토리얼 중 나가면 G.hint가 지워지지 않고(main.js:265 G.step<0 조기 반환) 다른 판에 힌트 표식이 남을 수 있음 | startRun에서 G.hint=null |
| 19 | 멀티터치 | 통과 | - | CDP 두 손가락: 첫 손가락만 조이스틱(x=1), 둘째는 무시, 첫 손가락을 떼면 입력 0으로 정지, touchcancel도 0 (main.js:62-76). 버튼 위 누름은 조이스틱 제외 | - |
| 20 | 키보드(PC) 입력 | 문제 | 경미 | (a) main.js:90 keys가 blur/pause 때 비워지지 않음 -> 키를 누른 채 창 전환 후 keyup을 놓치면 복귀 때 영주가 혼자 이동(재현: 1초에 6.4칸 이동). (b) 버튼에 포커스가 남은 채 Enter/Space를 누르면 버튼 기본 동작과 window 핸들러가 같이 실행(카드 포커스+Enter -> 건설 대신 밤 시작이 됨, 재현 확인). (c) Escape 연타 토글 정상 | pause/blur에서 keys.clear(), 단축키 핸들러에서 e.target이 button이면 무시 또는 preventDefault+blur |
| 21 | 세로 방향 처리 | 문제 | 중대 | index.html:108 세로+터치면 "가로로 돌려 주세요" 오버레이만 덮고 게임은 계속 진행(재현: 밤 중 390x844로 전환 후 3초 동안 sim t 0.65->3.65). resize 핸들러(main.js:615)가 pause하지 않음 -> 폰을 세로로 잡는 사이 적이 성을 부술 수 있음. 오버레이가 pointer를 막아 조작 불가 | 세로 전환 시 pause() 호출(또는 matchMedia 리스너), 오버레이 위에 '계속하기' |
| 22 | 크기·해상도 (소형/대형/DPR 3) | 문제 | 경미 | DPR 3 -> 캔버스는 2배로 제한(844x390 -> 1688x780 OK). 2560x1440 @DPR3(태블릿/폴더블) = 5120x2880 = 14.7MP로 상한 없음(render.js:20) -> 저가 대형 화면에서 fill 부담 가능. 568x320, 667x375 정상, e2e 4크기 통과. 320x180(비현실적 극소)에서 HUD가 화면 밖으로 나감 | 총 픽셀 상한(예 3MP) 적용. 극소 크기는 무시 가능 |
| 23 | 리사이즈/전체화면 복귀 | 통과 | - | resize -> R.resize + 조이스틱 재배치, placeBuild가 key 비교로 재배치. 크기 변경 후 오류 0. goFull은 coarse 포인터에서만, 실패 catch 처리됨(main.js:397-404) | - |
| 24 | 숫자 입력 방어 (NaN/극단 입력) | 문제 | 경미 | sim.js step은 st.input을 신뢰: input.y=NaN이면 영주 좌표가 NaN이 됨(재현), 크기 5짜리 입력은 속도 5배(실측 2초 56.96 vs 정상). UI는 항상 길이 <=1의 유한 값을 만들어 현재는 도달 불가이나, 변조 저장/향후 입력원 추가 시 위험 | step에서 input을 isFinite/길이 1로 클램프 |
| 25 | innerHTML 사용 보안 | 통과(경미 주의) | 경미 | innerHTML 보간은 전부 data.js 상수(이름/설명/아이콘)이거나 숫자. 사용자 문자열 입력 UI 없음. 단 결과 화면(main.js:468-)이 불러온 저장의 st.stats.kills/units.length/night를 이스케이프 없이 삽입 -> 변조한 localStorage는 자기 자신만 XSS(self-XSS), 외부 유입 경로 없음. tip/banner는 textContent | 선택: 숫자 강제(Number()) |
| 26 | 설정 초기화/기록 지우기 | 통과 | - | 두 번 눌러야 삭제(main.js:523-526), 프로필+실행 키 삭제 후 타이틀 복귀. 경미: R.settings.shake가 기본값으로 안 돌아감(재시작 전까지) | profile 재설정 후 R.settings 동기화 |
| 27 | 빌드 산출물 | 통과 | - | tools/build.mjs: esbuild 번들 minify, es2020, `</script` 이스케이프(dist에 미이스케이프 0건), 단일 HTML 85KB, 외부 요청 없음, 서비스워커/매니페스트 없음(오프라인 설치 불가, 출시 요건이면 별도). 재빌드 후 e2e 9/9 | - |
| 28 | 구형 브라우저 CSS/JS 문법 | 문제 | 경미 | `inset:`(index.html:15,58,70,108)은 iOS 14.5+/WebView 87+ 필요 -> 그 이하는 #app/#cv/#screen 크기가 0이 되어 빈 화면. `??`/`?.`는 iOS 13.4+. pointer events/vibrate는 가드됨(main.js:36) | top/left/right/bottom:0 폴백 병기 또는 지원 하한 명시(iOS 16+/Chrome 99+로 #1과 함께) |
| 29 | 진동·전체화면·방향잠금 API 가드 | 통과 | - | navigator.vibrate try/catch, requestFullscreen/orientation.lock 존재 확인+catch(main.js:397-404). iPhone에서 전체화면 미지원이어도 진행 | - |
| 30 | 포인터 캡처/손가락 이탈 | 통과 | - | pointercancel/pointerup 처리, 일시정지 시 joy.id 해제(main.js:293). setPointerCapture는 try/catch | - |
| 31 | 이어하기 시 상태 정합 (prevPhase/speed) | 통과 | - | 새 st 로드 시 beginRun이 speed=1, fx 초기화, 카메라 스냅(main.js:279-). 승/패 상태 저장본(1.2초 안에 앱 종료)도 이어하면 endRun으로 정상 종료 | - |
| 32 | 점수/경험치 변조·반복 | 통과 | - | 패배 판도 XP를 지급(재도전 파밍 가능하나 1판 약 2XP 수준으로 미미). 별 계산 sim 기반 | 밸런스 영역, 기술 차단 사유 아님 |
| 33 | 성능(프레임) | 통과 | - | e2e: 병사 270+적 180 헤드리스 소프트웨어 렌더에서 중앙값 16.7ms. HUD는 hudCache로 DOM 쓰기 최소화. 단 일시정지 중에도 매 프레임 전체 재렌더(main.js:581) -> 배터리 낭비(경미) | 일시정지/결과 화면에서는 렌더 빈도 제한 |
| 34 | 접근성/탭 영역 | 통과 | - | e2e: 모든 버튼 >=48px, 4크기x9화면 겹침/잘림 없음 | - |

(총 34개 검토 영역)

## 심각도 집계
- 치명 1 (#1)
- 중대 5 (#2, #3, #4, #15, #21)
- 경미 8 (#10, #13, #20, #22, #24, #25, #26, #28) (+ #11, #18, #33의 사소한 점)
- 통과 약 20

## 출시 막는 문제 (blockers)
1. 치명 #1: src/render.js:148/186/381/508 `ctx.roundRect` 무가드 -> roundRect 미지원 기기(iOS<16, 구형 안드로이드 WebView)에서 첫 프레임에 영구 정지. (재현 실측: 시뮬 시간 0.0167에서 멈춤)
2. 중대 #2: src/main.js:564-592 rAF 루프에 예외 방어 없음 -> 어떤 예외든 게임 전체 동결(위 #1 포함).
3. 중대 #3/#4: src/sim.js:946 load, src/main.js:33,333 저장/프로필 형태 검증 없음 -> 구버전 저장이나 손상 저장 한 번으로 타이틀이 비어 영구 사용 불가(재현 3종).
4. 중대 #15: src/main.js:158-176 금화가 오를 때마다 카드 DOM을 갈아끼움 -> 밤에 건설/업그레이드 탭이 누락(재현 확인), 철거 확인 상태도 풀림. 핵심 조작의 신뢰도 문제.
5. 중대 #21: index.html:108 + src/main.js:615 세로 전환 시 오버레이만 뜨고 게임은 계속 진행.

## 이번에 배운 저장할 만한 사실 (메인 세션용)
- 이 게임 저장 키: gg_banner_profile_v1 / gg_banner_run_v1 / gg_banner_ckpt_v1. 스크래치 테스트는 /tmp/qa/*.mjs, playwright는 절대경로 `/home/claude/war/release-html/node_modules/playwright/index.mjs`로 import해야 /tmp에서 돌아감.
