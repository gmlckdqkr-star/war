using System;
using System.Collections.Generic;

// Daily.cs: "오늘의 공성". The siege of the day comes ONLY from the local calendar date, so every player on the
// same date gets the same siege, the same twists and the same strength, with no server (Wordle-style).
// It is the real siege whose anniversary is today when there is one, otherwise a siege from the same season.
// Difficulty rises through the week (월 쉬움 → 일 대공성).
namespace GG.Chronicle
{
    public enum Mod : byte { Rain, Fog, NightAssault, Feint, SecondWave, NoOil, NoCrossbow, SpearShort, Militia, DoubleSappers, DoubleRam }

    public class SiegeSetup
    {
        public int day = -1;          // daily: day number; campaign: -1
        public Siege siege; public uint seed; public float strength; public bool anniversary; public int weekday;   // 0 = Sunday
        public List<Mod> mods = new List<Mod>();
        public bool Has(Mod m) => mods.Contains(m);
    }

    public static class Hash
    {
        // splitmix32-style integer hash: stable across platforms and runtimes (never use string.GetHashCode for this).
        public static uint Mix(uint x) { x += 0x9E3779B9u; x ^= x >> 16; x *= 0x85EBCA6Bu; x ^= x >> 13; x *= 0xC2B2AE35u; x ^= x >> 16; return x; }
        public static uint Mix(uint a, uint b) => Mix(a ^ Mix(b + 0x632BE5ABu));
    }

    public static class Daily
    {
        public static readonly DateTime Epoch = new DateTime(2024, 1, 1);   // a Monday; day 0
        public const uint Salt = 0x47474331u;                                 // "GGC1": changing it reshuffles every day, so never change it after release

        public static int DayNo(DateTime local) => (int)Math.Floor((local.Date - Epoch).TotalDays);
        public static DateTime DateOf(int day) => Epoch.AddDays(day);

        public static readonly string[] WeekdayName = { "일", "월", "화", "수", "목", "금", "토" };
        // Strength by weekday (Sunday = index 0 is the hardest, "주말 대공성").
        // Tuned with unity/ChronicleTests (CAL=1): the reference player wins ~95% on Monday and ~55-65% on Sunday.
        public static readonly float[] WeekdayStrength = { 0.93f, 0.68f, 0.72f, 0.77f, 0.82f, 0.86f, 0.90f };
        public const float CampaignBase = 0.78f, MinDaily = 0.66f;   // below ~0.66 an idle garrison can win; never allowed
        // Historical size matters, but only half as much as the weekday, so a famous siege is never hopeless.
        public static float Scale(Siege s) => 1f + (s.scale - 1f) * .5f;
        // Campaign gets harder through the ages (the garrison gains veterans along the way): x0.90 at the first siege, x1.25 at the last.
        public static float EraRamp(int siegeId) => .90f + .35f * siegeId / Math.Max(1, Sieges.All.Length - 1);
        static readonly int[] WeekdayMods = { 2, 1, 1, 1, 1, 2, 2 };

        public static readonly string[] ModName = { "비", "안개", "야습", "양동", "끈질긴 적장", "기름 부족", "노대 출정", "창병 결원", "의병 합류", "땅굴", "거대 충차" };
        public static readonly string[] ModText =
        {
            "적 궁수·조총이 젖어 60%만 쏜다",
            "정찰 보고에 30초 뒤에 오는 부대가 보이지 않는다",
            "적이 30% 빨리 닥치고 첫 공격이 15% 더 많다",
            "보고된 주력이 반대편 성벽으로 돌아 늦게 온다. 보고 위치엔 미끼 궁수만 있다",
            "2분 30초 뒤 첫 공격의 60%가 다시 몰려온다",
            "끓는 기름조가 없다",
            "석궁 부대가 다른 성으로 떠났다",
            "창대 하나가 절반 인원이다",
            "의병 창병 30명이 합류한다",
            "적 파쇄병(땅굴)이 두 배다",
            "성문에 공성추가 한 대 더 온다",
        };

        static int Circ(int a, int b) { int d = Math.Abs(a - b) % 365; return Math.Min(d, 365 - d); }

        // Sieges whose key date falls on this calendar day.
        public static List<int> Anniversaries(int day)
        {
            var dt = DateOf(day); int doy = Sieges.DayOfYear(dt.Month, dt.Day); var r = new List<int>();
            foreach (var s in Sieges.All) if (Sieges.DayOfYear(s) == doy) r.Add(s.id);
            return r;
        }

        // Season candidates: sieges whose key date is within 15 days of today (at least the 3 nearest).
        public static List<int> Candidates(int day)
        {
            var dt = DateOf(day); int doy = Sieges.DayOfYear(dt.Month, dt.Day);
            var r = new List<int>(); foreach (var s in Sieges.All) if (Circ(Sieges.DayOfYear(s), doy) <= 15) r.Add(s.id);
            if (r.Count < 3)
            {
                var ids = new List<int>(); foreach (var s in Sieges.All) ids.Add(s.id);
                ids.Sort((a, b) => Circ(Sieges.DayOfYear(Sieges.All[a]), doy).CompareTo(Circ(Sieges.DayOfYear(Sieges.All[b]), doy)));
                r = ids.GetRange(0, 3);
            }
            return r;
        }

        // Defined as one chain from day 0 (the epoch), so "never the same siege two days running" holds for every day.
        // Results are cached; the first call walks the chain once (a few thousand cheap steps).
        static readonly Dictionary<int, int> cache = new Dictionary<int, int>();
        static int cachedTo = -1;

