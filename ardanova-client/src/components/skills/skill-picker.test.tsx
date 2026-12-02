// @vitest-environment jsdom
import { useState } from "react";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import type { SelectedSkill, SkillNode } from "~/lib/contracts/skill-contract";

import { SkillPicker } from "./skill-picker";

function node(
  slug: string,
  label: string,
  tier: string,
  parentSlug: string | null,
  path: string[],
): SkillNode {
  return { slug, label, tier, status: "CURATED", parentSlug, path };
}

const tree = [
  node("design", "Design & Creative", "CATEGORY", null, []),
  node("ux", "UX & Product Design", "SPECIALTY", "design", [
    "Design & Creative",
  ]),
  node("figma", "Figma", "SKILL", "ux", [
    "Design & Creative",
    "UX & Product Design",
  ]),
  node("land", "Land & Ecology", "CATEGORY", null, []),
];

/** The .NET API's three reads, answered from the small tree above. */
function answer(input: { q?: string; parent?: string }): SkillNode[] {
  if (input.q) {
    return tree.filter((entry) =>
      entry.label.toLowerCase().includes(input.q!.toLowerCase()),
    );
  }
  if (input.parent) {
    return tree.filter((entry) => entry.parentSlug === input.parent);
  }
  return tree.filter((entry) => entry.tier === "CATEGORY");
}

const addCustom = vi.fn();

vi.mock("~/trpc/react", () => ({
  api: {
    skill: {
      search: {
        useQuery: (input: { q?: string; parent?: string }) => ({
          data: answer(input),
          isFetching: false,
          isError: false,
        }),
      },
      addCustom: {
        useMutation: () => ({
          mutate: (
            input: { label: string; parentSlug?: string },
            options: { onSuccess: (created: SkillNode) => void },
          ) => {
            addCustom(input);
            options.onSuccess({
              slug: input.label.toLowerCase().replace(/\s+/g, "-"),
              label: input.label,
              tier: "SKILL",
              status: "UNREVIEWED",
              parentSlug: input.parentSlug ?? null,
              path: [],
            });
          },
        }),
      },
    },
  },
}));

function Host({ onChange }: { onChange?: (next: SelectedSkill[]) => void }) {
  const [value, setValue] = useState<SelectedSkill[]>([]);
  return (
    <SkillPicker
      value={value}
      onChange={(next) => {
        setValue(next);
        onChange?.(next);
      }}
    />
  );
}

afterEach(() => {
  cleanup();
  addCustom.mockReset();
});

describe("SkillPicker", () => {
  it("type-ahead finds a skill in any tier, shows where it lives, and chips it", async () => {
    render(<Host />);

    fireEvent.change(screen.getByRole("combobox"), {
      target: { value: "figma" },
    });
    const option = await screen.findByRole("option", { name: /Figma/ });
    expect(option.textContent).toContain("Design & Creative › UX & Product");
    fireEvent.click(option);

    expect(screen.getByRole("button", { name: "Remove Figma" })).toBeTruthy();
  });

  it("browses category, specialty, skill, and backs out through the breadcrumb", async () => {
    render(<Host />);
    fireEvent.focus(screen.getByRole("combobox"));

    fireEvent.click(await screen.findByRole("option", { name: /Design/ }));
    fireEvent.click(await screen.findByRole("option", { name: /UX/ }));
    fireEvent.click(await screen.findByRole("option", { name: /Figma/ }));
    expect(screen.getByRole("button", { name: "Remove Figma" })).toBeTruthy();

    fireEvent.click(screen.getByRole("button", { name: "All categories" }));
    expect(
      await screen.findByRole("option", { name: /Land & Ecology/ }),
    ).toBeTruthy();
  });

  it("offers a new skill when nothing matches, files it under the open specialty, and selects it", async () => {
    render(<Host />);
    const input = screen.getByRole("combobox");
    fireEvent.focus(input);
    fireEvent.click(await screen.findByRole("option", { name: /Design/ }));
    fireEvent.click(await screen.findByRole("option", { name: /UX/ }));

    fireEvent.change(input, { target: { value: "Rain garden design" } });
    fireEvent.click(
      await screen.findByRole("option", {
        name: /Add .Rain garden design. as a new skill/,
      }),
    );

    expect(addCustom).toHaveBeenCalledWith({
      label: "Rain garden design",
      parentSlug: "ux",
    });
    expect(
      screen.getByRole("button", { name: "Remove Rain garden design" }),
    ).toBeTruthy();
  });

  it("does not offer a duplicate when the text is an existing skill, and works from the keyboard", async () => {
    const onChange = vi.fn();
    render(<Host onChange={onChange} />);
    const input = screen.getByRole("combobox");

    fireEvent.change(input, { target: { value: "FIGMA" } });
    await screen.findByRole("option", { name: /Figma/ });
    expect(screen.queryByText(/as a new skill/)).toBeNull();

    fireEvent.keyDown(input, { key: "Enter" });
    expect(onChange).toHaveBeenLastCalledWith([
      { slug: "figma", label: "Figma" },
    ]);

    fireEvent.keyDown(input, { key: "Backspace" });
    expect(onChange).toHaveBeenLastCalledWith([]);
  });
});
