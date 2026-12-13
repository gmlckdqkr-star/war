// Deterministic RNG whose whole state is one ulong, so it can be saved and a restart never rerolls an outcome.
namespace GG.Meta
{
    public struct Rng
    {
        public ulong State;
        public Rng(ulong seed) { State = seed == 0 ? 0x9E3779B97F4A7C15UL : seed; }

        // SplitMix64
        public ulong NextU64()
        {
            ulong z = (State += 0x9E3779B97F4A7C15UL);
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>Uniform in [0,1).</summary>
        public double Next01() { return (NextU64() >> 11) * (1.0 / 9007199254740992.0); }

        /// <summary>Uniform int in [lo, hi).</summary>
        public int Range(int lo, int hi) { return hi <= lo ? lo : lo + (int)(NextU64() % (ulong)(hi - lo)); }

        public bool Chance(double p) { return Next01() < p; }
    }
}
