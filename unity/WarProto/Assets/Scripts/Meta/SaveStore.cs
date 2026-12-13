using System;
using System.IO;
using System.Text;

namespace GG.Meta
{
    /// <summary>File operations, swappable so tests can "pull the plug" between any two steps.</summary>
    public interface IFileOps
    {
        bool Exists(string path);
        byte[] Read(string path);
        void WriteDurable(string path, byte[] bytes);   // write + flush to disk
        void Copy(string src, string dst);              // overwrite
        void Delete(string path);
        void Move(string src, string dst);               // dst must not exist
    }

    public class RealFileOps : IFileOps
    {
        public bool Exists(string p) { return File.Exists(p); }
        public byte[] Read(string p) { return File.ReadAllBytes(p); }
        public void WriteDurable(string p, byte[] b)
        {
            using (var fs = new FileStream(p, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(b, 0, b.Length);
                fs.Flush(true);
            }
        }
        public void Copy(string s, string d) { File.Copy(s, d, true); }
        public void Delete(string p) { if (File.Exists(p)) File.Delete(p); }
        public void Move(string s, string d) { File.Move(s, d); }
    }

    public enum LoadSource { Main, Temp, Backup1, Backup2, NewGame, ResetAfterCorruption, NewerVersion }

    /// <summary>
    /// Crash-safe local save with no server. Every save gets a rising sequence number and a CRC-32.
    /// Write order: new file → rotate backups → swap in. A crash at any step leaves at least one valid copy,
    /// and loading picks the valid copy with the highest sequence number.
    /// </summary>
    public class SaveStore
    {
        const string Magic = "GGSAVE";
        const int Format = 1;
        public const string ExportPrefix = "GG1.";

        readonly IFileOps fs;
        readonly string main, tmp, bak1, bak2, corrupt;
        long seq;
        bool readOnly;

        public LoadSource LastLoad { get; private set; }
        public string LastError { get; private set; }

        public SaveStore(string directory, IFileOps ops = null)
        {
            fs = ops ?? new RealFileOps();
            if (ops == null) Directory.CreateDirectory(directory);
            main = Path.Combine(directory, "save.dat");
            tmp = Path.Combine(directory, "save.tmp");
            bak1 = Path.Combine(directory, "save.bak1");
            bak2 = Path.Combine(directory, "save.bak2");
            corrupt = Path.Combine(directory, "save.corrupt");
        }

        // ---------- envelope ----------
        static string Wrap(string body, long seq)
        {
            uint crc = Crc32.Of(Encoding.UTF8.GetBytes(body));
            return Magic + " " + Format + " " + seq + " " + crc.ToString("x8") + "\n" + body;
        }

        /// <summary>Returns the body if the envelope is intact, else null.</summary>
        static string Unwrap(string text, out long seq)
        {
            seq = -1;
            int nl = text.IndexOf('\n');
            if (nl < 0) return null;
            var head = text.Substring(0, nl).Split(' ');
            if (head.Length != 4 || head[0] != Magic || head[1] != Format.ToString()) return null;
            long s; uint crc;
            if (!long.TryParse(head[2], out s)) return null;
            if (!uint.TryParse(head[3], System.Globalization.NumberStyles.HexNumber, null, out crc)) return null;
            string body = text.Substring(nl + 1);
            if (Crc32.Of(Encoding.UTF8.GetBytes(body)) != crc) return null;
            seq = s;
            return body;
        }

