using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

// Chronicle.cs: the player's record. Official daily attempt (first finished battle of the day counts, like Wordle),
// play streak, the 365-day history calendar with gold/silver seals, catch-up tokens, and the share code
// that lets a friend see your result and play the very same siege with no server.
namespace GG.Chronicle
{
    public enum Seal : byte { None, Silver, Gold }   // Gold: held on the real anniversary. Silver: held on any other day.

    public class DailyResult
    {
        public int day; public bool held; public int lossPct, timeSec, cmdsAlive;
        public byte[] walls = new byte[5];   // per wall section at the end: 0 intact (>66%), 1 damaged, 2 breached
    }

    public enum RecordKind { Official, Practice, CatchUp, ClockBack }

    public class ChronicleState
    {
        public int lastOfficial = int.MinValue, streak, bestStreak, tokens, officialPlays, officialHeld;
        public readonly Dictionary<int, Seal> seals = new Dictionary<int, Seal>();   // by siege id
        public readonly HashSet<int> playedDays = new HashSet<int>();                 // official or catch-up
        public readonly Timeline timeline = new Timeline();
        public int campaignNext;                                                       // next siege id in "나의 세계사"
        public DailyResult lastResult;

        public const int MaxTokens = 3, TokenEvery = 7;

        public bool OfficialDone(int today) => playedDays.Contains(today);

        // Record a finished daily battle. 'today' is the device's local day number; 'r.day' is the siege day played.
        public RecordKind Record(DailyResult r, int today)
        {
            if (lastOfficial != int.MinValue && today < lastOfficial) return RecordKind.ClockBack;   // clock moved back: practice only
            var setup = Daily.For(r.day);
            if (r.day == today)
            {
                if (playedDays.Contains(today)) return RecordKind.Practice;
                streak = lastOfficial == today - 1 ? streak + 1 : 1;
                bestStreak = Math.Max(bestStreak, streak); lastOfficial = today; playedDays.Add(today);
                officialPlays++; if (r.held) officialHeld++;
                if (streak % TokenEvery == 0) tokens = Math.Min(MaxTokens, tokens + 1);
                Write(setup, r, setup.anniversary); lastResult = r;
                return RecordKind.Official;
            }
            if (r.day < today && !playedDays.Contains(r.day) && tokens > 0)
            {   // catch-up: a missed past day, played with a token. Counts for the calendar, not the streak, never gold.
                tokens--; playedDays.Add(r.day); Write(setup, r, false);
                return RecordKind.CatchUp;
            }
            return RecordKind.Practice;
        }

        void Write(SiegeSetup setup, DailyResult r, bool anniversary)
        {
            int id = setup.siege.id; timeline.Set(id, r.held);
            if (!r.held) return;
            var s = anniversary ? Seal.Gold : Seal.Silver;
            if (!seals.TryGetValue(id, out var old) || old < s) seals[id] = s;
        }

        // Campaign result ("나의 세계사", chronological).
        public void RecordCampaign(int siegeId, bool held)
        {
            timeline.Set(siegeId, held);
            if (held && (!seals.TryGetValue(siegeId, out var o) || o == Seal.None)) seals[siegeId] = Seal.Silver;
            campaignNext = Math.Max(campaignNext, siegeId + 1);
        }

        public int SealCount(Seal min) { int n = 0; foreach (var kv in seals) if (kv.Value >= min) n++; return n; }

        // ---- plain-text save (embed as one string field in GG.Meta's save) ----
        public string ToText()
        {
            var ci = CultureInfo.InvariantCulture; var b = new StringBuilder("ggchron=1\n");
            void P(string k, object v) => b.Append(k).Append('=').Append(Convert.ToString(v, ci)).Append('\n');
            P("last", lastOfficial); P("streak", streak); P("best", bestStreak); P("tokens", tokens); P("plays", officialPlays); P("held", officialHeld);
            P("camp", campaignNext); P("tl", timeline.Code());
            var sb = new StringBuilder(); foreach (var kv in seals) sb.Append(kv.Key).Append(':').Append((int)kv.Value).Append(',');
            P("seals", sb.ToString().TrimEnd(','));
            var days = new List<int>(playedDays); days.Sort(); P("days", string.Join(",", days));
            if (lastResult != null) P("lastres", ShareCode.Encode(lastResult));
            return b.ToString();
        }

