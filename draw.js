// SoriAmp 앱의 그리기 코드(Draw.swift, MainView.swift, EQView.swift, PlaylistView.swift)를 캔버스로 옮긴 것
// 좌표는 앱과 같이 Winamp 원래 크기(메인 창 275×116) 기준이고, 그리기 전에 배율 K를 곱함

const rgb = (h) => [1, 3, 5].map((i) => parseInt(h.slice(i, i + 2), 16));
export const mix = (a, b, t) => {
  const p = rgb(a), q = rgb(b);
  return '#' + p.map((v, i) => Math.round(v + (q[i] - v) * t).toString(16).padStart(2, '0')).join('');
};
const alpha = (h, a) => `rgba(${rgb(h).join(',')},${a})`;

export const R = (x, y, w, h) => ({ x, y, w, h });
const inset = (r, dx, dy) => R(r.x + dx, r.y + dy, r.w - dx * 2, r.h - dy * 2);

export const clock = (s) =>
  `${String(Math.min(Math.floor(s / 60), 99)).padStart(2, '0')}:${String(Math.floor(s) % 60).padStart(2, '0')}`;
export const short = (s) => `${Math.floor(s / 60)}:${String(Math.floor(s) % 60).padStart(2, '0')}`;

// 메인 창 배치 (MainView.L)
export const L = {
  options: R(6, 3, 9, 9), minimize: R(244, 3, 9, 9), shade: R(254, 3, 9, 9), close: R(264, 3, 9, 9),
  clutter: R(10, 22, 8, 43), lcd: R(20, 22, 84, 42),
  status: R(24, 28, 8, 8), time: R(36, 24, 64, 16), vis: R(24, 44, 76, 16),
  art: R(22, 24, 38, 38), artStatus: R(63, 26, 6, 6), artTime: R(62, 31, 39, 12), artVis: R(64, 45, 36, 15),
  marquee: R(109, 23, 157, 13), kbps: R(109, 40, 20, 10), khz: R(153, 40, 16, 10),
  mono: R(205, 40, 26, 10), stereo: R(233, 40, 33, 10),
  volume: R(107, 57, 68, 13), balance: R(177, 57, 38, 13), eq: R(219, 58, 23, 12), pl: R(243, 58, 23, 12),
  seek: R(16, 72, 248, 10),
  transport: {
    prev: R(16, 88, 23, 18), play: R(39, 88, 23, 18), pause: R(62, 88, 23, 18), stop: R(85, 88, 23, 18),
    next: R(108, 88, 22, 18), eject: R(133, 89, 20, 16), download: R(153, 89, 20, 16), mcp: R(173, 89, 20, 16),
  },
  shuffle: R(195, 89, 34, 15), repeat: R(230, 89, 20, 15), logo: R(250, 89, 15, 16), grip: R(265, 106, 10, 10),
};
// 접은 메인 창 배치 (MainView.S)
export const S = {
  title: R(18, 2, 87, 10), time: R(107, 2, 40, 10), seek: R(223, 4, 19, 6),
  transport: {
    prev: R(150, 3, 8, 8), play: R(159, 3, 8, 8), pause: R(168, 3, 8, 8), stop: R(177, 3, 8, 8),
    next: R(186, 3, 8, 8), eject: R(195, 3, 8, 8), download: R(204, 3, 8, 8), mcp: R(213, 3, 8, 8),
  },
};
// 이퀄라이저 창 배치 (EQView.L)
export const E = {
  shade: R(254, 3, 9, 9), close: R(264, 3, 9, 9), on: R(14, 18, 26, 12), auto: R(40, 18, 32, 12),
  graph: R(86, 17, 113, 19), presets: R(217, 18, 44, 12), headroom: R(202, 33, 59, 3),
  preamp: R(21, 38, 14, 63), band: (i) => R(78 + i * 18, 38, 14, 63), thumb: 11,
  labels: ['60', '170', '310', '600', '1K', '3K', '6K', '12K', '14K', '16K'],
};
// 재생목록 창 배치 (PlaylistView)
export const P = {
  w: 275, h: 232, rowH: 11, list: R(12, 20, 243, 174), scroll: R(260, 20, 8, 174),
  shade: R(254, 4, 9, 9), close: R(264, 4, 9, 9), shadeFolded: R(254, 3, 9, 9), closeFolded: R(264, 3, 9, 9),
};

