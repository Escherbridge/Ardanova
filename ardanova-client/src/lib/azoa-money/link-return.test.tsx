// @vitest-environment jsdom
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AzoaLinkReturn } from "./link-return";
import { LINK_REFUSALS, type LinkConfirmOutcome } from "./contracts";
import { LINK_REFUSAL_COPY } from "./verification-status";

const SECRET_CODE = "lc_private-7f3a91-code";
const edge = vi.hoisted(() => ({
  sessionStatus: "authenticated" as string,
  confirm: vi.fn(),
}));
vi.mock("next-auth/react", () => ({
  useSession: () => ({
    data:
      edge.sessionStatus === "authenticated" ? { user: { id: "ada" } } : null,
    status: edge.sessionStatus,
  }),
}));
// Network edge: the one tRPC mutation the return page may call.
vi.mock("~/trpc/react", () => ({
  api: {
    useUtils: () => ({
      client: { money: { confirmAzoaLink: { mutate: edge.confirm } } },
    }),
  },
}));

function arriveWithCode(search = `?link_code=${SECRET_CODE}&tab=money`) {
  window.history.replaceState(null, "", `/portfolio/withdraw${search}`);
}

beforeEach(() => {
  localStorage.clear();
  sessionStorage.clear();
  edge.sessionStatus = "authenticated";
  edge.confirm.mockReset();
  edge.confirm.mockResolvedValue({ outcome: "linked", alreadyLinked: false });
});
afterEach(() => {
  cleanup();
  window.history.replaceState(null, "", "/");
});

describe("returning from AZOA with a link code", () => {
  it("strips the code from the address bar, confirms once for the signed-in member, and keeps it nowhere", async () => {
    arriveWithCode();
    const { rerender } = render(<AzoaLinkReturn />);

    await screen.findByText("Your AZOA account is connected.");
    expect(new URLSearchParams(window.location.search).has("link_code")).toBe(
      false,
    );
    expect(new URLSearchParams(window.location.search).get("tab")).toBe(
      "money",
    );
    rerender(<AzoaLinkReturn />);
    expect(edge.confirm).toHaveBeenCalledTimes(1);
    expect(edge.confirm).toHaveBeenCalledWith({ code: SECRET_CODE });
    expect(JSON.stringify({ ...localStorage })).not.toContain(SECRET_CODE);
    expect(JSON.stringify({ ...sessionStorage })).not.toContain(SECRET_CODE);
    expect(document.cookie).not.toContain(SECRET_CODE);
    expect(document.body.innerHTML).not.toContain(SECRET_CODE);
  });

  it("shows nothing and calls nothing when there is no code", async () => {
    arriveWithCode("");
    render(<AzoaLinkReturn />);
    await Promise.resolve();
    expect(edge.confirm).not.toHaveBeenCalled();
    expect(screen.queryByRole("status")).toBeNull();
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("waits for the session, then confirms exactly once", async () => {
    edge.sessionStatus = "loading";
    arriveWithCode();
    const { rerender } = render(<AzoaLinkReturn />);
    expect(window.location.search).not.toContain("link_code");
    expect(edge.confirm).not.toHaveBeenCalled();

    edge.sessionStatus = "authenticated";
    rerender(<AzoaLinkReturn />);
    await screen.findByText("Your AZOA account is connected.");
    expect(edge.confirm).toHaveBeenCalledTimes(1);
  });

  it("when signed out, posts nothing, drops the code from the URL, and sends the member to sign in without it", async () => {
    edge.sessionStatus = "unauthenticated";
    arriveWithCode();
    render(<AzoaLinkReturn />);

    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toMatch(/start again/);
    expect(edge.confirm).not.toHaveBeenCalled();
    expect(window.location.search).not.toContain("link_code");
    const signIn = screen.getByRole("link", { name: "Sign in" });
    const href = signIn.getAttribute("href") ?? "";
    expect(href).toMatch(/^\/auth\/signin\?/);
    expect(decodeURIComponent(href)).not.toContain(SECRET_CODE);
    expect(decodeURIComponent(href)).not.toContain("link_code");
  });

  it.each(LINK_REFUSALS)(
    "refusal %s shows its plain sentence and a way forward, never the code",
    async (reason) => {
      const outcome: LinkConfirmOutcome = { outcome: "refused", reason };
      edge.confirm.mockResolvedValue(outcome);
      arriveWithCode();
      render(<AzoaLinkReturn />);

      const alert = await screen.findByRole("alert");
      expect(alert.textContent).toContain(LINK_REFUSAL_COPY[reason].sentence);
      expect(alert.textContent).not.toContain(reason);
      expect(alert.textContent).not.toContain(SECRET_CODE);
      // An unverified email has no page to go to on this deployment, so that refusal is a sentence only.
      expect(screen.queryAllByRole("link")).toHaveLength(
        reason === "setup_required" ? 0 : 1,
      );
    },
  );

  it("treats a failed call as unconfirmed and offers to start again", async () => {
    edge.confirm.mockRejectedValue(new Error("socket hang up /api/internal"));
    arriveWithCode();
    render(<AzoaLinkReturn />);

    const alert = await screen.findByRole("alert");
    await waitFor(() => expect(alert.textContent).toMatch(/Try again shortly/));
    expect(document.body.textContent).not.toMatch(/socket|\/api\//);
    expect(
      screen.getByRole("link", { name: "Start again" }).getAttribute("href"),
    ).toBe("/settings/verification");
  });
});
