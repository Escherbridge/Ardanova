/**
 * YOU PROBABLY DON'T NEED TO EDIT THIS FILE, UNLESS:
 * 1. You want to modify request context (see Part 1).
 * 2. You want to create a new middleware or type of procedure (see Part 3).
 *
 * TL;DR - This is where all the tRPC server stuff is created and plugged in. The pieces you will
 * need to use are documented accordingly near the end.
 */

import { initTRPC, TRPCError } from "@trpc/server";
import superjson from "superjson";
import { ZodError } from "zod";

import { auth } from "~/server/auth";
import { runWithActorAssertion } from "~/server/actor-assertion";
import {
  readMoneyCode,
  readMoneyIntentId,
} from "~/server/api/money-refusal-error";
import { readHelpWantedExistingPostId } from "~/server/api/help-wanted-conflict-error";
import { readRetryAfterSeconds } from "~/server/api/retry-after-error";
import { readTaskClaimCode } from "~/server/api/task-claim-conflict-error";
import { InvalidApiPathError } from "~/lib/api/path";
import {
  findApiFailure,
  runWithApiFailureTrail,
} from "~/lib/api/failure-trail";
import {
  type UserRole,
  type UserType,
  type VerificationLevel,
  checkRole,
  checkUserType,
  checkVerificationLevel,
} from "~/server/api/lib/rbac";

/**
 * 1. CONTEXT
 *
 * This section defines the "contexts" that are available in the backend API.
 *
 * These allow you to access things when processing a request, like the database, the session, etc.
 *
 * This helper generates the "internals" for a tRPC context. The API handler and RSC clients each
 * wrap this and provides the required context.
 *
 * @see https://trpc.io/docs/server/context
 */
export const createTRPCContext = async (opts: { headers: Headers }) => {
  // auth(), not authForPage(): only the seeded preview row may reach data; see src/server/auth/AGENTS.md.
  const session = await auth();

  return {
    session,
    ...opts,
  };
};

/**
 * zod's own `ZodError.message` is `JSON.stringify(issues)`, and `flatten()` groups every issue
 * under its top-level field key — so an unbounded array that fails element-by-element turns into
 * one huge `message` string and one huge `fieldErrors[field]` array (see SECURITY-DEPENDENCIES.md
 * "unbounded array" entry: a 100,000-element array produced ~179 MB of echoed issue JSON). Capping
 * both to a handful of issues keeps the error response small no matter how many issues zod
 * produced, while every invalid field's key is still present for "check the X and Y fields" copy.
 */
const MAX_ECHOED_ZOD_ISSUES = 10;

function summarizeZodError(zodError: ZodError) {
  const total = zodError.issues.length;
  const omitted = Math.max(0, total - MAX_ECHOED_ZOD_ISSUES);
  const message = omitted
    ? `${JSON.stringify(zodError.issues.slice(0, MAX_ECHOED_ZOD_ISSUES))} …and ${omitted} more issue(s) omitted`
    : zodError.message;

  const { formErrors, fieldErrors } = zodError.flatten();
  const cappedFieldErrors: Record<string, string[]> = {};
  for (const [field, messages] of Object.entries(
    fieldErrors as Record<string, string[] | undefined>,
  )) {
    cappedFieldErrors[field] = (messages ?? []).slice(0, MAX_ECHOED_ZOD_ISSUES);
  }

  return { message, flattened: { formErrors, fieldErrors: cappedFieldErrors } };
}

/**
 * 2. INITIALIZATION
 *
 * This is where the tRPC API is initialized, connecting the context and transformer. We also parse
 * ZodErrors so that you get typesafety on the frontend if your procedure fails due to validation
 * errors on the backend.
 */