const FONT = '"SoriAmp Web", "Apple SD Gothic Neo", "Malgun Gothic", sans-serif';

/** 한 캔버스에 그리는 도구. K는 1단위가 차지하는 실제 픽셀 수 */
export function painter(ctx, K) {
  const snap = (v) => Math.round(v * K) / K;

  const fill = (r, c) => {
    const x = snap(r.x), y = snap(r.y);
    ctx.fillStyle = c;
    ctx.fillRect(x, y, snap(r.x + r.w) - x, snap(r.y + r.h) - y);
  };
  const line = (x1, y1, x2, y2, c, w = 0.5) => {
    ctx.beginPath();
    ctx.moveTo(x1, y1);
    ctx.lineTo(x2, y2);
    ctx.lineWidth = w;
    ctx.strokeStyle = c;
    ctx.stroke();
  };
  const gradient = (r, a, b) => {
    const g = ctx.createLinearGradient(0, r.y, 0, r.y + r.h);
    g.addColorStop(0, a);
    g.addColorStop(1, b);
    return g;
  };
  const poly = (pts, c) => {
    ctx.beginPath();
    pts.forEach(([x, y], i) => (i ? ctx.lineTo(x, y) : ctx.moveTo(x, y)));
    ctx.closePath();
    ctx.fillStyle = c;
    ctx.fill();
  };
  const raised = (r, t, pressed) => {
    const light = pressed ? t.bodyDark : t.bodyLight, dark = pressed ? t.bodyLight : t.bodyDark;
    const i = inset(r, 0.25, 0.25), X = i.x + i.w, Y = i.y + i.h;
    line(i.x, i.y, X, i.y, light);
    line(i.x, i.y, i.x, Y, light);
    line(i.x, Y, X, Y, dark);
    line(X, i.y, X, Y, dark);
  };
  const sunken = (r, t, c) => { fill(r, c); raised(r, t, true); };
  const body = (r, t) => {
    ctx.fillStyle = gradient(r, mix(t.body, t.bodyLight, 0.18), mix(t.body, t.bodyDark, 0.25));
    ctx.fillRect(r.x, r.y, r.w, r.h);
    raised(r, t, false);
  };
  const button = (r, t, pressed) => {
    const top = pressed ? mix(t.button, t.bodyDark, 0.25) : mix(t.button, t.bodyLight, 0.35);
    const bottom = mix(t.button, t.bodyDark, pressed ? 0.05 : 0.2);
    ctx.beginPath();
    ctx.roundRect(r.x, r.y, r.w, r.h, 1.2);
    ctx.fillStyle = gradient(r, top, bottom);
    ctx.fill();
    ctx.lineWidth = 0.5;
    ctx.strokeStyle = alpha(t.bodyDark, 0.9);
    ctx.stroke();
  };

  const setFont = (size, weight) => { ctx.font = `${weight} ${size}px ${FONT}`; };
  // mono이면 숫자를 모두 0의 폭에 맞춤(앱의 고정 폭 숫자)
  const width = (s, size, weight = 400, mono = false) => {
    setFont(size, weight);
    if (!mono) return ctx.measureText(s).width;
    const zero = ctx.measureText('0').width;
    return [...s].reduce((w, ch) => w + (/\d/.test(ch) ? zero : ctx.measureText(ch).width), 0);
  };
  const text = (s, r, { size, color, weight = 400, align = 'left', mono = false }) => {
    const w = align === 'left' && !mono ? 0 : width(s, size, weight, mono);
    setFont(size, weight);
    ctx.fillStyle = color;
    let x = snap(align === 'center' ? r.x + (r.w - w) / 2 : align === 'right' ? r.x + r.w - w : r.x);
    const y = snap(r.y + r.h / 2 + size * 0.356);
    if (!mono) { ctx.fillText(s, x, y); return; }
    const zero = ctx.measureText('0').width;
    for (const ch of s) {
      const cw = ctx.measureText(ch).width, digit = /\d/.test(ch);
      ctx.fillText(ch, digit ? x + (zero - cw) / 2 : x, y);
      x += digit ? zero : cw;
    }
  };
  const clipped = (r, f) => {
    ctx.save();
    ctx.beginPath();
    ctx.rect(r.x, r.y, r.w, r.h);
    ctx.clip();
    f();
    ctx.restore();
  };

  const titleBar = (r, t, title) => {
    const base = t.titleActive;
    ctx.fillStyle = gradient(r, mix(base, t.bodyLight, 0.25), mix(base, t.bodyDark, 0.2));
    ctx.fillRect(r.x, r.y, r.w, r.h);
    const w = width(title, 7, 700), x0 = r.x + r.w / 2 - w / 2 - 4, x1 = x0 + w + 8;
    const grip = mix(t.titleText, base, 0.55);
    for (let y = r.y + 4; y <= r.y + r.h - 4; y += 2) {
      line(r.x + 18, y, x0, y, grip);
      line(x1, y, r.x + r.w - 34, y, grip);
    }
    text(title, R(x0, r.y, w + 8, r.h), { size: 7, color: t.titleText, weight: 700, align: 'center' });
  };
  const titleButton = (r, kind, t) => {
    button(r, t, false);
    const c = t.buttonText, i = inset(r, 2.2, 2.2), X = i.x + i.w, Y = i.y + i.h;
    if (kind === 'options') for (let k = 0; k < 3; k++) line(i.x, i.y + (k * i.h) / 2, X, i.y + (k * i.h) / 2, c, 0.8);
    if (kind === 'minimize') line(i.x, Y, X, Y, c, 1);
    if (kind === 'shade') {
      ctx.lineWidth = 0.7;
      ctx.strokeStyle = c;
      ctx.strokeRect(i.x, i.y, i.w, i.h);
      fill(R(i.x, i.y, i.w, 1.2), c);
    }
    if (kind === 'close') { line(i.x, i.y, X, Y, c, 0.9); line(X, i.y, i.x, Y, c, 0.9); }
  };
  const led = (r, on, t) => {
    ctx.beginPath();
    ctx.roundRect(r.x, r.y, r.w, r.h, r.h / 2);
    ctx.fillStyle = on ? t.accent : mix(t.accent, t.bodyDark, 0.8);
    if (on) { ctx.shadowColor = alpha(t.accent, 0.8); ctx.shadowBlur = 2 * K; }
    ctx.fill();
    ctx.shadowBlur = 0;
  };

  const icon = (kind, r, c) => {
    const s = Math.min(r.w, r.h), x = r.x + (r.w - s) / 2, y = r.y + (r.h - s) / 2, w = s;
    const X = x + s, Y = y + s, mx = x + s / 2, my = y + s / 2;
    const tri = (a, b, right) => poly(right ? [[a, y], [b, my], [a, Y]] : [[b, y], [a, my], [b, Y]], c);
    const bar = (bx, by, bw, bh) => { ctx.fillStyle = c; ctx.fillRect(bx, by, bw, bh); };
    switch (kind) {
      case 'play': tri(x + w * 0.15, X - w * 0.05, true); break;
      case 'pause': bar(x + w * 0.15, y, w * 0.25, s); bar(X - w * 0.4, y, w * 0.25, s); break;
      case 'stop': bar(x + w * 0.08, y + w * 0.08, w * 0.84, w * 0.84); break;
      case 'prev': bar(x, y, w * 0.14, s); tri(x + w * 0.12, mx + w * 0.06, false); tri(mx, X, false); break;
      case 'next': tri(x, mx, true); tri(mx - w * 0.06, X - w * 0.12, true); bar(X - w * 0.14, y, w * 0.14, s); break;
      case 'eject':
        poly([[x, y + w * 0.62], [mx, y], [X, y + w * 0.62]], c);
        bar(x, Y - w * 0.22, w, w * 0.22);
        break;
      case 'download':
        bar(mx - w * 0.1, y, w * 0.2, w * 0.4);
        poly([[x + w * 0.2, y + w * 0.36], [X - w * 0.2, y + w * 0.36], [mx, y + w * 0.72]], c);
        bar(x, Y - w * 0.16, w, w * 0.16);
        bar(x, Y - w * 0.4, w * 0.14, w * 0.4);
        bar(X - w * 0.14, Y - w * 0.4, w * 0.14, w * 0.4);
        break;
      case 'mcp':
        bar(x + w * 0.22, y, w * 0.14, w * 0.3);
        bar(X - w * 0.36, y, w * 0.14, w * 0.3);
        bar(x + w * 0.06, y + w * 0.3, w * 0.88, w * 0.16);
        poly([[x + w * 0.16, y + w * 0.46], [X - w * 0.16, y + w * 0.46], [X - w * 0.32, y + w * 0.74], [x + w * 0.32, y + w * 0.74]], c);
        bar(mx - w * 0.07, y + w * 0.74, w * 0.14, w * 0.26);
    }
  };

  const level = (v, t) => {
    const [green, yellow, red] = [t.vis[17], t.vis[9], t.vis[2]];
    return v < 0.5 ? mix(green, yellow, v * 2) : mix(yellow, red, (v - 0.5) * 2);
  };
  const thumb = (r, t) => {
    button(r, t, false);
    const c = mix(t.buttonText, t.button, 0.4);
    for (let k = -1; k <= 1; k++) line(r.x + r.w / 2 + k * 1.6, r.y + 2.5, r.x + r.w / 2 + k * 1.6, r.y + r.h - 2.5, c);
  };
  const track = (r, t, f, color, fromCenter) => {
    const g = R(r.x, r.y + r.h / 2 - 2, r.w, 4), i = inset(g, 0.75, 0.75);
    sunken(g, t, t.display);
    const mid = i.x + i.w / 2, x = i.x + i.w * f;
    fill(fromCenter ? R(Math.min(mid, x), i.y, Math.abs(x - mid), i.h) : R(i.x, i.y, i.w * f, i.h), color);
  };
  const toggle = (r, label, on, t) => {
    button(r, t, false);
    led(R(r.x + 3, r.y + r.h / 2 - 1.25, 2.5, 2.5), on, t);
    text(label, R(r.x + 6, r.y, r.w - 7, r.h), { size: 5.5, color: t.buttonText, weight: 700, align: 'center' });
  };
  const grip = (r, t) => {
    const X = r.x + r.w, Y = r.y + r.h;
    for (let k = 0; k < 3; k++) {
      const o = k * 2.5;
      line(X - 1 - o, Y - 0.5, X - 0.5, Y - 1 - o, t.bodyLight, 0.6);
      line(X - 0.3 - o, Y - 0.2, X - 0.2, Y - 0.3 - o, t.bodyDark, 0.4);
    }
  };
  return { ctx, fill, line, body, sunken, button, text, width, clipped, titleBar, titleButton, led, icon, level, thumb,
    track, toggle, grip, gradient };
}

