#!/usr/bin/env node
// make_font.js - instance a TrueType variable font at a given wght and subset it
// into a small static TTF (for Unity UI). Plain Node built-ins only.
//
// Usage: node make_font.js <in.ttf> <chars.txt> <out.ttf> [wght=500]
//
// Pipeline:
//   1. normalise wght via fvar, map through avar, apply gvar (shared/embedded
//      peak tuples, intermediate regions, shared/private packed point numbers,
//      packed deltas, IUP, composite offsets, phantom points -> advance width)
//   2. subset to .notdef + chars.txt + printable ASCII + U+00A0 (+ components)
//   3. write head/hhea/maxp/OS/2/name/cmap/hmtx/loca/glyf/post with recomputed
//      bboxes, metrics, maxp counts, checksums and checkSumAdjustment.
// Hinting instructions are dropped (no fpgm/prep/cvt in the output).
// ES module (the enclosing package.json sets "type": "module").
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const FAMILY = 'Noto Sans KR UI';
const PS_NAME = FAMILY.replace(/\s+/g, '');

// ---------------------------------------------------------------- helpers
const f2dot14 = (buf, off) => buf.readInt16BE(off) / 16384;
const fixed = (buf, off) => buf.readInt32BE(off) / 65536;
const otRound = (v) => Math.floor(v + 0.5);
const roundF2 = (v) => Math.round(v * 16384) / 16384;
function fail(msg) { console.error('error: ' + msg); process.exit(1); }

function readTables(buf) {
  const sfnt = buf.readUInt32BE(0);
  if (sfnt !== 0x00010000 && sfnt !== 0x74727565) fail('not a TrueType (glyf) font');
  const n = buf.readUInt16BE(4);
  const t = {};
  for (let i = 0; i < n; i++) {
    const o = 12 + 16 * i;
    const tag = buf.toString('latin1', o, o + 4);
    const off = buf.readUInt32BE(o + 8), len = buf.readUInt32BE(o + 12);
    t[tag] = buf.subarray(off, off + len);
  }
  return t;
}

// ---------------------------------------------------------------- cmap
function parseCmap(cmap) {
  const map = new Map();
  const n = cmap.readUInt16BE(2);
  const subs = [];
  for (let i = 0; i < n; i++) {
    const pid = cmap.readUInt16BE(4 + 8 * i), eid = cmap.readUInt16BE(6 + 8 * i);
    const off = cmap.readUInt32BE(8 + 8 * i);
    const fmt = cmap.readUInt16BE(off);
    const unicode = pid === 0 || (pid === 3 && (eid === 1 || eid === 10));
    if (unicode && (fmt === 4 || fmt === 12)) subs.push({ fmt, off });
  }
  subs.sort((a, b) => b.fmt - a.fmt); // format 12 first
  for (const { fmt, off } of subs) {
    const s = cmap.subarray(off);
    if (fmt === 12) {
      const ng = s.readUInt32BE(12);
      for (let i = 0; i < ng; i++) {
        const st = s.readUInt32BE(16 + 12 * i), en = s.readUInt32BE(20 + 12 * i), g = s.readUInt32BE(24 + 12 * i);
        for (let c = st; c <= en; c++) if (!map.has(c)) map.set(c, g + (c - st));
      }
    } else {
      const segX2 = s.readUInt16BE(6), segs = segX2 / 2;
      const endO = 14, startO = 16 + segX2, deltaO = 16 + 2 * segX2, roO = 16 + 3 * segX2;
      for (let i = 0; i < segs; i++) {
        const end = s.readUInt16BE(endO + 2 * i), start = s.readUInt16BE(startO + 2 * i);
        const delta = s.readUInt16BE(deltaO + 2 * i), ro = s.readUInt16BE(roO + 2 * i);
        for (let c = start; c <= end && c !== 0xffff; c++) {
          let g;
          if (ro === 0) g = (c + delta) & 0xffff;
          else {
            const addr = roO + 2 * i + ro + 2 * (c - start);
            g = s.readUInt16BE(addr);
            if (g !== 0) g = (g + delta) & 0xffff;
          }
          if (g !== 0 && !map.has(c)) map.set(c, g);
        }
      }
    }
  }
  return map;
}

// ---------------------------------------------------------------- glyf
function parseGlyph(data) {
  if (!data || data.length < 10) return { type: 'empty' };
  const nc = data.readInt16BE(0);
  const bbox = [data.readInt16BE(2), data.readInt16BE(4), data.readInt16BE(6), data.readInt16BE(8)];
  if (nc === 0) return { type: 'empty' };
  if (nc > 0) {
    const endPts = [];
    for (let i = 0; i < nc; i++) endPts.push(data.readUInt16BE(10 + 2 * i));
    const nPts = endPts[nc - 1] + 1;
    const instrLen = data.readUInt16BE(10 + 2 * nc);
    let p = 12 + 2 * nc + instrLen;
    const flags = new Uint8Array(nPts);
    for (let i = 0; i < nPts;) {
      const f = data[p++];
      flags[i++] = f;
      if (f & 8) { let r = data[p++]; while (r-- > 0 && i < nPts) flags[i++] = f; }
    }
    const xs = new Array(nPts), ys = new Array(nPts);
    let v = 0;
    for (let i = 0; i < nPts; i++) {
      const f = flags[i];
      if (f & 2) { const d = data[p++]; v += (f & 0x10) ? d : -d; }
      else if (!(f & 0x10)) { v += data.readInt16BE(p); p += 2; }
      xs[i] = v;
    }
    v = 0;
    for (let i = 0; i < nPts; i++) {
      const f = flags[i];
      if (f & 4) { const d = data[p++]; v += (f & 0x20) ? d : -d; }
      else if (!(f & 0x20)) { v += data.readInt16BE(p); p += 2; }
      ys[i] = v;
    }
    const on = new Uint8Array(nPts);
    for (let i = 0; i < nPts; i++) on[i] = flags[i] & 1;
    return { type: 'simple', bbox, endPts, xs, ys, on, overlap: (flags[0] & 0x40) !== 0, instrLen };
  }
  // composite
  const comps = [];
  let p = 10, flags, hasInstr = false;
  do {
    flags = data.readUInt16BE(p);
    const gid = data.readUInt16BE(p + 2);
    p += 4;
    const xy = (flags & 0x0002) !== 0;
    let a1, a2;
    if (flags & 0x0001) {
      a1 = xy ? data.readInt16BE(p) : data.readUInt16BE(p);
      a2 = xy ? data.readInt16BE(p + 2) : data.readUInt16BE(p + 2);
      p += 4;
    } else {
      a1 = xy ? data.readInt8(p) : data.readUInt8(p);
      a2 = xy ? data.readInt8(p + 1) : data.readUInt8(p + 1);
      p += 2;
    }
    let m = [1, 0, 0, 1], tRaw = Buffer.alloc(0);
    if (flags & 0x0008) { const s = f2dot14(data, p); m = [s, 0, 0, s]; tRaw = data.subarray(p, p + 2); p += 2; }
    else if (flags & 0x0040) { m = [f2dot14(data, p), 0, 0, f2dot14(data, p + 2)]; tRaw = data.subarray(p, p + 4); p += 4; }
    else if (flags & 0x0080) { m = [f2dot14(data, p), f2dot14(data, p + 2), f2dot14(data, p + 4), f2dot14(data, p + 6)]; tRaw = data.subarray(p, p + 8); p += 8; }
    if (flags & 0x0100) hasInstr = true;
    comps.push({ flags, gid, xy, a1, a2, m, tRaw: Buffer.from(tRaw) });
  } while (flags & 0x0020);
  return { type: 'composite', bbox, comps, hasInstr };
}

