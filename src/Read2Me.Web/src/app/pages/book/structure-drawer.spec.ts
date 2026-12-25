import { describe, expect, it } from 'bun:test';
import { StructureDrawer } from './structure-drawer';

describe('StructureDrawer', () => {
  it('is narrow below 700px at the default text size, and wide from there', () => {
    const drawer = new StructureDrawer();
    drawer.setPageWidth(699, 16);
    expect(drawer.narrow()).toBe(true);
    drawer.setPageWidth(700, 16);
    expect(drawer.narrow()).toBe(false);
  });

  it('follows larger text', () => {
    const drawer = new StructureDrawer();
    drawer.setPageWidth(800, 20);
    expect(drawer.narrow()).toBe(true);
  });

  it('keeps the layout while the page is not laid out', () => {
    const drawer = new StructureDrawer();
    drawer.setPageWidth(0, 16);
    expect(drawer.narrow()).toBe(false);
  });

  it('opens on a narrow page only, and is closed again after a trip to a wide one', () => {
    const drawer = new StructureDrawer();
    drawer.show();
    expect(drawer.open()).toBe(false);
    drawer.setPageWidth(358, 16);
    expect(drawer.open()).toBe(false);
    drawer.show();
    expect(drawer.open()).toBe(true);
    drawer.setPageWidth(900, 16);
    drawer.setPageWidth(358, 16);
    expect(drawer.open()).toBe(false);
  });
});
