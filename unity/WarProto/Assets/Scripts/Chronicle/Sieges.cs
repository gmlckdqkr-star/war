using System;

// GG.Chronicle: the hook layer. "역사에서 함락된 성을, 그 날짜에, 당신이 지켜낸다. 그리고 당신의 세계사가 바뀐다."
// Pure C# (no UnityEngine): the same code runs in Unity and in the headless dotnet checks (unity/ChronicleTests).
//
// Sieges.cs: the historical calendar. Every entry is a real siege with its key date (fall or relief),
// the attacker, and what really happened. Dates marked approx=true are approximate (lunar/Julian conversion
// or a multi-month siege); ALL entries still need a human fact check before release (see unity/CHRONICLE.md).
namespace GG.Chronicle
{
    // How an attacker fights. Maps to the threat mix the battle builds (see ArmyAdapter).
    public enum Doctrine : byte { Horde, Heavy, Engineer, Gunpowder, Raider }

    public enum Faction : byte { Rome, Goths, Tang, Umayyad, Norse, Crusaders, Mongols, Mamluks, English, Oirat, Ottomans, Spanish, Japanese, Mughals, Qing }

    public class Siege
    {
        public int id; public string name, place; public int year, month, day; public bool approx;
        public Faction att; public Doctrine doc; public bool histFell; public float scale = 1f; public string note;
        public string YearText => year < 0 ? $"기원전 {-year}" : year.ToString();
        public string Title => $"{YearText} {name}";
    }

    public static class Sieges
    {
        public static readonly string[] FactionName =
        { "로마군", "서고트군", "당나라군", "우마이야군", "바이킹", "십자군", "몽골군", "맘루크군", "잉글랜드군", "오이라트군", "오스만군", "스페인군", "왜군", "무굴군", "청군" };

        public static readonly string[] DoctrineName = { "기마 물량", "중갑 돌격", "공병·땅굴", "화약 사격", "약탈 기습" };

        static int n;
        static Siege S(string name, string place, int y, int m, int d, bool approx, Faction f, Doctrine doc, bool fell, float scale, string note)
            => new Siege { id = n++, name = name, place = place, year = y, month = m, day = d, approx = approx, att = f, doc = doc, histFell = fell, scale = scale, note = note };

