using System;
using System.Collections.Generic;

// Timeline.cs: "나의 세계사". Every siege you hold or lose is written into your own history.
// An attacker's momentum (기세) at a siege is derived ONLY from your results at earlier sieges against that power,
// plus a few turning points (key links). Nothing is stored except the outcomes, so it can never drift.
namespace GG.Chronicle
{
    public enum Outcome : byte { None, Held, Fell }

    public class KeyLink
    {
        public int siege; public Outcome when; public Faction f; public float delta; public string line;
    }

    public class Timeline
    {
        public readonly Outcome[] res = new Outcome[Sieges.All.Length];

        public const float PerResult = 0.04f, MinMomentum = 0.75f, MaxMomentum = 1.35f;

        static int Id(string name) { foreach (var s in Sieges.All) if (s.name == name) return s.id; throw new ArgumentException(name); }

        // Turning points (game fiction, shown as "당신의 역사"). 'when' is the outcome that differs from real history.
        public static readonly KeyLink[] Links =
        {
            new KeyLink { siege = Id("로마 약탈"), when = Outcome.Held, f = Faction.Goths, delta = -.10f, line = "로마가 버텼다. 서로마의 몰락이 늦어진다." },
            new KeyLink { siege = Id("예루살렘 공성"), when = Outcome.Held, f = Faction.Crusaders, delta = -.15f, line = "예루살렘이 버텼다. 십자군 왕국이 세워지지 않는다. 이후 십자군의 기세가 꺾인다." },
            new KeyLink { siege = Id("콘스탄티노플 약탈 (1204)"), when = Outcome.Held, f = Faction.Ottomans, delta = -.05f, line = "약탈당하지 않은 비잔티움이 더 오래 강성하다. 훗날 오스만의 진격이 더뎌진다." },
            new KeyLink { siege = Id("바그다드 공성"), when = Outcome.Held, f = Faction.Mongols, delta = -.08f, line = "바그다드가 버텼다. 지혜의 집이 불타지 않았다." },
            new KeyLink { siege = Id("조어성 전투"), when = Outcome.Fell, f = Faction.Mongols, delta = .12f, line = "조어성이 무너지고 몽케 칸이 살아남았다. 몽골의 정복이 빨라진다." },
            new KeyLink { siege = Id("오를레앙 공성"), when = Outcome.Fell, f = Faction.English, delta = .12f, line = "오를레앙이 무너졌다. 백년전쟁이 잉글랜드 쪽으로 기운다." },
            new KeyLink { siege = Id("콘스탄티노플 함락"), when = Outcome.Held, f = Faction.Ottomans, delta = -.15f, line = "1453년 5월 29일, 천 년의 성벽이 버텼다. 오스만의 서진이 꺾인다." },
            new KeyLink { siege = Id("테노치티틀란 함락"), when = Outcome.Held, f = Faction.Spanish, delta = -.10f, line = "테노치티틀란이 버텼다. 아즈텍의 수도가 살아남는다." },
            new KeyLink { siege = Id("빈 공성 (1529)"), when = Outcome.Fell, f = Faction.Ottomans, delta = .12f, line = "빈이 무너졌다. 오스만군이 중부 유럽 깊숙이 들어온다." },
            new KeyLink { siege = Id("몰타 대공성"), when = Outcome.Fell, f = Faction.Ottomans, delta = .08f, line = "몰타가 무너졌다. 지중해가 오스만의 바다가 된다." },
            new KeyLink { siege = Id("부산진성 전투"), when = Outcome.Held, f = Faction.Japanese, delta = -.08f, line = "부산진이 버텼다. 왜군의 상륙이 늦어져 조선이 대비할 시간을 번다." },
            new KeyLink { siege = Id("동래성 전투"), when = Outcome.Held, f = Faction.Japanese, delta = -.08f, line = "동래가 버텼다. 한양으로 가는 길이 막힌다." },
            new KeyLink { siege = Id("진주성 2차 전투"), when = Outcome.Held, f = Faction.Japanese, delta = -.05f, line = "진주가 두 번 버텼다. 호남이 끝까지 지켜진다." },
            new KeyLink { siege = Id("남한산성 항전"), when = Outcome.Held, f = Faction.Qing, delta = -.10f, line = "남한산성이 버텼다. 삼전도의 항복은 없었다." },
        };

        public void Set(int siege, bool held) => res[siege] = held ? Outcome.Held : Outcome.Fell;

        public bool Diverged(int siege) => res[siege] != Outcome.None && (res[siege] == Outcome.Fell) != Sieges.All[siege].histFell;

        public int Divergences { get { int n = 0; for (int k = 0; k < res.Length; k++) if (Diverged(k)) n++; return n; } }
        public int Played { get { int n = 0; foreach (var r in res) if (r != Outcome.None) n++; return n; } }

        // Attacker momentum at siege 'beforeSiege' (chronological index), from your results at earlier sieges only.
        public float Momentum(Faction f, int beforeSiege)
        {
            float m = 1f;
            for (int k = 0; k < Math.Min(beforeSiege, res.Length); k++)
            {
                if (res[k] == Outcome.None) continue;
                if (Sieges.All[k].att == f) m += res[k] == Outcome.Held ? -PerResult : PerResult;
            }
            foreach (var l in Links) if (l.f == f && l.siege < beforeSiege && res[l.siege] == l.when) m += l.delta;
            return Math.Max(MinMomentum, Math.Min(MaxMomentum, m));
        }

        // Your history, in order: one line per siege that went differently from real history, plus turning points.
        public List<string> Story()
        {
            var lines = new List<string>();
            for (int k = 0; k < res.Length; k++)
            {
                if (!Diverged(k)) continue;
                bool linked = false;
                foreach (var l in Links) if (l.siege == k && res[k] == l.when) { lines.Add($"{Sieges.All[k].YearText}  {l.line}"); linked = true; }
                if (!linked) lines.Add($"{Sieges.All[k].YearText}  {Sieges.FlipLine(Sieges.All[k])}");
            }
            return lines;
        }

        // Compact fingerprint of a timeline (one char per siege: . unplayed, H held, F fell).
        public string Code() { var c = new char[res.Length]; for (int k = 0; k < res.Length; k++) c[k] = res[k] == Outcome.None ? '.' : res[k] == Outcome.Held ? 'H' : 'F'; return new string(c); }
        public void LoadCode(string code) { for (int k = 0; k < res.Length && k < code.Length; k++) res[k] = code[k] == 'H' ? Outcome.Held : code[k] == 'F' ? Outcome.Fell : Outcome.None; }
    }
}
