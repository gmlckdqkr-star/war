using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

// Gate 2b: the one table of words the game shows. Every label passes through Loc.T on its way to the screen: English in,
// Korean out. Lines with {0} {1} are patterns (the numbers and names in them are kept); the rest are phrases, matched as
// whole words, the longest first, so a line with no Korean entry stays English (the fallback). -warLang en turns it off.
// The font (Resources/Fonts/NotoSansKR-UI.ttf) holds only the glyphs used here: after editing this table, run
//   node unity/tools/loc_chars.js && node unity/tools/make_font.js <NotoSansKR-VF.ttf> <chars.txt> <out.ttf> 500
public static class Loc
{
    public static bool Ko = true;

    static readonly string[,] Table =
    {
        // ---------- patterns (keep these first) ----------
        // ---------- gate 3 patterns ----------
        { "3 food + {0} gold each", "1명당 식량 3 + 골드 {0}" },
        { "THE CASTLE FELL IN WAVE {0}", "{0}차 웨이브에서 성이 함락되었다" },
        { "WAVE {0}:", "{0}차 웨이브:" },
        { "PART {0}", "{0}단계" },
        { "lord Lv{0}", "영주 Lv{0}" },
        { "LORD Lv{0}", "영주 Lv{0}" },
        { "the lord: level {0}", "영주: {0}레벨" },
        { "not enough ({0})", "부족 ({0})" },
        { "{0} armoured", "{0} 갑옷 강화" },
        { "{0} mended", "{0} 수리 완료" },
        { "{0} works plundered", "생산 건물 {0}곳 약탈 중" },
        // ---------- gate 4a patterns: the plots ----------
        { "no room for another work ({0}/{1}): a stronger castle allows more", "작업장 자리가 없음 ({0}/{1}): 성을 키우면 늘어남" },
        { "works {0}/{1}", "작업장 {0}/{1}" },
        { "condition {0}%", "상태 {0}%" },
        { "Level {0}/{1}", "레벨 {0}/{1}" },
        { "Condition {0}%", "상태 {0}%" },
        { "+{0} {1}/min", "+{0} {1}/분" },
        { "+{0}/min", "+{0}/분" },
        { "raiding bands driven off {0}/{1}", "쫓아낸 약탈대 {0}/{1}" },
        { "carried off by raiders {0}", "약탈당한 자원 {0}" },
        { "{0} food", "식량 {0}" },
        { "{0} wood", "목재 {0}" },
        { "{0} stone", "석재 {0}" },
        { "WAVE {0} BROKEN", "{0}차 웨이브 격파" },
        { "WAVE {0}/{1}", "웨이브 {0}/{1}" },
        { "NIGHT {0}:", "{0}일째 밤:" },
        { "night {0} of {1}", "{1}일 중 {0}일째 밤" },
        { "THE CASTLE FELL ON NIGHT {0}", "{0}일째 밤에 성이 함락되었다" },
        { "THE CASTLE FELL — battle {0}", "성 함락 — {0}번째 전투" },
        { "{0} IS DOWN", "{0} 쓰러짐" },
        { "cut him down and wave {0} breaks", "그를 베면 {0}차 웨이브가 무너진다" },
        { "night {0}", "{0}일째 밤" },
        { "battle {0}", "{0}번째 전투" },
        { "of {0} men", "{0}명" },
        { "({0} men) as:", "({0}명) →" },
        { "{0} gold each", "1명당 {0} 골드" },
        { "{0} gold", "{0} 골드" },
        { "{0} men", "{0}명" },
        { "{0}s ride", "말로 {0}초" },
        { "{0} inside", "{0}명 들어옴" },
        { "tower {0}%", "공성탑 {0}%" },
        { "gate {0}%", "성문 {0}%" },
        { "not enough gold ({0})", "골드 부족 ({0})" },
        { "retrained as {0}", "{0}(으)로 재훈련" },
        { "{0} formed", "{0} 편성 완료" },
        { "{0} armour improved", "{0} 갑옷 강화" },
        { "{0} built", "{0} 건설 완료" },
        { "({0}/{1} squads)", "(분대 {0}/{1})" },
        { "hold this ground {0}", "이 자리를 {0} 지켜라" },
        { "BANNER {0}s", "깃발 {0}초" },
        { "line width x{0}", "대열 폭 x{0}" },
        { "within {0}m", "{0}m 안" },

        // ---------- the night ----------
        { "VICTORY — ALL THREE WAVES BROKEN", "승리 — 세 웨이브를 모두 격파" },
        { "DAWN — BUT THE WALLS ARE THEIRS", "새벽 — 그러나 성벽은 적의 손에" },
        { "DAWN — THE CASTLE HOLDS", "새벽 — 성은 버텼다" },
        { "THE LORD HAS FALLEN", "영주가 쓰러졌다" },
        { "THE KEEP HAS FALLEN", "본성이 함락되었다" },
        { "VICTORY — the siege is broken", "승리 — 포위가 풀렸다" },
        { "DEFEAT — the keep has fallen", "패배 — 본성이 함락되었다" },
        { "ALL WAVES BROKEN", "모든 웨이브 격파" },
        { "ENEMIES LEFT", "남은 적" },
        { "they run for their camp", "적이 진영으로 달아난다" },
        { "dawn", "새벽까지" },
        { "tap: the morning after", "탭: 다음 날 아침" },
        { "tap to ride again", "탭: 다시 출전" },
        { "LEFT thumb holds the reins: up rides on, sideways turns", "왼손 엄지로 고삐: 위로 전진, 옆으로 방향 전환" },
        { "RIGHT thumb glances around", "오른손 엄지로 둘러보기" },
        { "CHARGE into them — ride to the RED markers", "돌격 — 빨간 표시로 달려라" },
        { "up: ride on", "위: 전진" },
        { "side: turn", "옆: 회전" },
        { "HORSE WINDED — walk to rest it", "말이 지쳤다 — 걸어서 쉬게 하라" },
        { "WAR CRY", "함성" },
        { "rally, +morale", "결집, 사기 상승" },
        { "plant: a post", "꽂기: 거점" },
        { "FOR THE CASTLE!", "성을 위하여!" },
        { "BANNER PLANTED", "깃발을 꽂았다" },
        { "BANNER", "깃발" },
        { "by your hand! his wave wavers", "영주의 손으로! 그의 웨이브가 흔들린다" },
        { "DUEL", "결투" },
        { "CHARGE", "돌격" },
        { "120 horse", "기병 120" },
        { "used", "사용함" },
        { "The relief horse rides out of the gate!", "구원 기병이 성문을 나선다!" },
        { "HORN!  The relief horse rides in", "뿔나팔! 구원 기병이 달려온다" },
        { "relief horse: pick the edge they ride in from", "구원 기병: 들어올 방향을 고르시오" },
        { "HORN", "뿔나팔" },
        { "VIEW", "시점" },
        { "1st person", "1인칭" },
        { "3rd person", "3인칭" },
        { "FOLLOW", "따르라" },
        { "ride with me", "나와 함께" },
        { "HOLD HERE", "여기서 버텨라" },
        { "or tap the map", "또는 지도를 탭" },
        { "ATTACK", "공격" },
        { "nearest ahead", "앞의 가까운 적" },
        { "drop on the map to send them there", "지도에 놓아 그곳으로 보내기" },
        { "tap the map: hold there", "지도를 탭: 그 자리 사수" },
        { "following", "따르는 중" },
        { "fighting", "교전 중" },
        { "RUNNING", "패주" },
        { "holding", "사수 중" },
        { "TACTIC", "전술" },
        { "back to the lord", "영주에게 돌아가기" },
        { "view from above", "위에서 보기" },
        { "HOLD", "사수" },
        { "stand here", "이 자리에" },
        { "nearest foe", "가까운 적" },
        { "the lord", "영주를" },
        { "WIDER", "넓게" },
        { "DEEPER", "깊게" },
        { "CLEAR", "해제" },
        { "TACTIC — time runs at a quarter. Tap a squad or drag a box round them", "전술 — 시간이 1/4로 흐른다. 분대를 탭하거나 끌어서 묶으시오" },
        { "tap the ground to send them · drag a line to walk it · pinch for a wider line", "땅을 탭해 보내기 · 선을 그려 그 길로 · 두 손가락으로 대열 넓히기" },
        { "DAY — tap squads (or drag a box), tap the ground to set them there. Tap a site to build.", "낮 — 분대를 탭(또는 끌어서 묶기), 땅을 탭해 배치. 터를 탭해 건설." },
        { "BOX SELECT: drag over your squads", "묶어서 선택: 아군 분대 위로 끌기" },
        { "BREACHED", "돌파됨" },
        { "RAM", "충차" },
        { "Korean", "한국어" },
        { "COLLAPSED", "붕괴" },
        { "TUNNEL OPEN", "땅굴 개통" },
        { "DIGGING", "굴착 중" },
        { "TOWER UP", "공성탑 접안" },
        { "GATE BROKEN", "성문 파괴" },
        { "quiet", "조용함" },
        { "over", "넘어옴" },
        { "ride", "거리" },
        { "ALL", "전체" },
        { "pick", "선택" },

        // ---------- the day ----------
        { "THE CHRONICLE ENDS", "연대기의 끝" },
        { "DAY — before", "낮 — " },
        { "THE CASTLE FELL", "성이 함락되었다" },
        { "THE CASTLE HELD", "성이 버텼다" },
        { "THE CASTLE STOOD FIVE NIGHTS", "성이 다섯 밤을 버텼다" },
        { "build stronger walls sooner", "더 일찍 튼튼한 성벽을 지으시오" },
        { "champions cut down by your hand:", "영주가 직접 벤 적 장수:" },
        { "champions you cut down", "직접 벤 적 장수" },
        { "enemies killed", "죽인 적" },
        { "our fallen", "아군 전사" },
        { "back from the infirmary", "의무실에서 복귀" },
        { "The lord learns from the night — choose one", "영주가 밤에서 배운다 — 하나를 고르시오" },
        { "NEW CAMPAIGN", "새 원정" },
        { "CONTINUE", "계속" },
        { "NIGHT FALLS ▶", "밤이 온다 ▶" },
        { "GOLD", "골드" },
        { "walls:", "성벽:" },
        { "stone + outer wall", "석벽 + 외벽" },
        { "timber palisade", "목책" },
        { "enemy x", "적 x" },
        { "perks", "특성" },
        { "done", "완료" },
        { "BUILT", "건설됨" },
        { "BUILD", "건설" },
        { "REPAIR", "수리" },
        { "walls whole", "성벽 온전함" },
        { "RECRUIT", "모병" },
        { "squads full", "분대 정원 참" },
        { "ARMOUR", "갑옷" },
        { "needs smithy", "대장간 필요" },
        { "best armour", "최고 갑옷" },
        { "posted", "배치됨" },
        { "at muster", "집결지" },
        { "TROOPS", "병력" },
        { "form · retrain · send home", "편성 · 재훈련 · 해산" },
        { "RETRAIN", "재훈련" },
        { "FORM A SQUAD", "분대 편성" },
        { "SEND HOME", "해산" },
        { "the picked squad", "선택한 분대" },
        { "pick a squad to retrain it or send it home", "분대를 골라 재훈련하거나 해산" },
        { "stone wall", "석벽 필요" },
        { "outer wall", "외벽 필요" },
        { "now", "현재" },
        { "needs the stone wall", "석벽을 지어야 한다" },
        { "needs the outer wall", "외벽을 지어야 한다" },
        { "they are that already", "이미 그 병과다" },
        { "no room: build the barracks, or send a squad home", "자리가 없다: 병영을 짓거나 분대를 해산" },
        { "pick one squad to send home", "해산할 분대 하나를 고르시오" },
        { "squad sent home", "분대 해산" },
        { "the wall archers keep the wall", "성벽 병력은 성벽을 지킨다" },
        { "nothing more to build there", "더 지을 것이 없다" },
        { "the walls are whole", "성벽은 온전하다" },
        { "mended", "수리 완료" },
        { "no gold to mend", "수리할 골드가 없다" },
        { "every squad is full", "모든 분대가 정원이다" },
        { "recruits arrive at nightfall", "신병이 해 질 녘에 도착한다" },
        { "no gold for recruits", "모병할 골드가 없다" },
        { "build the smithy first", "대장간을 먼저 지으시오" },
        { "best armour already", "이미 최고 갑옷" },
        { "not enough gold", "골드 부족" },

        // ---------- buildings ----------
        { "WALLS", "성벽" }, { "GATE TOWER", "성문 탑" }, { "EAST TOWER", "동쪽 탑" }, { "WEST TOWER", "서쪽 탑" },
        { "GATEHOUSE", "성문루" }, { "BARRACKS", "병영" }, { "SMITHY", "대장간" }, { "INFIRMARY", "의무실" },
        { "STONE WALL: wall HP x3.3, gate HP x2", "석벽: 성벽 내구 x3.3, 성문 내구 x2" },
        { "OUTER WALL: a low curtain 14 m out; climbers crawl over it under your arrows", "외벽: 14m 앞의 낮은 벽, 넘어오는 적이 화살 아래에 놓인다" },
        { "stone wall with outer wall (max)", "석벽과 외벽 (최대)" },
        { "built: 25 archers on it", "건설됨: 궁수 25명 배치" },
        { "TOWER: 25 more archers, the wall there cannot be breached", "탑: 궁수 25명 추가, 그 성벽은 뚫리지 않는다" },
        { "gate at max", "성문 최대" },
        { "IRON-BOUND GATE", "쇠테 두른 성문" },
        { "gate HP +50 %", "성문 내구 +50 %" },
        { "BARRACKS Lv2: 11 squads, 40 free recruits a day, men 40 % cheaper", "병영 2단계: 분대 11개, 매일 무료 신병 40명, 병력 40 % 할인" },
        { "BARRACKS Lv1 (Lv2 needs the stone wall)", "병영 1단계 (2단계는 석벽 필요)" },
        { "BARRACKS: 9 squads, 25 free recruits a day, men 25 % cheaper", "병영: 분대 9개, 매일 무료 신병 25명, 병력 25 % 할인" },
        { "SMITHY Lv2: 50 men a squad, armour Lv2", "대장간 2단계: 분대당 50명, 갑옷 2단계" },
        { "SMITHY Lv1 (Lv2 needs the stone wall)", "대장간 1단계 (2단계는 석벽 필요)" },
        { "SMITHY: 45 men a squad, armour for each troop (+25 % HP)", "대장간: 분대당 45명, 병과별 갑옷 (+25 % 체력)" },
        { "built: half the fallen come back", "건설됨: 전사자 절반이 돌아온다" },
        { "INFIRMARY: half of each night's fallen come back", "의무실: 매일 밤 전사자 절반이 돌아온다" },

        // ---------- troops ----------
        { "SPEARMEN", "창병" }, { "SWORD & SHIELD", "검·방패병" }, { "ARCHERS", "궁수" }, { "KNIGHTS", "기사" },
        { "LADDER MEN", "사다리병" }, { "COMMANDER", "지휘관" }, { "CREW", "공성 인부" }, { "MILITIA", "민병" },
        { "HUNTERS", "사냥꾼" }, { "CROSSBOWS", "석궁병" }, { "PIKEMEN", "장창병" }, { "LONGBOWS", "장궁병" },
        { "HEAVY HORSE", "중기병" }, { "BOILING OIL", "끓는 기름 조" }, { "ENGINEERS", "공병" }, { "BALLISTA", "노포 조" },
        { "MEN IN PLATE", "중갑 보병" },
        { "SPEARS", "창병" }, { "SWORDS", "검병" }, { "HORSE", "기병" }, { "LADDERS", "사다리" }, { "LORD", "영주" },
        { "XBOWS", "석궁" }, { "PIKES", "장창" }, { "H.HORSE", "중기병" }, { "OIL", "기름" }, { "PLATE", "중갑" }, { "MEN", "병사" },
        { "steady line; stops horse", "단단한 대열, 기병을 막는다" },
        { "shields against arrows; beats spears", "방패로 화살을 막고 창병에 강하다" },
        { "volleys from the wall", "성벽에서 일제 사격" },
        { "the charge; rides down archers", "돌격, 궁수를 짓밟는다" },
        { "cheap spears, light coats", "싼 창, 가벼운 누비옷" },
        { "javelins at the wall foot, short range", "성벽 아래로 투창, 사거리 짧음" },
        { "bolts go through plate and shields", "볼트가 판금과 방패를 뚫는다" },
        { "long pikes: horse dies on them", "긴 장창: 기병이 꽂힌다" },
        { "outranges their archers", "적 궁수보다 멀리 쏜다" },
        { "barded horse, hits hardest", "마갑 두른 말, 가장 강한 일격" },
        { "pours on ladders, climbers and the ram", "사다리·오르는 적·충차에 붓는다" },
        { "mend the wall and gate near them", "가까운 성벽과 성문을 고친다" },
        { "bolts at the siege tower, ram, catapults", "공성탑·충차·투석기에 볼트" },

        // ---------- the lord's perks, the champions, the threats ----------
        { "SPURS", "박차" }, { "WIDE BANNER", "넓은 깃발" }, { "KEEN BLADE", "예리한 칼날" }, { "STRONG HORSE", "튼튼한 말" },
        { "LOUD HORN", "우렁찬 뿔나팔" }, { "STUBBORN FLAG", "꺾이지 않는 깃발" }, { "HEAVY MAIL", "두꺼운 사슬갑옷" },
        { "charge every 5.6 s (was 8)", "돌격 5.6초마다 (기존 8)" },
        { "banner aura 21 m (was 15)", "깃발 범위 21m (기존 15)" },
        { "riding cuts +40 % harder, faster", "기마 베기 +40 % 더 세고 빠르게" },
        { "horse wind +50 %", "말 지구력 +50 %" },
        { "war cry every 26 s (was 40)", "함성 26초마다 (기존 40)" },
        { "planted banner lasts 45 s (was 30)", "꽂은 깃발 45초 유지 (기존 30)" },
        { "lord HP +25 %", "영주 체력 +25 %" },
        { "ORVAN THE BLACK WOLF", "검은 늑대 오르반" }, { "SIR GAUT IRONJAW", "무쇠턱 가우트 경" }, { "HRODRIC THE RED", "붉은 흐로드릭" },
        { "GATE", "성문" }, { "EAST", "동쪽" }, { "WEST", "서쪽" }, { "CENTRE", "중앙" },

        // ---------- the older single battle and the three-siege campaign ----------
        { "UPKEEP — before", "정비 — " }, { "enemy army", "적 군세" }, { "WOOD", "목재" }, { "STONE", "석재" }, { "garrison", "수비대" },
        { "the first assault is coming: spend the treasury", "첫 공격이 온다: 금고를 쓰시오" },
        { "CONTINUE ▶ upkeep", "계속 ▶ 정비" }, { "CAMPAIGN WON — three sieges held", "원정 승리 — 세 번의 포위를 버텼다" },
        { "FIGHT", "전투" }, { "AUTO SPEND", "자동 지출" }, { "nothing affordable", "살 수 있는 것이 없다" },
        { "tap a wall section", "성벽 구간을 탭" }, { "REINFORCE", "보강" }, { "max Lv", "최대 단계" }, { "intact", "온전함" },
        { "REPAIR GATE", "성문 수리" }, { "gate intact", "성문 온전함" }, { "gate max Lv", "성문 최대 단계" },
        { "ranks full", "정원 참" }, { "SPEAR", "창병" }, { "SWORD", "검병" }, { "ARCHER", "궁수" },
        { "TOWER", "탑" }, { "max", "최대" }, { "stone", "석재" }, { "wood", "목재" }, { "gold", "골드" },
        { "built", "건설됨" }, { "men", "명" },
        // ---------- gate 3: the realm ----------
        { "NEXT WAVE IN", "다음 웨이브까지" },
        { "RAIDERS", "약탈대" },
        { "BOSS", "보스" },
        { "THE WAVE IS HELD", "웨이브를 막아냈다" },
        { "The lord learns from the wave — choose one", "영주가 웨이브에서 배운다 — 하나를 고르세요" },
        { "CHAPTER 1 COMPLETE: TEN WAVES HELD", "1장 완료: 열 번의 웨이브를 막아냈다" },
        { "stronger walls, and the right men for what comes", "더 강한 성벽과, 오는 적에 맞는 병력을" },
        { "NEW CHAPTER", "새 장 시작" },
        { "reward", "보상" },
        { "FOOD", "식량" }, { "WOOD", "목재" }, { "STONE", "석재" }, { "GOLD", "금" },
        { "coming:", "다가오는 적:" },
        { "orcs", "오크" }, { "the dead", "언데드" }, { "a troll", "트롤" }, { "trolls x2", "트롤 x2" }, { "goblin bombers", "고블린 폭탄병" }, { "harpies", "하피" },
        { "THE TROLL CHIEF", "트롤 족장" }, { "THE DRAGON", "드래곤" },
        { "ORCS", "오크" }, { "GOBLINS", "고블린" }, { "TROLLS", "트롤" }, { "SKELETONS", "해골병" }, { "HARPIES", "하피" }, { "TROLL CHIEF", "트롤 족장" }, { "DRAGON", "드래곤" }, { "CHIEF", "족장" },
        { "FARM", "농장" }, { "LUMBER CAMP", "벌목장" }, { "QUARRY", "채석장" }, { "GOLD MINE", "금광" },
        { "not built", "미건설" }, { "PLUNDERED!", "약탈당함!" },
        // gate 5b: the controls
        { "CONTROLS", "조작" },
        { "QUICK", "빠름" },
        { "SMOOTH", "부드러움" },
        { "OLD HORSE", "예전 말" },
        { "turns and stops at once", "바로 돌고 바로 멈춤" },
        { "a little softer", "조금 부드럽게" },
        { "wide turns, slow to stop", "크게 돌고 늦게 멈춤" },
        { "FROM ABOVE", "위에서" },
        { "BEHIND", "뒤에서" },
        { "OLD CAMERA", "예전 카메라" },
        { "high and steady, never turns", "높고 고정, 돌지 않음" },
        { "lower, turns slowly with him", "낮게, 영주를 따라 천천히 돎" },
        { "as in gate 5", "지난 판 그대로" },
        { "THE HORSE", "말 조작" }, { "The lord fell — his men carried him back to the keep", "영주가 쓰러졌다 — 병사들이 본성으로 데려왔다" }, { "on the first night he rides out again", "첫 밤에는 다시 싸울 수 있다: 다시 출격하세요" }, { "FIRST PERSON", "1인칭" }, { "through his eyes", "영주의 눈으로" },
        { "CAMERA", "카메라" },
        { "CAMERA DISTANCE", "카메라 거리" },
        { "- CLOSER", "- 가깝게" },
        { "FARTHER +", "멀게 +" },
        { "CLOSE", "닫기" },
        { "touch and drag on the left", "왼쪽을 누른 채 끌기" },
        { "the squads fall behind", "분대가 뒤처짐" },
        { "hold", "누르고 있기" },
        { "LEFT side: touch and drag, the lord rides that way", "왼쪽: 누른 채 끌면 영주가 그 방향으로 달림" },
        // gate 5: the day in the lord's view, the army's buildings, the squads' intent
        { "ARMY", "군대" },
        { "raiders at {0} of your works", "약탈대가 작업장 {0}곳을 털고 있음" },
        { "when you are ready", "준비되면" },
        { "ARCHERY RANGE", "사격장" },
        { "STABLES", "마구간" },
        { "stop on open ground to build", "빈 땅에 멈추면 건설할 수 있습니다" },
        { "OPEN GROUND", "빈 땅" },
        { "outside the walls: 10 more men, but raiders come for it", "성 밖: 병사 10명 더, 대신 약탈대가 노림" },
        { "inside the walls: safe; bows go up on the wall walk", "성 안: 안전함, 궁수는 성벽 위로 올라감" },
        { "max {0} buildings now", "지금은 최대 {0}채" },
        { "cannot build here:", "여기엔 지을 수 없음:" },
        { "too far out", "너무 멂" },
        { "too close to the wall", "성벽에 너무 가까움" },
        { "too close to the keep", "본성에 너무 가까움" },
        { "a work's plot", "작업장 터" },
        { "the gate road", "성문 길" },
        { "another building", "다른 건물" },
        { "empty: put a work here", "빈 터: 작업장을 지으세요" },
        { "RAISE TO Lv{0}", "Lv{0}로 올리기" },
        { "no room for another work ({0}/{1})", "작업장 자리가 없음 ({0}/{1})" },
        { "at its best", "최고 단계" },
        { "it is at its best", "이미 최고 단계" },
        { "RAISE →", "강화 →" },
        { "THE KEEP", "본성" },
        { "the lord's level and armour open from wave 2", "영주 레벨과 갑옷은 웨이브 2부터" },
        { "HP and sword", "체력과 검" },
        { "armour: nothing to buy", "갑옷: 더 살 것 없음" },
        { "+25 % HP", "체력 +25%" },
        { "the castle allows {0} buildings now (more from waves 4 and 7)", "지금 성에는 건물을 {0}채까지 (웨이브 4·7에 늘어남)" },
        { "{0} built: its men muster at dusk", "{0} 완공: 병사는 해질녘에 모입니다" },
        { "GUARD", "경계" },
        { "WITH YOU", "동행" },
        { "FIGHTING", "교전" },
        { "BACK", "복귀" },
        { "STEP 1/5 — touch the left side and drag: ride onto the glowing square and let go", "1/5단계 — 화면 왼쪽을 누른 채 끌어서 빛나는 칸 위로 간 뒤 손을 떼세요" },
        { "STEP 2/5 — press BARRACKS: its spearmen guard this ground and ride with you", "2/5단계 — '병영'을 누르세요: 창병이 이곳을 지키고 영주와 함께 싸웁니다" },
        { "STEP 3/5 — press WAVE NOW: night falls and you lead them out", "3/5단계 — '웨이브 시작'을 누르면 밤이 되고 군대를 이끌고 나갑니다" },
        { "STEP 4/5 — touch the left side and drag: the lord rides that way", "4/5단계 — 화면 왼쪽을 누른 채 끌면 영주가 그 방향으로 달립니다" },
        { "STEP 5/5 — ALL FOLLOW forms the squads round you · CHARGE sends them all at the foe", "5/5단계 — '모두 따라와'로 분대가 영주 곁에 진을 짜고, '돌격'으로 모두 적에게 돌진합니다" },
        { "at the squads' pace", "분대 속도로 이동" },
        { "double-tap the circle: gallop", "원을 두 번 탭: 질주" },
        { "GALLOP", "질주" },
        { "— the squads fall behind", "— 분대가 뒤처짐" },
        // gate 4b: the first-run guide and the night stick
        { "no time limit", "시간 제한 없음" },
        { "HOW TO PLAY", "도움말" },
        { "STEP 1/4 — tap a grey plot outside the wall to put a work there", "1/4단계 — 성벽 밖 회색 빈 터를 눌러 작업장을 지으세요" },
        { "STEP 2/4 — press BUILD", "2/4단계 — '건설'을 누르세요" },
        { "STEP 3/4 — press WAVE NOW: night falls and you ride out as the lord", "3/4단계 — '웨이브 시작'을 누르면 밤이 되고 영주로 나가 싸웁니다" },
        { "STEP 3/4 — push the circle at the bottom left: the lord rides that way", "3/4단계 — 왼쪽 아래 원을 밀면 영주가 그 방향으로 달립니다" },
        { "STEP 4/4 — ALL FOLLOW calls the squads to you · CHARGE rides into the foe", "4/4단계 — '모두 따라와'로 분대를 부르고 '돌격'으로 적에게 돌진하세요" },
        { "Hold the castle until dawn. Break all three attacks to win the wave", "새벽까지 성을 지키세요. 세 방향 공격을 모두 꺾으면 웨이브 승리" },
        { "NEW: the castle's buildings, recruits, the lord's level", "새로 열림: 성 건물, 병력 보충, 영주 레벨" },
        { "NEW: armour, troops, yard bowmen", "새로 열림: 갑옷, 병력 편성, 마당 궁수" },
        { "push: ride that way", "밀면 그 방향으로 달림" },
        { "ALL FOLLOW", "모두 따라와" },
        { "squads to me", "분대 집결" },
        { "LEFT circle: push and the lord rides that way", "왼쪽 원: 밀면 영주가 그 방향으로 달림" },
        { "RIGHT side: drag to turn the view", "오른쪽: 끌어서 시야 돌리기" },
        // gate 4a: the plots and watchtowers
        { "Far out: rich ground, and the raiders want it most. A long ride for the lord.", "먼 땅: 기름져서 약탈대가 가장 노린다. 영주가 달려가기엔 멀다." },
        { "Close to the wall: poor ground, but quick to defend.", "성벽 가까이: 땅은 척박하지만 지키기 쉽다." },
        { "Halfway out.", "중간 거리." },
        { "watchtower built (12 bowmen, from the next preparation)", "망루 완성 (궁수 12명, 다음 준비 시간부터)" },
        { "it has its watchtower", "이미 망루가 있음" }, { "build the work first", "작업장을 먼저 지어야 함" },
        { "no room for more works", "작업장 자리 없음" }, { "WATCHTOWER", "망루" }, { "12 bowmen", "궁수 12명" }, { "+tower", "+망루" },
        { "NEAR", "근거리" }, { "MID", "중거리" }, { "FAR", "원거리" },
        { "outside the walls: raiders come for it.", "성 밖: 약탈대가 노린다." },
        { "(the castle's rank sets the limit).", "(성의 단계가 상한)." },
        { "MEND", "수리" }, { "UPGRADE", "업그레이드" }, { "needs a stronger castle", "성을 더 키워야 함" },
        { "lord at his best", "영주 최고 레벨" }, { "the lord is at his best", "영주가 최고 레벨이다" },
        { "· HP +15 % · sword +12 %", "· 체력 +15 % · 검 +12 %" },
        { "WAVE NOW ▶", "웨이브 시작 ▶" }, { "skip the wait", "기다리지 않기" },
        { "INTO THE YARD", "마당으로" }, { "against harpies", "하피 대비" }, { "TO THE WALL", "성벽으로" }, { "bowmen back up", "궁수 성벽 복귀" },
        { "YARD BOWMEN", "마당 궁수" }, { "pick a bow squad", "궁수 분대 선택" }, { "pick one squad of bowmen", "궁수 분대 하나를 고르세요" },
        { "they will stand in the yard", "마당에 배치됩니다" }, { "back to the wall walk", "성벽 위로 복귀" },
        { "RIDE OUT", "출격" }, { "the lord against the raiders", "영주가 약탈대를 친다" },
        { "in the yard", "마당" }, { "on the wall", "성벽 위" }, { "on the ground", "지상" },
        { "recruits join at the wave", "신병은 웨이브 때 합류" }, { "not enough food or gold", "식량 또는 골드 부족" },
        { "(from the next wave)", "(다음 웨이브부터)" }, { "(they march out with the next wave)", "(다음 웨이브에 합류)" },
        { "squad sent home", "분대 귀향" },
    };