        // id = index, FROZEN: saves, share codes and chapter data (PR #6: 5, 10, 19, 32) refer to ids. Append new sieges at the END only;
        // never insert, reorder or delete (ChronicleTests checks this). Chronological order is used only for ids 0..37.
        public static readonly Siege[] All =
        {
            S("시라쿠사 공성", "시칠리아", -212, 9, 1, true, Faction.Rome, Doctrine.Engineer, true, 1.00f, "아르키메데스의 병기도 끝내 로마군을 막지 못했다."),
            S("로마 약탈", "로마", 410, 8, 24, false, Faction.Goths, Doctrine.Raider, true, 0.95f, "알라리크의 서고트군이 800년 만에 로마 성문을 넘었다."),
            S("안시성 전투", "요동", 645, 9, 18, true, Faction.Tang, Doctrine.Engineer, false, 1.10f, "당 태종의 대군이 토산까지 쌓았지만 안시성은 버텼다."),
            S("콘스탄티노플 공성 (717)", "콘스탄티노플", 718, 8, 15, false, Faction.Umayyad, Doctrine.Engineer, false, 1.05f, "우마이야 함대와 육군이 1년을 에워쌌지만 테오도시우스 성벽은 무너지지 않았다."),
            S("파리 공성", "파리", 885, 11, 24, false, Faction.Norse, Doctrine.Raider, false, 0.90f, "센강을 거슬러 온 바이킹 선단을 파리 시테섬이 막아냈다."),
            S("예루살렘 공성", "예루살렘", 1099, 7, 15, false, Faction.Crusaders, Doctrine.Heavy, true, 1.00f, "1차 십자군이 공성탑으로 북쪽 성벽을 넘었다."),
            S("다마스쿠스 공성", "다마스쿠스", 1148, 7, 28, false, Faction.Crusaders, Doctrine.Heavy, false, 1.00f, "2차 십자군은 닷새 만에 물러났다."),
            S("아크레 공성 (1191)", "아크레", 1191, 7, 12, false, Faction.Crusaders, Doctrine.Heavy, true, 1.10f, "리처드 1세와 필리프 2세 앞에서 아크레 수비대가 항복했다."),
            S("콘스탄티노플 약탈 (1204)", "콘스탄티노플", 1204, 4, 13, false, Faction.Crusaders, Doctrine.Heavy, true, 1.05f, "4차 십자군이 기독교 도시를 약탈했다."),
            S("사마르칸트 공성", "사마르칸트", 1220, 3, 15, true, Faction.Mongols, Doctrine.Horde, true, 1.05f, "칭기즈 칸의 군대 앞에서 호라즘의 수도가 무너졌다."),
            S("귀주성 전투", "고려 귀주", 1232, 1, 15, true, Faction.Mongols, Doctrine.Horde, false, 1.00f, "박서의 고려군이 몽골의 포차와 땅굴을 몇 달 동안 막아냈다."),
            S("처인성 전투", "고려 처인", 1232, 12, 16, true, Faction.Mongols, Doctrine.Horde, false, 0.85f, "승려 김윤후의 화살에 몽골 장수 살리타이가 쓰러졌다."),
            S("바그다드 공성", "바그다드", 1258, 2, 10, false, Faction.Mongols, Doctrine.Horde, true, 1.15f, "훌레구의 몽골군이 아바스 왕조의 수도를 무너뜨렸다."),
            S("조어성 전투", "사천 조어성", 1259, 8, 11, false, Faction.Mongols, Doctrine.Horde, false, 1.10f, "남송의 산성 아래에서 몽케 칸이 숨졌다."),
            S("양양 공성", "양양·번성", 1273, 3, 14, true, Faction.Mongols, Doctrine.Engineer, true, 1.20f, "5년을 버틴 양양이 회회포(평형추 투석기) 앞에 항복했다."),
            S("아크레 함락 (1291)", "아크레", 1291, 5, 18, false, Faction.Mamluks, Doctrine.Engineer, true, 1.15f, "맘루크의 땅굴과 투석기에 마지막 십자군 거점이 무너졌다."),
            S("칼레 공성", "칼레", 1347, 8, 3, false, Faction.English, Doctrine.Heavy, true, 0.95f, "11개월 봉쇄 끝에 굶주린 칼레가 항복했다."),
            S("오를레앙 공성", "오를레앙", 1429, 5, 8, false, Faction.English, Doctrine.Heavy, false, 1.00f, "잔 다르크가 이끈 구원군으로 포위가 풀렸다."),
            S("베이징 방어전", "베이징", 1449, 10, 27, true, Faction.Oirat, Doctrine.Horde, false, 1.05f, "황제가 포로가 된 뒤에도 우겸이 수도를 지켰다."),
            S("콘스탄티노플 함락", "콘스탄티노플", 1453, 5, 29, false, Faction.Ottomans, Doctrine.Engineer, true, 1.25f, "거포와 땅굴, 53일의 공방 끝에 천 년의 성벽이 무너졌다."),
            S("베오그라드 공성", "베오그라드", 1456, 7, 22, false, Faction.Ottomans, Doctrine.Engineer, false, 1.15f, "후냐디 야노시의 구원군이 메흐메트 2세를 물리쳤다."),
            S("로도스 공성 (1480)", "로도스", 1480, 8, 17, true, Faction.Ottomans, Doctrine.Engineer, false, 1.05f, "구호기사단이 오스만군을 막아냈다."),
            S("테노치티틀란 함락", "테노치티틀란", 1521, 8, 13, false, Faction.Spanish, Doctrine.Gunpowder, true, 1.10f, "스페인군과 연합군 앞에 아즈텍의 수도가 무너졌다."),
            S("로도스 공성 (1522)", "로도스", 1522, 12, 22, true, Faction.Ottomans, Doctrine.Engineer, true, 1.20f, "쉴레이만 1세의 반 년 포위 끝에 기사단이 섬을 넘겨주었다."),
            S("빈 공성 (1529)", "빈", 1529, 10, 15, false, Faction.Ottomans, Doctrine.Engineer, false, 1.15f, "첫눈과 땅굴 싸움 끝에 쉴레이만이 물러났다."),
            S("에게르 공성", "에게르", 1552, 10, 18, true, Faction.Ottomans, Doctrine.Engineer, false, 1.05f, "2천 명 남짓한 수비대가 대군을 막아냈다."),
            S("몰타 대공성", "몰타", 1565, 9, 8, false, Faction.Ottomans, Doctrine.Engineer, false, 1.20f, "넉 달을 버틴 몰타에 구원군이 닿았다."),
            S("시게트바르 공성", "시게트바르", 1566, 9, 7, false, Faction.Ottomans, Doctrine.Engineer, true, 1.15f, "즈리니 미클로시가 마지막 돌격으로 성과 함께 쓰러졌다."),
            S("치토르가르 공성", "치토르가르", 1568, 2, 23, false, Faction.Mughals, Doctrine.Engineer, true, 1.10f, "악바르의 땅굴과 화약에 라지푸트의 요새가 무너졌다."),
            S("나가시노성 전투", "나가시노", 1575, 6, 28, false, Faction.Japanese, Doctrine.Gunpowder, false, 0.95f, "작은 성이 버티는 사이 오다·도쿠가와 연합군의 조총이 다케다 기병을 무너뜨렸다."),
            S("부산진성 전투", "부산진", 1592, 5, 23, true, Faction.Japanese, Doctrine.Gunpowder, true, 1.00f, "정발의 수비대가 조총 앞에 하루를 버티지 못했다."),
            S("동래성 전투", "동래", 1592, 5, 25, true, Faction.Japanese, Doctrine.Gunpowder, true, 1.00f, "\"싸워 죽기는 쉬워도 길을 빌려주기는 어렵다\" 송상현이 성과 함께 쓰러졌다."),
            S("진주성 1차 전투", "진주", 1592, 11, 13, true, Faction.Japanese, Doctrine.Gunpowder, false, 1.10f, "김시민의 3,800명이 2만 왜군을 엿새 동안 막아냈다."),
            S("행주대첩", "행주산성", 1593, 3, 14, true, Faction.Japanese, Doctrine.Gunpowder, false, 1.10f, "권율의 군민이 돌과 화차로 3만 대군을 물리쳤다."),
            S("진주성 2차 전투", "진주", 1593, 7, 27, true, Faction.Japanese, Doctrine.Gunpowder, true, 1.30f, "복수를 다짐한 왜군 9만 앞에서 진주성이 끝내 무너졌다."),
            S("오사카 여름 전투", "오사카성", 1615, 6, 4, true, Faction.Japanese, Doctrine.Gunpowder, true, 1.15f, "해자를 메운 오사카성이 도쿠가와군에게 함락되었다."),
            S("남한산성 항전", "남한산성", 1637, 2, 24, true, Faction.Qing, Doctrine.Horde, true, 1.10f, "47일을 버틴 인조가 삼전도로 내려가 항복했다."),
            S("빈 공성 (1683)", "빈", 1683, 9, 12, false, Faction.Ottomans, Doctrine.Engineer, false, 1.30f, "두 달을 버틴 빈에 폴란드 날개 기병이 도착했다."),
        };

        public static Siege Get(int id) => id >= 0 && id < All.Length ? All[id] : null;

        // Day of year (1..366) of the siege's key date in a non-leap year layout (Feb 29 folds to Feb 28).
        static readonly int[] CumDays = { 0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334 };
        public static int DayOfYear(int month, int day) => CumDays[month - 1] + Math.Min(day, month == 2 ? 28 : 31);
        public static int DayOfYear(Siege s) => DayOfYear(s.month, s.day);

        // Narrative only: the "what changed" line when the player's outcome differs from history (game fiction).
        public static string FlipLine(Siege s) => s.histFell
            ? $"{s.place}{Josa(s.place)} 버텼다. 실제 역사에서는 함락된 성이다."
            : $"{s.place}{Josa(s.place)} 무너졌다. 실제 역사에서는 지켜낸 성이다.";

        // Subject particle 이/가 from the last syllable's final consonant.
        public static string Josa(string w)
        {
            if (string.IsNullOrEmpty(w)) return "이(가)";
            char c = w[w.Length - 1];
            if (c < 0xAC00 || c > 0xD7A3) return "이(가)";
            return (c - 0xAC00) % 28 != 0 ? "이" : "가";
        }
    }
}