        public static int PickSiege(int day)
        {
            if (day <= 0) return Step(day, -1);
            lock (cache)
            {
                if (day <= cachedTo) return cache[day];
                int prev = cachedTo < 0 ? Step(0, -1) : cache[cachedTo];
                if (cachedTo < 0) { cache[0] = prev; cachedTo = 0; }
                for (int d = cachedTo + 1; d <= day; d++) { prev = Step(d, prev); cache[d] = prev; }
                cachedTo = day; return prev;
            }
        }

        static int Step(int day, int yesterday)
        {
            uint h = Hash.Mix((uint)day, Salt);
            var ann = Anniversaries(day); if (ann.Count > 0) return ann[(int)(h % (uint)ann.Count)];
            // never yesterday's siege, never tomorrow's anniversary (it stays fresh); keep at least 2 choices
            var skip = Anniversaries(day + 1); skip.Add(yesterday);
            var c = Candidates(day); c.RemoveAll(skip.Contains);
            if (c.Count < 2)
            {
                var dt = DateOf(day); int doy = Sieges.DayOfYear(dt.Month, dt.Day);
                var ids = new List<int>(); foreach (var s in Sieges.All) if (!skip.Contains(s.id) && !c.Contains(s.id)) ids.Add(s.id);
                ids.Sort((x, y) => Circ(Sieges.DayOfYear(Sieges.All[x]), doy).CompareTo(Circ(Sieges.DayOfYear(Sieges.All[y]), doy)));
                for (int k = 0; c.Count < 2 && k < ids.Count; k++) c.Add(ids[k]);
            }
            return c[(int)(h % (uint)c.Count)];
        }

        public static SiegeSetup For(int day)
        {
            var s = Sieges.All[PickSiege(day)]; int wd = (int)DateOf(day).DayOfWeek;
            var st = new SiegeSetup { day = day, siege = s, seed = Hash.Mix((uint)day, Salt ^ 0xD1CEu), weekday = wd, anniversary = Anniversaries(day).Contains(s.id) };
            st.strength = Math.Max(MinDaily, Scale(s) * WeekdayStrength[wd]);
            PickMods(st, WeekdayMods[wd], Hash.Mix(st.seed, 0x30Du));
            return st;
        }

        // Campaign ("나의 세계사") setup: chronological, strength follows the attacker's momentum in YOUR timeline.
        public static SiegeSetup Campaign(int siegeId, Timeline tl, uint runSeed)
        {
            var s = Sieges.All[siegeId];
            var st = new SiegeSetup { siege = s, seed = Hash.Mix((uint)siegeId + 1u, runSeed), weekday = 3 };
            st.strength = CampaignBase * Scale(s) * EraRamp(siegeId) * tl.Momentum(s.att, siegeId);
            PickMods(st, 1, Hash.Mix(st.seed, 0xCA3Bu));
            return st;
        }

        static bool Fits(Mod m, Doctrine d) => m switch
        {
            Mod.DoubleSappers => d == Doctrine.Engineer || d == Doctrine.Gunpowder || d == Doctrine.Horde,
            Mod.DoubleRam => d != Doctrine.Gunpowder,
            Mod.Rain => d == Doctrine.Horde || d == Doctrine.Gunpowder || d == Doctrine.Engineer,
            _ => true,
        };

        static void PickMods(SiegeSetup st, int count, uint h)
        {
            var pool = new List<Mod>();
            for (int m = 0; m < ModName.Length; m++) if (Fits((Mod)m, st.siege.doc)) pool.Add((Mod)m);
            // Mondays always bring help (의병) or bad weather for the enemy; the hard days never do.
            if (st.day >= 0 && st.weekday == 1) { st.mods.Add(h % 2 == 0 ? Mod.Militia : (Fits(Mod.Rain, st.siege.doc) ? Mod.Rain : Mod.Militia)); return; }
            if (st.weekday == 0 || st.weekday >= 5) pool.Remove(Mod.Militia);
            bool squadMod = false;   // at most one "our army is short" twist per day
            while (st.mods.Count < count && pool.Count > 0)
            {
                h = Hash.Mix(h, (uint)st.mods.Count + 7u);
                var m = pool[(int)(h % (uint)pool.Count)]; pool.Remove(m);
                bool isSquad = m == Mod.NoOil || m == Mod.NoCrossbow || m == Mod.SpearShort;
                if (isSquad && squadMod) continue;
                if ((m == Mod.Fog && st.mods.Contains(Mod.Feint)) || (m == Mod.Feint && st.mods.Contains(Mod.Fog))) continue;   // one deception per day
                squadMod |= isSquad; st.mods.Add(m);
            }
        }

        public static string Describe(SiegeSetup st)
        {
            var s = st.siege; var b = new System.Text.StringBuilder();
            if (st.day >= 0)
            {
                var dt = DateOf(st.day);
                b.Append($"{dt.Month}월 {dt.Day}일 ({WeekdayName[st.weekday]}) 오늘의 공성 #{st.day + 1}\n");
                if (st.anniversary) b.Append($"★ 오늘은 {s.YearText}년 바로 그날입니다.\n");
            }
            b.Append($"{s.Title} · {s.place}\n공격군: {Sieges.FactionName[(int)s.att]} ({Sieges.DoctrineName[(int)s.doc]}) · 전력 {st.strength * 100:0}%\n");
            b.Append($"실제 역사: {(s.histFell ? "함락" : "사수")} — {s.note}\n");
            foreach (var m in st.mods) b.Append($"· {ModName[(int)m]}: {ModText[(int)m]}\n");
            return b.ToString();
        }
    }
}
