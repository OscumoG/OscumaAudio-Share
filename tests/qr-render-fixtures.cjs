// Uses the already-running interface test browser. Every PNG comes from
// clicking the real Show QR button; no encoder or SVG is reimplemented here.
const fs = require('node:fs/promises');
const path = require('node:path');
const crypto = require('node:crypto');

async function captureQrFixtures(page, outputDirectory) {
  const directory = path.resolve(outputDirectory);
  await fs.mkdir(directory, {recursive:true});
  const original = await page.evaluate(() => structuredClone(window.__state));
  const viewport = page.viewportSize();
  const wasOpen = await page.locator('#settings-dialog').evaluate(dialog => dialog.open);
  const rows = ['image\turi\thost\tport\tcode\tmode'];
  const details = [];
  let highDpi;
  async function capture(target, name, width, height, mode, host, port, theme) {
    if (await target.locator('#settings-dialog').evaluate(dialog => dialog.open)) await target.keyboard.press('Escape');
    await target.setViewportSize({width, height});
    // These deterministic test-only values have the same length/character set
    // as the server's real secret and SHA-256 certificate pin.
    const code = crypto.createHash('sha256').update('test-secret-' + mode).digest('hex').slice(0,32).toUpperCase() + ':' +
      crypto.createHash('sha256').update('test-fingerprint-' + mode).digest('hex').toUpperCase() + ':T2';
    await target.evaluate(({mode, host, port, code, theme}) => {
      window.__state = {...window.__state, platform:'windows', pairCode:code,
        connection:{...window.__state.connection, mode, addresses:[host]},
        settings:{...window.__state.settings, theme, fontScale:100, port, connectionMode:mode}};
      window.OscumaHost.receive({type:'state', state:window.__state});
    }, {mode, host, port, code, theme});
    await target.locator('[data-page="connection"]').click();
    await target.locator('[data-command="showQr"]').click();
    const svg = target.locator('.qr-panel svg');
    await svg.waitFor({state:'visible'});
    // Let ResizeObserver and layout settle; no rendering code is replaced.
    await target.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
    const image = name + '.png';
    await svg.screenshot({path:path.join(directory, image), animations:'disabled'});
    const uri = 'oscumaaudio://pair?' + new URLSearchParams({v:'1', host, port:String(port), code, mode});
    rows.push([image, uri, host, port, code, mode].join('\t'));
    details.push(await svg.evaluate((element, name) => {
      const box=element.getBoundingClientRect(), css=getComputedStyle(element);
      return {image:name, viewport:[innerWidth,innerHeight], dpr:devicePixelRatio,
        width:box.width, height:box.height, viewBox:element.getAttribute('viewBox'),
        border:css.borderWidth, borderRadius:css.borderRadius};
    }, image));
  }
  try {
    await capture(page, 'lan-desktop', 1280, 900, 'lan', '192.168.1.20', 49821, 'dark');
    await capture(page, 'lan-tablet-light', 768, 900, 'lan', '192.168.1.20', 49821, 'light');
    await capture(page, 'lan-narrow', 390, 844, 'lan', '192.168.1.20', 49821, 'dark');
    await capture(page, 'lan-compact', 320, 640, 'lan', '192.168.1.20', 49821, 'light');
    await capture(page, 'wifi-direct-desktop', 1280, 900, 'wifiDirect', '192.168.49.1', 51999, 'light');
    await capture(page, 'usb-narrow', 390, 844, 'usb', '127.0.0.1', 49821, 'dark');
    // Reuse the same Chromium instance for actual high-DPI rendering.
    highDpi = await page.context().browser().newPage({viewport:{width:390,height:844}, deviceScaleFactor:2});
    await highDpi.addInitScript(initial => {
      window.__state = initial;
      window.chrome ??= {};
      window.chrome.webview = {addEventListener() {}, postMessage(request) {
        queueMicrotask(() => {
          window.OscumaHost?.receive({type:'result', id:request.id, ok:true, data:{}});
          window.OscumaHost?.receive({type:'state', state:window.__state});
        });
      }};
    }, original);
    await highDpi.goto(page.url());
    await highDpi.locator('[data-command="showQr"]').waitFor({state:'attached'});
    await capture(highDpi, 'wifi-direct-narrow-2x', 390, 844, 'wifiDirect', '192.168.49.1', 51999, 'dark');
    await capture(highDpi, 'usb-desktop-2x', 1280, 900, 'usb', '127.0.0.1', 49821, 'light');
    await fs.writeFile(path.join(directory, 'manifest.tsv'), rows.join('\n') + '\n', 'utf8');
    await fs.writeFile(path.join(directory, 'render-details.json'), JSON.stringify(details, null, 2) + '\n', 'utf8');
    console.log(`PASS captured ${details.length} real QR screenshots for independent ZXing decoding`);
  } finally {
    if (highDpi) await highDpi.close();
    if (await page.locator('#settings-dialog').evaluate(dialog => dialog.open)) await page.keyboard.press('Escape');
    await page.setViewportSize(viewport);
    await page.evaluate(initial => {
      window.__state = initial;
      window.OscumaHost.receive({type:'state', state:window.__state});
    }, original);
    if (wasOpen) await page.locator('[data-command="showQr"]').click();
  }
}

module.exports = {captureQrFixtures};