/** 앨범 아트. 꾸며 낸 앨범 세 장을 도형으로 그림 */
export function cover(g, r, album) {
  const { ctx, fill, clipped } = g, u = r.w / 38;
  const circle = (x, y, rad, c) => {
    ctx.beginPath(); ctx.arc(r.x + x * u, r.y + y * u, rad * u, 0, 7); ctx.fillStyle = c; ctx.fill();
  };
  const box = (x, y, w, h, c) => fill(R(r.x + x * u, r.y + y * u, w * u, h * u), c);
  clipped(r, () => {
    if (album === 0) {
      fill(r, '#22345f');
      for (let i = 0; i < 26; i++) circle((i * 17.3) % 38, (i * 7.7) % 22, 0.25, '#dfe8ff');
      circle(28, 9, 4.4, '#ffe9a0');
      circle(8, 46, 22, '#9fb4dd'); circle(34, 48, 24, '#8aa2d2'); circle(19, 62, 33, '#eef3ff');
      for (const [x, y] of [[6, 25], [31, 24]]) {
        ctx.beginPath(); ctx.moveTo(r.x + x * u, r.y + y * u); ctx.lineTo(r.x + (x + 3) * u, r.y + (y + 9) * u);
        ctx.lineTo(r.x + (x - 3) * u, r.y + (y + 9) * u); ctx.fillStyle = '#1d3b3d'; ctx.fill();
      }
    } else if (album === 1) {
      fill(r, '#15171c');
      box(5, 6, 28, 18, '#2b303a'); box(7, 8, 24, 14, '#0d2a20');
      [14, 9, 17, 12, 6].forEach((w, i) => box(9, 10 + i * 2.2, w, 0.9, i === 3 ? '#f0b64a' : '#57d08a'));
      box(17, 24, 4, 4, '#2b303a'); box(0, 28, 38, 10, '#5a3b25'); box(27, 23, 5, 5, '#e9e2d3'); circle(32.4, 25.4, 1.2, '#e9e2d3');
    } else {
      fill(r, '#f08a4b');
      circle(19, 22, 9, '#ffd98a');
      box(0, 27, 38, 11, '#5b2f45');
      box(4, 15, 0.8, 13, '#3a1d2e'); box(33, 15, 0.8, 13, '#3a1d2e'); box(4, 16, 30, 0.5, '#3a1d2e');
      box(8, 16.4, 6, 7, '#fff4e0'); box(16, 16.4, 5, 5, '#7fc4c0'); box(23, 16.4, 7, 8, '#fff4e0');
    }
  });
}