const t = initTRPC.context<typeof createTRPCContext>().create({
  transformer: superjson,
  errorFormatter({ shape, error }) {
    // Never ship server stack traces (absolute paths, bundle layout) to the browser.
    const { stack: _stack, ...data } = shape.data;
    const zodError = error.cause instanceof ZodError ? error.cause : null;
    const zodSummary = zodError ? summarizeZodError(zodError) : null;
    return {
      ...shape,
      message: zodSummary?.message ?? shape.message,
      data: {
        ...data,
        zodError: zodSummary?.flattened ?? null,
        // The BFF's money code, set only by a money procedure; the browser releases a saved
        // request key on this and never on `code` (see ~/lib/commerce/AGENTS.md).
        moneyCode: readMoneyCode(error),
        // Set only with `needs_review`: the held payment the page records and quotes, never resends.
        moneyIntentId: readMoneyIntentId(error),
        // Set only on a HELP_WANTED 409: the already-existing post, so the composer offers "Edit your ask".
        helpWantedExistingPostId: readHelpWantedExistingPostId(error),
        // Set only on a refused claim's 409: TASK_TAKEN / TASK_DONE / TASK_UNDER_AGREEMENT, so the card words each.
        taskClaimCode: readTaskClaimCode(error),
        // Set only when the API sent Retry-After (a publish 429): whole seconds until the composer may try again.
        retryAfterSeconds: readRetryAfterSeconds(error),
      },
    };
  },
});

/**
 * Create a server-side caller.
 *
 * @see https://trpc.io/docs/server/server-side-calls
 */
export const createCallerFactory = t.createCallerFactory;

/**
 * 3. ROUTER & PROCEDURE (THE IMPORTANT BIT)
 *
 * These are the pieces you use to build your tRPC API. You should import these a lot in the
 * "/src/server/api/routers" directory.
 */

/**
 * This is how you create new routers and sub-routers in your tRPC API.
 *
 * @see https://trpc.io/docs/router
 */
export const createTRPCRouter = t.router;

/**
 * Middleware for timing procedure execution and adding an artificial delay in development.
 *
 * You can remove this if you don't like it, but it can help catch unwanted waterfalls by simulating
 * network latency that would occur in production but not in local development.
 */
const timingMiddleware = t.middleware(async ({ next, path }) => {
  const start = Date.now();

  // Vitest runs in dev mode too; a random 100-500 ms per call made chained reads outlast Testing Library's 1 s waits.
  if (t._config.isDev && !process.env.VITEST) {
    // artificial delay in dev
    const waitMs = Math.floor(Math.random() * 400) + 100;
    await new Promise((resolve) => setTimeout(resolve, waitMs));
  }

  const result = await next();

  if (t._config.isDev) {
    const end = Date.now();
    console.info(`[TRPC] ${path} took ${end - start}ms to execute`);
  }

  return result;
});

/** An id the API client refuses to place in a URL path is the caller's bad input, not a server fault. */
const invalidApiPathMiddleware = t.middleware(async ({ next }) => {
  const result = await next();
  if (!result.ok && result.error.cause instanceof InvalidApiPathError) {
    throw new TRPCError({
      code: "BAD_REQUEST",
      message: "Invalid id",
      cause: result.error.cause,
    });
  }
  return result;
});

/** tRPC codes for the API statuses a caller caused; anything else stays a server fault. */
const apiStatusCodes: Partial<Record<number, TRPCError["code"]>> = {
  400: "BAD_REQUEST",
  401: "UNAUTHORIZED",
  403: "FORBIDDEN",
  404: "NOT_FOUND",
  409: "CONFLICT",
  429: "TOO_MANY_REQUESTS",
};

/** A router that rethrows the API's 4xx message verbatim keeps the API's status. See lib/api/AGENTS.md §Failure trail. */
const apiStatusMiddleware = t.middleware(({ next }) =>
  runWithApiFailureTrail(async () => {
    const result = await next();
    if (result.ok || result.error.code !== "INTERNAL_SERVER_ERROR")
      return result;
    const failure = findApiFailure(result.error.message);
    const code = failure ? apiStatusCodes[failure.status] : undefined;
    if (!code) return result;
    throw new TRPCError({
      code,
      message: result.error.message,
      cause: result.error.cause,
    });
  }),
);

/**
 * Public (unauthenticated) procedure
 *
 * This is the base piece you use to build new queries and mutations on your tRPC API. It does not
 * guarantee that a user querying is authorized, but you can still access user session data if they
 * are logged in.
 */
export const publicProcedure = t.procedure
  .use(timingMiddleware)
  .use(invalidApiPathMiddleware)
  .use(apiStatusMiddleware)
  .use(({ ctx, next }) => {
    // A signed-in caller is still identified on public reads, so .NET can return their own private fields.
    const user = ctx.session?.user;
    return user?.id
      ? runWithActorAssertion({ subject: user.id, role: user.role }, () =>
          next(),
        )
      : next();
  });

