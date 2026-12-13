using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GG.Meta
{
    public class Stats { public int Battles, Threats, Saves; }

    /// <summary>
    /// Everything the game must remember. Serialised as plain "key=value" lines (no reflection, no JSON package),
    /// so it works the same in the editor, on Android and in the test runner, and old saves can be migrated by key.
    /// </summary>
    public class SaveData
    {
        public const int CurrentVersion = 1;
        public int Version = CurrentVersion;
        public CastleState Castle = new CastleState();
        public Rng Rng;
        public PendingThreat Pending;
        public int QuietStreak;
        public ThreatKind LastThreat;
        public HashSet<string> Owned = new HashSet<string>();   // entitlement cache (store is the source of truth)
        public string PendingPurchase = "";
        public string Banner = "", CastleSkin = "";             // selected cosmetics
        public Stats Stats = new Stats();
        public long SavedAtUnix;

        public static SaveData NewGame(ulong seed)
        {
            if (seed == 0) seed = (ulong)DateTime.UtcNow.Ticks;
            return new SaveData { Rng = new Rng(seed) };
        }

        // ---------- text form ----------
        static string I(long v) { return v.ToString(CultureInfo.InvariantCulture); }
        static string F(float v) { return v.ToString("R", CultureInfo.InvariantCulture); }

        public string ToText()
        {
            var c = Castle;
            var sb = new StringBuilder();
            Action<string, string> w = (k, v) => sb.Append(k).Append('=').Append(Escape(v)).Append('\n');
            w("version", I(Version));
            w("savedAt", I(SavedAtUnix));
            w("chapter", I(c.Chapter)); w("battlesWon", I(c.BattlesWon));
            w("population", I(c.Population)); w("troops", I(c.Troops)); w("wounded", I(c.Wounded));
            w("food", I(c.Food)); w("gold", I(c.Gold)); w("morale", I(c.Morale)); w("unrest", I(c.Unrest)); w("wall", I(c.Wall));
            w("mit", string.Join(",", I(c.Mit.Infirmary), I(c.Mit.Cistern), I(c.Mit.Masonry), I(c.Mit.Granary), I(c.Mit.Watch)));
            w("next", string.Join(",", F(c.Next.GateHpMul), F(c.Next.HornCavalryMul), F(c.Next.ArcherAmmoMul)));
            var conds = new List<string>();
            foreach (var x in c.Conditions) conds.Add(I((int)x.Kind) + ":" + I(x.Severity) + ":" + I(x.BattlesLeft));
            w("conditions", string.Join(",", conds.ToArray()));
            w("rng", Rng.State.ToString(CultureInfo.InvariantCulture));
            w("pending", I((int)Pending.Kind) + ":" + I(Pending.Severity) + ":" + Pending.OutcomeSeed.ToString(CultureInfo.InvariantCulture));
            w("quiet", I(QuietStreak)); w("lastThreat", I((int)LastThreat));
            var owned = new List<string>(Owned); owned.Sort(StringComparer.Ordinal);
            w("owned", string.Join(",", owned.ToArray()));
            w("pendingPurchase", PendingPurchase);
            w("banner", Banner); w("castleSkin", CastleSkin);
            w("stats", string.Join(",", I(Stats.Battles), I(Stats.Threats), I(Stats.Saves)));
            return sb.ToString();
        }

        /// <summary>Parses text written by any version up to <see cref="CurrentVersion"/>. Throws FormatException on anything malformed.</summary>
        public static SaveData FromText(string text)
        {
            var kv = new Dictionary<string, string>();
            foreach (var raw in text.Split('\n'))
            {
                if (raw.Length == 0) continue;
                int eq = raw.IndexOf('=');
                if (eq <= 0) throw new FormatException("bad line");
                kv[raw.Substring(0, eq)] = Unescape(raw.Substring(eq + 1));
            }
            Func<string, string> g = k => { string v; return kv.TryGetValue(k, out v) ? v : null; };
            int version = PInt(g("version") ?? "0");
            if (version < 1) throw new FormatException("no version");
            if (version > CurrentVersion) throw new NewerSaveException(version);
            Migrate(kv, version);

            var d = new SaveData();
            var c = d.Castle;
            d.SavedAtUnix = PLong(g("savedAt") ?? "0");
            c.Chapter = PInt(g("chapter")); c.BattlesWon = PInt(g("battlesWon"));
            c.Population = PInt(g("population")); c.Troops = PInt(g("troops")); c.Wounded = PInt(g("wounded"));
            c.Food = PInt(g("food")); c.Gold = PInt(g("gold")); c.Morale = PInt(g("morale")); c.Unrest = PInt(g("unrest")); c.Wall = PInt(g("wall"));
            var m = Ints(g("mit"), 5);
            c.Mit = new Mitigation { Infirmary = m[0], Cistern = m[1], Masonry = m[2], Granary = m[3], Watch = m[4] };
            var n = (g("next") ?? "1,1,1").Split(',');
            if (n.Length != 3) throw new FormatException("next");
            c.Next = new NextBattle { GateHpMul = PF(n[0]), HornCavalryMul = PF(n[1]), ArcherAmmoMul = PF(n[2]) };
            c.Conditions.Clear();
            foreach (var part in Split(g("conditions")))
            {
                var q = part.Split(':');
                if (q.Length != 3) throw new FormatException("condition");
                c.Conditions.Add(new Condition { Kind = Kind(q[0]), Severity = PInt(q[1]), BattlesLeft = PInt(q[2]) });
            }
            d.Rng = new Rng { State = ulong.Parse(g("rng") ?? "1", NumberStyles.None, CultureInfo.InvariantCulture) };
            var p = (g("pending") ?? "0:0:0").Split(':');
            if (p.Length != 3) throw new FormatException("pending");
            d.Pending = new PendingThreat { Kind = Kind(p[0]), Severity = PInt(p[1]), OutcomeSeed = ulong.Parse(p[2], NumberStyles.None, CultureInfo.InvariantCulture) };
            d.QuietStreak = PInt(g("quiet") ?? "0"); d.LastThreat = Kind(g("lastThreat") ?? "0");
            foreach (var id in Split(g("owned"))) d.Owned.Add(id);
            d.PendingPurchase = g("pendingPurchase") ?? "";
            d.Banner = g("banner") ?? ""; d.CastleSkin = g("castleSkin") ?? "";
            var st = Ints(g("stats") ?? "0,0,0", 3);
            d.Stats = new Stats { Battles = st[0], Threats = st[1], Saves = st[2] };
            c.Clamp();
            return d;
        }

        /// <summary>Upgrades older key sets in place. Add a step here whenever CurrentVersion goes up.</summary>
        static void Migrate(Dictionary<string, string> kv, int from)
        {
            // v1 is the first version; example for the future:
            // if (from < 2) { kv["newKey"] = "default"; }
        }

        static ThreatKind Kind(string s)
        {
            int k = PInt(s);
            if (k < 0 || k > (int)ThreatKind.Revolt) throw new FormatException("threat kind");
            return (ThreatKind)k;
        }
        static IEnumerable<string> Split(string s) { return string.IsNullOrEmpty(s) ? new string[0] : s.Split(','); }
        static int[] Ints(string s, int n)
        {
            var parts = (s ?? "").Split(',');
            if (parts.Length != n) throw new FormatException("expected " + n + " numbers");
            var r = new int[n]; for (int i = 0; i < n; i++) r[i] = PInt(parts[i]); return r;
        }
        static int PInt(string s)
        {
            if (s == null) throw new FormatException("missing key");
            return int.Parse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }
        static long PLong(string s) { return long.Parse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture); }
        static float PF(string s)
        {
            float f = float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (float.IsNaN(f) || f < 0f || f > 4f) throw new FormatException("multiplier");
            return f;
        }
        static string Escape(string v) { return v.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\r", "\\r"); }
        static string Unescape(string v)
        {
            var sb = new StringBuilder(v.Length);
            for (int i = 0; i < v.Length; i++)
            {
                if (v[i] != '\\' || i + 1 >= v.Length) { sb.Append(v[i]); continue; }
                char n = v[++i];
                sb.Append(n == 'n' ? '\n' : n == 'r' ? '\r' : n);
            }
            return sb.ToString();
        }
    }

    public class NewerSaveException : FormatException
    {
        public readonly int Version;
        public NewerSaveException(int v) : base("save written by a newer version " + v) { Version = v; }
    }
}
