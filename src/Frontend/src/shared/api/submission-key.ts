/**
 * The `Idempotency-Key` of a form's submissions (docs/developer/api-conventions.md §8): one key per submission, and
 * the same key when the user submits the same values again after a failure, so a retry of a request whose answer was
 * lost (a timeout, a dropped connection) replays the first answer instead of creating a second case or reading.
 * Different values are a new submission with a new key: the API answers `422` to a key reused with another request.
 *
 * Framework-free; a form keeps one per open form in a ref, and calls `reset()` after a success.
 */
export class SubmissionKey {
  private last: { payload: string; key: string } | undefined;
  private readonly newKey: () => string;

  /** `newKey` makes a key: `crypto.randomUUID()` unless a test passes its own. */
  constructor(newKey: () => string = () => crypto.randomUUID()) {
    this.newKey = newKey;
  }

  /** The key for a submission of `payload`: the previous key if the payload is the same, else a new one. */
  for(payload: unknown): string {
    const serialized = JSON.stringify(payload);
    if (this.last?.payload !== serialized) {
      this.last = { payload: serialized, key: this.newKey() };
    }
    return this.last.key;
  }

  /** Forgets the last submission: the next one gets a new key, whatever its values. */
  reset(): void {
    this.last = undefined;
  }
}