        public static ChronicleState FromText(string text)
        {
            var st = new ChronicleState(); var ci = CultureInfo.InvariantCulture;
            foreach (var raw in text.Split('\n'))
            {
                int eq = raw.IndexOf('='); if (eq <= 0) continue;
                string k = raw.Substring(0, eq).Trim(), v = raw.Substring(eq + 1).Trim();
                switch (k)
                {
                    case "last": st.lastOfficial = int.Parse(v, ci); break;
                    case "streak": st.streak = int.Parse(v, ci); break;
                    case "best": st.bestStreak = int.Parse(v, ci); break;
                    case "tokens": st.tokens = int.Parse(v, ci); break;
                    case "plays": st.officialPlays = int.Parse(v, ci); break;
                    case "held": st.officialHeld = int.Parse(v, ci); break;
                    case "camp": st.campaignNext = int.Parse(v, ci); break;
                    case "tl": st.timeline.LoadCode(v); break;
                    case "seals": foreach (var p in v.Split(',')) { var kv = p.Split(':'); if (kv.Length == 2) st.seals[int.Parse(kv[0], ci)] = (Seal)int.Parse(kv[1], ci); } break;
                    case "days": foreach (var p in v.Split(',')) if (p.Length > 0) st.playedDays.Add(int.Parse(p, ci)); break;
                    case "lastres": st.lastResult = ShareCode.Decode(v); break;
                }
            }
            return st;
        }
    }

    // 12-character share code "XXXX-XXXX-XXXX" (Crockford base32): 44 bits of result + 16-bit check.
    // Not security (the game is offline); it stops typos and casual edits, and carries the day so a friend's
    // phone rebuilds the exact same siege from the date alone.
    public static class ShareCode
    {
        const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

        public static string Encode(DailyResult r)
        {
            ulong p = 0; int bit = 0;
            void Put(int v, int bits) { p |= ((ulong)(uint)v & ((1UL << bits) - 1)) << bit; bit += bits; }
            Put(r.day, 16); Put(r.held ? 1 : 0, 1); Put(Clamp(r.lossPct, 0, 100), 7); Put(Clamp(r.timeSec / 4, 0, 255), 8);
            for (int k = 0; k < 5; k++) Put(Math.Min((int)r.walls[k], 3), 2);
            Put(Clamp(r.cmdsAlive, 0, 3), 2);   // 44 bits
            p |= (ulong)Check(p) << 44;
            var c = new char[12]; for (int k = 0; k < 12; k++) { c[k] = Alphabet[(int)(p & 31)]; p >>= 5; }
            var s = new string(c); return s.Substring(0, 4) + "-" + s.Substring(4, 4) + "-" + s.Substring(8, 4);
        }

        public static DailyResult Decode(string code)
        {
            if (code == null) return null;
            var s = code.ToUpperInvariant().Replace("-", "").Replace(" ", "").Replace('O', '0').Replace('I', '1').Replace('L', '1');
            if (s.Length != 12) return null;
            ulong p = 0;
            for (int k = 11; k >= 0; k--) { int v = Alphabet.IndexOf(s[k]); if (v < 0) return null; p = (p << 5) | (uint)v; }
            ulong payload = p & ((1UL << 44) - 1);
            if ((p >> 44) != Check(payload)) return null;
            int bit = 0; int Get(int bits) { int v = (int)((payload >> bit) & ((1UL << bits) - 1)); bit += bits; return v; }
            var r = new DailyResult { day = Get(16), held = Get(1) == 1, lossPct = Get(7), timeSec = Get(8) * 4 };
            for (int k = 0; k < 5; k++) r.walls[k] = (byte)Get(2);
            r.cmdsAlive = Get(2);
            if (r.lossPct > 100) return null;
            return r;
        }

        static uint Check(ulong payload) => Hash.Mix((uint)payload, Hash.Mix((uint)(payload >> 32), 0xC0DEu)) & 0xFFFFu;
        static int Clamp(int v, int a, int b) => v < a ? a : v > b ? b : v;

        static readonly string[] WallIcon = { "🟩", "🟨", "🟥", "⬛" };

        // Spoiler-free share text (the result, not how to win).
        public static string ShareText(DailyResult r, ChronicleState st)
        {
            var setup = Daily.For(r.day); var s = setup.siege; var b = new StringBuilder();
            b.Append($"GG 오늘의 공성 #{r.day + 1} · {s.Title}\n");
            b.Append($"역사: {(s.histFell ? "함락" : "사수")} → 나: {(r.held ? "사수" : "함락")}{(r.held && s.histFell ? " ✨역사를 바꿈" : "")}{(setup.anniversary ? " ★그날" : "")}\n");
            for (int k = 0; k < 5; k++) b.Append(WallIcon[Math.Min((int)r.walls[k], 3)]);
            b.Append($"  {r.timeSec / 60}:{r.timeSec % 60:00} · 손실 {r.lossPct}% · 지휘관 {r.cmdsAlive}/3\n");
            if (st != null) b.Append($"🔥 {st.streak}일 연속 · 바꾼 역사 {st.timeline.Divergences}\n");
            b.Append($"도전 코드 {Encode(r)}");
            return b.ToString();
        }
    }
}
