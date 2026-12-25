// Streaming video (Media Source Extensions) for a WebKit that was built without it: YouTube, Twitch, Vimeo and every site that
// uses hls.js or dash.js. The page hands over pieces of mp4 as usual. This script takes them apart into frames, joins sound and
// picture into one growing mp4 and sends that to the app (Stream.cs), which plays it into the page's own <video> element, where
// Windows decodes it. A growing file cannot be rewound, so each seek starts a new one, and the element shows the page the times,
// states and events of the whole film instead of those of the file.
(function (port) {
  'use strict';
  const app = window.webkit && webkit.messageHandlers && webkit.messageHandlers.stream;
  if (!app || window.MediaSource) return;
  const post = app.postMessage.bind(app);
  delete Object.getPrototypeOf(webkit).messageHandlers; // sites take it for the sign of an app's web view

  const SCALE = 90000, AHEAD = 6, START = 1.5, GAP = 0.35, KEEP = 20, LIMIT = { vide: 160e6, soun: 16e6 };
  const media = HTMLMediaElement.prototype, own = Object.getOwnPropertyDescriptors(media), video = Object.getOwnPropertyDescriptors(HTMLVideoElement.prototype);
  const get = (el, name) => (own[name] || video[name]).get.call(el), put = (el, name, v) => own[name].set.call(el, v);
  const players = new WeakMap(), urls = new Map();
  const soon = f => setTimeout(f, 0), fire = (at, type) => at.dispatchEvent(new Event(type)), error = (text, name) => new DOMException(text, name || 'InvalidStateError');

  // ---- mp4 ----
  const view = b => new DataView(b.buffer, b.byteOffset, b.byteLength), text = s => Uint8Array.from(s, c => c.charCodeAt(0)), name4 = (b, i) => String.fromCharCode(b[i], b[i + 1], b[i + 2], b[i + 3]);
  function join(list) { let n = 0; for (const x of list) n += x.length; const r = new Uint8Array(n); n = 0; for (const x of list) { r.set(x, n); n += x.length; } return r; }
  function u32(...v) { const r = new Uint8Array(v.length * 4), d = view(r); v.forEach((x, i) => d.setUint32(i * 4, x >>> 0)); return r; }
  function box(type, ...parts) { const b = join(parts); return join([u32(b.length + 8), text(type), b]); }
  function* boxes(b, s = 0, e = b.length) {
    const d = view(b);
    while (s + 8 <= e) {
      let n = d.getUint32(s), h = 8;
      if (n === 1 && s + 16 <= e) { n = d.getUint32(s + 8) * 4294967296 + d.getUint32(s + 12); h = 16; }
      if (n === 0) n = e - s;
      if (n < h || s + n > e) return;
      yield { type: name4(b, s + 4), start: s, body: s + h, end: s + n };
      s += n;
    }
  }
  function find(b, path, s, e) {
    let at = { body: s, end: e };
    for (const type of path.split('.')) { let hit = null; for (const x of boxes(b, at.body, at.end)) if (x.type === type) { hit = x; break; } if (!hit) return null; at = hit; }
    return at;
  }

  // The start of a stream (moov): what each of its tracks holds.
  function tracksOf(b, moov) {
    const d = view(b), out = [], extends_ = find(b, 'mvex', moov.body, moov.end);
    for (const k of boxes(b, moov.body, moov.end)) {
      if (k.type !== 'trak') continue;
      const tk = find(b, 'tkhd', k.body, k.end), md = find(b, 'mdia.mdhd', k.body, k.end), hd = find(b, 'mdia.hdlr', k.body, k.end), sd = find(b, 'mdia.minf.stbl.stsd', k.body, k.end);
      const entry = sd && boxes(b, sd.body + 8, sd.end).next().value;
      if (!tk || !md || !hd || !entry) continue;
      const t = { id: d.getUint32(tk.body + (b[tk.body] ? 20 : 12)), scale: d.getUint32(md.body + (b[md.body] ? 20 : 12)), kind: name4(b, hd.body + 8), codec: entry.type, entry: b.slice(entry.start, entry.end), dur: 0, size: 0, flags: 0 };
      if (t.kind === 'vide') {
        t.width = d.getUint16(entry.body + 24); t.height = d.getUint16(entry.body + 26);
        const c = find(b, 'avcC', entry.body + 78, entry.end);
        if (c) t.sets = parameterSets(b.slice(c.body, c.end));
        t.key = t.codec;
      } else if (t.kind === 'soun') {
        // The decoder's own settings; the boxes around them also hold bit rates, which differ between qualities.
        const c = find(b, 'esds', entry.body + 28, entry.end); let p = c ? c.body + 4 : 0, key = '';
        for (; c && p < c.end - 2; p++) if (b[p] === 5 && b[p - 1] !== 0x80) { let q = p + 1; while (b[q] & 0x80) q++; key = b.slice(q + 1, q + 1 + b[q]).join(); if (key) break; }
        t.key = t.codec + key;
      } else continue;
      if (extends_) for (const x of boxes(b, extends_.body, extends_.end)) if (x.type === 'trex' && d.getUint32(x.body + 4) === t.id) { t.dur = d.getUint32(x.body + 12); t.size = d.getUint32(x.body + 16); t.flags = d.getUint32(x.body + 20); }
      out.push(t);
    }
    return out;
  }
  function parameterSets(c) {
    const out = [], d = view(c); let p = 5;
    for (let g = 0; g < 2; g++) { let n = c[p++] & (g ? 255 : 31); while (n--) { const l = d.getUint16(p); out.push(u32(l), c.subarray(p + 2, p + 2 + l)); p += 2 + l; } }
    return join(out);
  }

  // A piece of a stream (moof and the mdat behind it) as frames, with times in seconds.
  function framesOf(b, moof, tracks) {
    const d = view(b), out = [];
    for (const f of boxes(b, moof.body, moof.end)) {
      if (f.type !== 'traf') continue;
      const h = find(b, 'tfhd', f.body, f.end), track = h && tracks.find(t => t.id === d.getUint32(h.body + 4)) || tracks.length === 1 && tracks[0];
      if (!h || !track) continue;
      const has = d.getUint32(h.body) & 0xffffff; let p = h.body + 8, base = moof.start, { dur, size, flags } = track;
      if (has & 1) { base = d.getUint32(p) * 4294967296 + d.getUint32(p + 4); p += 8; if (!(has & 0x20000) && base > b.length) base = moof.start; }
      if (has & 2) p += 4;
      if (has & 8) { dur = d.getUint32(p); p += 4; }
      if (has & 16) { size = d.getUint32(p); p += 4; }
      if (has & 32) flags = d.getUint32(p);
      const q = find(b, 'tfdt', f.body, f.end); let t = !q ? 0 : b[q.body] ? d.getUint32(q.body + 4) * 4294967296 + d.getUint32(q.body + 8) : d.getUint32(q.body + 4), at = base;
      for (const r of boxes(b, f.body, f.end)) {
        if (r.type !== 'trun') continue;
        const has = d.getUint32(r.body) & 0xffffff, signed = b[r.body], n = d.getUint32(r.body + 4); let p = r.body + 8, first = null;
        if (has & 1) { at = base + d.getInt32(p); p += 4; }
        if (has & 4) { first = d.getUint32(p); p += 4; }
        for (let i = 0; i < n; i++) {
          let dur1 = dur, size1 = size, flags1 = i === 0 && first !== null ? first : flags, shift = 0;
          if (has & 0x100) { dur1 = d.getUint32(p); p += 4; }
          if (has & 0x200) { size1 = d.getUint32(p); p += 4; }
          if (has & 0x400) { flags1 = d.getUint32(p); p += 4; }
          if (has & 0x800) { shift = signed ? d.getInt32(p) : d.getUint32(p); p += 4; }
          if (at + size1 > b.length) return out;
          out.push({ track, dts: t / track.scale, pts: (t + shift) / track.scale, dur: dur1 / track.scale, key: track.kind === 'soun' || !(flags1 & 0x10000), data: b.subarray(at, at + size1) });
          at += size1; t += dur1;
        }
      }
    }
    return out;
  }

  const matrix = [0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x40000000];
  function moovBox(tracks, length) {
    const trak = (t, i) => {
      const v = t.kind === 'vide';
      return box('trak', box('tkhd', u32(7, 0, 0, i + 1, 0, 0, 0, 0, 0, v ? 0 : 0x1000000, ...matrix, v ? t.width << 16 : 0, v ? t.height << 16 : 0)),
        box('mdia', box('mdhd', u32(0, 0, 0, SCALE, 0, 0x55c40000)), box('hdlr', u32(0, 0), text(t.kind), u32(0, 0, 0, 0)),
          box('minf', v ? box('vmhd', u32(1, 0, 0)) : box('smhd', u32(0, 0)), box('dinf', box('dref', u32(0, 1), box('url ', u32(1)))),
            box('stbl', box('stsd', u32(0, 1), t.entry), box('stts', u32(0, 0)), box('stsc', u32(0, 0)), box('stsz', u32(0, 0, 0)), box('stco', u32(0, 0))))));
    };
    return join([box('ftyp', text('iso6'), u32(0), text('iso6mp41')),
      box('moov', box('mvhd', u32(0, 0, 0, 1000, Math.round((length > 0 && length < 4e6 ? length : 86400) * 1000), /* a file without a length stalls every few seconds; live streams get a day */ 0x10000, 0x1000000, 0, 0, ...matrix, 0, 0, 0, 0, 0, 0, tracks.length + 1)), ...tracks.map(trak), box('mvex', ...tracks.map((t, i) => box('trex', u32(0, i + 1, 1, 0, 0, 0)))))]);
  }
  let sequence = 1;
  function moofBox(id, list) { // list: { dts, pts, dur, key, data }, times in SCALE units
    const head = offset => box('moof', box('mfhd', u32(0, sequence)), box('traf', box('tfhd', u32(0x20000, id)), box('tfdt', u32(0x1000000, Math.floor(list[0].dts / 4294967296), list[0].dts)),
      box('trun', u32(0x1000f01, list.length, offset, ...list.flatMap(f => [f.dur, f.data.length, f.key ? 0x2000000 : 0x1010000, f.pts - f.dts])))));
    const size = head(0).length, bytes = list.reduce((n, f) => n + f.data.length, 0), r = join([head(size + 8), u32(8 + bytes), text('mdat'), ...list.map(f => f.data)]);
    sequence++;
    return r;
  }
  const filler = join([u32(65536), text('free'), new Uint8Array(65528)]); // Windows reads in blocks of this size and holds back an unfinished one

  // ---- what the page asks for: MediaSource and SourceBuffer ----
  const handlers = (c, types) => { for (const type of types) { const slot = Symbol(type); Object.defineProperty(c.prototype, 'on' + type, { configurable: true, enumerable: true, get() { return this[slot] ? this[slot].f : null; }, set(f) { if (this[slot]) this.removeEventListener(type, this[slot]); this[slot] = null; if (typeof f === 'function') { const h = e => f.call(this, e); h.f = f; this[slot] = h; this.addEventListener(type, h); } } }); } };
  class Ranges { constructor(list) { this.list = list; Object.defineProperty(this, 'list', { enumerable: false }); } get length() { return this.list.length; } start(i) { return this.at(i)[0]; } end(i) { return this.at(i)[1]; } at(i) { if (!(i >= 0 && i < this.list.length)) throw error('The index is not in the allowed range.', 'IndexSizeError'); return this.list[i]; } }
  Object.defineProperty(Ranges.prototype, Symbol.toStringTag, { value: 'TimeRanges' });
  const both = (a, b) => { const out = []; for (const x of a) for (const y of b) { const s = Math.max(x[0], y[0]), e = Math.min(x[1], y[1]); if (e > s) out.push([s, e]); } return out; };

  class SourceBufferList extends EventTarget { constructor() { super(); Object.defineProperty(this, 'all', { value: [] }); } get length() { return this.all.length; } [Symbol.iterator]() { return this.all[Symbol.iterator](); } item(i) { return this.all[i]; } set_(list) { for (let i = 0; i < Math.max(list.length, this.all.length); i++) if (i < list.length) this[i] = list[i]; else delete this[i]; this.all.splice(0, 9, ...list); } }
  handlers(SourceBufferList, ['addsourcebuffer', 'removesourcebuffer']);

  class SourceBuffer extends EventTarget {
    constructor(source, type) {
      super();
      const s = { source, type, updating: false, offset: 0, from: 0, to: Infinity, mode: 'segments', parts: [], bytes: 0, need: 8, tracks: null, lists: {}, size: 0, ranges: null, job: 0, groupEnd: 0, group: null };
      Object.defineProperty(this, 's', { value: s });
    }
    get updating() { return this.s.updating; }
    get buffered() { this.check(); return new Ranges(rangesOf(this)); }
    get mode() { return this.s.mode; }
    set mode(v) { this.idle(); if (v !== 'segments' && v !== 'sequence') return; if (v === 'sequence') this.s.group = this.s.groupEnd; this.s.mode = v; }
    get timestampOffset() { return this.s.offset; }
    set timestampOffset(v) { v = +v; if (!isFinite(v)) throw new TypeError('The value is not a finite number.'); this.idle(); this.s.offset = v; if (this.s.mode === 'sequence') this.s.group = v; }
    get appendWindowStart() { return this.s.from; }
    set appendWindowStart(v) { this.idle(); if (!(v >= 0 && v < this.s.to)) throw new TypeError('The start is outside the window.'); this.s.from = +v; }
    get appendWindowEnd() { return this.s.to; }
    set appendWindowEnd(v) { this.idle(); if (!(v > this.s.from)) throw new TypeError('The end is outside the window.'); this.s.to = +v; }
    check() { if (!this.s.source) throw error('This SourceBuffer has been removed from the parent media source.'); }
    idle() { this.check(); if (this.s.updating) throw error('This SourceBuffer is still processing an earlier call.'); }
    appendBuffer(data) {
      this.idle();
      const m = this.s.source.m, raw = data instanceof ArrayBuffer ? new Uint8Array(data) : ArrayBuffer.isView(data) ? new Uint8Array(data.buffer, data.byteOffset, data.byteLength) : null;
      if (!raw) throw new TypeError('The data is not an ArrayBuffer or ArrayBufferView.');
      if (m.player && m.player.failed) throw error('The media element has an error.');
      const limit = LIMIT[/^audio/.test(this.s.type) ? 'soun' : 'vide'];
      if (this.s.size + raw.length > limit) { evict(this, m.player ? m.player.time() - KEEP : 0); if (this.s.size + raw.length > limit) throw error('The buffer is full.', 'QuotaExceededError'); }
      reopen(m);
      const bytes = raw.slice();
      this.work(() => { take(this, bytes); });
    }
    remove(start, end) {
      this.idle();
      if (!(start >= 0) || isNaN(this.s.source.m.duration) || start > this.s.source.m.duration || !(end > start)) throw new TypeError('The range is not valid.');
      reopen(this.s.source.m);
      this.work(() => { cut(this, start, end); });
    }
    abort() {
      this.check();
      if (this.s.source.m.state !== 'open') throw error('The media source is not open.');
      const s = this.s;
      if (s.updating) { clearTimeout(s.job); s.updating = false; fire(this, 'abort'); fire(this, 'updateend'); }
      Object.assign(s, { parts: [], bytes: 0, need: 8, from: 0, to: Infinity });
    }
    changeType(type) { this.idle(); if (!MediaSource.isTypeSupported(type)) throw error('The type is not supported.', 'NotSupportedError'); reopen(this.s.source.m); this.s.type = type; Object.assign(this.s, { parts: [], bytes: 0, need: 8 }); }
    work(f) {
      const s = this.s, m = s.source.m;
      s.updating = true;
      s.job = soon(() => {
        fire(this, 'updatestart');
        if (!s.updating) return;
        let bad = null;
        try { f(); } catch (e) { bad = e; }
        s.updating = false;
        if (bad) { console.warn('stream: ' + bad.message); fire(this, 'error'); fire(this, 'updateend'); if (m.player) m.player.fail(3, bad.message); return; }
        if (m.player) m.player.changed();
        fire(this, 'update'); fire(this, 'updateend');
      });
    }
  }
  handlers(SourceBuffer, ['updatestart', 'update', 'updateend', 'error', 'abort']);

  const reopen = m => { if (m.state === 'ended') { m.state = 'open'; soon(() => fire(m.me, 'sourceopen')); } };

  // Bytes come in any pieces; whole boxes are used as soon as they are there.
  function take(buffer, bytes) {
    const s = buffer.s;
    s.parts.push(bytes); s.bytes += bytes.length;
    if (s.bytes < s.need) return;
    const b = s.parts.length === 1 ? s.parts[0] : join(s.parts), d = view(b);
    let at = 0, moof = null;
    for (;;) {
      s.need = at + 8;
      if (b.length < s.need) break;
      let n = d.getUint32(at);
      if (n === 1) { s.need = at + 16; if (b.length < s.need) break; n = d.getUint32(at + 8) * 4294967296 + d.getUint32(at + 12); }
      const type = name4(b, at + 4);
      if (n < 8 || !/^[\w ©-]{4}$/.test(type)) throw new Error('the data is not mp4');
      s.need = at + n;
      if (b.length < s.need) break;
      if (type === 'moov') {
        const tracks = tracksOf(b, { body: at + 8, end: at + n });
        if (!tracks.length || tracks.some(t => !/^(avc[13]|mp4a)$/.test(t.codec))) throw new Error('unsupported codec ' + tracks.map(t => t.codec));
        s.tracks = tracks;
        // without a length from the page the first head says it, or that there is none
        if (isNaN(s.source.m.duration)) { const body = at + 8, end = at + n, h = find(b, 'mvhd', body, end), x = find(b, 'mvex.mehd', body, end), long = h && b[h.body], v = !h ? 0 : x ? (b[x.body] ? d.getUint32(x.body + 4) * 4294967296 + d.getUint32(x.body + 8) : d.getUint32(x.body + 4)) : long ? d.getUint32(h.body + 24) * 4294967296 + d.getUint32(h.body + 28) : d.getUint32(h.body + 16); setDuration(s.source.m, v > 0 ? v / d.getUint32(h.body + (long ? 20 : 12)) : Infinity); }
      }
      else if (type === 'moof') moof = at;
      // The frames of a moof lie in the mdat behind it, at places counted from the start of the moof.
      else if (type === 'mdat' && moof !== null) {
        if (!s.tracks) throw new Error('a piece came before the start of its stream');
        const piece = b.subarray(moof, at + n); moof = null;
        store(buffer, framesOf(piece, boxes(piece).next().value, s.tracks));
      }
      at += n;
    }
    if (moof !== null) at = moof;
    s.parts = at < b.length ? [b.subarray(at)] : []; s.bytes = b.length - at; s.need -= at;
  }

  // New frames take the place of the ones they overlap.
  function store(buffer, frames) {
    const s = buffer.s;
    if (!frames.length) return;
    if (s.mode === 'sequence' && s.group !== null) { s.offset = s.group - Math.min(...frames.map(f => f.pts)); s.group = null; }
    for (const kind of new Set(frames.map(f => f.track.kind))) {
      let add = frames.filter(f => f.track.kind === kind), open = kind === 'soun';
      for (const f of add) { f.dts += s.offset; f.pts += s.offset; }
      add = add.filter(f => { const inside = f.pts >= s.from - 1e-3 && f.pts + f.dur <= s.to + 1e-3; if (!inside) { if (f.key || f.dts >= s.to) open = kind === 'soun'; return false; } if (f.key || !open && follows(s.lists[kind], f)) open = true; return open; });
      if (!add.length) continue;
      // A piece can go on inside a group of pictures: its first ones are shown before the last one that is here already, which has to stay.
      const old = add[0].key ? [] : (s.lists[kind] || []).filter(f => f.dts < add[0].dts), last = old[old.length - 1], on = last && Math.abs(last.dts + last.dur - add[0].dts) < 0.1;
      const a = Math.max(add.reduce((m, f) => Math.min(m, f.pts), Infinity), on ? old.reduce((m, f) => Math.max(m, f.pts + f.dur), 0) : 0), e = add.reduce((m, f) => Math.max(m, f.pts + f.dur), 0);
      s.groupEnd = Math.max(e, 0);
      const list = without(s, kind, a, e);
      let i = list.length; while (i > 0 && list[i - 1].dts > add[0].dts) i--;
      s.lists[kind] = list.slice(0, i).concat(add, list.slice(i));
      for (const f of add) s.size += f.data.length;
      if (isFinite(s.source.m.duration) && e > s.source.m.duration) setDuration(s.source.m, e);
    }
    s.ranges = null;
  }
  // Frames that continue the last stored group may start without a key frame.
  const follows = (list, f) => !!list && list.some(x => Math.abs(x.dts + x.dur - f.dts) < 0.1);
  // The frames of one kind outside a span; ones that need a removed frame go as well.
  function without(s, kind, a, e) {
    const list = s.lists[kind] || [], out = []; let broken = false;
    for (const f of list) { const mid = f.pts + f.dur / 2; if (mid >= a && mid < e) { broken = true; s.size -= f.data.length; continue; } if (f.key) broken = false; if (broken) { s.size -= f.data.length; continue; } out.push(f); }
    return out;
  }
  function cut(buffer, a, e) { const s = buffer.s; for (const kind in s.lists) s.lists[kind] = without(s, kind, a, e); s.ranges = null; }
  function evict(buffer, before) { const s = buffer.s; for (const kind in s.lists) { const list = s.lists[kind]; let i = 0; list.forEach((f, k) => { if (f.key && f.pts <= before) i = k; }); for (const f of list.slice(0, i)) s.size -= f.data.length; s.lists[kind] = list.slice(i); } s.ranges = null; }

  function rangesOf(buffer) {
    const s = buffer.s;
    if (s.ranges) return s.ranges;
    let out = null;
    for (const kind in s.lists) {
      const r = [];
      for (const f of [...s.lists[kind]].sort((x, y) => x.pts - y.pts)) { const last = r[r.length - 1]; if (last && f.pts <= last[1] + Math.max(0.05, f.dur * 1.5)) last[1] = Math.max(last[1], f.pts + f.dur); else r.push([Math.max(0, f.pts), f.pts + f.dur]); }
      out = out ? both(out, r) : r;
    }
    return s.ranges = out || [];
  }

  const setDuration = (m, v) => { if (Object.is(m.duration, v)) return; m.duration = v; if (m.player) m.player.durationChanged(); };

  class MediaSource extends EventTarget {
    constructor() { super(); Object.defineProperty(this, 'm', { value: { me: this, state: 'closed', duration: NaN, player: null, live: null, buffers: new SourceBufferList(), active: new SourceBufferList() } }); }
    get readyState() { return this.m.state; }
    get sourceBuffers() { return this.m.buffers; }
    get activeSourceBuffers() { return this.m.active; }
    get duration() { return this.m.state === 'closed' ? NaN : this.m.duration; }
    set duration(v) {
      v = +v;
      if (!(v >= 0)) throw new TypeError('The duration is not valid.');
      if (this.m.state !== 'open' || this.m.buffers.all.some(b => b.s.updating)) throw error('The media source is not open or still busy.');
      const last = Math.max(0, ...this.m.buffers.all.map(b => { const r = rangesOf(b); return r.length ? r[r.length - 1][1] : 0; }));
      setDuration(this.m, Math.max(v, last));
    }
    addSourceBuffer(type) {
      if (!type) throw new TypeError('The type is empty.');
      if (!MediaSource.isTypeSupported(type)) throw error('The type is not supported: ' + type, 'NotSupportedError');
      if (this.m.state !== 'open') throw error('The media source is not open.');
      if (this.m.buffers.length > 3) throw error('There are too many source buffers.', 'QuotaExceededError');
      const b = new SourceBuffer(this, String(type)), all = [...this.m.buffers.all, b];
      this.m.buffers.set_(all); this.m.active.set_(all);
      soon(() => fire(this.m.buffers, 'addsourcebuffer'));
      return b;
    }
    removeSourceBuffer(b) {
      if (!this.m.buffers.all.includes(b)) throw error('The source buffer is not part of this media source.', 'NotFoundError');
      if (b.s.updating) { clearTimeout(b.s.job); b.s.updating = false; fire(b, 'abort'); fire(b, 'updateend'); }
      b.s.source = null; b.s.lists = {};
      const all = this.m.buffers.all.filter(x => x !== b);
      this.m.buffers.set_(all); this.m.active.set_(all);
      soon(() => fire(this.m.buffers, 'removesourcebuffer'));
    }
    endOfStream(why) {
      if (this.m.state !== 'open' || this.m.buffers.all.some(b => b.s.updating)) throw error('The media source is not open or still busy.');
      this.m.state = 'ended';
      soon(() => fire(this, 'sourceended'));
      if (why) { if (this.m.player) this.m.player.fail(why === 'network' ? 2 : 3, 'The page ended the stream: ' + why); return; }
      const last = Math.max(0, ...this.m.buffers.all.map(b => { const r = rangesOf(b); return r.length ? r[r.length - 1][1] : 0; }));
      if (last) setDuration(this.m, last);
      if (this.m.player) this.m.player.changed();
    }
    setLiveSeekableRange(a, e) { if (this.m.state !== 'open') throw error('The media source is not open.'); if (!(a >= 0 && e >= a)) throw new TypeError('The range is not valid.'); this.m.live = [a, e]; }
    clearLiveSeekableRange() { this.m.live = null; }
    static get canConstructInDedicatedWorker() { return false; }
    // H.264 and AAC in mp4, which every Windows decodes. Sites also ask with impossible sizes, to find out who says yes to everything.
    static isTypeSupported(type) {
      const m = /^\s*(video|audio)\/mp4\s*(?:;(.*))?$/i.exec(type);
      if (!m) return false;
      const rest = m[2] || '', codecs = /codecs\s*=\s*(?:"([^"]*)"|'([^']*)'|([^;\s]*))/i.exec(rest);
      if (!codecs) return !/codecs/i.test(rest);
      for (const [, k, v] of rest.replace(codecs[0], '').matchAll(/([\w-]+)\s*=\s*"?([^";]*)"?/g)) {
        const n = parseFloat(v), top = { width: 4096, height: 2304, framerate: 120, bitrate: 3e8, channels: 8 }[k.toLowerCase()];
        if (top && !(n <= top) || /^eotf$/i.test(k) && v.trim() !== 'bt709' || /^(cryptoblockformat|tunnelmode|decode-to-texture)$/i.test(k) && v !== 'false') return false;
      }
      const list = (codecs[1] || codecs[2] || codecs[3] || '').split(',').map(x => x.trim()).filter(Boolean);
      return list.length > 0 && list.every(c => /^mp4a\.40\.(0?2|0?5|29)$/i.test(c) || m[1].toLowerCase() === 'video' && /^avc[13]\.(42|4d|58|64)[0-9a-f]{2}([0-9a-f]{2})$/i.test(c) && parseInt(c.slice(-2), 16) <= 52);
    }
  }
  handlers(MediaSource, ['sourceopen', 'sourceended', 'sourceclose']);

  // ---- the player behind one <video> or <audio> element ----
  // Events of the growing file are not the page's business; the page gets those of the film.
  const hidden = ['loadstart', 'progress', 'suspend', 'abort', 'emptied', 'stalled', 'loadedmetadata', 'loadeddata', 'canplay', 'canplaythrough', 'playing', 'waiting', 'seeking', 'seeked', 'ended', 'durationchange', 'timeupdate', 'play', 'pause', 'ratechange', 'volumechange', 'resize', 'error'];
  const trusted = Object.getOwnPropertyDescriptor(new Event('x'), 'isTrusted');
  const sift = e => { const p = e.isTrusted && players.get(e.target); if (p) { e.stopImmediatePropagation(); p.native(e.type); } };
  for (const type of hidden) window.addEventListener(type, sift, true);

  class Player {
    constructor(el, m, url) {
      Object.assign(this, { el, m, url, ready: 0, paused: get(el, 'paused'), auto: get(el, 'paused'), rate: get(el, 'defaultPlaybackRate'), usual: get(el, 'defaultPlaybackRate'), target: 0, seeking: false, ended: false, failed: null, session: null, waits: [], shown: null, count: 0, told: 0, moved: 0, patience: 2000, errors: 0, sound: get(el, 'muted') + ' ' + get(el, 'volume') });
      m.player = this; players.set(el, this);
      for (const type of hidden) el.addEventListener(type, sift, true);
      // The real address of the file stays out of the page's sight.
      const p = this, attr = name => String(name).toLowerCase() === 'src';
      el.getAttribute = function (n) { return attr(n) ? p.url || null : Element.prototype.getAttribute.call(this, n); };
      el.hasAttribute = function (n) { return attr(n) ? !!p.url : Element.prototype.hasAttribute.call(this, n); };
      el.setAttribute = function (n, v) { if (attr(n)) this.src = v; else Element.prototype.setAttribute.call(this, n, v); };
      el.removeAttribute = function (n) { if (attr(n)) { p.detach(); Element.prototype.removeAttribute.call(this, n); } else Element.prototype.removeAttribute.call(this, n); };
      // a film that the page forgot can go
      const me = new WeakRef(this), timer = this.timer = setInterval(() => { const p = me.deref(); if (p) p.tick(); else clearInterval(timer); }, 200);
      soon(() => { if (players.get(el) !== this) return; fire(el, 'loadstart'); m.state = 'open'; fire(m.me, 'sourceopen'); });
    }
    detach() {
      const { el, m } = this;
      if (players.get(el) !== this) return;
      players.delete(el); clearInterval(this.timer);
      for (const type of hidden) el.removeEventListener(type, sift, true);
      for (const n of ['getAttribute', 'hasAttribute', 'setAttribute', 'removeAttribute']) delete el[n];
      this.stop(); this.settle(error('The operation was aborted.', 'AbortError'));
      Element.prototype.removeAttribute.call(el, 'src'); put(el, 'defaultPlaybackRate', this.usual); own.load.value.call(el);
      m.player = null; m.state = 'closed'; m.duration = NaN;
      for (const b of m.buffers.all) { clearTimeout(b.s.job); b.s.source = null; b.s.lists = {}; }
      m.buffers.set_([]); m.active.set_([]);
      soon(() => fire(m.me, 'sourceclose'));
    }
    get length() { return this.m.duration; }
    time() {
      const s = this.session;
      if (this.seeking || !s) return this.target;
      if (this.ended) return isFinite(this.length) ? this.length : s.end;
      return Math.min(s.from + get(this.el, 'currentTime'), Math.max(s.end, s.from));
    }
    ranges() {
      const all = this.m.buffers.all.filter(b => Object.keys(b.s.lists).length || b.s.tracks);
      if (!all.length || all.length < this.m.buffers.length) return [];
      let lists = all.map(rangesOf);
      if (this.m.state === 'ended') { const last = Math.max(...lists.map(r => r.length ? r[r.length - 1][1] : 0)); lists = lists.map(r => r.map((x, i) => i === r.length - 1 ? [x[0], last] : x)); }
      return lists.reduce(both);
    }
    seekable() { const d = this.length, r = this.ranges(); if (d === Infinity) { const l = this.m.live; return l ? [[r.length ? Math.min(l[0], r[0][0]) : l[0], r.length ? Math.max(l[1], r[r.length - 1][1]) : l[1]]] : r.length ? [[0, r[r.length - 1][1]]] : []; } return d > 0 ? [[0, d]] : []; }
    // How far the film goes on from a moment without a hole.
    until(t) { let e = t; for (const r of this.ranges()) if (r[0] <= e + GAP && r[1] > e) e = r[1]; return e; }

    tracks() { const out = []; for (const b of this.m.buffers.all) for (const t of b.s.tracks || []) if (!out.some(x => x.t.kind === t.kind)) out.push({ b, t }); return out.sort(x => x.t.kind === 'vide' ? -1 : 1); }
    setReady(v) {
      const was = this.ready, el = this.el;
      if (was === v) return;
      this.ready = v;
      if (v < 1) return;
      if (was < 1) { this.see(this.tracks().map(x => x.t).find(t => t.kind === 'vide')); fire(el, 'durationchange'); fire(el, 'loadedmetadata'); if (this.shown) fire(el, 'resize'); }
      if (was < 2 && v >= 2 && !this.loaded) { this.loaded = true; fire(el, 'loadeddata'); }
      if (was < 3 && v >= 3) { fire(el, 'canplay'); if (this.auto && this.paused && get(el, 'autoplay')) this.play(true).catch(() => { }); }
      if (was < 4 && v >= 4) fire(el, 'canplaythrough');
    }
    see(track) { if (!track || this.shown && this.shown.width === track.width && this.shown.height === track.height) return; const first = !this.shown; this.shown = track; if (!first) fire(this.el, 'resize'); }
    durationChanged() { if (this.ready >= 1) fire(this.el, 'durationchange'); }

    // Called after every change of the buffers and five times a second.
    changed() { fire(this.el, 'progress'); this.tick(); }
    tick() {
      const { el, m } = this;
      if (this.failed || !m.buffers.length || players.get(el) !== this) return;
      const all = this.tracks();
      if (m.buffers.all.some(b => !b.s.tracks)) return;
      if (this.ready < 1) this.setReady(1);
      const now = this.time(), end = this.until(now), rest = end - now, complete = m.state === 'ended' && end >= this.length - GAP;
      if (this.ended) return;
      if (!this.session) {
        if (rest >= START || complete && rest > 0) this.open(now, all);
        else if (complete && !(rest > 0) && this.length > 0 && now >= this.length - GAP) { this.seeking && this.arrived(); this.finish(); }
        return;
      }
      const s = this.session;
      this.send();
      if (!s.live) { if (this.sleeps && get(el, 'readyState') >= 2) this.started(); return; } // the first picture is not there yet
      if (s.closed && !this.paused && now < this.told - 0.3) { this.over(); return; } // the file has ended; with "loop" WebKit does not say so
      // Now and then Windows never gets going after a jump. A new file at the same moment does.
      const clock = performance.now();
      if (Math.abs(now - this.told) > 1e-3 || this.paused || !this.rate || s.dry || s.closed) { this.moved = clock; if (now > s.from + 1) this.patience = 2000; }
      else if (clock - this.moved > this.patience) { this.patience *= 2; this.restart(); return; }
      this.count += Math.max(0, now - this.told) < 2 ? Math.max(0, now - this.told) : 0; this.told = now;
      while (s.sizes.length > 1 && s.sizes[1][0] <= now) s.sizes.shift();
      if (s.sizes.length) this.see(s.sizes[0][1]);
      const left = s.end - now;
      if (s.closed && left < 0.08 && !this.paused) { this.over(); return; }
      if (!s.dry && left < 0.12 && !s.closed) { s.dry = true; s.hold = true; this.halt(); this.setReady(2); if (!this.paused) fire(el, 'waiting'); }
      else if (s.dry && (left > 1 || s.closed)) { s.dry = false; this.setReady(3); if (!this.paused && this.rate) { s.resumes = true; this.start(); } }
      if (!s.dry) this.setReady(rest > 3 || complete ? 4 : rest > 0.1 ? 3 : 2);
    }

    // A new file that starts at this moment of the film.
    open(from, all) {
      this.stop();
      const id = Array.from(crypto.getRandomValues(new Uint8Array(16)), x => x.toString(16).padStart(2, '0')).join('');
      this.session = { id, from, end: from, heads: all.map(x => (x.b.s.lists[x.t.kind].find(f => f.pts + f.dur > from + 0.002) || { track: x.t }).track), next: all.map(() => ({ frame: null, last: -1, floor: 0 })), sizes: [], closed: false, live: false, dry: false, hold: false };
      this.write(moovBox(this.session.heads, this.length - from));
      this.send();
      put(this.el, 'src', 'httpd://127.0.0.1:' + port + '/' + id);
      const rate = this.rate || 1;
      put(this.el, 'defaultPlaybackRate', rate); put(this.el, 'playbackRate', rate);
      if (this.paused) { this.sleeps = true; own.load.value.call(this.el); } else this.start();
    }
    stop() { const s = this.session; if (s) { this.session = null; this.sleeps = false; post('x' + s.id); } }
    write(bytes) { const id = this.session.id; for (let i = 0; i < bytes.length; i += 262144) { const part = bytes.subarray(i, i + 262144); let t = ''; for (let k = 0; k < part.length; k += 8192) t += String.fromCharCode.apply(null, part.subarray(k, k + 8192)); post('d' + id + t); } }

    // Sends what the film has, up to a few seconds ahead of the picture.
    send() {
      const s = this.session, all = this.tracks(), parts = [];
      if (s.closed) return;
      if (all.length !== s.heads.length || all.some((x, i) => x.t.kind !== s.heads[i].kind)) { this.restart(); return; }
      const now = this.time(), limit = Math.min(now + AHEAD * Math.max(1, this.rate || 1), this.until(Math.max(s.end, now)));
      // Live streams come frame by frame. Passed on like that, with the empty block each time, Windows stops for a moment every few seconds.
      if (s.live && this.m.state !== 'ended' && limit - s.end < 0.5 && s.end - now > 2) return;
      for (let from = s.end; from < limit - 1e-3;) {
        const to = Math.min(from + 0.5, limit);
        for (let i = 0; i < all.length; i++) {
          const list = this.pick(all[i].b.s.lists[all[i].t.kind] || [], s, i, to);
          if (!list) { if (parts.length) this.write(join(parts)); s.closed = s.other = true; post('c' + s.id); return; }
          if (list.length) parts.push(moofBox(i + 1, list));
        }
        s.end = from = to;
      }
      const over = this.m.state === 'ended' && s.end >= this.until(now) - 1e-3 && s.end >= this.length - GAP;
      if (!parts.length && !over) return;
      parts.push(filler); this.write(join(parts));
      if (over) { s.closed = true; post('c' + s.id); }
    }
    // The frames of one track up to a moment, with their times in the file; null when they need another decoder.
    pick(list, s, i, to) {
      const n = s.next[i], head = s.heads[i], video = head.kind === 'vide', tick = t => Math.round((t - s.from) * SCALE);
      let k = n.frame ? list.indexOf(n.frame) + 1 : 0, early = [], add = [];
      const jump = !k;
      if (jump) {
        // The start, or the page has put other frames in place of the next ones: go on at the same moment. The picture needs the key
        // frame before it, so the frames in between go to the decoder at once, too short to be seen.
        k = list.findIndex(f => tick(f.pts + f.dur) > n.floor + 180);
        if (k < 0) return [];
        while (k > 0 && !list[k].key) k--;
      }
      for (; k < list.length && (list[k].dts < to || list[k].pts < to); k++) { if (list[k].track.key !== head.key) { if (add.length) break; return null; } add.push(list[k]); }
      if (jump && video) early = add.filter(f => tick(f.pts) < n.floor - 90).map(f => f.pts).sort((a, b) => a - b);
      if (jump && !video) add = add.filter(f => tick(f.pts + f.dur / 2) > n.floor);
      const out = add.map(f => {
        const dts = n.last = Math.max(n.last + 1, tick(f.dts)), at = early.indexOf(f.pts), pts = !video ? dts : at >= 0 ? n.floor + at : jump ? Math.max(n.floor + early.length, tick(f.pts)) : tick(f.pts);
        if (video && f.track !== n.track) { if (n.track) s.mixed = true; n.track = f.track; s.sizes.push([f.pts, f.track]); }
        return { dts, pts, dur: 0, key: f.key, data: f.key && f.track.sets && s.mixed ? join([f.track.sets, f.data]) : f.data, own: f.dur };
      });
      out.forEach((x, i) => { x.dur = i + 1 < out.length ? out[i + 1].dts - x.dts : Math.max(1, Math.round(x.own * SCALE)); });
      if (add.length) { n.frame = add[add.length - 1]; n.floor = add.reduce((m, f) => Math.max(m, tick(f.pts + f.dur)), n.floor); }
      return out;
    }
    restart() { const t = this.time(); this.stop(); this.target = t; }

    start() { // lets the file run
      const s = this.session;
      const p = own.play.value.call(this.el);
      if (p) p.catch(e => { if (this.session === s && e.name === 'NotAllowedError' && !this.paused) { this.paused = true; fire(this.el, 'pause'); this.settle(e); } });
    }
    started() { // the first picture of a file is there
      const s = this.session;
      if (!s || s.live || s.asked) return;
      if (this.paused || get(this.el, 'muted') || !s.heads.some(h => h.kind === 'soun')) { this.go(s); return; }
      // Only now WebKit knows that the film has sound, and whether it wanted a click for that.
      s.asked = true;
      const p = own.play.value.call(this.el); let no = null;
      if (p) p.catch(e => { no = e; });
      soon(() => {
        if (this.session !== s) return;
        s.asked = false;
        if (no && no.name === 'NotAllowedError' && !this.paused) { this.paused = true; s.hold = true; this.halt(); this.go(s); fire(this.el, 'pause'); this.settle(no); } else this.go(s);
      });
    }
    go(s) {
      if (s.live) return;
      s.live = true; this.sleeps = false; this.told = s.from; this.moved = performance.now();
      if (this.seeking) this.arrived();
      this.setReady(3);
      if (!this.paused) this.playing();
      if (!this.rate) { s.hold = true; this.halt(); } // speed 0: some players hold the picture that way
      this.tick();
    }
    arrived() { this.seeking = false; fire(this.el, 'timeupdate'); fire(this.el, 'seeked'); }
    playing() { fire1(this.el, 'playing'); this.settle(); }
    settle(e) { for (const w of this.waits.splice(0)) e ? w[1](e) : w[0](); }
    over() { if (this.session.other) { const t = this.session.end; this.stop(); this.target = t; this.tick(); } else this.finish(); } // the end of the film, or of what this decoder can play
    finish() {
      this.ended = true; this.target = this.length;
      if (get(this.el, 'loop')) { this.seek(0); return; }
      if (this.session) { this.session.hold = true; this.halt(); }
      fire(this.el, 'timeupdate');
      if (!this.paused) { this.paused = true; fire(this.el, 'pause'); }
      fire(this.el, 'ended'); this.settle();
    }
    fail(code, message) {
      if (this.failed) return;
      const e = Object.create(MediaError.prototype); Object.defineProperties(e, { code: { value: code }, message: { value: message || '' } });
      this.failed = e; this.stop();
      fire(this.el, 'error'); this.settle(error('The element has no supported sources.', 'NotSupportedError'));
    }
    native(type) {
      const s = this.session;
      if (!s) return;
      if (type === 'playing') { s.hold = false; if (!s.live) this.started(); else if (s.resumes) { s.resumes = false; this.playing(); } }
      else if (type === 'timeupdate') { if (s.live && !this.paused) { this.tick(); if (!this.ended && !this.seeking) fire(this.el, 'timeupdate'); } }
      else if (type === 'seeking') { const t = get(this.el, 'currentTime'); if (s.live && !this.ended && (t > 0 || !s.closed)) this.seek(s.from + t); } // the controls of WebKit
      else if (type === 'ended') { if (s.closed && !this.ended) this.over(); }
      // Not from the page: the element left the document, or a key of the keyboard was pressed.
      else if (type === 'pause') { if (s.closed) this.tick(); if (this.session === s && !s.hold && !this.paused && s.live && !this.ended && !get(this.el, 'ended') && get(this.el, 'paused')) { this.paused = true; fire(this.el, 'pause'); } }
      else if (type === 'play') { if (this.paused && s.live && !this.ended && !get(this.el, 'paused')) { this.paused = false; s.resumes = true; fire(this.el, 'play'); } }
      else if (type === 'volumechange') { const now = get(this.el, 'muted') + ' ' + get(this.el, 'volume'); if (now !== this.sound) { this.sound = now; fire(this.el, type); } }
      else if (type === 'error' && get(this.el, 'error')) { if (++this.errors > 3) this.fail(3, get(this.el, 'error').message); else this.restart(); }
    }

    // WebKit ignores pause() without a click while there is sound; what it says about the volume meanwhile stays here (see native).
    halt() {
      const el = this.el;
      own.pause.value.call(el);
      if (get(el, 'paused')) return;
      const muted = get(el, 'muted');
      put(el, 'muted', true); own.pause.value.call(el); put(el, 'muted', muted);
    }

    play(auto) {
      const el = this.el;
      if (this.failed) return Promise.reject(error('The element has no supported sources.', 'NotSupportedError'));
      if (this.ended) this.seek(0);
      const was = this.paused, s = this.session;
      this.paused = this.auto = false;
      if (was) { fire1(el, 'play'); if (this.ready < 3) fire1(el, 'waiting'); }
      if (!was && s && s.live && !s.dry) return Promise.resolve();
      const done = new Promise((yes, no) => this.waits.push([yes, no]));
      if (s && s.live && !this.rate) this.playing();
      else if (s && !s.dry) { s.resumes = s.live; this.start(); }
      // A click has to count now, not when the film's data is there.
      else if (!s && !auto) { const idle = get(el, 'networkState') !== 0, p = own.play.value.call(el); if (p) p.catch(e => { if (e.name === 'NotAllowedError' && !this.paused) { this.paused = true; fire(el, 'pause'); this.settle(e); } }); if (idle) own.pause.value.call(el); }
      return done;
    }
    pause() {
      this.auto = false;
      if (this.paused) return;
      this.paused = true;
      if (this.session) { this.session.hold = true; this.halt(); if (!this.session.live) this.sleeps = true; }
      fire1(this.el, 'timeupdate'); fire1(this.el, 'pause');
      this.settle(error('The operation was aborted.', 'AbortError'));
    }
    seek(t) {
      t = Math.max(0, +t);
      if (isFinite(this.length)) t = Math.min(t, this.length);
      if (this.ready < 1) { this.target = t; return; }
      // Players that see no progress for a second nudge the time a little. The file on its way will do; a new one would start all over.
      const s = this.session;
      if (s && !s.live && !this.paused && t >= s.from && t < s.from + 0.3) { this.target = t; this.seeking = true; fire1(this.el, 'seeking'); return; }
      this.stop(); this.ended = false; this.seeking = true; this.target = t; this.errors = 0;
      this.halt();
      soon(() => { if (this.seeking) fire(this.el, 'seeking'); });
      this.setReady(1);
      clearTimeout(this.soonTick); this.soonTick = soon(() => { if (!this.paused && this.seeking) fire(this.el, 'waiting'); this.tick(); });
    }
  }
  const fire1 = (el, type) => soon(() => fire(el, type));

  // ---- the element as the page sees it ----
  const define = (at, name, d) => Object.defineProperty(at, name, Object.assign({ configurable: true, enumerable: true }, d));
  function show(name, read, write) {
    const d = own[name] || video[name], at = own[name] ? media : HTMLVideoElement.prototype;
    if (!d || !d.get) return;
    define(at, name, { get() { const p = players.get(this); return p ? read(p) : d.get.call(this); }, set: d.set || write ? function (v) { const p = players.get(this); if (p && write) write(p, v); else if (d.set) d.set.call(this, v); } : undefined });
  }
  show('currentTime', p => p.time(), (p, v) => { if (!isFinite(v)) throw new TypeError('The provided double value is non-finite.'); p.seek(v); });
  show('duration', p => p.ready < 1 ? NaN : p.length);
  show('buffered', p => new Ranges(p.ranges()));
  show('seekable', p => new Ranges(p.ready < 1 ? [] : p.seekable()));
  show('played', p => new Ranges(p.count > 0 ? [[Math.max(0, p.time() - p.count), p.time()]] : []));
  show('readyState', p => p.ready);
  show('networkState', p => p.failed ? 3 : p.m.state === 'ended' ? 1 : 2);
  show('paused', p => p.paused);
  show('ended', p => p.ended);
  show('seeking', p => p.seeking);
  show('error', p => p.failed);
  show('currentSrc', p => p.url);
  show('videoWidth', p => p.shown ? p.shown.width : 0);
  show('videoHeight', p => p.shown ? p.shown.height : 0);
  show('playbackRate', p => p.rate, (p, v) => { v = +v; if (!(v >= 0 && v <= 16)) throw error('The rate is not supported.', 'NotSupportedError'); if (v === p.rate) return; const s = p.session, held = !p.rate; p.rate = v; if (s && v) { put(p.el, 'playbackRate', v); if (held && s.live && !s.dry && !p.paused) p.start(); } else if (s && s.live) { s.hold = true; p.halt(); } fire1(p.el, 'ratechange'); });
  const attach = (el, m, url) => { const p = players.get(el); if (p) p.detach(); if (m.player) m.player.detach(); if (url && get(el, 'networkState')) { Element.prototype.removeAttribute.call(el, 'src'); own.load.value.call(el); } new Player(el, m, url); };
  define(media, 'src', { get() { const p = players.get(this); return p ? p.url : own.src.get.call(this); }, set(v) { const m = urls.get(String(v)); if (m) { attach(this, m, String(v)); return; } const p = players.get(this); if (p) p.detach(); own.src.set.call(this, v); } });
  define(media, 'srcObject', { get() { const p = players.get(this); return p && !p.url ? p.m.me : own.srcObject ? own.srcObject.get.call(this) : null; }, set(v) { if (v instanceof MediaSource) { attach(this, v.m, ''); return; } const p = players.get(this); if (p) p.detach(); if (own.srcObject) own.srcObject.set.call(this, v); } });
  const setAttribute = Element.prototype.setAttribute;
  define(media, 'setAttribute', { enumerable: false, writable: true, value: function (n, v) { if (String(n).toLowerCase() === 'src' && urls.has(String(v))) this.src = v; else setAttribute.call(this, n, v); } });
  define(media, 'play', { writable: true, value: function play() { const p = players.get(this); if (p) return p.play(); skip(this); return own.play.value.call(this); } });
  define(media, 'pause', { writable: true, value: function pause() { const p = players.get(this); if (p) p.pause(); else own.pause.value.call(this); } });
  define(media, 'load', { writable: true, value: function load() {
    const p = players.get(this);
    if (p) { p.detach(); if (p.url && urls.has(p.url)) attach(this, p.m, p.url); return; }
    const s = this.hasAttribute('src') ? null : [...this.children].find(x => x.localName === 'source' && urls.has(x.src));
    if (s) attach(this, urls.get(s.src), s.src); else own.load.value.call(this);
  } });
  // WebKit says "probably" to every kind of film. These it plays without a picture, not at all, or (HEVC) only where Windows has an extra.
  const dark = type => /webm|ogg|codecs.*\b(vp0?[89]|av01|hvc1|hev1|dvh1|dvhe|theora)\b/i.test(type);
  define(media, 'canPlayType', { writable: true, value: function canPlayType(type) { return dark(type) ? '' : own.canPlayType.value.call(this, type); } });
  // From a list of films it takes the first, so those are taken out if there is another.
  const skip = el => {
    const list = el.hasAttribute('src') ? [] : [...el.children].filter(x => x.localName === 'source'), bad = list.filter(x => x.type ? dark(x.type) : /\.(webm|og[gv])([?#]|$)/i.test(x.src));
    if (!bad.length || bad.length === list.length) return;
    const chosen = bad.some(x => x.src === el.currentSrc);
    for (const x of bad) x.type = 'video/none';
    if (chosen) own.load.value.call(el);
  };
  addEventListener('loadstart', e => { if (e.target instanceof HTMLMediaElement) skip(e.target); }, true);
  define(media, 'fastSeek', { writable: true, value: function fastSeek(t) { this.currentTime = t; } });
  define(HTMLVideoElement.prototype, 'getVideoPlaybackQuality', { writable: true, value: function getVideoPlaybackQuality() { const p = players.get(this), n = p ? Math.round(p.count * 30) : 0; return { creationTime: performance.now(), totalVideoFrames: n, droppedVideoFrames: 0, corruptedVideoFrames: 0 }; } });

  const create = URL.createObjectURL, revoke = URL.revokeObjectURL;
  URL.createObjectURL = function createObjectURL(o) { if (!(o instanceof MediaSource)) return create.call(URL, o); const url = create.call(URL, new Blob([])); urls.set(url, o.m); return url; };
  URL.revokeObjectURL = function revokeObjectURL(url) { urls.delete(String(url)); revoke.call(URL, url); };

  for (const c of [MediaSource, SourceBuffer, SourceBufferList]) { Object.defineProperty(c.prototype, Symbol.toStringTag, { value: c.name, configurable: true }); Object.defineProperty(window, c.name, { value: c, writable: true, configurable: true, enumerable: false }); }
  // WebKit's own answers are switched off in the app: they are about its own (missing) MediaSource, and always no.
  const mediaCapabilities = { decodingInfo: async c => {
    const ok = !c.keySystemConfiguration && !(c.video && c.video.width * c.video.height > 4096 * 2304)
      && [c.video, c.audio].every(x => !x || (c.type === 'media-source' ? MediaSource.isTypeSupported(x.contentType) : !!document.createElement('video').canPlayType(x.contentType)));
    return { supported: ok, smooth: ok, powerEfficient: ok, configuration: c };
  } };
  if (!navigator.mediaCapabilities) define(Navigator.prototype, 'mediaCapabilities', { get: () => mediaCapabilities });
})(0);