// ---------------------------------------------------------------- gvar
function readPackedPoints(buf, p) {
  let count = buf[p++];
  if (count === 0) return { points: null, p }; // all points
  if (count & 0x80) count = ((count & 0x7f) << 8) | buf[p++];
  const pts = [];
  let last = 0;
  while (pts.length < count) {
    const ctl = buf[p++];
    const run = (ctl & 0x7f) + 1;
    for (let i = 0; i < run && pts.length < count; i++) {
      let d;
      if (ctl & 0x80) { d = buf.readUInt16BE(p); p += 2; } else { d = buf[p++]; }
      last += d;
      pts.push(last);
    }
  }
  return { points: pts, p };
}

function readPackedDeltas(buf, p, n) {
  const out = new Array(n);
  let k = 0;
  while (k < n) {
    const ctl = buf[p++];
    const run = (ctl & 0x3f) + 1;
    const kind = ctl & 0xc0;
    for (let i = 0; i < run && k < n; i++) {
      if (kind === 0x80) out[k++] = 0;
      else if (kind === 0x40) { out[k++] = buf.readInt16BE(p); p += 2; }
      else if (kind === 0xc0) { out[k++] = buf.readInt32BE(p); p += 4; }
      else { out[k++] = buf.readInt8(p); p += 1; }
    }
  }
  return { deltas: out, p };
}

function tupleScalar(coords, peak, start, end) {
  let scalar = 1;
  for (let i = 0; i < coords.length; i++) {
    const pk = peak[i];
    if (pk === 0) continue;
    const lo = start ? start[i] : Math.min(0, pk);
    const hi = end ? end[i] : Math.max(0, pk);
    if (lo > pk || pk > hi) continue;
    if (lo < 0 && hi > 0) continue;
    const v = coords[i];
    if (v === pk) continue;
    if (v <= lo || hi <= v) return 0;
    scalar *= v < pk ? (v - lo) / (pk - lo) : (v - hi) / (pk - hi);
  }
  return scalar;
}

// Interpolate untouched points (IUP) for one contour [s..e], in-place on dx/dy.
function iupContour(dx, dy, touched, xs, ys, s, e) {
  const idx = [];
  for (let i = s; i <= e; i++) if (touched[i]) idx.push(i);
  if (idx.length === 0) { for (let i = s; i <= e; i++) { dx[i] = 0; dy[i] = 0; } return; }
  if (idx.length === e - s + 1) return;
  const n = e - s + 1;
  for (let k = 0; k < idx.length; k++) {
    const r1 = idx[k], r2 = idx[(k + 1) % idx.length];
    // untouched points strictly between r1 and r2 (cyclic)
    let i = r1 + 1 > e ? s : r1 + 1;
    let guard = 0;
    while (i !== r2 && guard++ < n) {
      dx[i] = iupCoord(xs[i], xs[r1], xs[r2], dx[r1], dx[r2]);
      dy[i] = iupCoord(ys[i], ys[r1], ys[r2], dy[r1], dy[r2]);
      i = i + 1 > e ? s : i + 1;
    }
  }
}
function iupCoord(x, x1, x2, d1, d2) {
  if (x1 === x2) return d1 === d2 ? d1 : 0;
  if (x1 > x2) { [x1, x2] = [x2, x1]; [d1, d2] = [d2, d1]; }
  if (x <= x1) return d1;
  if (x >= x2) return d2;
  return d1 + (x - x1) * (d2 - d1) / (x2 - x1);
}

