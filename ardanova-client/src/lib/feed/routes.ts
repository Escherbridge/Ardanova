/** Every href the feed kit links to, in one place so a route move is one edit. */

const segment = (value: string) => encodeURIComponent(value);

export const feedRoutes = {
  project: (slug: string) => `/projects/${segment(slug)}`,
  projectBoard: (slug: string) => `/projects/${segment(slug)}/board`,
  projectInvest: (slug: string) => `/projects/${segment(slug)}/invest`,
  projectComments: (slug: string) => `/projects/${segment(slug)}?tab=comments`,
  guild: (slug: string) => `/guilds/${segment(slug)}`,
  /** The opportunity page resolves by slug; an id-only link 404s until the card carries one. */
  opportunity: (opportunity: { id: string; slug?: string | null }) =>
    `/opportunities/${segment(opportunity.slug || opportunity.id)}`,
  task: (taskId: string) => `/tasks/${segment(taskId)}`,
  person: (userId: string) => `/dashboard/profile/${segment(userId)}`,
  tag: (tag: string) => `/tag/${segment(tag)}`,
  /** Opens a draft; the conversation is created on first send, never on load. */
  chatWith: (userId: string) => `/chats?with=${segment(userId)}`,
  /** The event's own page: when, where, who hosts, RSVP. */
  event: (eventId: string) => `/events/${segment(eventId)}`,
  /** A governance proposal's page. */
  proposal: (proposalId: string) => `/governance/${segment(proposalId)}`,
  /** A shop item's page under its project. */
  product: (projectSlug: string, productId: string) =>
    `/projects/${segment(projectSlug)}/shop/${segment(productId)}`,
  /** The "add a shop item" form of a project. */
  newProduct: (projectSlug: string) =>
    `/projects/${segment(projectSlug)}/shop/new`,
  events: "/events",
  startProject: "/projects/create",
} as const;