        // ---------- load ----------
        public SaveData Load(ulong newGameSeed = 0)
        {
            SaveData best = null; long bestSeq = -1; LoadSource bestSrc = LoadSource.NewGame;
            bool anyFile = false, newer = false;
            Try(main, LoadSource.Main, ref best, ref bestSeq, ref bestSrc, ref anyFile, ref newer);
            Try(tmp, LoadSource.Temp, ref best, ref bestSeq, ref bestSrc, ref anyFile, ref newer);
            Try(bak1, LoadSource.Backup1, ref best, ref bestSeq, ref bestSrc, ref anyFile, ref newer);
            Try(bak2, LoadSource.Backup2, ref best, ref bestSeq, ref bestSrc, ref anyFile, ref newer);

            if (newer)
            {
                // A newer app wrote this save (e.g. the player downgraded). Never overwrite it.
                readOnly = true;
                LastLoad = LoadSource.NewerVersion;
                return SaveData.NewGame(newGameSeed);
            }
            if (best != null)
            {
                seq = bestSeq;
                LastLoad = bestSrc;
                if (bestSrc == LoadSource.Temp) Promote();
                return best;
            }
            if (anyFile && fs.Exists(main))
            {
                try { fs.Copy(main, corrupt); } catch (Exception e) { LastError = e.Message; }
            }
            LastLoad = anyFile ? LoadSource.ResetAfterCorruption : LoadSource.NewGame;
            seq = 0;
            return SaveData.NewGame(newGameSeed);
        }

        /// <summary>A crash between steps 3 and 4 of <see cref="Save"/> left the newest copy in save.tmp: finish the swap.</summary>
        void Promote()
        {
            try
            {
                if (fs.Exists(main)) { fs.Copy(main, bak1); fs.Delete(main); }
                fs.Move(tmp, main);
            }
            catch (Exception e) { LastError = e.Message; }
        }

        void Try(string path, LoadSource src, ref SaveData best, ref long bestSeq, ref LoadSource bestSrc, ref bool anyFile, ref bool newer)
        {
            try
            {
                if (!fs.Exists(path)) return;
                anyFile = true;
                long s;
                string body = Unwrap(Encoding.UTF8.GetString(fs.Read(path)), out s);
                if (body == null || s <= bestSeq) return;
                var d = SaveData.FromText(body);
                best = d; bestSeq = s; bestSrc = src;
            }
            catch (NewerSaveException) { newer = true; }
            catch (Exception e) { LastError = path + ": " + e.Message; }
        }

        // ---------- save ----------
        /// <summary>Writes a checkpoint. Returns false (and keeps the game running) if the disk refuses.</summary>
        public bool Save(SaveData d)
        {
            if (readOnly) { LastError = "save is from a newer version; not overwriting"; return false; }
            try
            {
                d.SavedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                d.Stats.Saves++;
                long next = seq + 1;
                var bytes = Encoding.UTF8.GetBytes(Wrap(d.ToText(), next));
                fs.WriteDurable(tmp, bytes);                        // 1. new copy on disk (old main untouched)
                if (fs.Exists(bak1)) fs.Copy(bak1, bak2);           // 2. rotate backups
                if (fs.Exists(main)) { fs.Copy(main, bak1); fs.Delete(main); }  // 3. old main becomes backup
                fs.Move(tmp, main);                                 // 4. swap in
                seq = next;
                return true;
            }
            catch (Exception e)
            {
                d.Stats.Saves--;
                LastError = e.Message;
                return false;
            }
        }

        // ---------- move between phones without a server ----------
        public static string Export(SaveData d)
        {
            var bytes = Encoding.UTF8.GetBytes(Wrap(d.ToText(), 0));
            return ExportPrefix + Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        /// <summary>Returns null if the code is mistyped, damaged or from a newer version.</summary>
        public static SaveData Import(string code)
        {
            try
            {
                code = (code ?? "").Trim();
                if (!code.StartsWith(ExportPrefix, StringComparison.Ordinal)) return null;
                string b = code.Substring(ExportPrefix.Length).Replace('-', '+').Replace('_', '/');
                b = b.PadRight(b.Length + (4 - b.Length % 4) % 4, '=');
                long s;
                string body = Unwrap(Encoding.UTF8.GetString(Convert.FromBase64String(b)), out s);
                return body == null ? null : SaveData.FromText(body);
            }
            catch (Exception) { return null; }
        }
    }

    public static class Crc32
    {
        static readonly uint[] Table = Build();
        static uint[] Build()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[i] = c;
            }
            return t;
        }
        public static uint Of(byte[] data)
        {
            uint c = 0xFFFFFFFFu;
            foreach (var b in data) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
            return c ^ 0xFFFFFFFFu;
        }
    }
}
