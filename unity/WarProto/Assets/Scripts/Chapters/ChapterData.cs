// Historical chapters: the attacking army of each chapter, its special engines and tactics, and the Korean story text.
// Pure data (no UnityEngine). BattleSim.Build() takes the attacker list from here when BattleSim.chapter is set;
// everything else (defenders, castle, horn relief) stays the main battle's.
// Balance values were tuned in the headless sim (unity/Headless) and are listed in unity/CHAPTERS.md.
using System.Collections.Generic;

public enum CTag : byte
{
    None,       // ordinary squad: the stock attacker AI drives it (ladders, infantry waves, archers, catapults, ram)
    Volley,     // massed missile volleys fired on a shared clock (arquebus, horse bows): ChapterStep resolves them
    Ambush,     // hidden heavy horse: waits off the field until defenders come outside the wall
    TowerCrew,  // pushes a siege tower (link = tower index)
    TowerEscort,// follows a tower and boards it once it docks (link = tower index)
    TowerBoard, // starts empty (off the field): men who board a docked tower appear on the wall walk in this squad
    Sapper,     // digs a mine under the wall from a tunnel mouth (link = tunnel index)
    MineGuard,  // guards the tunnel mouth, storms the breach when the mine is fired (link = tunnel index)
    Bombard,    // crew of a great gun (link = bombard index)
    Screen,     // pikes planted in front of the shooters (keeps sorties off the guns)
}

public struct ArmyEntry
{
    public Cls cls; public int n, size, files, wave, link; public float x0, x1, z, hp; public CTag tag;   // hp: multiplier on the class's hit points (shields, armour)
    public ArmyEntry(Cls cls, int n, int size, int files, float x0, float x1, float z, int wave = 0, CTag tag = CTag.None, int link = 0, float hp = 1f)
    { this.hp = hp; this.cls = cls; this.n = n; this.size = size; this.files = files; this.x0 = x0; this.x1 = x1; this.z = z; this.wave = wave; this.tag = tag; this.link = link; }
}

// one shared volley clock per chapter: every `period` seconds all shooters in range fire together, after an
// `aim` second warning (the cue the player answers by ordering the wall to take cover)
public struct VolleyDef { public float range, dmg, period, aim, acc, wallCover, duckCover, start; public bool kite; }

public sealed class ChapterDef
{
    public int id; public string key, year, enemy, title, place;
    public int siegeId = -1; public string siegeName;   // the matching entry of Chronicle/Sieges.cs (daily siege calendar, PR #5)
    public string[] intro;          // shown before the battle, one line per tap
    public string threat, counter;  // the chapter's danger and its answer (shown on the scout card, one line each)
    public string[] cues;           // in-battle warning banners: [0] volley aim / tower / mine etc.
    public string win, lose;
    public ArmyEntry[] army;
    public VolleyDef volley;
    public float[] towerX = new float[0], cartX = new float[0], cartStart = new float[0], tunnelX = new float[0], bombardX = new float[0];
    public bool feignedRetreat;     // horse archers ride off after their volleys and the hidden horse waits for a sortie
    public int spareLadders = 4;
}

public static class Chapters
{
    public static readonly ChapterDef[] All = { Crusade(), Mongol(), Ottoman(), Imjin() };
    public static ChapterDef Get(int id) { foreach (var c in All) if (c.id == id) return c; return null; }

