// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

const projects = vi.hoisted(() => ({ current: undefined as unknown }));

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn() }),
  useSearchParams: () => new URLSearchParams({ type: "task" }),
}));
vi.mock("~/hooks/use-enum", () => ({
  useEnumOptions: () => ({ options: [] }),
}));
vi.mock("~/components/feed/post-to-feed", () => ({
  usePostToFeed: () => ({
    checked: true,
    setChecked: vi.fn(),
    afterCreate: vi.fn(),
    stalled: false,
    publishing: false,
    retry: vi.fn(),
    continueWithout: vi.fn(),
  }),
  PostToFeedControls: () => null,
  afterCreateHref: (fallback: string) => fallback,
}));
vi.mock("~/trpc/react", () => {
  const mutation = { mutate: vi.fn(), mutateAsync: vi.fn(), isPending: false };
  return {
    api: {
      project: {
        getMyProjects: { useQuery: () => ({ data: projects.current }) },
        getMembers: {
          useQuery: () => ({ data: undefined, isLoading: false }),
        },
      },
      task: { create: { useMutation: () => mutation } },
      backlog: { createPbi: { useMutation: () => mutation } },
    },
  };
});

const { default: CreateTaskPage } = await import("./page");

afterEach(cleanup);

describe("/tasks/create without a project", () => {
  it("says a task needs a project and offers Define a project instead of an empty picker", () => {
    projects.current = { items: [] };
    render(<CreateTaskPage />);

    expect(
      screen.getByRole("heading", { name: "You need a project to add a task" }),
    ).toBeTruthy();
    expect(
      screen
        .getByRole("link", { name: "Define a project" })
        .getAttribute("href"),
    ).toBe("/projects/create");
    expect(screen.queryByRole("combobox", { name: /Project/ })).toBeNull();
  });

  it("with a project, opens the form and its project picker", () => {
    projects.current = {
      items: [{ id: "project-barn", title: "Barn raising" }],
    };
    render(<CreateTaskPage />);

    expect(screen.getByRole("combobox", { name: /Project/ })).toBeTruthy();
    expect(screen.queryByRole("link", { name: "Define a project" })).toBeNull();
  });
});
