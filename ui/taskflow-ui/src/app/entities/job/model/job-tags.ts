export const MAX_TAGS = 7;
export const TAG_MAX_LENGTH = 32;
export const NAME_MAX_LENGTH = 100;
export const DESCRIPTION_MAX_LENGTH = 2_000;

const TAG_PATTERN = /^[a-z0-9][a-z0-9._-]{0,31}$/;

export function normalizeTag(raw: string): string {
  return raw.trim().toLowerCase();
}

export function isValidTag(tag: string): boolean {
  return TAG_PATTERN.test(tag);
}

export function addTag(tags: readonly string[], raw: string): readonly string[] {
  const tag = normalizeTag(raw);
  if (!isValidTag(tag) || tags.includes(tag) || tags.length >= MAX_TAGS) {
    return tags;
  }
  return [...tags, tag];
}

export function removeTag(tags: readonly string[], tag: string): readonly string[] {
  return tags.includes(tag) ? tags.filter((current) => current !== tag) : tags;
}
