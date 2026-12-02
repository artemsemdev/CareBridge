/** A name's initials for an avatar: "Dr. Lee" -> "DL", "Cora" -> "CO". Punctuation is ignored. */
export function initials(name: string): string {
  const words = name
    .replace(/[^\p{L}\s]/gu, "")
    .split(/\s+/)
    .filter((word) => word.length > 0);
  const [first = "", second] = words;
  const letters =
    second === undefined
      ? first.slice(0, 2)
      : `${first[0] ?? ""}${second[0] ?? ""}`;
  return letters.toUpperCase();
}
