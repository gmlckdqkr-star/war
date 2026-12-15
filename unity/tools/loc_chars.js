// Gate 2b: every character the Korean UI can show, read from the language table (WarProto/Assets/Scripts/Loc.cs),
// plus printable ASCII and the few signs the labels use. Writes the list make_font.js subsets the font to.
//   node unity/tools/loc_chars.js [out.txt]
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
const here = path.dirname(fileURLToPath(import.meta.url));
const src = fs.readFileSync(path.join(here, "../WarProto/Assets/Scripts/Loc.cs"), "utf8");
const out = process.argv[2] || path.join(here, "loc_chars.txt");
const set = new Set();
for (const m of src.matchAll(/\{\s*"((?:[^"\\]|\\.)*)"\s*,\s*"((?:[^"\\]|\\.)*)"\s*\}/g)) for (const ch of m[2]) set.add(ch);
for (let c = 0x20; c <= 0x7e; c++) set.add(String.fromCharCode(c));
for (const ch of "▶·—×→%…") set.add(ch);
const chars = [...set].sort().join("");
fs.writeFileSync(out, chars, "utf8");
console.log(`${set.size} characters, ${[...set].filter(c => c >= "가" && c <= "힣").length} Hangul syllables -> ${out}`);