function drawVis(g, t, s, r, bands, dots) {
  const { ctx, fill } = g;
  if (dots) for (let y = r.y + 1; y < r.y + r.h; y += 2) for (let x = r.x + 1; x < r.x + r.w; x += 2) {
    ctx.fillStyle = t.vis[1];
    ctx.fillRect(x, y, 0.5, 0.5);
  }
  if (s.vis === 'off') return;
  if (s.vis === 'oscilloscope') {
    ctx.beginPath();
    for (let i = 0; i < 76; i++) {
      const y = r.y + r.h / 2 - Math.max(-1, Math.min(1, s.wave(i / 76))) * (r.h / 2 - 0.5);
      i ? ctx.lineTo(r.x + i, y) : ctx.moveTo(r.x + i, y);
    }
    ctx.lineWidth = 0.6;
    ctx.strokeStyle = t.vis[18];
    ctx.stroke();
    return;
  }
  for (let i = 0; i < bands; i++) {
    const h = s.bars[i] * r.h, x = r.x + i * 4, bottom = r.y + r.h;
    for (let row = 0; row < Math.ceil(h); row++) {
      const rh = Math.min(1, h - row), idx = 2 + Math.min(15, Math.max(0, r.h - 1 - row));
      fill(R(x, bottom - row - rh, 3, rh), t.vis[idx]);
    }
    if (s.peaks[i] > 0.02) fill(R(x, Math.max(r.y, bottom - s.peaks[i] * r.h - 0.75), 3, 0.75), t.vis[23]);
  }
}

