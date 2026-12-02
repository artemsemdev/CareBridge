import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { axe } from "@/test";

// Self-tests of the accessibility check: it must pass accessible markup and fail inaccessible markup, otherwise the
// "has no axe violations" tests would prove nothing.
describe("axe and toHaveNoViolations", () => {
  it("passes markup without violations", async () => {
    const { container } = render(
      <main>
        <button type="button">Save</button>
      </main>,
    );

    expect(await axe(container)).toHaveNoViolations();
  });

  it("fails on a violation and names the rule and the element", async () => {
    const { container } = render(
      <main>
        <button type="button" id="unnamed" />
      </main>,
    );

    const results = await axe(container);

    expect(() => {
      expect(results).toHaveNoViolations();
    }).toThrow(/button-name[\s\S]*#unnamed/);
  });

  it("lets a test turn a rule off", async () => {
    const { container } = render(
      <main>
        <button type="button" />
      </main>,
    );

    expect(
      await axe(container, { rules: { "button-name": { enabled: false } } }),
    ).toHaveNoViolations();
  });
});
