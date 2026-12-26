import { THEMES } from './themes.js';
import { L, S, E, P, mix, painter, short, clock, drawMain, drawEQ, drawPL } from './draw.js';

const $ = (q) => document.querySelector(q);
const player = $('#player');
const calm = matchMedia('(prefers-reduced-motion: reduce)');

// 꾸며 낸 곡. 실제 가수나 앨범이 아님
const ALBUMS = [
  { name: '겨울 산책', artist: '호쌤 밴드', kbps: 320, khz: 48, bpm: 96, root: 0.18,
    songs: [['겨울 산책', 204], ['장갑 한 짝', 187], ['버스 창가의 성에', 231], ['귤 상자가 빌 때까지', 219]] },
  { name: '밤의 작업실', artist: '야간 빌드', kbps: 912, khz: 48, bpm: 124, root: 0.1,
    songs: [['세미콜론 왈츠', 176], ['새벽 세 시의 커피포트', 248], ['초록불이 켜질 때', 212], ['되돌리기 단추', 195]] },
  { name: '옥상의 여름', artist: '옥상 라디오부', kbps: 320, khz: 44, bpm: 108, root: 0.26,
    songs: [['빨래 마르는 시간', 198], ['수박 반 통', 163], ['선풍기 3단', 225], ['늦게 지는 해', 257]] },
];
const TRACKS = ALBUMS.flatMap((a, album) => a.songs.map(([title, dur]) => ({ album, dur, title: `${a.artist} - ${title}` })));

