import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";

import { SimulationNotice } from "./simulation-notice";

describe("legal notice on /news, /notes and /patterns", () => {
  it("keeps the legal notice and carries no test, sandbox or demo label", () => {
    const html = renderToStaticMarkup(
      <SimulationNotice includeAzoa includeLegalAdvice />,
    );
    expect(html).toContain("do not automatically create legal ownership");
    expect(html).toContain("not legal advice");
    expect(html).not.toMatch(
      /role="status"|practice mode|test network|simulated|sandbox|demo/i,
    );
  });
});
