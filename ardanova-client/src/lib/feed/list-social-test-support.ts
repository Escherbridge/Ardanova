import type { FeedSocial } from "~/lib/contracts/feed-contract";

/** One object's feed post as the API sends it: three likes, two replies, nothing followed. */
export function socialPostFor(
  subjectKind: FeedSocial["subjectKind"],
  subjectId: string,
  overrides: Partial<FeedSocial> = {},
): FeedSocial {
  return {
    subjectKind,
    subjectId,
    postId: `post-of-${subjectId}`,
    counters: { likes: 3, replies: 2, shares: 0 },
    viewer: { isMember: false, isFollowing: false, canClaim: false },
    activity: null,
    project: null,
    guild: null,
    ...overrides,
  };
}

const mutation = { mutate: () => undefined, isPending: false };
const followMutations = {
  useMutation: () => ({
    mutate: () => undefined,
    mutateAsync: () => Promise.resolve({}),
    isPending: false,
  }),
};

/**
 * Adds what `useListSocial` needs to a page test's tRPC mock, in one place: `api.useQueries` answering `feed.social` from
 * `social`, the Follow mutations, and `useUtils`. Anything the page test already defines wins.
 * Usage: `vi.mock("~/trpc/react", async () => ({ api: (await import("~/lib/feed/list-social-test-support")).withListSocial({ ... }, social) }))`.
 */
export function withListSocial(
  api: Record<string, unknown>,
  social: { items: unknown[]; failing: boolean },
): Record<string, unknown> {
  const namespace = (name: string) =>
    (api[name] as Record<string, unknown> | undefined) ?? {};
  return {
    useUtils: () => ({}),
    useQueries: (
      build: (t: {
        feed: { social: (input: unknown) => unknown };
      }) => unknown[],
    ) =>
      build({ feed: { social: (input) => input } }).map(() =>
        social.failing
          ? { data: undefined, error: new Error("boom"), dataUpdatedAt: 0 }
          : { data: { items: social.items }, error: null, dataUpdatedAt: 1 },
      ),
    ...api,
    project: {
      followProject: followMutations,
      unfollowProject: followMutations,
      ...namespace("project"),
    },
    guild: {
      followGuild: followMutations,
      unfollowGuild: followMutations,
      ...namespace("guild"),
    },
    post: {
      like: { useMutation: () => mutation },
      unlike: { useMutation: () => mutation },
      ...namespace("post"),
    },
  };
}