function marquee(g, t, s, r) {
  const str = s.flash || s.marquee, w = g.width(str, 7.5, 500);
  g.clipped(r, () => {
    const one = (x) => g.text(str, R(x, r.y, w + 2, r.h), { size: 7.5, color: t.displayText, weight: 500 });
    if (w > r.w && !s.flash) {
      const off = s.scroll % (w + 30);
      one(r.x - off);
      one(r.x - off + w + 30);
    } else one(r.x);
  });
}

export function drawMain(g, t, s) {
  const { body, titleBar, titleButton, sunken, text, icon, fill, track, thumb, toggle, button, line, ctx } = g;
  const label = (v, r, o) => text(v, r, { size: 6.5, color: t.displayText, weight: 500, align: 'center', mono: true, ...o });
  if (s.shadeMain) {
    const bar = R(0, 0, 275, 14);
    ctx.fillStyle = g.gradient(bar, mix(t.titleActive, t.bodyLight, 0.25), mix(t.titleActive, t.bodyDark, 0.2));
    ctx.fillRect(0, 0, 275, 14);
    titleButton(L.options, 'options', t);
    sunken(S.title, t, t.display);
    marquee(g, t, s, inset(S.title, 1.5, 0));
    sunken(S.time, t, t.display);
    label(clock(s.time), S.time, { size: 7.5, weight: 600 });
    for (const [id, r] of Object.entries(S.transport)) icon(id, inset(r, 1.2, 1.2), t.titleText);
    sunken(S.seek, t, t.display);
    fill(R(S.seek.x + 0.5, S.seek.y + 0.5, (S.seek.w - 1) * (s.time / s.duration), S.seek.h - 1), t.accent);
  } else {
    body(R(0, 0, 275, 116), t);
    titleBar(R(0, 0, 275, 14), t, 'Hossam SoriAmp');
    titleButton(L.options, 'options', t);

    sunken(L.clutter, t, mix(t.body, t.bodyDark, 0.4));
    [...'OAIDV'].forEach((ch, i) => text(ch, R(L.clutter.x, L.clutter.y + 1 + i * 8.2, 8, 8),
      { size: 5.5, color: mix(t.buttonText, t.body, 0.4), weight: 700, align: 'center' }));

    const art = s.vis === 'artwork', dim = mix(t.displayText, t.display, 0.78);
    sunken(L.lcd, t, t.display);
    if (art) cover(g, L.art, s.album);
    icon(s.mode, art ? L.artStatus : L.status, s.mode === 'stop' ? dim : t.displayText);
    if (!s.blink) {
      text(clock(s.time), art ? L.artTime : L.time,
        { size: art ? 10 : 14.5, color: t.displayText, weight: 600, align: 'right', mono: true });
    }
    drawVis(g, t, s, art ? L.artVis : L.vis, art ? 9 : 19, !art);

    sunken(L.marquee, t, t.display);
    marquee(g, t, s, inset(L.marquee, 2, 0));
    sunken(L.kbps, t, t.display);
    sunken(L.khz, t, t.display);
    label(String(s.kbps), L.kbps);
    label(String(s.khz), L.khz);
    text('kbps', R(L.kbps.x + 21.5, 40, 20, 10), { size: 5.5, color: t.buttonText });
    text('kHz', R(L.khz.x + 17.5, 40, 20, 10), { size: 5.5, color: t.buttonText });
    text('MONO', L.mono, { size: 5.5, color: dim, weight: 700, align: 'center' });
    text('STEREO', L.stereo, { size: 5.5, color: t.accent, weight: 700, align: 'center' });

    const v = s.volume, b = s.balance, f = s.time / s.duration;
    track(L.volume, t, v, g.level(v, t));
    thumb(R(L.volume.x + v * (L.volume.w - 14), L.volume.y + 1, 14, 11), t);
    track(L.balance, t, (b + 1) / 2, g.level(Math.abs(b), t), true);
    thumb(R(L.balance.x + ((b + 1) / 2) * (L.balance.w - 14), L.balance.y + 1, 14, 11), t);
    const groove = inset(L.seek, 0, 2);
    sunken(groove, t, t.display);
    fill(R(groove.x + 0.75, groove.y + 0.75, (groove.w - 1.5) * f, groove.h - 1.5), mix(t.accent, t.display, 0.55));
    thumb(R(L.seek.x + f * (L.seek.w - 29), L.seek.y, 29, 10), t);

    toggle(L.eq, 'EQ', s.showEQ, t);
    toggle(L.pl, 'PL', s.showPL, t);
    toggle(L.shuffle, 'SHUFFLE', s.shuffle, t);
    toggle(L.repeat, 'REP', s.repeat, t);
    for (const [id, r] of Object.entries(L.transport)) {
      button(r, t, s.pressed === id);
      const z = ['eject', 'download', 'mcp'].includes(id) ? 6.5 : 7;
      icon(id, R(r.x + (r.w - z) / 2, r.y + (r.h - z) / 2, z, z), t.buttonText);
    }
    // 로고: 동심원 음파
    const cx = L.logo.x + 6, cy = L.logo.y + 8;
    fill(R(cx - 1.4, cy - 1.4, 2.8, 2.8), t.accent);
    for (let k = 1; k <= 3; k++) {
      ctx.beginPath();
      ctx.arc(cx, cy, k * 2.8, -Math.PI / 4, Math.PI / 4);
      ctx.lineWidth = 0.8;
      ctx.strokeStyle = alpha(t.accent, 1 - k * 0.22);
      ctx.stroke();
    }
    g.grip(L.grip, t);
  }
  titleButton(L.minimize, 'minimize', t);
  titleButton(L.shade, 'shade', t);
  titleButton(L.close, 'close', t);
}