    // 1099 — siege towers rolled against the wall (Jerusalem, 1099). Answer: burn or stop the towers before they dock.
    static ChapterDef Crusade() => new ChapterDef
    {
        id = 1, siegeId = 5, siegeName = "예루살렘 공성", key = "crusade", year = "1099", enemy = "십자군", title = "제1장 · 움직이는 탑", place = "변경성 남쪽 성벽",
        intro = new[]
        {
            "1099년 여름. 바다 건너 온 기사들이 변경성 앞 들판에 진을 쳤다.",
            "그들은 사다리보다 무서운 것을 가져왔다. 숲을 베어 만든 나무 탑 세 개다.",
            "탑이 성벽에 붙는 순간, 그 안의 군사가 다리를 내리고 성벽 위로 곧장 건너온다.",
            "성주는 명했다. \"탑을 미는 자들을 먼저 쏘아라. 붙으면 그 자리를 창으로 막고 불을 놓아라.\"",
        },
        threat = "공성탑 3기: 성벽에 붙으면 성벽 위로 병사가 쏟아진다.",
        counter = "궁수로 탑을 미는 병사를 먼저 쏘고, 붙을 자리에 창병을 세워 불을 놓는다.",
        cues = new[] { "공성탑 접근!", "공성탑이 성벽에 붙었다!", "공성탑이 불탄다!" },
        win = "세 탑 중 하나도 성벽을 넘지 못했다. 기사들은 탑의 잿더미를 두고 물러갔다.",
        lose = "탑에서 내린 다리를 따라 기사들이 성벽을 넘었다. 변경성의 첫 번째 연대기는 여기서 끝난다.",
        towerX = new[] { -47f, -15f, 65f },
        army = new[]
        {
            new ArmyEntry(Cls.Archer, 8, 40, 20, -140, 140, 45),             // crossbowmen
            new ArmyEntry(Cls.Ladder, 6, 20, 10, -105, 105, 30),
            new ArmyEntry(Cls.Sword, 6, 50, 10, -120, 120, 15),
            new ArmyEntry(Cls.Spear, 4, 50, 10, -90, 90, 0),
            new ArmyEntry(Cls.Sword, 6, 50, 10, -120, 120, -20, 1),
            new ArmyEntry(Cls.Spear, 4, 50, 10, -90, 90, -35, 1),
            new ArmyEntry(Cls.Cavalry, 2, 40, 10, -200, -170, 0),            // knights
            new ArmyEntry(Cls.Cavalry, 2, 40, 10, 170, 200, 0),
            new ArmyEntry(Cls.Crew, 1, 12, 4, -40, -40, 36.5f),              // mangonels
            new ArmyEntry(Cls.Crew, 1, 12, 4, 40, 40, 36.5f),
            new ArmyEntry(Cls.Crew, 1, 30, 10, -47, -47, 66, 0, CTag.TowerCrew, 0),
            new ArmyEntry(Cls.Crew, 1, 30, 10, -15, -15, 66, 0, CTag.TowerCrew, 1),
            new ArmyEntry(Cls.Crew, 1, 30, 10, 65, 65, 66, 0, CTag.TowerCrew, 2),
            new ArmyEntry(Cls.Sword, 2, 50, 10, -51, -43, 56, 0, CTag.TowerEscort, 0),
            new ArmyEntry(Cls.Sword, 2, 50, 10, -19, -11, 56, 0, CTag.TowerEscort, 1),
            new ArmyEntry(Cls.Sword, 2, 50, 10, 61, 69, 56, 0, CTag.TowerEscort, 2),
            new ArmyEntry(Cls.Sword, 1, 160, 10, -47, -47, -240, 0, CTag.TowerBoard, 0),
            new ArmyEntry(Cls.Sword, 1, 160, 10, -15, -15, -240, 0, CTag.TowerBoard, 1),
            new ArmyEntry(Cls.Sword, 1, 160, 10, 65, 65, -240, 0, CTag.TowerBoard, 2),
            new ArmyEntry(Cls.Sword, 1, 40, 10, 0, 0, -65),
            new ArmyEntry(Cls.Commander, 1, 1, 1, 0, 0, -58),
        },
    };

