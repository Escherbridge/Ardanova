import { moneyRouter } from "~/server/api/routers/money";
import { adminRouter } from "~/server/api/routers/admin";
import { postRouter } from "~/server/api/routers/post";
import { feedRouter } from "~/server/api/routers/feed";
import { marketRouter } from "~/server/api/routers/market";
import { projectRouter } from "~/server/api/routers/project";
import { guildRouter } from "~/server/api/routers/guild";
import { taskRouter } from "~/server/api/routers/task";
import { eventRouter } from "~/server/api/routers/event";
import { opportunityRouter } from "~/server/api/routers/opportunity";
import { governanceRouter } from "~/server/api/routers/governance";
import { sprintRouter } from "~/server/api/routers/sprint";
import { epicRouter } from "~/server/api/routers/epic";
import { backlogRouter } from "~/server/api/routers/backlog";
import { chatRouter } from "~/server/api/routers/chat";
import { enumRouter } from "~/server/api/routers/enum";
import { taxonomyRouter } from "~/server/api/routers/taxonomy";
import { skillRouter } from "~/server/api/routers/skill";
import { placeRouter } from "~/server/api/routers/place";
import { tagRouter } from "~/server/api/routers/tag";
import { featureRouter } from "~/server/api/routers/feature";
import { productRouter } from "~/server/api/routers/product";
import { opportunityBidRouter } from "~/server/api/routers/opportunity-bid";
import { membershipCredentialRouter } from "~/server/api/routers/membership-credential";
import { credentialUtilityRouter } from "~/server/api/routers/credential-utility";
import { profileRouter } from "~/server/api/routers/profile";
import { xpRouter } from "~/server/api/routers/xp";
import { streakRouter } from "~/server/api/routers/streak";
import { achievementRouter } from "~/server/api/routers/achievement";
import { leaderboardRouter } from "~/server/api/routers/leaderboard";
import { referralRouter } from "~/server/api/routers/referral";
import { projectTokensRouter } from "~/server/api/routers/project-tokens";
import { tokenBalancesRouter } from "~/server/api/routers/token-balances";
import { payoutsRouter } from "~/server/api/routers/payouts";
import { treasuryRouter } from "~/server/api/routers/treasury";
import { projectGatesRouter } from "~/server/api/routers/project-gates";
import { exchangeRouter } from "~/server/api/routers/exchange";
import { userRouter } from "~/server/api/routers/user";
import { notificationRouter } from "~/server/api/routers/notification";
import { activityRouter } from "~/server/api/routers/activity";
import { attachmentRouter } from "~/server/api/routers/attachment";
import { taskEscrowRouter } from "~/server/api/routers/task-escrow";
import { commentRouter } from "~/server/api/routers/comment";
import { swapRouter } from "~/server/api/routers/swap";
import { azoaCustodialAccountRouter } from "~/server/api/routers/azoa-custodial-account";
import { fundingIntentRouter } from "~/server/api/routers/funding-intent";
import { addFundsRouter } from "~/server/api/routers/add-funds";
import { agentAccessRouter } from "~/server/api/routers/agent-access";
import { novaRouter } from "~/server/api/routers/nova";
import { createCallerFactory, createTRPCRouter } from "~/server/api/trpc";

/**
 * This is the primary router for your server.
 *
 * All routers added in /api/routers should be manually added here.
 */
export const appRouter = createTRPCRouter({
  admin: adminRouter,
  money: moneyRouter,
  post: postRouter,
  feed: feedRouter,
  market: marketRouter,
  project: projectRouter,
  guild: guildRouter,
  task: taskRouter,
  event: eventRouter,
  opportunity: opportunityRouter,
  governance: governanceRouter,
  sprint: sprintRouter,
  epic: epicRouter,
  backlog: backlogRouter,
  chat: chatRouter,
  enum: enumRouter,
  taxonomy: taxonomyRouter,
  skill: skillRouter,
  place: placeRouter,
  tag: tagRouter,
  feature: featureRouter,
  product: productRouter,
  opportunityBid: opportunityBidRouter,
  membershipCredential: membershipCredentialRouter,
  credentialUtility: credentialUtilityRouter,
  profile: profileRouter,
  xp: xpRouter,
  streak: streakRouter,
  achievement: achievementRouter,
  leaderboard: leaderboardRouter,
  referral: referralRouter,
  projectTokens: projectTokensRouter,
  tokenBalances: tokenBalancesRouter,
  payouts: payoutsRouter,
  treasury: treasuryRouter,
  projectGates: projectGatesRouter,
  exchange: exchangeRouter,
  user: userRouter,
  notification: notificationRouter,
  activity: activityRouter,
  attachment: attachmentRouter,
  taskEscrow: taskEscrowRouter,
  comment: commentRouter,
  swap: swapRouter,
  azoaCustodialAccount: azoaCustodialAccountRouter,
  fundingIntent: fundingIntentRouter,
  addFunds: addFundsRouter,
  agentAccess: agentAccessRouter,
  nova: novaRouter,
});

// export type definition of API
export type AppRouter = typeof appRouter;

/**
 * Create a server-side caller for the tRPC API.
 * @example
 * const trpc = createCaller(createContext);
 * const res = await trpc.post.all();
 *       ^? Post[]
 */
export const createCaller = createCallerFactory(appRouter);