class Gvar {
  constructor(gvar, axisCount) {
    this.b = gvar;
    if (!gvar) return;
    this.axisCount = gvar.readUInt16BE(4);
    if (this.axisCount !== axisCount) fail('gvar axisCount != fvar axisCount');
    const sharedCount = gvar.readUInt16BE(6), sharedOff = gvar.readUInt32BE(8);
    this.glyphCount = gvar.readUInt16BE(12);
    this.longOffsets = (gvar.readUInt16BE(14) & 1) !== 0;
    this.dataOff = gvar.readUInt32BE(16);
    this.shared = [];
    for (let i = 0; i < sharedCount; i++) {
      const t = [];
      for (let a = 0; a < this.axisCount; a++) t.push(f2dot14(gvar, sharedOff + 2 * (i * this.axisCount + a)));
      this.shared.push(t);
    }
  }
  off(i) { return this.longOffsets ? this.b.readUInt32BE(20 + 4 * i) : this.b.readUInt16BE(20 + 2 * i) * 2; }
  // Returns list of {scalar, points|null, dx[], dy[]} for tuples with non-zero scalar.
  tuples(gid, coords, stats) {
    if (!this.b || gid >= this.glyphCount) return [];
    const s = this.off(gid), e = this.off(gid + 1);
    if (e <= s) return [];
    const d = this.b.subarray(this.dataOff + s, this.dataOff + e);
    const tvc = d.readUInt16BE(0), count = tvc & 0x0fff;
    let q = d.readUInt16BE(2);
    let p = 4;
    const ac = this.axisCount, heads = [];
    for (let t = 0; t < count; t++) {
      const size = d.readUInt16BE(p), ti = d.readUInt16BE(p + 2);
      p += 4;
      let peak;
      if (ti & 0x8000) { peak = []; for (let a = 0; a < ac; a++) peak.push(f2dot14(d, p + 2 * a)); p += 2 * ac; }
      else peak = this.shared[ti & 0x0fff];
      let start = null, end = null;
      if (ti & 0x4000) {
        start = []; end = [];
        for (let a = 0; a < ac; a++) start.push(f2dot14(d, p + 2 * a));
        p += 2 * ac;
        for (let a = 0; a < ac; a++) end.push(f2dot14(d, p + 2 * a));
        p += 2 * ac;
        stats.intermediate++;
      }
      heads.push({ size, ti, peak, start, end });
    }
    let sharedPoints = null;
    if (tvc & 0x8000) { const r = readPackedPoints(d, q); sharedPoints = r.points; q = r.p; stats.sharedPointSets++; }
    const out = [];
    for (const h of heads) {
      const blockEnd = q + h.size;
      const scalar = tupleScalar(coords, h.peak, h.start, h.end);
      if (scalar !== 0) {
        let pts = sharedPoints, r = q;
        if (h.ti & 0x2000) { const rp = readPackedPoints(d, r); pts = rp.points; r = rp.p; stats.privatePointSets++; }
        out.push({ scalar, points: pts, r, d });
      }
      q = blockEnd;
    }
    return out;
  }
}