    // 1231 — horse archers, catapults and the feigned retreat (the Mongol sieges of Goryeo's northern forts).
    // Answer: never chase out of the gate; hold the breaches.
    static ChapterDef Mongol() => new ChapterDef
    {
        id = 2, siegeId = 10, siegeName = "귀주성 전투", key = "mongol", year = "1231", enemy = "몽골군", title = "제2장 · 물러나는 말발굽", place = "변경성 북문",
        intro = new[]
        {
            "1231년 가을. 북쪽 초원에서 온 기마군이 변경성을 에워쌌다.",
            "그들은 쇠뇌와 투석기로 성벽을 두드리고, 말 위에서 활을 쏘며 성 앞을 휘젓는다.",
            "때로는 겁먹은 듯 달아난다. 그러나 노장들은 알고 있다. 그 등 뒤 언덕에 창기병이 숨어 있다는 것을.",
            "성주는 명했다. \"쫓지 마라. 성문을 열면 성이 열린다. 무너진 곳은 몸으로 막아라.\"",
        },
        threat = "기마 궁수가 치고 빠진다. 성 밖으로 나간 부대는 매복 창기병에게 포위되고, 성문이 뚫린다.",
        counter = "성 밖 추격 금지. 기병은 성 안에 두고, 투석기가 낸 틈을 예비대로 막는다.",
        cues = new[] { "적이 달아난다… 함정일 수 있다!", "매복이다! 창기병이 성문으로 달려든다!", "성문이 뚫렸다!" },
        win = "말발굽 소리가 멀어졌다. 이번에는 진짜로 떠난 것이다.",
        lose = "추격대를 따라 적 기병이 성문으로 들이닥쳤다. 변경성은 하룻밤 사이에 무너졌다.",
        feignedRetreat = true,
        volley = new VolleyDef { range = 70f, dmg = 30f, period = 6f, aim = 1.2f, acc = .36f, wallCover = .45f, duckCover = .2f, start = 20f, kite = true },
        army = new[]
        {
            new ArmyEntry(Cls.Cavalry, 3, 40, 10, -150, -60, 20, 0, CTag.Volley),   // horse archers
            new ArmyEntry(Cls.Cavalry, 3, 40, 10, 60, 150, 20, 0, CTag.Volley),
            new ArmyEntry(Cls.Cavalry, 2, 45, 9, -165, -150, 105, 0, CTag.Ambush),    // heavy lancers behind the hills on the flanks
            new ArmyEntry(Cls.Cavalry, 2, 45, 9, 150, 165, 105, 0, CTag.Ambush),
            new ArmyEntry(Cls.Ladder, 8, 20, 10, -105, 105, 30),
            new ArmyEntry(Cls.Sword, 7, 50, 10, -120, 120, 15),                   // levies driven in front
            new ArmyEntry(Cls.Spear, 4, 50, 10, -90, 90, 0),
            new ArmyEntry(Cls.Sword, 7, 50, 10, -120, 120, -20, 1),
            new ArmyEntry(Cls.Spear, 4, 50, 10, -90, 90, -35, 1),
            new ArmyEntry(Cls.Sword, 5, 50, 10, -120, 120, -50, 2),
            new ArmyEntry(Cls.Spear, 3, 50, 10, -90, 90, -65, 2),
            new ArmyEntry(Cls.Crew, 1, 12, 4, -6, -6, 33f), new ArmyEntry(Cls.Crew, 1, 12, 4, 4, 4, 31f),   // a battery of catapults at the edge of bowshot, unguarded-looking (the bait)
            new ArmyEntry(Cls.Crew, 1, 12, 4, 14, 14, 33f), new ArmyEntry(Cls.Crew, 1, 12, 4, 24, 24, 31f),
            new ArmyEntry(Cls.Crew, 1, 12, 4, 34, 34, 33f), new ArmyEntry(Cls.Crew, 1, 12, 4, 44, 44, 31f),
            new ArmyEntry(Cls.Sword, 1, 40, 10, 0, 0, -65),
            new ArmyEntry(Cls.Commander, 1, 1, 1, 0, 0, -58),
        },
    };

    // 1453 — great bombards and mines under the wall (Constantinople, 1453). Answer: counter-mine where the ground shakes.
    static ChapterDef Ottoman() => new ChapterDef
    {
        id = 3, siegeId = 19, siegeName = "콘스탄티노플 함락", key = "ottoman", year = "1453", enemy = "오스만군", title = "제3장 · 땅 밑의 북소리", place = "변경성 서쪽 성벽",
        intro = new[]
        {
            "1453년 봄. 동쪽의 대군이 사람 키보다 큰 청동 대포를 끌고 왔다.",
            "대포 한 발에 성벽 한 칸이 무너진다. 하지만 정말 무서운 것은 소리 없이 다가온다.",
            "밤마다 땅 밑에서 곡괭이 소리가 들린다. 그들은 성벽 아래로 굴을 파고 있다.",
            "성주는 명했다. \"땅이 울리는 곳을 찾아라. 그 위에서 맞굴을 파 무너뜨려라.\"",
        },
        threat = "대포가 성벽을 부수고, 땅굴이 완성되면 성벽 다섯 칸이 한꺼번에 무너진다.",
        counter = "땅이 울리는 표식 위에 분대를 보내 맞굴을 파라. 무너진 틈은 칼병으로 막는다.",
        cues = new[] { "땅 밑에서 곡괭이 소리가 들린다!", "땅굴이 무너졌다! 맞굴 성공", "성벽 밑이 터졌다!" },
        win = "땅굴은 모두 무너졌고, 대포는 식었다. 술탄의 군대는 다음 해를 기약하며 물러갔다.",
        lose = "굉음과 함께 성벽이 꺼졌다. 먼지 속에서 예니체리가 쏟아져 들어왔다.",
        tunnelX = new[] { -63f, 66f }, bombardX = new[] { -10f },
        volley = new VolleyDef { range = 95f, dmg = 30f, period = 11f, aim = 2.2f, acc = .28f, wallCover = .5f, duckCover = .15f, start = 30f },
        army = new[]
        {
            new ArmyEntry(Cls.Archer, 5, 40, 20, -130, 130, 45),
            new ArmyEntry(Cls.Archer, 4, 40, 20, -90, 90, 60, 0, CTag.Volley, 0, 2.2f),   // behind pavises       // janissary handgunners
            new ArmyEntry(Cls.Spear, 2, 50, 12, -60, 60, 70, 0, CTag.Screen),         // azab pikes screening the guns
            new ArmyEntry(Cls.Ladder, 6, 20, 10, -105, 105, 30),
            new ArmyEntry(Cls.Sword, 7, 50, 10, -120, 120, 15),                      // azaps
            new ArmyEntry(Cls.Spear, 4, 50, 10, -90, 90, 0),
            new ArmyEntry(Cls.Sword, 6, 50, 10, -120, 120, -20, 1),
            new ArmyEntry(Cls.Spear, 3, 50, 10, -90, 90, -35, 1),
            new ArmyEntry(Cls.Cavalry, 2, 40, 10, -200, -170, 0),                    // sipahis
            new ArmyEntry(Cls.Cavalry, 2, 40, 10, 170, 200, 0),
            new ArmyEntry(Cls.Crew, 1, 20, 5, -63, -63, 100, 0, CTag.Sapper, 0),
            new ArmyEntry(Cls.Crew, 1, 20, 5, 66, 66, 100, 0, CTag.Sapper, 1),
            new ArmyEntry(Cls.Sword, 2, 50, 10, -71, -55, 88, 0, CTag.MineGuard, 0, 1.4f),  // janissaries waiting for the mine
            new ArmyEntry(Cls.Sword, 2, 50, 10, 58, 74, 88, 0, CTag.MineGuard, 1, 1.4f),
            new ArmyEntry(Cls.Crew, 1, 16, 4, -10, -10, 18, 0, CTag.Bombard, 0),
            new ArmyEntry(Cls.Sword, 1, 40, 10, 0, 0, -65),
            new ArmyEntry(Cls.Commander, 1, 1, 1, 0, 0, -58),
        },
    };

