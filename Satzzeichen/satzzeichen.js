// Setzt fehlende Satzzeichen mit XLM-RoBERTa (lokal). Aendert nur Zeichen und Satzanfaenge, nie Woerter.
const fs = require('fs'), path = require('path'), ort = require('onnxruntime-node');
function loadSp(file) {
  const b = fs.readFileSync(file); let p = 0; const pieces = [];
  const vi = (q) => { let r = 0, m = 1, x; do { x = b[q.p++]; r += (x & 127) * m; m *= 128; } while (x & 128); return r; };
  const q = { p: 0 };
  while (q.p < b.length) {
    const tag = vi(q), wt = tag & 7, fn = tag >> 3;
    if (wt === 2) { const len = vi(q), end = q.p + len;
      if (fn === 1) { let s = '', sc = 0, ty = 1; while (q.p < end) { const t = vi(q); if (t === 10) { const l = vi(q); s = b.toString('utf8', q.p, q.p + l); q.p += l; } else if (t === 21) { sc = b.readFloatLE(q.p); q.p += 4; } else if (t === 24) ty = vi(q); else break; } pieces.push([s, sc, ty]); }
      q.p = end; }
    else if (wt === 0) vi(q); else if (wt === 5) q.p += 4; else q.p += 8;
  }
  const map = new Map(); let max = 0, min = 0; pieces.forEach(([s, sc, ty], i) => { if (ty === 1 || ty === 4) { map.set(s, [i, sc]); max = Math.max(max, s.length); min = Math.min(min, sc); } });
  const id = s => pieces.findIndex(x => x[0] === s);
  return { map, max, unk: id('<unk>'), bos: id('<s>'), eos: id('</s>'), min, n: pieces.length };
}
function encode(sp, text) {
  const s = '▁' + text.trim().replace(/\s+/g, '▁'), n = s.length, best = new Float64Array(n + 1).fill(-1e18), back = new Array(n + 1); best[0] = 0;
  for (let i = 0; i < n; i++) { if (best[i] < -1e17) continue; let one = false;
    for (let l = 1; l <= sp.max && i + l <= n; l++) { const e = sp.map.get(s.substr(i, l)); if (!e) continue; if (l === 1) one = true; if (best[i] + e[1] > best[i + l]) { best[i + l] = best[i] + e[1]; back[i + l] = [i, e[0]]; } }
    if (!one && best[i] + sp.min - 10 > best[i + 1]) { best[i + 1] = best[i] + sp.min - 10; back[i + 1] = [i, sp.unk]; } }
  const out = []; for (let i = n; i > 0; i = back[i][0]) out.unshift({ id: back[i][1], t: s.slice(back[i][0], i) }); return out;
}
const POST = ['', '', '.', ',', '?', '?', ',', '.', ',', '', '.', '?', ',', ';', '.', ',', '?'];
class Satzzeichen {
  static async create(dir, threads = 4) { const m = new Satzzeichen(); m.sp = loadSp(path.join(dir, 'sp.model')); m.s = await ort.InferenceSession.create(path.join(dir, 'model.onnx'), { intraOpNumThreads: threads, graphOptimizationLevel: 'all' }); return m; }
  // je Wort: Zeichen danach, neuer Satz danach, Anfangsbuchstabe gross
  async predict(text) {
    const tk = encode(this.sp, text.toLowerCase()).slice(0, 254), ids = [this.sp.bos, ...tk.map(x => x.id), this.sp.eos];
    const r = await this.s.run({ input_ids: new ort.Tensor('int64', BigInt64Array.from(ids.map(BigInt)), [1, ids.length]) }); const w = [];
    tk.forEach((x, i) => { const k = i + 1; if (x.t[0] === '▁') w.push({ p: '', seg: false, cap: false, t: '' }); const c = w[w.length - 1], start = c.t === '';
      if (start) { const o = x.t[0] === '▁' ? 1 : 0; if (x.t.length > o) c.cap = !!r.cap_preds.data[k * 16 + o]; } c.t += x.t.replace('▁', '');
      const a = POST[Number(r.post_preds.data[k])]; if (a) c.p = a; if (r.seg_preds.data[k]) c.seg = true; }); return w;
  }
  async fix(text) {
    const words = text.trim().split(/\s+/), bare = words.map(x => x.replace(/[.,?!;:]+$/, '')), pr = await this.predict(bare.join(' ')); if (pr.length !== words.length) return text; let up = false;
    return words.map((x, i) => { let y = x; if (up) y = y[0].toUpperCase() + y.slice(1); const own = /[.,?!;:]$/.test(x); up = pr[i].seg || /[.?!]$/.test(x); if (!own && pr[i].p) y += pr[i].p; return y; }).join(' ');
  }
}
module.exports = { Satzzeichen };
