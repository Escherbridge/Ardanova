// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import { feedCardFixture } from "~/lib/feed/card-fixture";

import { NoteBody } from "./note-body";

describe("a note's pictures on its feed card", () => {
  it("reads each image through /api/media with its description", () => {
    render(
      <NoteBody
        card={feedCardFixture({
          media: [
            {
              bucketPath: "posts/user_ada/20261202/barn.png",
              alt: "The new roof",
            },
          ],
        })}
      />,
    );
    expect(
      screen.getByRole("img", { name: "The new roof" }).getAttribute("src"),
    ).toBe("/api/media/posts/user_ada/20261202/barn.png");
  });
});