// ---------------------------------------------------------------- main build
function build(inPath, charsPath, outPath, wght) {
  const src = fs.readFileSync(inPath);
  const T = readTables(src);
  for (const tag of ['head', 'hhea', 'maxp', 'OS/2', 'name', 'cmap', 'hmtx', 'loca', 'glyf', 'post'])
    if (!T[tag]) fail('missing table ' + tag);

  // --- axes / normalisation
  let axes = [];
  if (T.fvar) {
    const fv = T.fvar, aOff = fv.readUInt16BE(4), ac = fv.readUInt16BE(8), asz = fv.readUInt16BE(10);
    for (let i = 0; i < ac; i++) {
      const o = aOff + i * asz;
      axes.push({ tag: fv.toString('latin1', o, o + 4), min: fixed(fv, o + 4), def: fixed(fv, o + 8), max: fixed(fv, o + 12) });
    }
  }
  const coords = axes.map((ax) => {
    let v = ax.tag === 'wght' ? wght : ax.def;
    v = Math.min(ax.max, Math.max(ax.min, v));
    let n = 0;
    if (v < ax.def) n = (v - ax.def) / (ax.def - ax.min);
    else if (v > ax.def) n = (v - ax.def) / (ax.max - ax.def);
    return roundF2(n);
  });
  const rawCoords = coords.slice();
  if (T.avar) {
    const av = T.avar;
    let p = 8;
    const ac = av.readUInt16BE(6);
    for (let a = 0; a < ac; a++) {
      const cnt = av.readUInt16BE(p); p += 2;
      const map = [];
      for (let i = 0; i < cnt; i++) map.push([f2dot14(av, p + 4 * i), f2dot14(av, p + 4 * i + 2)]);
      p += 4 * cnt;
      if (a < coords.length && cnt > 0) {
        const v = coords[a];
        let r = v;
        for (let i = 0; i < cnt; i++) {
          if (v === map[i][0]) { r = map[i][1]; break; }
          if (i > 0 && v < map[i][0]) {
            const [x0, y0] = map[i - 1], [x1, y1] = map[i];
            r = y0 + (y1 - y0) * (v - x0) / (x1 - x0);
            break;
          }
        }
        coords[a] = roundF2(r);
      }
    }
  }
  if (!axes.some((a) => a.tag === 'wght')) console.warn('warning: font has no wght axis; output is the default instance');

  // --- basic tables
  const head = T.head, hhea = T.hhea, maxp = T.maxp, loca = T.loca, glyf = T.glyf, hmtx = T.hmtx;
  const numGlyphs = maxp.readUInt16BE(4);
  const locLong = head.readInt16BE(50) === 1;
  const glyphData = (g) => {
    const s = locLong ? loca.readUInt32BE(4 * g) : loca.readUInt16BE(2 * g) * 2;
    const e = locLong ? loca.readUInt32BE(4 * g + 4) : loca.readUInt16BE(2 * g + 2) * 2;
    return glyf.subarray(s, e);
  };
  const nhm = hhea.readUInt16BE(34);
  const hmet = (g) => {
    const adv = hmtx.readUInt16BE(4 * Math.min(g, nhm - 1));
    const lsb = g < nhm ? hmtx.readInt16BE(4 * g + 2) : hmtx.readInt16BE(4 * nhm + 2 * (g - nhm));
    return [adv, lsb];
  };

  // --- character set
  const cmap = parseCmap(T.cmap);
  let text = fs.readFileSync(charsPath, 'utf8');
  const wanted = new Set();
  for (const ch of text) {
    const cp = ch.codePointAt(0);
    if (cp === 0xfeff || cp === 0x0a || cp === 0x0d || cp === 0x09) continue;
    wanted.add(cp);
  }
  for (let c = 0x20; c <= 0x7e; c++) wanted.add(c);
  wanted.add(0xa0);
  const missing = [];
  const cpToOld = new Map();
  for (const cp of [...wanted].sort((a, b) => a - b)) {
    const g = cmap.get(cp);
    if (g === undefined || g === 0 || g >= numGlyphs) missing.push(cp); else cpToOld.set(cp, g);
  }

  // --- glyph closure (composites)
  const parsed = new Map();
  const getParsed = (g) => { if (!parsed.has(g)) parsed.set(g, parseGlyph(glyphData(g))); return parsed.get(g); };
  const keep = new Set();
  const stack = [0, ...cpToOld.values()];
  while (stack.length) {
    const g = stack.pop();
    if (keep.has(g)) continue;
    if (g >= numGlyphs) fail('component glyph id out of range: ' + g);
    keep.add(g);
    const pg = getParsed(g);
    if (pg.type === 'composite') for (const c of pg.comps) if (!keep.has(c.gid)) stack.push(c.gid);
  }
  const oldOrder = [...keep].sort((a, b) => a - b);
  const oldToNew = new Map(oldOrder.map((g, i) => [g, i]));

  // --- instancing
  const gvar = new Gvar(T.gvar, axes.length);
  const stats = { tuplesApplied: 0, iupTuples: 0, iupGlyphs: 0, compositesWithDeltas: 0, intermediate: 0,
    sharedPointSets: 0, privatePointSets: 0, allPointTuples: 0, phantomShift: 0, advChanged: 0, instrDropped: 0 };
  const inst = new Map(); // old gid -> instanced glyph
  for (const g of oldOrder) {
    const pg = parsed.get(g);
    const [adv, lsb] = hmet(g);
    let nPts = 0, ox = [], oy = [];
    if (pg.type === 'simple') { nPts = pg.xs.length; ox = pg.xs.slice(); oy = pg.ys.slice(); if (pg.instrLen) stats.instrDropped++; }
    else if (pg.type === 'composite') { nPts = pg.comps.length; ox = pg.comps.map((c) => (c.xy ? c.a1 : 0)); oy = pg.comps.map((c) => (c.xy ? c.a2 : 0)); if (pg.hasInstr) stats.instrDropped++; }
    const xMin0 = pg.type === 'empty' ? 0 : pg.bbox[0];
    const leftX = xMin0 - lsb;
    ox.push(leftX, leftX + adv, 0, 0);
    oy.push(0, 0, 0, 0);
    const total = nPts + 4;
    const ax = new Float64Array(total), ay = new Float64Array(total);
    const tuples = gvar.tuples(g, coords, stats);
    let usedIup = false;
    for (const t of tuples) {
      const n = t.points ? t.points.length : total;
      if (!t.points) stats.allPointTuples++;
      const rx = readPackedDeltas(t.d, t.r, n);
      const ry = readPackedDeltas(t.d, rx.p, n);
      const dx = new Float64Array(total), dy = new Float64Array(total);
      if (!t.points) { for (let i = 0; i < total; i++) { dx[i] = rx.deltas[i]; dy[i] = ry.deltas[i]; } }
      else {
        const touched = new Uint8Array(total);
        t.points.forEach((pt, i) => { if (pt < total) { dx[pt] += rx.deltas[i]; dy[pt] += ry.deltas[i]; touched[pt] = 1; } });
        if (pg.type === 'simple') {
          let s = 0, needs = false;
          for (const e of pg.endPts) {
            let cnt = 0;
            for (let i = s; i <= e; i++) cnt += touched[i];
            if (cnt !== e - s + 1) { needs = true; iupContour(dx, dy, touched, ox, oy, s, e); }
            s = e + 1;
          }
          if (needs) { usedIup = true; stats.iupTuples++; }
        }
      }
      for (let i = 0; i < total; i++) { ax[i] += t.scalar * dx[i]; ay[i] += t.scalar * dy[i]; }
      stats.tuplesApplied++;
    }
    if (usedIup) stats.iupGlyphs++;
    const fx = new Array(total), fy = new Array(total);
    for (let i = 0; i < total; i++) { fx[i] = ox[i] + ax[i]; fy[i] = oy[i] + ay[i]; }
    // Put the instance origin (left phantom) at x=0 so that lsb == xMin.
    const shift = fx[nPts];
    if (Math.abs(shift) > 1e-9) stats.phantomShift++;
    const newAdv = Math.max(0, otRound(fx[nPts + 1] - shift));
    if (newAdv !== adv) stats.advChanged++;
    const rec = { type: pg.type, adv: newAdv };
    if (pg.type === 'simple') {
      rec.endPts = pg.endPts; rec.on = pg.on; rec.overlap = pg.overlap;
      rec.xs = new Array(nPts); rec.ys = new Array(nPts);
      for (let i = 0; i < nPts; i++) { rec.xs[i] = otRound(fx[i] - shift); rec.ys[i] = otRound(fy[i]); }
    } else if (pg.type === 'composite') {
      let moved = false;
      rec.comps = pg.comps.map((c, i) => {
        if (!c.xy) return { ...c };
        const nx = otRound(fx[i] - shift), ny = otRound(fy[i]);
        if (nx !== c.a1 || ny !== c.a2) moved = true;
        return { ...c, a1: nx, a2: ny };
      });
      if (moved) stats.compositesWithDeltas++;
    }
    inst.set(g, rec);
  }

  // --- outlines of composites (flattened) for bbox / maxp
  const flatCache = new Map();
  function flatten(g, depth) {
    if (depth > 32) fail('composite recursion too deep at glyph ' + g);
    if (flatCache.has(g)) return flatCache.get(g);
    const r = inst.get(g);
    let res;
    if (r.type === 'simple') res = { pts: r.xs.map((x, i) => [x, r.ys[i]]), contours: r.endPts.length, depth: 0 };
    else if (r.type === 'empty') res = { pts: [], contours: 0, depth: 0 };
    else {
      const pts = []; let contours = 0, dep = 0;
      for (const c of r.comps) {
        const sub = flatten(c.gid, depth + 1);
        const [a, b, cc, d] = c.m;
        const tp = sub.pts.map(([x, y]) => [a * x + cc * y, b * x + d * y]);
        let ofx, ofy;
        if (c.xy) {
          ofx = c.a1; ofy = c.a2;
          if (c.flags & 0x0800) { const tx = a * ofx + cc * ofy, ty = b * ofx + d * ofy; ofx = tx; ofy = ty; }
        } else {
          const pp = pts[c.a1], cp = tp[c.a2];
          ofx = pp && cp ? pp[0] - cp[0] : 0; ofy = pp && cp ? pp[1] - cp[1] : 0;
        }
        for (const [x, y] of tp) pts.push([otRound(x + ofx), otRound(y + ofy)]);
        contours += sub.contours;
        dep = Math.max(dep, sub.depth + 1);
      }
      res = { pts, contours, depth: dep };
    }
    flatCache.set(g, res);
    return res;
  }

  // --- encode glyphs
  const glyphBufs = [];
  const metrics = [];
  const mx = { maxPoints: 0, maxContours: 0, maxCompositePoints: 0, maxCompositeContours: 0, maxComponentElements: 0, maxComponentDepth: 0 };
  let fxMin = 32767, fyMin = 32767, fxMax = -32768, fyMax = -32768, simpleCount = 0, compositeCount = 0;
  for (const g of oldOrder) {
    const r = inst.get(g);
    const fl = flatten(g, 0);
    let bbox = null;
    if (fl.pts.length) {
      bbox = [32767, 32767, -32768, -32768];
      for (const [x, y] of fl.pts) {
        if (x < bbox[0]) bbox[0] = x; if (y < bbox[1]) bbox[1] = y;
        if (x > bbox[2]) bbox[2] = x; if (y > bbox[3]) bbox[3] = y;
      }
      fxMin = Math.min(fxMin, bbox[0]); fyMin = Math.min(fyMin, bbox[1]);
      fxMax = Math.max(fxMax, bbox[2]); fyMax = Math.max(fyMax, bbox[3]);
    }
    metrics.push({ adv: r.adv, lsb: bbox ? bbox[0] : 0, bbox });
    if (r.type === 'simple' && bbox) {
      simpleCount++;
      mx.maxPoints = Math.max(mx.maxPoints, r.xs.length);
      mx.maxContours = Math.max(mx.maxContours, r.endPts.length);
      glyphBufs.push(encodeSimple(r, bbox));
    } else if (r.type === 'composite' && bbox) {
      compositeCount++;
      mx.maxCompositePoints = Math.max(mx.maxCompositePoints, fl.pts.length);
      mx.maxCompositeContours = Math.max(mx.maxCompositeContours, fl.contours);
      mx.maxComponentElements = Math.max(mx.maxComponentElements, r.comps.length);
      mx.maxComponentDepth = Math.max(mx.maxComponentDepth, fl.depth);
      glyphBufs.push(encodeComposite(r, bbox, oldToNew));
    } else glyphBufs.push(Buffer.alloc(0));
  }
  if (fxMin > fxMax) { fxMin = fyMin = fxMax = fyMax = 0; }

  // --- glyf / loca
  let total = 0;
  const offsets = [0];
  const padded = glyphBufs.map((b) => { const pad = (4 - (b.length % 4)) % 4; const pb = pad ? Buffer.concat([b, Buffer.alloc(pad)]) : b; total += pb.length; offsets.push(total); return pb; });
  const glyfOut = Buffer.concat(padded);
  const shortLoca = total / 2 <= 0xffff;
  const locaOut = Buffer.alloc(offsets.length * (shortLoca ? 2 : 4));
  offsets.forEach((o, i) => (shortLoca ? locaOut.writeUInt16BE(o / 2, 2 * i) : locaOut.writeUInt32BE(o, 4 * i)));

  // --- hmtx / hhea
  const nG = oldOrder.length;
  let nHM = nG;
  while (nHM > 1 && metrics[nHM - 1].adv === metrics[nHM - 2].adv) nHM--;
  const hmtxOut = Buffer.alloc(4 * nHM + 2 * (nG - nHM));
  let advMax = 0, minLsb = 32767, minRsb = 32767, maxExt = -32768;
  metrics.forEach((m, i) => {
    if (i < nHM) { hmtxOut.writeUInt16BE(m.adv, 4 * i); hmtxOut.writeInt16BE(m.lsb, 4 * i + 2); }
    else hmtxOut.writeInt16BE(m.lsb, 4 * nHM + 2 * (i - nHM));
    advMax = Math.max(advMax, m.adv);
    if (m.bbox) {
      const w = m.bbox[2] - m.bbox[0];
      minLsb = Math.min(minLsb, m.lsb);
      minRsb = Math.min(minRsb, m.adv - m.lsb - w);
      maxExt = Math.max(maxExt, m.lsb + w);
    }
  });
  if (minLsb === 32767) { minLsb = 0; minRsb = 0; maxExt = 0; }
  const hheaOut = Buffer.from(hhea.subarray(0, 36));
  hheaOut.writeUInt16BE(advMax, 10);
  hheaOut.writeInt16BE(minLsb, 12);
  hheaOut.writeInt16BE(minRsb, 14);
  hheaOut.writeInt16BE(maxExt, 16);
  hheaOut.writeUInt16BE(nHM, 34);

  // --- head
  const headOut = Buffer.from(head.subarray(0, 54));
  headOut.writeUInt32BE(0, 8);
  const now = BigInt(Math.floor(Date.now() / 1000) + 2082844800);
  headOut.writeBigInt64BE(now, 28);
  headOut.writeInt16BE(fxMin, 36); headOut.writeInt16BE(fyMin, 38);
  headOut.writeInt16BE(fxMax, 40); headOut.writeInt16BE(fyMax, 42);
  headOut.writeUInt16BE(headOut.readUInt16BE(44) & ~0x0003, 44); // macStyle: not bold/italic
  headOut.writeInt16BE(shortLoca ? 0 : 1, 50);
  headOut.writeInt16BE(0, 52);

  // --- maxp (version 1.0, no hinting)
  const maxpOut = Buffer.alloc(32);
  maxpOut.writeUInt32BE(0x00010000, 0);
  maxpOut.writeUInt16BE(nG, 4);
  maxpOut.writeUInt16BE(mx.maxPoints, 6);
  maxpOut.writeUInt16BE(mx.maxContours, 8);
  maxpOut.writeUInt16BE(mx.maxCompositePoints, 10);
  maxpOut.writeUInt16BE(mx.maxCompositeContours, 12);
  maxpOut.writeUInt16BE(2, 14); // maxZones
  maxpOut.writeUInt16BE(mx.maxComponentElements, 28);
  maxpOut.writeUInt16BE(mx.maxComponentDepth, 30);

  // --- cmap
  const newMap = new Map();
  for (const [cp, og] of cpToOld) newMap.set(cp, oldToNew.get(og));
  const cmapOut = buildCmap(newMap);

  // --- OS/2
  const os2Out = Buffer.from(T['OS/2']);
  os2Out.writeUInt16BE(Math.round(Math.min(1000, Math.max(1, wght))), 4);
  let advSum = 0, advN = 0;
  for (const m of metrics) if (m.adv > 0) { advSum += m.adv; advN++; }
  os2Out.writeInt16BE(advN ? Math.round(advSum / advN) : 0, 2);
  const cps = [...newMap.keys()].sort((a, b) => a - b);
  os2Out.writeUInt16BE(Math.min(cps[0], 0xffff), 64);
  os2Out.writeUInt16BE(Math.min(cps[cps.length - 1], 0xffff), 66);
  let fsSel = os2Out.readUInt16BE(62);
  fsSel = (fsSel & ~0x0061) | 0x0040; // not italic/bold, REGULAR
  os2Out.writeUInt16BE(fsSel, 62);

  // --- name
  const names = readNames(T.name);
  const version = names.get(5) || 'Version 1.000';
  const nameRecs = new Map();
  if (names.has(0)) nameRecs.set(0, names.get(0));
  nameRecs.set(1, FAMILY);
  nameRecs.set(2, 'Regular');
  nameRecs.set(3, `${version.replace(/^Version\s*/i, '')};${PS_NAME}-wght${wght}`);
  nameRecs.set(4, FAMILY);
  nameRecs.set(5, version);
  nameRecs.set(6, PS_NAME);
  if (names.has(13)) nameRecs.set(13, names.get(13));
  if (names.has(14)) nameRecs.set(14, names.get(14));
  const nameOut = buildName(nameRecs);

  // --- post format 3
  const postOut = Buffer.alloc(32);
  T.post.copy(postOut, 0, 0, Math.min(32, T.post.length));
  postOut.writeUInt32BE(0x00030000, 0);
  postOut.fill(0, 16, 32);

  const font = assemble({
    'OS/2': os2Out, cmap: cmapOut, glyf: glyfOut, head: headOut, hhea: hheaOut,
    hmtx: hmtxOut, loca: locaOut, maxp: maxpOut, name: nameOut, post: postOut,
  });
  fs.writeFileSync(outPath, font);

  return { axes, rawCoords, coords, numGlyphs, nG, simpleCount, compositeCount, missing, stats, size: font.length,
    cpCount: newMap.size, shortLoca, copyright: names.get(0) || '' };
}