export function drawEQ(g, t, s) {
  const { body, titleBar, titleButton, sunken, text, fill, thumb, toggle, button, line, ctx } = g;
  body(R(0, 0, 275, s.shadeEQ ? 14 : 116), t);
  titleBar(R(0, 0, 275, 14), t, s.shadeEQ ? `이퀄라이저 ${s.eqOn ? '켜짐' : '꺼짐'}` : '이퀄라이저');
  titleButton(E.shade, 'shade', t);
  titleButton(E.close, 'close', t);
  if (s.shadeEQ) return;

  toggle(E.on, 'ON', s.eqOn, t);
  toggle(E.auto, 'AUTO', false, t);
  button(E.presets, t, false);
  text('프리셋', E.presets, { size: 6, color: t.buttonText, weight: 700, align: 'center' });

  const dim = mix(t.displayText, t.display, 0.78);
  sunken(E.graph, t, t.display);
  const i = inset(E.graph, 2, 2), my = i.y + i.h / 2, yOf = (db) => my - (db / 12) * (i.h / 2);
  line(i.x, my, i.x + i.w, my, dim, 0.4);
  line(i.x, yOf(s.preamp), i.x + i.w, yOf(s.preamp), mix(dim, t.displayText, 0.3), 0.4);
  const pts = s.bands.map((v, n) => [i.x + (n * i.w) / 9, yOf(v)]);
  g.clipped(i, () => {
    ctx.beginPath();
    ctx.moveTo(...pts[0]);
    for (let n = 0; n < 9; n++) {
      const [p0, p1, p2, p3] = [pts[Math.max(0, n - 1)], pts[n], pts[n + 1], pts[Math.min(9, n + 2)]];
      ctx.bezierCurveTo(p1[0] + (p2[0] - p0[0]) / 6, p1[1] + (p2[1] - p0[1]) / 6,
        p2[0] - (p3[0] - p1[0]) / 6, p2[1] - (p3[1] - p1[1]) / 6, p2[0], p2[1]);
    }
    ctx.lineWidth = 0.8;
    ctx.strokeStyle = s.eqOn ? t.displayText : dim;
    ctx.stroke();
  });

  g.led(R(E.headroom.x, E.headroom.y - 0.5, 3, 3), true, t);
  text('클리핑 방지', R(E.headroom.x + 4, E.headroom.y - 2.5, 55, 7), { size: 4.8, color: mix(t.buttonText, t.body, 0.25) });
  const c = mix(t.buttonText, t.body, 0.2);
  text('+12db', R(42, 37, 30, 8), { size: 5, color: c });
  text('+0db', R(42, 65.5, 30, 8), { size: 5, color: c });
  text('-12db', R(42, 94, 30, 8), { size: 5, color: c });

  const slider = (r, v) => {
    const at = (x) => r.y + ((12 - x) / 24) * (r.h - E.thumb), groove = R(r.x + r.w / 2 - 2, r.y, 4, r.h);
    const mid = at(0) + E.thumb / 2, ty = at(v) + E.thumb / 2;
    sunken(groove, t, t.display);
    fill(R(groove.x + 0.75, Math.min(mid, ty), 2.5, Math.abs(ty - mid)), g.level(Math.abs(v) / 12, t));
    line(r.x, mid, r.x + 2, mid, t.bodyLight);
    line(r.x + r.w - 2, mid, r.x + r.w, mid, t.bodyLight);
    thumb(R(r.x + r.w / 2 - E.thumb / 2, at(v), E.thumb, E.thumb), t);
  };
  slider(E.preamp, s.preamp);
  text('PREAMP', R(E.preamp.x - 8, 104, 30, 7), { size: 4.8, color: c, weight: 500, align: 'center' });
  s.bands.forEach((v, n) => {
    const r = E.band(n);
    slider(r, v);
    text(E.labels[n], R(r.x - 4, 104, r.w + 8, 7), { size: 5, color: c, weight: 500, align: 'center' });
  });
}