/**
 * Protected (authenticated) procedure
 *
 * If you want a query or mutation to ONLY be accessible to logged in users, use this. It verifies
 * the session is valid and guarantees `ctx.session.user` is not null.
 *
 * @see https://trpc.io/docs/procedures
 */
export const protectedProcedure = t.procedure
  .use(timingMiddleware)
  .use(invalidApiPathMiddleware)
  .use(apiStatusMiddleware)
  .use(({ ctx, next }) => {
    const session = ctx.session;
    const user = session?.user;
    if (!user?.id) {
      throw new TRPCError({ code: "UNAUTHORIZED" });
    }
    return runWithActorAssertion({ subject: user.id, role: user.role }, () =>
      next({
        ctx: {
          // infers the `session` as non-nullable
          session: { ...session, user },
        },
      }),
    );
  });

// ---------------------------------------------------------------------------
// 4. RBAC MIDDLEWARE & PROCEDURE BUILDERS
// ---------------------------------------------------------------------------

/**
 * Middleware that verifies the authenticated user has one of the specified roles.
 * Must be used after the auth middleware (i.e. on top of protectedProcedure).
 */
const requireRole = (allowedRoles: readonly UserRole[]) =>
  t.middleware(({ ctx, next }) => {
    const user = ctx.session?.user;
    if (!user) {
      throw new TRPCError({ code: "UNAUTHORIZED" });
    }
    const result = checkRole(user.role, allowedRoles);
    if (!result.allowed) {
      throw new TRPCError({ code: "FORBIDDEN", message: result.reason });
    }
    return next({
      ctx: {
        session: { ...ctx.session!, user },
      },
    });
  });

/**
 * Middleware that verifies the authenticated user has one of the specified user types.
 */
const requireUserType = (allowedTypes: readonly UserType[]) =>
  t.middleware(({ ctx, next }) => {
    const user = ctx.session?.user;
    if (!user) {
      throw new TRPCError({ code: "UNAUTHORIZED" });
    }
    const result = checkUserType(user.userType, allowedTypes);
    if (!result.allowed) {
      throw new TRPCError({ code: "FORBIDDEN", message: result.reason });
    }
    return next({
      ctx: {
        session: { ...ctx.session!, user },
      },
    });
  });

/**
 * Middleware that verifies the authenticated user meets a minimum verification level.
 */
const requireVerification = (minimumLevel: VerificationLevel) =>
  t.middleware(({ ctx, next }) => {
    const user = ctx.session?.user;
    if (!user) {
      throw new TRPCError({ code: "UNAUTHORIZED" });
    }
    const result = checkVerificationLevel(user.verificationLevel, minimumLevel);
    if (!result.allowed) {
      throw new TRPCError({ code: "FORBIDDEN", message: result.reason });
    }
    return next({
      ctx: {
        session: { ...ctx.session!, user },
      },
    });
  });

/**
 * Admin-only procedure: authenticated + ADMIN role.
 *
 * @example
 *   export const adminRouter = createTRPCRouter({
 *     listUsers: adminProcedure.query(async ({ ctx }) => { ... }),
 *   });
 */
export const adminProcedure = protectedProcedure.use(requireRole(["ADMIN"]));

/**
 * Create a role-protected procedure for a specific set of roles.
 *
 * @example
 *   const guildOrAdminProcedure = createRoleProtectedProcedure(["GUILD", "ADMIN"]);
 */
export function createRoleProtectedProcedure(
  allowedRoles: readonly UserRole[],
) {
  return protectedProcedure.use(requireRole(allowedRoles));
}

/**
 * Create a user-type-protected procedure.
 *
 * @example
 *   const freelancerProcedure = createUserTypeProtectedProcedure(["FREELANCER"]);
 */
export function createUserTypeProtectedProcedure(
  allowedTypes: readonly UserType[],
) {
  return protectedProcedure.use(requireUserType(allowedTypes));
}

/**
 * Create a verification-level-protected procedure.
 *
 * @example
 *   const verifiedProcedure = createVerificationProtectedProcedure("VERIFIED");
 */
export function createVerificationProtectedProcedure(
  minimumLevel: VerificationLevel,
) {
  return protectedProcedure.use(requireVerification(minimumLevel));
}