// ---------------------------------------------------------------- encoders
function encodeSimple(r, bbox) {
  const n = r.xs.length, nc = r.endPts.length;
  const flags = [], xb = [], yb = [];
  let px = 0, py = 0;
  for (let i = 0; i < n; i++) {
    let f = r.on[i] ? 1 : 0;
    if (i === 0 && r.overlap) f |= 0x40;
    const dx = r.xs[i] - px, dy = r.ys[i] - py;
    px = r.xs[i]; py = r.ys[i];
    if (dx === 0) f |= 0x10;
    else if (dx >= -255 && dx <= 255) { f |= 0x02; if (dx > 0) f |= 0x10; xb.push(Math.abs(dx)); }
    else xb.push((dx >> 8) & 0xff, dx & 0xff);
    if (dy === 0) f |= 0x20;
    else if (dy >= -255 && dy <= 255) { f |= 0x04; if (dy > 0) f |= 0x20; yb.push(Math.abs(dy)); }
    else yb.push((dy >> 8) & 0xff, dy & 0xff);
    flags.push(f);
  }
  const fb = [];
  for (let i = 0; i < n;) {
    const f = flags[i];
    let run = 1;
    while (i + run < n && flags[i + run] === f && run < 256) run++;
    if (run > 1) { fb.push(f | 0x08, run - 1); } else fb.push(f);
    i += run;
  }
  const head = Buffer.alloc(10 + 2 * nc + 2);
  head.writeInt16BE(nc, 0);
  head.writeInt16BE(bbox[0], 2); head.writeInt16BE(bbox[1], 4);
  head.writeInt16BE(bbox[2], 6); head.writeInt16BE(bbox[3], 8);
  r.endPts.forEach((e, i) => head.writeUInt16BE(e, 10 + 2 * i));
  head.writeUInt16BE(0, 10 + 2 * nc); // no instructions
  return Buffer.concat([head, Buffer.from(fb), Buffer.from(xb), Buffer.from(yb)]);
}

