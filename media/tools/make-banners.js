// Draws the banner and social images in media/ from the sprites in work/assets/sprites.
// Not part of the .NET solution. Needs Node with Playwright and the Inter font installed:
//   node media/tools/make-banners.js
// Change the wording or colours here and re-run; do not edit the PNGs by hand.
const { chromium } = require('playwright');
const fs = require('fs'); const path = require('path');
const S = path.join(__dirname, '..', '..', 'work', 'assets', 'sprites');
const uri = p => 'data:image/png;base64,' + fs.readFileSync(path.join(S, p)).toString('base64');
const moods = [
  ['thriving', 'Thriving', 'All good', '#e3f1dc', '#293a2a'],
  ['wilted', 'Wilted', 'Memory is running out', '#eeead0', '#37361f'],
  ['scorched', 'Scorched', 'Working too hard', '#fbe0d4', '#4a2a20'],
  ['drowsy', 'Drowsy', 'Battery is low', '#e2e5f1', '#2a2d3d'],
  ['rootbound', 'Root-bound', 'Disk is nearly full', '#efe1cf', '#3b3023'],
];
const css = (dark) => `
*{box-sizing:border-box;margin:0;padding:0}
html,body{background:transparent}
body{font-family:'Inter',sans-serif;color:${dark ? '#f1eee6' : '#201f1b'};-webkit-font-smoothing:antialiased}
.card{background:${dark ? '#1e201d' : '#fbf8f1'};border:1px solid ${dark ? '#34372f' : '#e6dfd0'};overflow:hidden;position:relative}
img.px{image-rendering:pixelated;display:block}
.eyebrow{font-weight:600;letter-spacing:.08em;text-transform:uppercase;color:${dark ? '#7fcf8a' : '#2c7a3a'}}
h1{font-family:'Inter Display','Inter',sans-serif;font-weight:800;letter-spacing:-.03em;line-height:1}
.tag{color:${dark ? '#c9c5ba' : '#55524a'};line-height:1.35;font-weight:450}
.tile{border-radius:18px;display:flex;align-items:center;justify-content:center}
.mood b{display:block;font-weight:700}
.mood span{display:block;color:${dark ? '#a8a499' : '#6b675d'}}
.pill{display:inline-block;border-radius:999px;font-weight:600;background:${dark ? '#2b3a2c' : '#e3f1dc'};color:${dark ? '#9fe0a6' : '#1f6b33'}}
`;
const tiles = (dark, size, scale, fs1, fs2, gap) => moods.map(m => `
  <div class="mood" style="width:${size}px;text-align:center">
    <div class="tile" style="width:${size}px;height:${size}px;background:${dark ? m[4] : m[3]}">
      <img class="px" src="${uri('sapling/' + m[0] + '.png')}" width="${32 * scale}" height="${32 * scale}">
    </div>
    <b style="font-size:${fs1}px;margin-top:${gap}px">${m[1]}</b>
    <span style="font-size:${fs2}px;margin-top:3px">${m[2]}</span>
  </div>`).join('');

