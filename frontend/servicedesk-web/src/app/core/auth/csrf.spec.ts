import { readCookie } from './csrf';

describe('readCookie', () => {
  afterEach(() => {
    document.cookie = 'sd_csrf=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/';
  });

  it('returns null when the cookie is absent', () => {
    expect(readCookie('sd_csrf')).toBeNull();
  });

  it('reads a matching cookie value and decodes it', () => {
    document.cookie = 'sd_csrf=token%2Bvalue; path=/';

    expect(readCookie('sd_csrf')).toBe('token+value');
  });

  it('does not match cookies whose name only ends with the requested name', () => {
    document.cookie = 'other_sd_csrf=wrong; path=/';

    expect(readCookie('sd_csrf')).toBeNull();
  });
});
