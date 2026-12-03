// Test-only: for stories that open a dialog.

/** Waits for a dialog's fade and zoom to finish, so the axe check after the story measures the colors at rest. */
export async function settleAnimations(): Promise<void> {
  await Promise.all(
    document
      .getAnimations()
      .map((animation) => animation.finished.catch(() => undefined)),
  );
}