    static Regex words; static Dictionary<string, string> map;
    static readonly Regex whole = new Regex("(?<=^|>|\n)[^<>\n]+(?=$|<|\n)", RegexOptions.CultureInvariant);
    static List<KeyValuePair<Regex, string>> pats;
    static readonly Dictionary<string, string> cache = new Dictionary<string, string>();

    static void Init()
    {
        if (map != null) return;
        map = new Dictionary<string, string>(); pats = new List<KeyValuePair<Regex, string>>();
        var keys = new List<string>();
        for (int i = 0; i < Table.GetLength(0); i++)
        {
            string en = Table[i, 0], ko = Table[i, 1];
            if (en.Contains("{0}"))
            {   // a pattern: each {n} takes a run of letters, digits and the signs numbers carry, never a tag or a line break
                // inside the line a {n} is lazy (a name may have spaces); at its end it takes one word
                string rx = Regex.Escape(en);
                foreach (var (ph, g) in new[] { ("{0}", "a"), ("{1}", "b") })
                {
                    string esc = Regex.Escape(ph);
                    rx = rx.EndsWith(esc) ? rx.Substring(0, rx.Length - esc.Length) + $"(?<{g}>[^\\s<>]+)" : rx;
                    rx = rx.Replace(esc, $"(?<{g}>[^<>\\n]+?)");
                }
                rx = "(?<![A-Za-z])" + rx + (en.EndsWith("}") ? "" : "(?![A-Za-z])");
                pats.Add(new KeyValuePair<Regex, string>(new Regex(rx, RegexOptions.CultureInvariant), ko.Replace("{0}", "${a}").Replace("{1}", "${b}")));
            }
            else if (!map.ContainsKey(en)) { map[en] = ko; keys.Add(en); }
        }
        keys.Sort((a, b) => b.Length.CompareTo(a.Length));
        pats.Sort((a, b) => Lit(b.Key).CompareTo(Lit(a.Key)));   // gate 5: the most specific (longest) pattern first
        var sb = new StringBuilder("(?<![A-Za-z.])(?:");
        for (int i = 0; i < keys.Count; i++) { if (i > 0) sb.Append('|'); sb.Append(Regex.Escape(keys[i])); }
        sb.Append(")(?![A-Za-z])");
        words = new Regex(sb.ToString(), RegexOptions.CultureInvariant);
    }