function encodeComposite(r, bbox, oldToNew) {
  const parts = [];
  const h = Buffer.alloc(10);
  h.writeInt16BE(-1, 0);
  h.writeInt16BE(bbox[0], 2); h.writeInt16BE(bbox[1], 4);
  h.writeInt16BE(bbox[2], 6); h.writeInt16BE(bbox[3], 8);
  parts.push(h);
  r.comps.forEach((c, i) => {
    let f = c.flags & ~(0x0001 | 0x0020 | 0x0100); // recompute words/more; drop instructions
    if (i < r.comps.length - 1) f |= 0x0020;
    let words;
    if (c.xy) words = c.a1 < -128 || c.a1 > 127 || c.a2 < -128 || c.a2 > 127;
    else words = c.a1 > 255 || c.a2 > 255;
    if (words) f |= 0x0001;
    const b = Buffer.alloc(4 + (words ? 4 : 2));
    b.writeUInt16BE(f, 0);
    b.writeUInt16BE(oldToNew.get(c.gid), 2);
    if (words) {
      if (c.xy) { b.writeInt16BE(c.a1, 4); b.writeInt16BE(c.a2, 6); } else { b.writeUInt16BE(c.a1, 4); b.writeUInt16BE(c.a2, 6); }
    } else if (c.xy) { b.writeInt8(c.a1, 4); b.writeInt8(c.a2, 5); } else { b.writeUInt8(c.a1, 4); b.writeUInt8(c.a2, 5); }
    parts.push(b, c.tRaw);
  });
  return Buffer.concat(parts);
}

