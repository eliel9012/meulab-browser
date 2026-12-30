// Turns full frames into what changed: a vertical copy for scrolling plus JPEG rectangles.
const sharp = require('sharp'); sharp.cache(false); sharp.concurrency(2);
const T = 48;

function shifted(prev, w, h, dy) {
  // Same move the phone does: content goes up by dy pixels (dy < 0: down).
  const row = w * 3, out = Buffer.from(prev);
  if (dy > 0) prev.copy(out, 0, dy * row); else prev.copy(out, -dy * row, 0, (h + dy) * row);
  return out;
}
function changedRects(a, b, w, h) {
  const rects = [], row = w * 3; let open = [];
  for (let y = 0; y < h; y += T) {
    const th = Math.min(T, h - y), runs = []; let run = null;
    for (let x = 0; x < w; x += T) {
      const n = Math.min(T, w - x) * 3; let diff = false;
      for (let j = 0; j < th && !diff; j++) { const o = (y + j) * row + x * 3; diff = a.compare(b, o, o + n, o, o + n) !== 0; }
      if (diff) { if (run) run.w += n / 3; else runs.push(run = { x, y, w: n / 3, h: th }); } else run = null;
    }
    const next = [];
    for (const r of runs) { const up = open.find(o => o.x === r.x && o.w === r.w); if (up) { up.h += r.h; next.push(up); } else { rects.push(r); next.push(r); } }
    open = next;
  }
  if (rects.length > 24) { // Many small pieces cost more to decode on the phone than one larger one.
    const x = Math.min(...rects.map(r => r.x)), y = Math.min(...rects.map(r => r.y));
    return [{ x, y, w: Math.max(...rects.map(r => r.x + r.w)) - x, h: Math.max(...rects.map(r => r.y + r.h)) - y }];
  }
  return rects;
}
class Encoder {
  constructor() { this.reset(); }
  reset() { this.prev = null; this.seq = 0; }
  async encode(image, scrollPx, quality) {
    const { data, info } = await sharp(image).removeAlpha().raw().toBuffer({ resolveWithObject: true });
    const w = info.width, h = info.height; let dy = 0, base = this.prev && this.prev.w === w && this.prev.h === h ? this.prev.data : null, rects;
    if (base) {
      dy = Math.round(scrollPx - this.prev.scroll);
      if (dy && Math.abs(dy) < h - T) base = shifted(base, w, h, dy); else dy = 0;
      rects = changedRects(base, data, w, h);
    } else rects = [{ x: 0, y: 0, w, h }];
    this.prev = { w, h, data, scroll: scrollPx };
    if (!rects.length && !dy) return null;
    const parts = await Promise.all(rects.map(r => sharp(data, { raw: { width: w, height: h, channels: 3 } })
      .extract({ left: r.x, top: r.y, width: r.w, height: r.h }).jpeg({ quality, chromaSubsampling: quality >= 80 ? '4:4:4' : '4:2:0' }).toBuffer()));
    const head = Buffer.alloc(12); head[0] = 1; head[1] = rects.length; head.writeUInt32LE(++this.seq, 2);
    head.writeUInt16LE(w, 6); head.writeUInt16LE(h, 8); head.writeInt16LE(dy, 10);
    const out = [head];
    rects.forEach((r, i) => { const b = Buffer.alloc(12); b.writeUInt16LE(r.x, 0); b.writeUInt16LE(r.y, 2); b.writeUInt16LE(r.w, 4); b.writeUInt16LE(r.h, 6); b.writeUInt32LE(parts[i].length, 8); out.push(b, parts[i]); });
    return Buffer.concat(out);
  }
}
module.exports = { Encoder, changedRects, shifted };
