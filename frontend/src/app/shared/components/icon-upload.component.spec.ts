import { ICON_MAX_BYTES, iconFileError } from './icon-upload.component';

describe('iconFileError', () => {
  const file = (type: string, size: number) => new File([new Uint8Array(size)], 'icon', { type });

  it('accepts PNG, JPEG, WebP and SVG up to 256 KB', () => {
    for (const type of ['image/png', 'image/jpeg', 'image/webp', 'image/svg+xml']) {
      expect(iconFileError(file(type, ICON_MAX_BYTES))).toBeNull();
    }
  });

  it('rejects other types and oversized files', () => {
    expect(iconFileError(file('image/gif', 10))).toContain('PNG, JPEG, WebP or SVG');
    expect(iconFileError(file('image/png', ICON_MAX_BYTES + 1))).toContain('256 KB');
  });
});