function buildCmap(map) {
  const cps = [...map.keys()].sort((a, b) => a - b);
  const bmp = cps.filter((c) => c <= 0xfffe);
  // format 4: segments of consecutive codes with consecutive glyph ids
  const segs = [];
  for (const c of bmp) {
    const g = map.get(c);
    const last = segs[segs.length - 1];
    if (last && c === last.end + 1 && g - c === last.g0 - last.start) last.end = c;
    else segs.push({ start: c, end: c, g0: g });
  }
  segs.push({ start: 0xffff, end: 0xffff, g0: 0, delta: 1 });
  const sc = segs.length;
  const f4 = Buffer.alloc(16 + 8 * sc);
  f4.writeUInt16BE(4, 0); f4.writeUInt16BE(f4.length, 2); f4.writeUInt16BE(0, 4);
  f4.writeUInt16BE(sc * 2, 6);
  const es = Math.floor(Math.log2(sc)), sr = 2 * 2 ** es;
  f4.writeUInt16BE(sr, 8); f4.writeUInt16BE(es, 10); f4.writeUInt16BE(sc * 2 - sr, 12);
  segs.forEach((s, i) => {
    f4.writeUInt16BE(s.end, 14 + 2 * i);
    f4.writeUInt16BE(s.start, 16 + 2 * sc + 2 * i);
    const delta = s.delta !== undefined ? s.delta : (s.g0 - s.start) & 0xffff;
    f4.writeUInt16BE(delta, 16 + 4 * sc + 2 * i);
    f4.writeUInt16BE(0, 16 + 6 * sc + 2 * i);
  });
  const subs = [{ pid: 0, eid: 3, data: f4 }, { pid: 3, eid: 1, data: f4 }];
  if (cps.some((c) => c > 0xffff)) {
    const groups = [];
    for (const c of cps) {
      const g = map.get(c), last = groups[groups.length - 1];
      if (last && c === last.end + 1 && g === last.g0 + (c - last.start)) last.end = c;
      else groups.push({ start: c, end: c, g0: g });
    }
    const f12 = Buffer.alloc(16 + 12 * groups.length);
    f12.writeUInt16BE(12, 0); f12.writeUInt32BE(f12.length, 4); f12.writeUInt32BE(groups.length, 12);
    groups.forEach((gr, i) => { f12.writeUInt32BE(gr.start, 16 + 12 * i); f12.writeUInt32BE(gr.end, 20 + 12 * i); f12.writeUInt32BE(gr.g0, 24 + 12 * i); });
    subs.push({ pid: 0, eid: 4, data: f12 }, { pid: 3, eid: 10, data: f12 });
    subs.sort((a, b) => a.pid - b.pid || a.eid - b.eid);
  }
  const hdr = Buffer.alloc(4 + 8 * subs.length);
  hdr.writeUInt16BE(0, 0); hdr.writeUInt16BE(subs.length, 2);
  const bodies = []; const placed = new Map();
  let off = hdr.length;
  subs.forEach((s, i) => {
    if (!placed.has(s.data)) { placed.set(s.data, off); bodies.push(s.data); off += s.data.length; }
    hdr.writeUInt16BE(s.pid, 4 + 8 * i); hdr.writeUInt16BE(s.eid, 6 + 8 * i); hdr.writeUInt32BE(placed.get(s.data), 8 + 8 * i);
  });
  return Buffer.concat([hdr, ...bodies]);
}

function readNames(name) {
  const out = new Map();
  const count = name.readUInt16BE(2), so = name.readUInt16BE(4);
  for (const want of [[3, 1, 0x409], [3, 1, -1], [1, 0, 0]]) {
    for (let i = 0; i < count; i++) {
      const o = 6 + 12 * i;
      const pid = name.readUInt16BE(o), eid = name.readUInt16BE(o + 2), lid = name.readUInt16BE(o + 4), nid = name.readUInt16BE(o + 6);
      const len = name.readUInt16BE(o + 8), off = name.readUInt16BE(o + 10);
      if (pid !== want[0] || eid !== want[1] || (want[2] >= 0 && lid !== want[2]) || out.has(nid)) continue;
      const raw = name.subarray(so + off, so + off + len);
      out.set(nid, pid === 3 ? Buffer.from(raw).swap16().toString('utf16le') : raw.toString('latin1'));
    }
  }
  return out;
}

function buildName(recs) {
  const ids = [...recs.keys()].sort((a, b) => a - b);
  const strs = ids.map((id) => Buffer.from(recs.get(id), 'utf16le').swap16());
  const hdr = Buffer.alloc(6 + 12 * ids.length);
  hdr.writeUInt16BE(0, 0); hdr.writeUInt16BE(ids.length, 2); hdr.writeUInt16BE(hdr.length, 4);
  let off = 0;
  ids.forEach((id, i) => {
    const o = 6 + 12 * i;
    hdr.writeUInt16BE(3, o); hdr.writeUInt16BE(1, o + 2); hdr.writeUInt16BE(0x409, o + 4); hdr.writeUInt16BE(id, o + 6);
    hdr.writeUInt16BE(strs[i].length, o + 8); hdr.writeUInt16BE(off, o + 10);
    off += strs[i].length;
  });
  return Buffer.concat([hdr, ...strs]);
}

