// 在真实浏览器里走一遍：选素材 → 框头 → 导出，再核对压缩包。
// 用法：node test_export.cjs [html] [输出 zip]。需要 playwright。图片是现场生成的色块，不是猫。
const { chromium } = require('playwright'), zlib = require('zlib'), fs = require('fs'), path = require('path'), assert = require('assert/strict')
const html = path.resolve(process.argv[2] || path.join(__dirname, 'KittyDesk-2.5D.html')), out = process.argv[3]
const W = 96, H = 64, BOX = { l: 20, t: 10, r: 80, b: 58 }

function png(shade) {
  const raw = Buffer.alloc((W * 4 + 1) * H)
  const dot = (x, y) => raw.set([shade, 120, 90, 255], y * (W * 4 + 1) + 1 + x * 4)
  for (let y = BOX.t; y < BOX.b; y++) for (let x = BOX.l; x < BOX.r; x++) dot(x, y)
  dot(3, 62) // 抠像残留的孤立噪点，不应被当成脚底
  const chunk = (t, d) => { const b = Buffer.alloc(12 + d.length); b.writeUInt32BE(d.length); b.write(t, 4, 'latin1'); d.copy(b, 8); b.writeUInt32BE(zlib.crc32(b.subarray(4, 8 + d.length)), 8 + d.length); return b }
  const ih = Buffer.alloc(13); ih.writeUInt32BE(W); ih.writeUInt32BE(H, 4); ih[8] = 8; ih[9] = 6
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ih), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))])
}
const files = (n, base) => Array.from({ length: n }, (_, i) => ({ name: String(i).padStart(4, '0') + '.png', mimeType: 'image/png', buffer: png(base + i) }))
function unzip(b) { const o = {}; for (let p = 0; b.readUInt32LE(p) === 0x04034b50;) { const n = b.readUInt16LE(p + 26), s = b.readUInt32LE(p + 18), k = b.toString('utf8', p + 30, p + 30 + n); o[k] = b.subarray(p + 30 + n, p + 30 + n + s); p += 30 + n + s } return o }

;(async () => {
  const browser = await chromium.launch(), page = await browser.newPage({ acceptDownloads: true }), errors = [], remote = []
  page.on('pageerror', e => errors.push(e.message)); page.on('request', r => { if (/^https?:/.test(r.url())) remote.push(r.url()) })
  await page.goto('file://' + html)
  const save = async () => { const [d] = await Promise.all([page.waitForEvent('download'), page.click('#export')]); return fs.readFileSync(await d.path()) }
  const ready = t => page.waitForFunction(t => document.getElementById(t[0]).textContent.includes(t[1]), t)

  // 单图包
  await page.setInputFiles('#inputIdle', files(1, 60)); await ready(['idleMeta', '静帧'])
  const box = async () => page.locator('#sprite').boundingBox()
  const mark = async () => { await page.click('#mark'); const b = await box(); await page.mouse.move(b.x + b.width * .25, b.y + b.height * .25); await page.mouse.down(); await page.mouse.move(b.x + b.width * .5, b.y + b.height * .625, { steps: 4 }); await page.mouse.up() }
  await mark(); let z = unzip(await save())
  assert.ok(z['pet.json'], '压缩包里没有 pet.json，只有 ' + Object.keys(z)); let m = JSON.parse(z['pet.json'])
  assert.deepEqual(Object.keys(m.actions), ['idle']); assert.deepEqual(m.actions.idle.frames, [{ file: 'idle/0000.png', ms: 1000 }])

  // 两动作包
  await page.setInputFiles('#inputIdle', files(5, 60)); await ready(['idleMeta', '5 帧']); await mark()
  await page.setInputFiles('#inputPet', files(3, 160)); await ready(['petMeta', '3 帧']); await page.selectOption('#petFps', '12')
  const buf = await save(); z = unzip(buf); m = JSON.parse(z['pet.json'])
  assert.deepEqual(Object.keys(z).sort(), ['idle/0000.png', 'idle/0001.png', 'idle/0002.png', 'idle/0003.png', 'idle/0004.png', 'pet.json', 'petHead/0000.png', 'petHead/0001.png', 'petHead/0002.png'])
  assert.deepEqual([m.canvasWidth, m.canvasHeight], [W, H]); assert.equal(m.bodyHeight, BOX.b - BOX.t); assert.deepEqual(m.anchor, { x: (BOX.l + BOX.r) / 2, y: BOX.b })
  assert.deepEqual(m.actions.idle.frames.map(f => f.ms), [42, 41, 42, 42, 41]); assert.equal(m.actions.idle.loop, true)
  assert.deepEqual(m.actions.petHead.frames.map(f => f.ms), [83, 84, 83]); assert.deepEqual([m.actions.petHead.loop, m.actions.petHead.next], [false, 'idle'])
  for (const a of Object.values(m.actions)) for (const [k, v] of Object.entries({ x: 24, y: 16, w: 24, h: 24 })) assert.ok(Number.isInteger(a.zones.head[k]) && Math.abs(a.zones.head[k] - v) <= 1, `head.${k}=${a.zones.head[k]}`)
  for (const k of ['schemaVersion', 'canvas', 'clips', 'hitZones']) assert.ok(!(k in m), '残留旧字段 ' + k)
  assert.ok(z['petHead/0001.png'].equals(png(161)), 'PNG 原始字节应保持不变')

  // 预览的点击区与桌宠一致：矩形的内切椭圆，四角不算。
  assert.deepEqual(await page.evaluate(() => [hitsHead({ x: head.x + head.width / 2, y: head.y + head.height / 2 }), hitsHead({ x: head.x + head.width * .03, y: head.y + head.height * .03 })]), [true, false])
  // “桌面 140 px” 按耳尖到脚底换算，不含透明留白。
  await page.click('#real'); assert.ok(Math.abs((await box()).height - 140 * H / (BOX.b - BOX.t)) < 1.5, '桌面预览高度 ' + (await box()).height)
  const text = await page.evaluate(() => document.documentElement.textContent); assert.ok(!text.includes('manifest.json'), '说明里仍提到 manifest.json')
  assert.deepEqual([errors, remote], [[], []]); await browser.close()
  if (out) fs.writeFileSync(out, buf); console.log('导出测试通过', buf.length, '字节')
})().catch(e => { console.error('失败：' + e.message.split('\n')[0]); process.exit(1) })