    static int Lit(Regex r) { var t = r.ToString(); return t.Length - 40 * (t.Split('?').Length - 1); }   // a pattern's length less its holes

    // English in, the player's language out (tags like <b> and <size=12> pass through untouched)
    public static string T(string s)
    {
        if (!Ko || string.IsNullOrEmpty(s)) return s;
        if (cache.TryGetValue(s, out var r)) return r;
        Init();
        r = s;
        // gate 5: a run of text (between tags and line breaks) that is a whole phrase of the table is taken as it is first,
        // so a short pattern cannot eat into a long line (e.g. "{0} ride" in a guide step)
        r = whole.Replace(r, m => map.TryGetValue(m.Value, out var k) ? k : m.Value);
        foreach (var p in pats) r = p.Key.Replace(r, p.Value);
        r = words.Replace(r, m => map[m.Value]);
        if (cache.Count > 4000) cache.Clear();
        cache[s] = r; return r;
    }

    // every character the Korean side can show (for the font subset)
    public static string Chars()
    {
        var set = new SortedSet<char>();
        for (int i = 0; i < Table.GetLength(0); i++) foreach (char ch in Table[i, 1]) set.Add(ch);
        for (char ch = ' '; ch <= '~'; ch++) set.Add(ch);
        foreach (char ch in "▶·—×→%…") set.Add(ch);
        return new string(new List<char>(set).ToArray());
    }
}