function checksum(buf) {
  let sum = 0;
  const n = Math.ceil(buf.length / 4);
  for (let i = 0; i < n; i++) {
    const o = 4 * i;
    const w = o + 4 <= buf.length ? buf.readUInt32BE(o)
      : ((buf[o] << 24) | ((buf[o + 1] || 0) << 16) | ((buf[o + 2] || 0) << 8) | (buf[o + 3] || 0)) >>> 0;
    sum = (sum + w) >>> 0;
  }
  return sum;
}

function assemble(tables) {
  const tags = Object.keys(tables).sort();
  const n = tags.length;
  const es = Math.floor(Math.log2(n)), sr = 16 * 2 ** es;
  const dir = Buffer.alloc(12 + 16 * n);
  dir.writeUInt32BE(0x00010000, 0);
  dir.writeUInt16BE(n, 4); dir.writeUInt16BE(sr, 6); dir.writeUInt16BE(es, 8); dir.writeUInt16BE(n * 16 - sr, 10);
  let off = dir.length;
  const bodies = [];
  let headOff = 0;
  tags.forEach((tag, i) => {
    const data = tables[tag];
    const o = 12 + 16 * i;
    dir.write(tag, o, 4, 'latin1');
    dir.writeUInt32BE(checksum(data), o + 4);
    dir.writeUInt32BE(off, o + 8);
    dir.writeUInt32BE(data.length, o + 12);
    if (tag === 'head') headOff = off;
    const pad = (4 - (data.length % 4)) % 4;
    bodies.push(data, Buffer.alloc(pad));
    off += data.length + pad;
  });
  const font = Buffer.concat([dir, ...bodies]);
  const adj = (0xb1b0afba - checksum(font)) >>> 0;
  font.writeUInt32BE(adj, headOff + 8);
  return font;
}

// ---------------------------------------------------------------- self-check of the output
function verify(outPath, charsPath) {
  const buf = fs.readFileSync(outPath);
  const T = readTables(buf);
  const problems = [];
  const n = buf.readUInt16BE(4);
  for (let i = 0; i < n; i++) {
    const o = 12 + 16 * i, tag = buf.toString('latin1', o, o + 4);
    let data = T[tag];
    if (tag === 'head') { data = Buffer.from(data); data.writeUInt32BE(0, 8); }
    if (checksum(data) !== buf.readUInt32BE(o + 4)) problems.push('bad checksum ' + tag);
  }
  if (checksum(buf) !== 0xb1b0afba) problems.push('bad checkSumAdjustment');
  const numGlyphs = T.maxp.readUInt16BE(4);
  const locLong = T.head.readInt16BE(50) === 1;
  const loc = (g) => (locLong ? T.loca.readUInt32BE(4 * g) : T.loca.readUInt16BE(2 * g) * 2);
  if (loc(numGlyphs) !== T.glyf.length) problems.push('loca end != glyf length');
  let parsedOk = 0;
  for (let g = 0; g < numGlyphs; g++) {
    if (loc(g + 1) < loc(g)) problems.push('loca not monotonic at ' + g);
    try {
      const pg = parseGlyph(T.glyf.subarray(loc(g), loc(g + 1)));
      if (pg.type === 'composite') for (const c of pg.comps) if (c.gid >= numGlyphs) problems.push('bad component gid in ' + g);
      parsedOk++;
    } catch (e) { problems.push('glyph ' + g + ' parse error: ' + e.message); }
  }
  const cmap = parseCmap(T.cmap);
  const unmapped = [];
  for (const ch of fs.readFileSync(charsPath, 'utf8')) {
    const cp = ch.codePointAt(0);
    if (cp === 0xfeff || cp === 0x0a || cp === 0x0d || cp === 0x09) continue;
    const g = cmap.get(cp);
    if (!g || g >= numGlyphs) unmapped.push(cp);
  }
  return { numGlyphs, parsedOk, cmapSize: cmap.size, unmapped, problems };
}

// ---------------------------------------------------------------- CLI
const isMain = process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url);
if (isMain) {
  const [inPath, charsPath, outPath, wghtArg] = process.argv.slice(2);
  if (!inPath || !charsPath || !outPath) {
    console.error('usage: node make_font.js <in.ttf> <chars.txt> <out.ttf> [wght=500]');
    process.exit(2);
  }
  const wght = wghtArg === undefined ? 500 : Number(wghtArg);
  if (!Number.isFinite(wght)) fail('wght must be a number');
  const r = build(inPath, charsPath, outPath, wght);
  const hex = (c) => 'U+' + c.toString(16).toUpperCase().padStart(4, '0');
  console.log(`axes: ${r.axes.map((a) => `${a.tag} ${a.min}..${a.max} (default ${a.def})`).join(', ')}`);
  console.log(`wght ${wght} -> normalised ${r.rawCoords.join(',')} -> avar ${r.coords.join(',')}`);
  console.log(`glyphs: ${r.nG} of ${r.numGlyphs} (simple ${r.simpleCount}, composite ${r.compositeCount}, empty ${r.nG - r.simpleCount - r.compositeCount}); ${r.cpCount} code points; loca ${r.shortLoca ? 'short' : 'long'}`);
  console.log('gvar:', JSON.stringify(r.stats));
  if (r.missing.length) console.log(`not in source font (skipped): ${r.missing.map(hex).join(' ')}`);
  const v = verify(outPath, charsPath);
  console.log(`verify: numGlyphs ${v.numGlyphs}, parsed ${v.parsedOk}, cmap entries ${v.cmapSize}, unmapped chars ${v.unmapped.length ? v.unmapped.map(hex).join(' ') : 'none'}, problems ${v.problems.length ? v.problems.join('; ') : 'none'}`);
  console.log(`wrote ${outPath} (${r.size} bytes)`);
  if (v.problems.length) process.exit(1);
}

export { build, verify, parseGlyph, parseCmap, readTables };