/** rows: [{album, title, info}] 또는 [{track, artist, title, dur}] */
export function drawPL(g, t, s, rows) {
  const { body, titleBar, titleButton, sunken, text, fill, thumb, button, icon, width } = g, { w, h } = P;
  if (s.shadePL) {
    const bar = R(0, 0, w, 14);
    body(bar, t);
    g.ctx.fillStyle = g.gradient(bar, mix(t.titleActive, t.bodyLight, 0.25), mix(t.titleActive, t.bodyDark, 0.2));
    g.ctx.fillRect(0, 0, w, 14);
    g.clipped(R(6, 2, w - 70, 10), () => text(s.marquee, R(6, 2, w - 70, 10), { size: 7, color: t.titleText, weight: 500 }));
    text(clock(s.time), R(w - 62, 2, 36, 10), { size: 7, color: t.titleText, align: 'right', mono: true });
    titleButton(P.shadeFolded, 'shade', t);
    titleButton(P.closeFolded, 'close', t);
    return;
  }
  body(R(0, 0, w, h), t);
  titleBar(R(0, 0, w, 20), t, '재생목록');
  titleButton(P.shade, 'shade', t);
  titleButton(P.close, 'close', t);
  sunken(P.list, t, t.listBackground);
  const size = 7.5, numW = width('12.', size, 400, true) + 2;
  g.clipped(inset(P.list, 1, 1), () => rows.forEach((row, k) => {
    const r = R(P.list.x + 1, P.list.y + 1 + k * P.rowH, P.list.w - 2, P.rowH);
    if (row.info) {
      const color = row.album === s.album ? t.listCurrent : t.listText, iw = width(row.info, size, 400, true) + 3;
      fill(r, mix(t.listText, t.listBackground, 0.82));
      text(`${row.folded ? '▸' : '▾'} ${row.title}`, R(r.x + 3, r.y, r.w, P.rowH), { size, color, weight: 700 });
      text(row.info, R(r.x + r.w - iw - 1, r.y, iw, P.rowH), { size, color, align: 'right', mono: true });
      return;
    }
    const now = row.track === s.track, color = now ? t.listCurrent : t.listText, dw = width(row.dur, size, 400, true) + 3;
    if (now) fill(r, t.listSelected);
    text(`${row.track + 1}.`, R(r.x + 8, r.y, numW, P.rowH), { size, color, align: 'right', mono: true });
    text(row.title, R(r.x + numW + 11, r.y, 0, P.rowH), { size, color, weight: now ? 600 : 400 });
    text(row.dur, R(r.x + r.w - dw - 1, r.y, dw, P.rowH), { size, color, align: 'right', mono: true });
  }));
  sunken(P.scroll, t, mix(t.body, t.bodyDark, 0.5));
  thumb(R(P.scroll.x, P.scroll.y, P.scroll.w, 18), t);
  [['ADD', 14], ['REM', 43], ['SEL', 72], ['MISC', 101], ['LIST', w - 46]].forEach(([id, x]) => {
    button(R(x, h - 30, 25, 18), t, false);
    text(id, R(x, h - 30, 25, 18), { size: 5.5, color: t.buttonText, weight: 700, align: 'center' });
  });
  const lcd = { size: 6.5, color: t.displayText, align: 'center', mono: true };
  sunken(R(w - 145, h - 33, 92, 13), t, t.display);
  text(`${short(s.duration)}/${short(s.total)}`, R(w - 143, h - 33, 88, 13), lcd);
  ['prev', 'play', 'pause', 'stop', 'next', 'eject'].forEach((id, n) =>
    icon(id, inset(R(w - 144 + n * 9, h - 16, 8, 8), 1.3, 1.3), t.buttonText));
  sunken(R(w - 88, h - 17, 35, 10), t, t.display);
  text(clock(s.time), R(w - 88, h - 17, 35, 10), lcd);
  g.grip(R(w - 13, h - 13, 12, 12), t);
}