// 앱의 EQ 프리셋 값 (EQPreset.swift)
const PRESETS = {
  평탄: [0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
  Classical: [0, 0, 0, 0, 0, 0, -7.2, -7.2, -7.2, -9.6],
  Dance: [9.6, 7.2, 2.4, 0, 0, -5.6, -7.2, -7.2, 0, 0],
  'Full Bass': [-8, 9.6, 9.6, 5.6, 1.6, -4, -8, -10.4, -11.2, -11.2],
  'Large Hall': [10.4, 10.4, 5.6, 5.6, 0, -4.8, -4.8, -4.8, 0, 0],
  Live: [-4.8, 0, 4, 5.6, 5.6, 5.6, 4, 2.4, 2.4, 2.4],
  Pop: [-1.6, 4.8, 7.2, 8, 5.6, 0, -2.4, -2.4, -1.6, -1.6],
  Rock: [8, 4.8, -5.6, -8, -3.2, 4, 8.8, 11.2, 11.2, 11.2],
  Techno: [8, 5.6, 0, -5.6, -4.8, 0, 8, 9.6, 9.6, 8.8],
};

const s = {
  track: 0, time: 75, mode: 'play', volume: 0.78, balance: 0, shuffle: false, repeat: true, vis: 'spectrum',
  showEQ: true, showPL: true, shadeMain: false, shadeEQ: false, shadePL: false, eqOn: true, preamp: 0,
  bands: [...PRESETS.Live], folded: new Set(), flash: '', scroll: 0, pressed: '',
  bars: new Float32Array(19), peaks: new Float32Array(19), total: TRACKS.reduce((n, t) => n + t.dur, 0),
  get album() { return TRACKS[this.track].album; },
  get duration() { return TRACKS[this.track].dur; },
  get kbps() { return ALBUMS[this.album].kbps; },
  get khz() { return ALBUMS[this.album].khz; },
  get marquee() { return `${this.track + 1}. ${TRACKS[this.track].title} (${short(this.duration)})`; },
  get blink() { return this.mode === 'pause' && !calm.matches && Math.floor(performance.now() / 500) % 2 === 1; },
  wave(x) {
    if (this.mode !== 'play') return 0;
    const t = this.time * 9;
    return 0.5 * Math.sin(x * 14 + t * 3) * (0.5 + beat(0.5) * 0.6) + 0.22 * Math.sin(x * 41 - t * 5) + 0.12 * Math.sin(x * 97 + t * 11);
  },
};
let theme = THEMES[0];

// ── 소리 없이 만든 스펙트럼 ─────────────────────────────

const frac = (v) => v - Math.floor(v);
const hash = (n) => frac(Math.sin(n * 127.1) * 43758.5453);
const bump = (x, c, w) => Math.exp(-(((x - c) / w) ** 2));
/** 박자에 맞춰 튀었다가 사그라드는 값. div는 박자를 나누는 수 */
const beat = (div, shift = 0) => Math.exp(-5 * frac((s.time * ALBUMS[s.album].bpm) / 60 * div + shift));

function level(x) {
  if (s.mode !== 'play') return 0;
  const a = ALBUMS[s.album], step = Math.floor((s.time * a.bpm) / 30), seed = step + s.track * 91;
  const note = a.root + hash(Math.floor(step / 2) + s.track * 37) * 0.3, flutter = hash(seed * 3.1 + Math.floor(x * 40) * 7.7);
  let v = 0.4 - 0.2 * x + 0.16 * flutter;
  v += 0.46 * beat(1) * bump(x, 0.05, 0.13) + 0.34 * beat(0.5, 0.5) * bump(x, 0.5, 0.2);
  v += 0.3 * beat(2) * bump(x, 0.9, 0.13) + 0.32 * bump(x, note, 0.06) + 0.22 * bump(x, note + 0.22, 0.07);
  if (s.eqOn) {
    const p = x * 9, i = Math.min(8, Math.floor(p));
    v += (s.bands[i] + (s.bands[i + 1] - s.bands[i]) * (p - i) + s.preamp) / 60;
  }
  return Math.max(0, Math.min(1, v));
}

const back = { bars: [], peaks: [] };
function settle(bars, peaks, n, k) {
  const fall = 0.056 * k; // 앱의 기본 감쇠 속도(30fps 기준)
  for (let i = 0; i < n; i++) {
    const fresh = level(i / (n - 1));
    bars[i] = calm.matches ? fresh : Math.max(fresh, (bars[i] || 0) - fall);
    peaks[i] = calm.matches ? Math.min(1, fresh + 0.06) * (fresh > 0) : Math.max(bars[i], (peaks[i] || 0) - fall * 0.35);
  }
}

// ── 그리기 ──────────────────────────────────────────

const wins = {
  main: { el: $('#win-main'), h: () => (s.shadeMain ? 14 : 116), draw: (g) => drawMain(g, theme, s) },
  eq: { el: $('#win-eq'), h: () => (s.shadeEQ ? 14 : 116), draw: (g) => drawEQ(g, theme, s) },
  pl: { el: $('#win-pl'), h: () => (s.shadePL ? 14 : P.h), draw: (g) => drawPL(g, theme, s, rows()) },
};
const ratio = () => Math.min(3, window.devicePixelRatio || 1);

function fit(canvas, w, h) {
  const pw = Math.round(w * ratio()), ph = Math.round(h * ratio());
  if (canvas.width !== pw || canvas.height !== ph) { canvas.width = pw; canvas.height = ph; }
  return canvas.getContext('2d');
}

function paint(id) {
  const win = wins[id], canvas = win.el.firstElementChild, w = win.el.clientWidth;
  if (!w) return;
  const k = w / 275, ctx = fit(canvas, w, k * win.h()), K = canvas.width / 275;
  ctx.setTransform(K, 0, 0, K, 0, 0);
  win.draw(painter(ctx, K));
}

const backdrop = $('#backdrop');
function paintBackdrop() {
  const w = backdrop.clientWidth, h = backdrop.clientHeight;
  const ctx = backdrop.getContext('2d');
  if (backdrop.width !== w || backdrop.height !== h) { backdrop.width = w; backdrop.height = h; }
  const n = w < 700 ? 16 : 40, cell = w / n, gap = Math.max(3, Math.round(cell * 0.18)), rh = h / 16;
  settle(back.bars, back.peaks, n, 1);
  ctx.clearRect(0, 0, w, h);
  for (let i = 0; i < n; i++) {
    const x = Math.round(i * cell + gap / 2), bw = Math.round(cell - gap), count = Math.round(Math.min(1, back.bars[i] * 1.15) * 16);
    for (let row = 0; row < count; row++) {
      ctx.fillStyle = theme.vis[17 - row];
      ctx.fillRect(x, Math.round(h - (row + 1) * rh), bw, Math.round(rh) - 2);
    }
    if (back.peaks[i] > 0.02) {
      ctx.fillStyle = theme.vis[23];
      ctx.fillRect(x, Math.round(h - Math.min(1, back.peaks[i] * 1.15) * h), bw, 3);
    }
  }
}

const sizer = $('#size'), stage = $('#size-stage canvas');
function paintSize() {
  const z = +sizer.value, box = stage.parentElement, w = Math.min(box.clientWidth, 275 * z), h = Math.min(box.clientHeight, 116 * z);
  stage.style.width = `${w}px`;
  stage.style.height = `${h}px`;
  const ctx = fit(stage, w, h), K = z * ratio();
  ctx.setTransform(K, 0, 0, K, 0, 0);
  ctx.clearRect(0, 0, 275, 116);
  drawMain(painter(ctx, K), theme, { ...s, shadeMain: false, vis: 'spectrum', flash: '', blink: false, scroll: 0,
    marquee: s.marquee, kbps: s.kbps, khz: s.khz, duration: s.duration, album: s.album });
  $('#size-out').textContent = `${z}배`;
  sizer.setAttribute('aria-valuetext', `${z}배`);
}

function rows() {
  return ALBUMS.flatMap((a, album) => {
    const list = TRACKS.map((t, track) => ({ track, album: t.album, title: t.title, dur: short(t.dur) })).filter((t) => t.album === album);
    const sum = a.songs.reduce((n, [, d]) => n + d, 0), folded = s.folded.has(album);
    return [{ album, folded, title: a.name, info: `${list.length}곡 · ${short(sum)}` }, ...(folded ? [] : list)];
  });
}

const paintAll = () => { paint('main'); paint('eq'); paint('pl'); };

// ── 움직임 ──────────────────────────────────────────

let onScreen = true, raf = 0, last = 0, second = -1;
const moving = () => onScreen && !document.hidden && !calm.matches;
const settled = () => s.mode !== 'play' && s.peaks.every((v) => v < 0.02);

function tick(now) {
  raf = requestAnimationFrame(tick);
  const dt = now - last;
  if (dt < 32) return; // 앱과 같이 1초에 30번
  last = now;
  if (s.mode === 'play') {
    s.time += Math.min(dt, 200) / 1000;
    s.scroll += 0.6;
    if (s.time >= s.duration) skip(1, true);
  }
  if (s.mode === 'play' || !settled()) { settle(s.bars, s.peaks, s.vis === 'artwork' ? 9 : 19, dt / 33); paintBackdrop(); }
  paint('main');
  if (Math.floor(s.time) !== second) { second = Math.floor(s.time); paint('pl'); paint('eq'); syncSeek(); }
}

function run() {
  cancelAnimationFrame(raf);
  raf = 0;
  if (moving()) { last = performance.now(); raf = requestAnimationFrame(tick); }
}

/** 상태가 바뀔 때마다 부름. 움직임을 줄인 상태에서는 이때만 다시 그림 */
function refresh() {
  if (!moving()) { settle(s.bars, s.peaks, s.vis === 'artwork' ? 9 : 19, 1); paintBackdrop(); }
  paintAll();
  sync();
}

new IntersectionObserver(([e]) => { onScreen = e.isIntersecting; run(); }).observe(player);
document.addEventListener('visibilitychange', run);
calm.addEventListener('change', () => { run(); refresh(); });

// ── 조작 ────────────────────────────────────────────

let flashTimer;
function flash(text) {
  s.flash = text;
  clearTimeout(flashTimer);
  flashTimer = setTimeout(() => { s.flash = ''; paint('main'); }, 1500);
}

function load(track) { s.track = track; s.time = 0; s.scroll = 0; }

/** 셔플은 앱과 같이 앨범 안에서만 섞음 */
function skip(dir, auto = false) {
  let next = s.track + dir;
  if (s.shuffle && dir > 0) {
    const mates = TRACKS.map((t, i) => i).filter((i) => TRACKS[i].album === s.album && i !== s.track);
    next = mates[Math.floor(Math.random() * mates.length)];
  }
  if (next < 0 || next >= TRACKS.length) {
    if (auto && !s.repeat) { s.mode = 'stop'; s.time = 0; return; }
    next = (next + TRACKS.length) % TRACKS.length;
  }
  load(next);
}

const VIS = ['spectrum', 'oscilloscope', 'artwork', 'off'];
const actions = {
  prev: () => skip(-1),
  next: () => skip(1),
  play: () => { s.mode = 'play'; },
  pause: () => { if (s.mode !== 'stop') s.mode = s.mode === 'pause' ? 'play' : 'pause'; },
  stop: () => { s.mode = 'stop'; s.time = 0; },
  shuffle: () => { s.shuffle = !s.shuffle; },
  repeat: () => { s.repeat = !s.repeat; },
  eq: () => { s.showEQ = !s.showEQ; },
  pl: () => { s.showPL = !s.showPL; },
  vis: () => { s.vis = VIS[(VIS.indexOf(s.vis) + 1) % VIS.length]; },
  shadeMain: () => { s.shadeMain = !s.shadeMain; },
  shadeEQ: () => { s.shadeEQ = !s.shadeEQ; },
  shadePL: () => { s.shadePL = !s.shadePL; },
  eqOn: () => { s.eqOn = !s.eqOn; },
};
function act(id) { actions[id](); refresh(); run(); }

const place = (el, r) => { for (const k of 'xywh') el.style.setProperty(`--${k}`, r[k]); };
const controls = {};

/** 캔버스 그림 위에 겹친 투명한 진짜 단추. 키보드와 화면 낭독기가 이것을 씀 */
function addButton(win, id, label, r, { toggles, action = id } = {}) {
  const b = document.createElement('button');
  b.type = 'button';
  b.setAttribute('aria-label', label);
  b.title = label;
  place(b, r);
  b.onclick = () => act(action);
  if (L.transport[id]) {
    b.onpointerdown = () => { s.pressed = id; paint('main'); };
    b.onpointerup = b.onpointerleave = () => { if (s.pressed) { s.pressed = ''; paint('main'); } };
  }
  wins[win].el.append(b);
  controls[id] = { el: b, toggles };
}

function addSlider(win, id, label, r, thumb, range, get, set, say, vertical) {
  const i = document.createElement('input');
  i.type = 'range';
  [i.min, i.max, i.step] = range;
  i.setAttribute('aria-label', label);
  i.style.setProperty('--thumb', thumb);
  if (vertical) i.className = 'vertical';
  place(i, r);
  const update = () => { i.value = get(); i.setAttribute('aria-valuetext', say(get())); };
  i.oninput = () => { set(+i.value); flash(`${label}: ${say(get())}`); refresh(); };
  wins[win].el.append(i);
  controls[id] = { el: i, update };
}

const db = (v) => `${v > 0 ? '+' : ''}${v.toFixed(1)} dB`;
const names = { prev: '이전 곡', play: '재생', pause: '일시정지', stop: '정지', next: '다음 곡' };

addButton('main', 'shadeMain', '메인 창 접기', L.shade, { toggles: () => s.shadeMain });
addButton('main', 'vis', '시각화 바꾸기', L.vis);
addSlider('main', 'volume', '볼륨', L.volume, 14, [0, 1, 0.01], () => s.volume, (v) => { s.volume = v; }, (v) => `${Math.round(v * 100)}%`);
addSlider('main', 'balance', '밸런스', L.balance, 14, [-1, 1, 0.02], () => s.balance,
  (v) => { s.balance = Math.abs(v) < 0.08 ? 0 : v; },
  (v) => (v === 0 ? '가운데' : `${Math.round(Math.abs(v) * 100)}% ${v < 0 ? '왼쪽' : '오른쪽'}`));
addButton('main', 'eq', '이퀄라이저 창', L.eq, { toggles: () => s.showEQ });
addButton('main', 'pl', '재생목록 창', L.pl, { toggles: () => s.showPL });
addSlider('main', 'seek', '탐색', L.seek, 29, [0, 1, 0.01], () => s.time / s.duration,
  (v) => { s.time = Math.min(v, 0.999) * s.duration; }, () => `${clock(s.time)}/${clock(s.duration)}`);
for (const id in names) addButton('main', id, names[id], L.transport[id]);
addButton('main', 'shuffle', '셔플', L.shuffle, { toggles: () => s.shuffle });
addButton('main', 'repeat', '반복', L.repeat, { toggles: () => s.repeat });

addButton('eq', 'shadeEQ', '이퀄라이저 창 접기', E.shade, { toggles: () => s.shadeEQ });
addButton('eq', 'closeEQ', '이퀄라이저 창 닫기', E.close, { action: 'eq' });
addButton('eq', 'eqOn', '이퀄라이저 켜기', E.on, { toggles: () => s.eqOn });
const presets = document.createElement('select');
presets.setAttribute('aria-label', '이퀄라이저 프리셋');
presets.title = '이퀄라이저 프리셋';
for (const p in PRESETS) presets.add(new Option(p, p, p === 'Live', p === 'Live'));
presets.onchange = () => { s.bands = [...PRESETS[presets.value]]; refresh(); };
place(presets, E.presets);
$('#win-eq').append(presets);
addSlider('eq', 'preamp', '프리앰프', E.preamp, E.thumb, [-12, 12, 0.1], () => s.preamp, (v) => { s.preamp = v; }, db, true);
E.labels.forEach((hz, i) => addSlider('eq', `band${i}`, `EQ ${hz}Hz`, E.band(i), E.thumb, [-12, 12, 0.1],
  () => s.bands[i], (v) => { s.bands[i] = v; }, db, true));

addButton('pl', 'shadePL', '재생목록 창 접기', P.shade, { toggles: () => s.shadePL });
addButton('pl', 'closePL', '재생목록 창 닫기', P.close, { action: 'pl' });
const list = document.createElement('ul');
place(list, P.list);
$('#win-pl').append(list);
function buildList() {
  const focused = [...list.querySelectorAll('button')].indexOf(document.activeElement);
  list.replaceChildren(...rows().map((r) => {
    const li = document.createElement('li'), b = document.createElement('button');
    b.type = 'button';
    if (r.info) {
      b.setAttribute('aria-label', `앨범 ${r.title}, ${r.info}`);
      b.setAttribute('aria-expanded', !r.folded);
      b.onclick = () => { r.folded ? s.folded.delete(r.album) : s.folded.add(r.album); buildList(); refresh(); };
    } else {
      b.setAttribute('aria-label', `${r.title}, ${r.dur}`);
      b.dataset.track = r.track;
      b.onclick = () => { load(r.track); s.mode = 'play'; refresh(); run(); };
    }
    li.append(b);
    return li;
  }));
  if (focused >= 0) list.querySelectorAll('button')[focused]?.focus();
}

function syncSeek() { controls.seek.update(); }
function sync() {
  player.classList.toggle('no-eq', !s.showEQ);
  player.classList.toggle('no-pl', !s.showPL);
  wins.eq.el.hidden = !s.showEQ;
  wins.pl.el.hidden = !s.showPL;
  for (const [k, win] of Object.entries(wins)) {
    const was = win.el.style.getPropertyValue('--h');
    win.el.style.setProperty('--h', win.h());
    win.el.classList.toggle('shaded', win.h() === 14);
    if (was !== String(win.h())) paint(k);
  }
  const folded = s.shadeMain;
  for (const id in names) place(controls[id].el, (folded ? S : L).transport[id]);
  place(controls.seek.el, folded ? S.seek : L.seek);
  place(controls.shadePL.el, s.shadePL ? P.shadeFolded : P.shade);
  place(controls.closePL.el, s.shadePL ? P.closeFolded : P.close);
  for (const c of Object.values(controls)) {
    if (c.toggles) c.el.setAttribute('aria-pressed', c.toggles());
    c.update?.();
  }
  list.querySelectorAll('[data-track]').forEach((b) =>
    (+b.dataset.track === s.track ? b.setAttribute('aria-current', 'true') : b.removeAttribute('aria-current')));
}

// 앱에만 있는 단추를 누르면 알려 줌
player.addEventListener('click', (e) => {
  if (e.target.tagName !== 'CANVAS' || e.target === backdrop) return;
  const win = e.target.parentElement, k = win.clientWidth / 275, x = e.offsetX / k, y = e.offsetY / k;
  const hit = (r) => x >= r.x && x <= r.x + r.w && y >= r.y && y <= r.y + r.h;
  const only = win === wins.main.el ? [L.options, L.minimize, L.close, L.clutter, ...(s.shadeMain
    ? [S.transport.eject, S.transport.download, S.transport.mcp] : [L.transport.eject, L.transport.download, L.transport.mcp])]
    : win === wins.eq.el ? [E.auto] : [{ x: 14, y: P.h - 30, w: 240, h: 24 }];
  if (only.some(hit)) { flash('이 단추는 앱에서만 움직입니다'); paint('main'); }
});

// 앱과 같은 단축키. 플레이어 안에 초점이 있을 때만 받음
player.addEventListener('keydown', (e) => {
  if (e.ctrlKey || e.metaKey || e.altKey || e.target.tagName === 'SELECT') return;
  const id = { KeyZ: 'prev', KeyX: 'play', KeyC: 'pause', KeyV: 'stop', KeyB: 'next', KeyS: 'shuffle', KeyR: 'repeat' }[e.code];
  if (id) { e.preventDefault(); act(id); }
});

// ── 테마 ────────────────────────────────────────────

function hsl(hex) {
  const [r, g, b] = [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255);
  const max = Math.max(r, g, b), min = Math.min(r, g, b), d = max - min, l = (max + min) / 2;
  const h = !d ? 0 : max === r ? ((g - b) / d + 6) % 6 : max === g ? (b - r) / d + 2 : (r - g) / d + 4;
  return [h * 60, d ? d / (1 - Math.abs(2 * l - 1)) : 0];
}
function luminance(hex) {
  const [r, g, b] = [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255)
    .map((v) => (v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

/** 밝은 테마를 골라도 페이지는 어둡게 두고, 테마의 색상만 옮김 */
function applyTheme(t) {
  theme = t;
  const [h, sat] = hsl(t.titleActive), q = Math.min(sat, 0.42) * 100, root = document.documentElement.style;
  const tone = (l, k = 1) => `hsl(${h.toFixed(0)} ${(q * k).toFixed(0)}% ${l}%)`;
  root.setProperty('--bg', tone(6));
  root.setProperty('--panel', tone(10));
  root.setProperty('--line', tone(24, 0.7));
  root.setProperty('--ink', tone(94, 0.5));
  root.setProperty('--dim', tone(74, 0.35));
  let accent = t.accent, text = t.displayText;
  while (luminance(accent) < 0.3) accent = mix(accent, '#ffffff', 0.08);
  while (luminance(text) < 0.3) text = mix(text, '#ffffff', 0.08);
  root.setProperty('--accent', accent);
  root.setProperty('--lcd', text);
  document.querySelector('meta[name="theme-color"]').content = getComputedStyle(document.documentElement).getPropertyValue('--bg');
}

const picker = $('#themes');
THEMES.forEach((t, i) => {
  const label = document.createElement('label'), input = document.createElement('input');
  const swatch = document.createElement('span'), name = document.createElement('b');
  input.type = 'radio';
  input.name = 'theme';
  input.value = t.id;
  input.checked = i === 0;
  input.onchange = () => { applyTheme(t); refresh(); paintSize(); };
  swatch.className = 'swatch';
  swatch.style.cssText = `--title:${t.titleActive};--body:${t.body};--display:${t.display}`;
  // 앱의 스펙트럼 색을 그대로 씀
  [0.45, 0.8, 1, 0.6, 0.35].forEach((v) => {
    const bar = document.createElement('i');
    bar.style.cssText = `height:${v * 100}%;background:linear-gradient(to top,${t.vis[17]},${t.vis[9]} ${60 / v}%,${t.vis[2]} ${100 / v}%)`;
    swatch.append(bar);
  });
  name.textContent = t.name;
  label.append(input, swatch, name);
  picker.append(label);
});

// ── 시작 ────────────────────────────────────────────

sizer.oninput = paintSize;
document.querySelectorAll('[data-copy]').forEach((b) => {
  b.onclick = async () => {
    const before = b.textContent;
    try {
      await navigator.clipboard.writeText(b.parentElement.querySelector('code').textContent);
      b.textContent = '복사함';
    } catch { b.textContent = '복사하지 못함'; }
    setTimeout(() => { b.textContent = before; }, 1500);
  };
});

// 좁은 화면에서는 세 창을 다 펼치면 길어져 이퀄라이저를 접어 둠
if (matchMedia('(max-width: 900px)').matches) s.shadeEQ = true;
if (matchMedia('(max-width: 520px)').matches) sizer.value = 1.25;

buildList();
applyTheme(theme);
settle(s.bars, s.peaks, 19, 1);
refresh();
paintSize();
run();
new ResizeObserver(() => { paintBackdrop(); paintAll(); paintSize(); }).observe(document.body);
Promise.all([400, 500, 600, 700].map((w) => document.fonts.load(`${w} 16px "SoriAmp Web"`, '가A1'))).then(() => { paintAll(); paintSize(); });
