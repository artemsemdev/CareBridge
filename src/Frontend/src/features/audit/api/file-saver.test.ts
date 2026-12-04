import { afterEach, describe, expect, it, vi } from "vitest";
import {
  fileNameFromDisposition,
  fileSaver,
} from "@/features/audit/api/file-saver";

describe("fileNameFromDisposition", () => {
  const fallback = "audit-trail.csv";

  it.each([
    ["attachment; filename=audit-trail-1.csv", "audit-trail-1.csv"],
    ['attachment; filename="audit trail.csv"', "audit_trail.csv"],
    [
      "attachment; filename=plain.csv; filename*=UTF-8''audit-trail-%C3%A9.csv",
      "audit-trail-_.csv",
    ],
    ["attachment; filename=../../etc/passwd", "_.._etc_passwd"],
    ["attachment; filename=.hidden", "hidden"],
  ])("reads %s as %s", (header, expected) => {
    expect(fileNameFromDisposition(header, fallback)).toBe(expected);
  });

  it.each([
    null,
    "attachment",
    'attachment; filename=""',
    "attachment; filename*=UTF-8''%E0%A4%A",
  ])("falls back without a usable name: %s", (header) => {
    expect(fileNameFromDisposition(header, fallback)).toBe(fallback);
  });
});

describe("fileSaver.save", () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it("clicks a download link to an object URL, then revokes the URL", () => {
    vi.useFakeTimers();
    const createObjectURL = vi.fn(() => "blob:carebridge/1");
    const revokeObjectURL = vi.fn();
    vi.stubGlobal(
      "URL",
      Object.assign(class extends URL {}, { createObjectURL, revokeObjectURL }),
    );
    const clicks: HTMLAnchorElement[] = [];
    const click = vi
      .spyOn(HTMLAnchorElement.prototype, "click")
      .mockImplementation(function (this: HTMLAnchorElement) {
        clicks.push(this);
      });
    const blob = new Blob(["a,b\r\n"], { type: "text/csv" });

    fileSaver.save(blob, "audit-trail-1.csv");

    expect(createObjectURL).toHaveBeenCalledWith(blob);
    expect(clicks).toHaveLength(1);
    expect(clicks[0]?.download).toBe("audit-trail-1.csv");
    expect(clicks[0]?.getAttribute("href")).toBe("blob:carebridge/1");
    expect(clicks[0]?.isConnected).toBe(false);
    expect(revokeObjectURL).not.toHaveBeenCalled();
    vi.runAllTimers();
    expect(revokeObjectURL).toHaveBeenCalledWith("blob:carebridge/1");
    click.mockRestore();
  });
});
