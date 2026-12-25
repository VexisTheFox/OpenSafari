// Self-check: node check.mjs - loads real pages in the bundled WebKit and fails if any does not render.
import { fileURLToPath } from 'node:url';
import { mkdirSync } from 'node:fs';
import assert from 'node:assert';
process.env.PLAYWRIGHT_BROWSERS_PATH = fileURLToPath(new URL('browser', import.meta.url));
const { webkit } = await import('playwright-core');
mkdirSync('shots', { recursive: true });
const b = await webkit.launch();
try {
  const urls = { apple: 'https://www.apple.com/', wikipedia: 'https://en.wikipedia.org/wiki/Safari_(web_browser)', github: 'https://github.com/WebKit/WebKit', youtube: 'https://www.youtube.com/watch?v=aqz-KE-bpKQ' };
  await Promise.all(Object.entries(urls).map(async ([n, u]) => {
    const p = await b.newPage({ viewport: { width: 1280, height: 800 } });
    const r = await p.goto(u, { waitUntil: 'domcontentloaded', timeout: 40000 });
    await p.waitForTimeout(4000);
    await p.screenshot({ path: `shots/${n}.png` });
    const len = await p.evaluate(() => document.body.innerText.length);
    console.log(n, r.status(), JSON.stringify(await p.title()), 'text', len);
    assert(r.ok() && len > 200, `${n} did not render`);
  }));
  const p = await b.newPage(); await p.goto('https://example.com');
  console.log('version', b.version(), await p.evaluate(() => {
    const v = document.createElement('video'), t = s => v.canPlayType(s) || 'no', gl = document.createElement('canvas').getContext('webgl2');
    return { ua: navigator.userAgent, mp4: t('video/mp4; codecs="avc1.42E01E, mp4a.40.2"'), webm: t('video/webm; codecs="vp9"'), mse: 'MediaSource' in window, webgl2: !!gl, wasm: 'WebAssembly' in window, webrtc: 'RTCPeerConnection' in window, drm: 'requestMediaKeySystemAccess' in navigator };
  }));
} finally { await b.close(); }
