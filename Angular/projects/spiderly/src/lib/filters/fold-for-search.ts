/**
 * Lowercased and stripped of diacritics for matching. NFD decomposition handles č/ć/š/ž, but NOT
 * đ — it is its own letter (U+0111), not a d carrying a mark, so it decomposes to nothing and has
 * to be mapped by hand.
 *
 * It maps to "dj", which is what a consuming app's own search already does (its place-name
 * normalizers, on the client and on the backend) and what someone
 * without a Serbian layout actually types. Mapping it to "d" — as this first shipped — folds
 * "Đorđe" to "dorde", so typing "djordje" finds nothing: the exact case the comment claimed to
 * fix, and one no spec covered because the test used "drzava", which has no đ in it.
 */
export function foldForSearch(value: string): string {
  return value
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/\u0111/g, 'dj')
    .replace(/\u0110/g, 'Dj')
    .toLowerCase()
    .trim();
}
