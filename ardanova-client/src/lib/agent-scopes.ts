export const AGENT_SCOPES = [
  "feed:read",
  "notifications:read",
  "notifications:write",
  "profile:read",
  "projects:read",
] as const;

export type AgentScope = (typeof AGENT_SCOPES)[number];

export const AGENT_SCOPE_META: Record<
  AgentScope,
  { label: string; description: string }
> = {
  "feed:read": {
    label: "Crawl public feed",
    description: "Read public posts, hashtags, and feed activity streams.",
  },
  "notifications:read": {
    label: "Read notifications",
    description: "Inspect your inbox alerts and unread counts.",
  },
  "notifications:write": {
    label: "Mark notifications read",
    description: "Acknowledge and mark your own notifications as read.",
  },
  "profile:read": {
    label: "Read account profile",
    description: "Inspect your ArdaNova handle, bio, level, and trust tier.",
  },
  "projects:read": {
    label: "Read projects",
    description: "List projects created by or joined as a member.",
  },
};