    // 1592 — arquebus volleys and armoured digging carts (the sieges of Jinju, 1592-93). Answer: take cover when the
    // matchlocks aim, and post men over the carts to drop stones on them.
    static ChapterDef Imjin() => new ChapterDef
    {
        id = 4, siegeId = 32, siegeName = "진주성 1차 전투", key = "imjin", year = "1592", enemy = "왜군", title = "제4장 · 조총의 비", place = "변경성 남문",
        intro = new[]
        {
            "1592년 늦가을. 바다를 건너온 왜군이 변경성 아래 강가를 메웠다.",
            "그들의 조총은 화살보다 멀리, 더 세게 닿는다. 화승 냄새가 퍼지면 곧 일제사격이 온다.",
            "총성이 멎으면 사다리가 오르고, 거북 등 같은 수레가 성벽 밑을 파고든다.",
            "성주는 명했다. \"화승이 타들어가면 여장 뒤로 엎드려라. 수레 위에서는 돌을 굴려라.\"",
        },
        threat = "조총 일제사격이 성벽 위를 쓸고, 귀갑차가 성벽 밑을 파서 무너뜨린다.",
        counter = "조준 경고가 뜨면 엄폐, 사격이 끝나면 일어선다. 귀갑차 위에 분대를 세워 돌을 떨군다.",
        cues = new[] { "조총수 조준! 엄폐하라!", "귀갑차가 성벽 밑을 판다!", "귀갑차 파괴!" },
        win = "조총 소리가 그쳤다. 강가에는 부서진 수레와 화승만 남았다.",
        lose = "무너진 성벽 틈으로 왜군의 깃발이 넘어왔다.",
        cartX = new[] { -65f, -15f, 65f }, cartStart = new[] { 35f, 55f, 75f },
        spareLadders = 8,
        volley = new VolleyDef { range = 100f, dmg = 44f, period = 10f, aim = 2.5f, acc = .3f, wallCover = .55f, duckCover = .12f, start = 25f },
        army = new[]
        {
            new ArmyEntry(Cls.Archer, 7, 40, 20, -130, 130, 60, 0, CTag.Volley, 0, 2.5f),  // behind bamboo-bundle shields     // teppo ashigaru
            new ArmyEntry(Cls.Archer, 3, 40, 20, -100, 100, 45),                     // yumi
            new ArmyEntry(Cls.Ladder, 8, 20, 10, -105, 105, 30),
            new ArmyEntry(Cls.Spear, 2, 50, 12, -70, 70, 75, 0, CTag.Screen),         // yari screening the guns
            new ArmyEntry(Cls.Spear, 5, 50, 10, -90, 90, 15),                        // yari ashigaru
            new ArmyEntry(Cls.Sword, 6, 50, 10, -120, 120, 0),                       // samurai
            new ArmyEntry(Cls.Spear, 5, 50, 10, -90, 90, -20, 1),
            new ArmyEntry(Cls.Sword, 5, 50, 10, -120, 120, -35, 1),
            new ArmyEntry(Cls.Spear, 4, 50, 10, -90, 90, -50, 2),
            new ArmyEntry(Cls.Sword, 4, 50, 10, -120, 120, -65, 2),
            new ArmyEntry(Cls.Sword, 1, 40, 10, 0, 0, -80),
            new ArmyEntry(Cls.Commander, 1, 1, 1, 0, 0, -58),
        },
    };
}
