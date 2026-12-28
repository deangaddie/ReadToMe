import { launch, openWeb, sleep, api } from './browse.mjs';
const { page, close } = await launch({ watchdogMs: 60000 });
const box = (t) => page.locator('.ps-switch label', { hasText: t }).locator('input');
for (const f of ['proto-paradise', 'proto-ferry', 'proto-earnest']) {
  const id = (await api(`/api/projects/${f}/proto-script`)).chapters[0].id;
  const path = `/projects/${f}/book?mode=speakers&chapter=${id}`;
  await openWeb(page, `${path}&found=A&cues=B&labels=1&audio=0`); await sleep(2000);
  page.setDefaultTimeout(4000); const n = () => page.locator('.ps-printed').count();
  const on = await n(); await box('Labels on lines').uncheck(); await sleep(400); const off = await n(); await box('Labels on lines').check(); await sleep(400);
  console.log(path, 'labels on/off/on', on, off, await n(), await page.locator('.ps-printed').first().textContent().catch(() => ''));
  await openWeb(page, `/projects/${f}`); await sleep(1500);
  for (const a of [false, true]) {
    await box('Some lines have audio').setChecked(a);
    await page.click('[data-action=proto-attribute]'); await sleep(300);
    console.log(' audio', a, (await page.locator('.ps-option').nth(1).innerText()).replace(/\n/g, ' | '));
    await page.keyboard.press('Escape'); await sleep(200);
  }
}
console.log(page.errors); await close();
