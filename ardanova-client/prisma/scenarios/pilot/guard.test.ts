import { describe, expect, it } from "vitest";

import {
  assertPilotAllowed,
  confirmationFor,
  parseTarget,
  type Fetcher,
} from "./guard";

const local =
  "postgresql://postgres:secret@127.0.0.1:5433/ardanova_pilot_proof";
const remote = "postgresql://app:secret@db.example.internal:5432/railway";
const confirmLocal = confirmationFor(parseTarget(local));
const confirmRemote = confirmationFor(parseTarget(remote));

const healthy =
  (deploymentKey: unknown): Fetcher =>
  async () => ({ ok: true, json: async () => ({ deploymentKey }) });

describe("the pilot seed guard", () => {
  it.each([
    ["no database url", {}, /DATABASE_URL is required/],
    [
      "a database url that is not postgres",
      { DATABASE_URL: "mysql://u:p@127.0.0.1/db" },
      /PostgreSQL/,
    ],
    [
      "no confirmation",
      { DATABASE_URL: local },
      /PILOT_SEED_CONFIRM=seed-pilot:127\.0\.0\.1:5433\/ardanova_pilot_proof/,
    ],
    [
      "a confirmation naming another database",
      {
        DATABASE_URL: local,
        PILOT_SEED_CONFIRM: "seed-pilot:127.0.0.1:5433/other",
      },
      /PILOT_SEED_CONFIRM=/,
    ],
    [
      "a remote database with a confirmation but no deployment key",
      { DATABASE_URL: remote, PILOT_SEED_CONFIRM: confirmRemote },
      /PILOT_SEED_DEPLOYMENT_KEY/,
    ],
  ])("refuses %s", async (_name, environment, message) => {
    await expect(assertPilotAllowed(environment, healthy("k"))).rejects.toThrow(
      message,
    );
  });

  it("allows a confirmed local database without any network call", async () => {
    const neverCalled: Fetcher = async () => {
      throw new Error("the guard must not fetch for a local database");
    };
    await expect(
      assertPilotAllowed(
        { DATABASE_URL: local, PILOT_SEED_CONFIRM: confirmLocal },
        neverCalled,
      ),
    ).resolves.toMatchObject({
      loopback: true,
      label: "127.0.0.1:5433/ardanova_pilot_proof",
    });
  });

  it("allows a remote database only when the deployment's own health check reports the expected key", async () => {
    const environment = {
      DATABASE_URL: remote,
      PILOT_SEED_CONFIRM: confirmRemote,
      PILOT_SEED_DEPLOYMENT_KEY: "demo-key",
      PILOT_SEED_HEALTH_URL: "https://demo.example.test/",
    };
    await expect(
      assertPilotAllowed(environment, healthy("demo-key")),
    ).resolves.toMatchObject({ loopback: false });
    await expect(
      assertPilotAllowed(environment, healthy("qa-other-key")),
    ).rejects.toThrow(/does not match/);
    await expect(
      assertPilotAllowed(environment, healthy(null)),
    ).rejects.toThrow(/does not match/);
    await expect(
      assertPilotAllowed(environment, async () => {
        throw new Error("offline");
      }),
    ).rejects.toThrow(/could not be read/);
    await expect(
      assertPilotAllowed(environment, async () => ({
        ok: false,
        json: async () => ({}),
      })),
    ).rejects.toThrow(/could not be read/);
  });

  it("never puts the password in the target it reports", () => {
    expect(JSON.stringify(parseTarget(remote))).not.toContain("secret");
  });
});