function hero(dark) { // 1600 x 560, rounded card on transparent
  return `<style>${css(dark)}</style>
  <div class="card" style="width:1600px;height:560px;border-radius:28px;padding:56px 64px;display:flex;align-items:center;gap:56px">
    <div style="flex:0 0 520px">
      <div class="eyebrow" style="font-size:17px">A tray companion for Windows</div>
      <h1 style="font-size:112px;margin-top:14px">Sprout</h1>
      <p class="tag" style="font-size:27px;margin-top:22px">A little plant that lives next to your clock. Its mood shows how your PC is doing.</p>
      <div style="margin-top:26px;display:flex;gap:10px;flex-wrap:wrap">
        <span class="pill" style="font-size:17px;padding:8px 16px">Names the app behind it</span>
        <span class="pill" style="font-size:17px;padding:8px 16px">Always asks first</span>
        <span class="pill" style="font-size:17px;padding:8px 16px">No account, no tracking</span>
      </div>
    </div>
    <div style="flex:1;display:flex;justify-content:space-between;align-items:flex-start">
      ${tiles(dark, 166, 4, 21, 15, 16)}
    </div>
  </div>`;
}
function social(dark) { // 1280 x 640 full bleed, content inside safe area
  return `<style>${css(dark)}</style>
  <div class="card" style="width:1280px;height:640px;border:0;padding:52px 80px 48px;display:flex;flex-direction:column;justify-content:space-between">
    <div style="display:flex;align-items:center;gap:32px">
      <div class="tile" style="width:150px;height:150px;border-radius:22px;background:${dark ? '#293a2a' : '#e3f1dc'}">
        <img class="px" src="${uri('bloom/thriving.png')}" width="128" height="128"></div>
      <div>
        <div class="eyebrow" style="font-size:18px">A tray companion for Windows</div>
        <h1 style="font-size:92px;margin-top:6px">Sprout</h1>
      </div>
    </div>
    <p class="tag" style="font-size:29px;max-width:1100px">A little plant that lives next to your clock. Its mood shows how your PC is doing, and it always asks before fixing anything.</p>
    <div style="display:flex;justify-content:space-between">${tiles(dark, 172, 4, 21, 15, 12)}</div>
  </div>`;
}
function square(dark) { // 1080 x 1080 "meet the moods"
  const rows = moods.map(m => `
    <div style="display:flex;align-items:center;gap:32px">
      <div class="tile" style="width:148px;height:148px;background:${dark ? m[4] : m[3]}">
        <img class="px" src="${uri('sapling/' + m[0] + '.png')}" width="128" height="128"></div>
      <div><b style="font-size:40px;font-weight:700;display:block">${m[1]}</b>
      <span class="tag" style="font-size:30px;display:block;margin-top:4px">${m[2]}</span></div>
    </div>`).join('');
  return `<style>${css(dark)}</style>
  <div class="card" style="width:1080px;height:1080px;border:0;padding:72px 84px;display:flex;flex-direction:column;justify-content:space-between">
    <div><div class="eyebrow" style="font-size:20px">Sprout · a tray companion for Windows</div>
    <h1 style="font-size:64px;margin-top:12px;letter-spacing:-.02em">One plant, five moods</h1></div>
    ${rows}
  </div>`;
}
function growth(dark) { // 1600 x 420 growth strip
  const st = [['seed', 'Seed'], ['sprout', 'Sprout'], ['sapling', 'Sapling'], ['bloom', 'Bloom']];
  const t = st.map((s, i) => `
    <div style="text-align:center"><div class="tile" style="width:200px;height:200px;background:${dark ? '#293a2a' : '#e3f1dc'}">
      <img class="px" src="${uri(s[0] + '/thriving.png')}" width="160" height="160"></div>
      <b style="display:block;font-size:22px;margin-top:14px">${s[1]}</b></div>
    ${i < 3 ? `<div style="font-size:40px;color:${dark ? '#5d6157' : '#b9b2a2'};padding-bottom:40px">→</div>` : ''}`).join('');
  return `<style>${css(dark)}</style>
  <div class="card" style="width:1200px;height:340px;border-radius:24px;padding:40px 56px;display:flex;align-items:center;justify-content:space-between">${t}</div>`;
}
(async () => {
  const out = path.join(__dirname, '..') + path.sep;
  const b = await chromium.launch();
  const jobs = [
    ['hero-light.png', hero(false), 1600, 560, true], ['hero-dark.png', hero(true), 1600, 560, true],
    ['social/social-preview.png', social(false), 1280, 640, false],
    ['social/moods-square.png', square(false), 1080, 1080, false],
    ['social/moods-square-dark.png', square(true), 1080, 1080, false],
    ['growth-light.png', growth(false), 1200, 340, true], ['growth-dark.png', growth(true), 1200, 340, true],
  ];
  for (const [name, html, w, h, transparent] of jobs) {
    const scale = name.startsWith('social/') ? 1 : 2;
    const p = await b.newPage({ viewport: { width: w, height: h }, deviceScaleFactor: scale });
    await p.setContent(html); await p.evaluate(() => document.fonts.ready);
    fs.mkdirSync(path.dirname(out + name), { recursive: true });
    await p.screenshot({ path: out + name, omitBackground: transparent, clip: { x: 0, y: 0, width: w, height: h } });
    await p.close(); console.log(name);
  }
  await b.close();
})();
