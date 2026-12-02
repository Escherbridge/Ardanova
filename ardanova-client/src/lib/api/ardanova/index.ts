import { env } from "~/env";
import { BaseApiClient, type BaseApiClientConfig } from "../base-client";
import { UsersEndpoint } from "./endpoints/users";
import { ProjectsEndpoint } from "./endpoints/projects";
import { GuildsEndpoint } from "./endpoints/guilds";
import { TasksEndpoint } from "./endpoints/tasks";
import { EventsEndpoint } from "./endpoints/events";
import { OpportunitiesEndpoint } from "./endpoints/opportunities";
import { GovernanceEndpoint } from "./endpoints/governance";
import { SprintsEndpoint } from "./endpoints/sprints";
import { EpicsEndpoint } from "./endpoints/epics";
import { BacklogEndpoint } from "./endpoints/backlog";
import { FeaturesEndpoint } from "./endpoints/features";
import { OpportunityBidsEndpoint } from "./endpoints/opportunity-bids";
import { MembershipCredentialsEndpoint } from "./endpoints/membership-credentials";
import { CredentialUtilityEndpoint } from "./endpoints/credential-utility";
import { ProductsEndpoint } from "./endpoints/products";
import { ChatEndpoint } from "./endpoints/chat";
import { EnumsEndpoint } from "./endpoints/enums";
import { TaxonomyEndpoint } from "./endpoints/taxonomy";
import { SkillsEndpoint } from "./endpoints/skills";
import { PlacesEndpoint } from "./endpoints/places";
import { StreaksEndpoint } from "./endpoints/streaks";
import { XPEventsEndpoint } from "./endpoints/xp-events";
import { AchievementsEndpoint } from "./endpoints/achievements";
import { LeaderboardsEndpoint } from "./endpoints/leaderboards";
import { ReferralsEndpoint } from "./endpoints/referrals";
import { ProjectTokensEndpoint } from "./endpoints/project-tokens";
import { TokenBalancesEndpoint } from "./endpoints/token-balances";
import { PayoutsEndpoint } from "./endpoints/payouts";
import { TreasuryEndpoint } from "./endpoints/treasury";
import { ProjectGatesEndpoint } from "./endpoints/project-gates";
import { ExchangeEndpoint } from "./endpoints/exchange";
import { PostsEndpoint } from "./endpoints/posts";
import { FeedEndpoint } from "./endpoints/feed";
import { MarketEndpoint } from "./endpoints/market";
import { NotificationsEndpoint } from "./endpoints/notifications";
import { ActivitiesEndpoint } from "./endpoints/activities";
import { WalletsEndpoint } from "./endpoints/wallets";
import { AttachmentsEndpoint } from "./endpoints/attachments";
import { AddFundsEndpoint } from "./endpoints/add-funds";
import { TaskEscrowsEndpoint } from "./endpoints/task-escrows";
import { AzoaCustodialAccountEndpoint } from "./endpoints/azoa-custodial-account";
import { FundingIntentsEndpoint } from "./endpoints/funding-intents";
import { NOVA_TURN_TIMEOUT_MS, NovaEndpoint } from "./endpoints/nova";

// Re-export types from endpoints
export type {
  User,
  CreateUserDto,
  UpdateUserDto,
  AdminUpdateUserRoleDto,
  AdminUpdateUserTypeDto,
  UserSkill,
  CreateUserSkillDto,
  UpdateUserSkillDto,
  UserExperience,
  CreateUserExperienceDto,
  UpdateUserExperienceDto,
  UserFollowDto,
  UserFollowCounts,
} from "./endpoints/users";
export type {
  Project,
  CreateProjectDto,
  UpdateProjectDto,
  SearchProjectsParams,
  ProjectResource,
  CreateResourceDto,
  UpdateResourceDto,
  ProjectMilestone,
  CreateMilestoneDto,
  UpdateMilestoneDto,
  ProjectMember,
  AddMemberDto,
  UpdateMemberDto,
  ProjectApplication,
  CreateApplicationDto,
  ReviewApplicationDto,
  Proposal as ProjectProposal,
  CreateProposalDto as CreateProjectProposalDto,
  Vote as ProjectVote,
  CastVoteDto as CastProjectVoteDto,
  ProjectUpdate,
  CreateUpdateDto,
  ProjectComment,
  CreateCommentDto,
  ProjectSupport,
  CreateSupportDto,
  ProjectFollowDto,
  ProjectFollowStatusDto,
  ProjectFollowState,
} from "./endpoints/projects";
export type {
  Guild,
  CreateGuildDto,
  UpdateGuildDto,
  GuildMember,
  CreateGuildMemberDto,
  UpdateGuildMemberDto,
  GuildReview,
  CreateGuildReviewDto,
  UpdateGuildReviewDto,
} from "./endpoints/guilds";
export type {
  Task,
  TaskCommerceView,
  TaskHelpWanted,
  CreateTaskDto,
  UpdateTaskDto,
  SearchTasksParams,
} from "./endpoints/tasks";
export type {
  Event,
  EventOrganizer,
  EventAttendee,
  CreateEventDto,
  UpdateEventDto,
  RegisterEventDto,
  SearchEventsParams,
} from "./endpoints/events";
export type {
  Opportunity,
  OpportunityApplication,
  CreateOpportunityDto,
  UpdateOpportunityDto,
  ApplyToOpportunityDto,
  SearchOpportunitiesParams,
} from "./endpoints/opportunities";
export type {
  Proposal,
  Vote,
  ProposalVoteSummary,
  CreateProposalDto,
  UpdateProposalDto,
  CastVoteDto,
  SearchProposalsParams,
} from "./endpoints/governance";
export type {
  Sprint,
  SprintStatus,
  CreateSprint,
  UpdateSprint,
} from "./endpoints/sprints";
export type {
  Epic,
  EpicPriority,
  EpicStatus,
  CreateEpic,
  UpdateEpic,
} from "./endpoints/epics";
export type {
  ProductBacklogItem,
  PbiType,
  PbiPriority,
  PbiStatus,
  CreateProductBacklogItem,
  UpdateProductBacklogItem,
} from "./endpoints/backlog";
export type {
  Feature,
  FeatureStatus,
  FeaturePriority,
  CreateFeature,
  UpdateFeature,
} from "./endpoints/features";
export type {
  Product,
  CreateProduct,
  UpdateProduct,
} from "./endpoints/products";
export type {
  OpportunityBid,
  OpportunityBidStatus,
  CreateOpportunityBid,
  UpdateOpportunityBid,
} from "./endpoints/opportunity-bids";
export type {
  MembershipCredential,
  MembershipCredentialStatus,
  MembershipGrantType,
  GrantMembershipCredentialDto,
  RevokeMembershipCredentialDto,
  UpdateMembershipCredentialMintDto,
  UpdateCredentialTierDto,
  CredentialEligibilityDto,
} from "./endpoints/membership-credentials";
export type {
  AsaInfo,
  CredentialChainDataResponse,
  CheckAutoGrantRequest,
  UpdateTierDto,
} from "./endpoints/credential-utility";
export type {
  ChatConversation,
  ChatParticipant,
  ChatMessage,
  GetConversationsParams,
  GetOrCreateDirectDto,
  CreateGroupDto,
  UpdateGroupDto,
  AddMemberDto as ChatAddMemberDto,
  SendMessageDto,
  UpdateMessageDto,
  MarkAsReadDto,
  TypingIndicatorDto,
  CursorPaginatedResult,
} from "./endpoints/chat";
export type { UserStreak, CreateUserStreakDto } from "./endpoints/streaks";
export type {
  XPEventDto,
  AwardXPDto,
  XPSummaryDto,
  LevelInfoDto,
  XPRewardsConfigDto,
} from "./endpoints/xp-events";
export type {
  AchievementDto,
  CreateAchievementDto,
  UpdateAchievementDto,
  UserAchievementDto,
  UpdateProgressDto,
} from "./endpoints/achievements";
export type {
  LeaderboardDto,
  CreateLeaderboardDto,
  LeaderboardEntryDto,
  CreateLeaderboardEntryDto,
  UpdateLeaderboardEntryDto,
} from "./endpoints/leaderboards";
export type {
  Referral,
  CreateReferralDto,
  ClaimReferralRewardDto,
} from "./endpoints/referrals";
export type {
  ProjectTokenConfigDto,
  CreateProjectTokenConfigDto,
  TokenAllocationDto,
  CreateTokenAllocationDto,
  CreateInvestorAllocationDto,
  CreateFounderAllocationDto,
  ProjectInvestmentDto,
  ProjectGateStatusDto,
  GateTransitionResultDto,
  FailProjectDto,
  ProjectTokenStatus,
  ProjectGateStatus,
  TokenHolderClass,
  AllocationStatus,
} from "./endpoints/project-tokens";
export type {
  TokenBalanceDto,
  UserPortfolioDto,
  ProjectTokenBalanceDto,
  ConversionPreviewDto,
} from "./endpoints/token-balances";
export type { PayoutRequestDto, PayoutStatus } from "./endpoints/payouts";
export type {
  TreasuryStatusDto,
  TreasuryTransactionDto,
  TreasuryTransactionType,
} from "./endpoints/treasury";
export type {
  Post,
  PostType,
  PostVisibility,
  CreatePostDto,
  UpdatePostDto,
  PostComment,
  CreatePostCommentDto,
  CreatePostShareDto,
} from "./endpoints/posts";
export type {
  FeedCard,
  FeedPage,
  FeedPageParams,
  FeedPostTypeCode,
  FeedScope,
} from "./endpoints/feed";
export type {
  Notification,
  NotificationSummary,
} from "./endpoints/notifications";
export type { Activity, CreateActivityDto } from "./endpoints/activities";
export type {
  Wallet,
  WalletProvider,
  CreateWalletDto,
  UpdateWalletDto,
  WalletVerificationChallenge,
  CompleteWalletVerificationDto,
} from "./endpoints/wallets";
export type {
  Attachment,
  CreateAttachmentDto,
  UploadRequestDto,
  UploadResponseDto,
  BulkUploadRequestDto,
  BulkUploadResponseDto,
  DownloadResponseDto,
} from "./endpoints/attachments";
export type {
  TaskEscrow,
  CreateTaskEscrowDto,
  // No ReleaseEscrowDto: release takes no body at all. The funder supplies no settlement
  // evidence, and the acting identity is read off the verified actor claim server-side.
  RefundEscrowDto,
  DisputeEscrowDto,
  ResolveDisputeDto,
} from "./endpoints/task-escrows";
export type {
  AzoaCustodialAccountCapabilitiesDto,
  AzoaCustodialAccountStatusDto,
  AzoaKycSessionDto,
  AzoaKycStatus,
} from "./endpoints/azoa-custodial-account";
export type {
  CreateFundingIntentRequest,
  FundingCheckout,
  FundingIntentStatus,
} from "./endpoints/funding-intents";
export type {
  NovaRefineRequest,
  NovaRefineResponse,
  NovaVerdict,
  NovaBrief,
  NovaStatus,
} from "./endpoints/nova";
export type {
  TaxonomyTerm,
  TaxonomyKind,
  TaxonomyKindCode,
} from "./endpoints/taxonomy";

// Re-export schemas for validation
export {
  GuildApiSchema,
  CreateGuildSchema,
  UpdateGuildSchema,
  GuildMemberApiSchema,
  CreateGuildMemberSchema,
  UpdateGuildMemberSchema,
  GuildReviewApiSchema,
  CreateGuildReviewSchema,
  UpdateGuildReviewSchema,
} from "./endpoints/guilds";

/**
 * ArdaNova API Client
 * Composes all ArdaNova endpoint modules into a single client instance
 */
export class ArdaNovaApiClient extends BaseApiClient {
  readonly users: UsersEndpoint;
  readonly projects: ProjectsEndpoint;
  readonly guilds: GuildsEndpoint;
  readonly tasks: TasksEndpoint;
  readonly events: EventsEndpoint;
  readonly opportunities: OpportunitiesEndpoint;
  readonly governance: GovernanceEndpoint;
  readonly sprints: SprintsEndpoint;
  readonly epics: EpicsEndpoint;
  readonly backlog: BacklogEndpoint;
  readonly features: FeaturesEndpoint;
  readonly products: ProductsEndpoint;
  readonly opportunityBids: OpportunityBidsEndpoint;
  readonly membershipCredentials: MembershipCredentialsEndpoint;
  readonly credentialUtility: CredentialUtilityEndpoint;
  readonly chat: ChatEndpoint;
  readonly enums: EnumsEndpoint;
  readonly taxonomy: TaxonomyEndpoint;
  readonly skills: SkillsEndpoint;
  readonly places: PlacesEndpoint;
  readonly streaks: StreaksEndpoint;
  readonly xpEvents: XPEventsEndpoint;
  readonly achievements: AchievementsEndpoint;
  readonly leaderboards: LeaderboardsEndpoint;
  readonly referrals: ReferralsEndpoint;
  readonly projectTokens: ProjectTokensEndpoint;
  readonly tokenBalances: TokenBalancesEndpoint;
  readonly payouts: PayoutsEndpoint;
  readonly treasury: TreasuryEndpoint;
  readonly projectGates: ProjectGatesEndpoint;
  readonly exchange: ExchangeEndpoint;
  readonly posts: PostsEndpoint;
  readonly feed: FeedEndpoint;
  readonly market: MarketEndpoint;
  readonly notifications: NotificationsEndpoint;
  readonly activities: ActivitiesEndpoint;
  readonly wallets: WalletsEndpoint;
  readonly attachments: AttachmentsEndpoint;
  readonly taskEscrows: TaskEscrowsEndpoint;
  readonly azoaCustodialAccount: AzoaCustodialAccountEndpoint;
  readonly fundingIntents: FundingIntentsEndpoint;
  readonly addFunds: AddFundsEndpoint;
  readonly nova: NovaEndpoint;

  constructor(config: BaseApiClientConfig) {
    super(config);
    this.users = new UsersEndpoint(this);
    this.projects = new ProjectsEndpoint(this);
    this.guilds = new GuildsEndpoint(this);
    this.tasks = new TasksEndpoint(this);
    this.events = new EventsEndpoint(this);
    this.opportunities = new OpportunitiesEndpoint(this);
    this.governance = new GovernanceEndpoint(this);
    this.sprints = new SprintsEndpoint(this);
    this.epics = new EpicsEndpoint(this);
    this.backlog = new BacklogEndpoint(this);
    this.features = new FeaturesEndpoint(this);
    this.products = new ProductsEndpoint(this);
    this.opportunityBids = new OpportunityBidsEndpoint(this);
    this.membershipCredentials = new MembershipCredentialsEndpoint(this);
    this.credentialUtility = new CredentialUtilityEndpoint(this);
    this.chat = new ChatEndpoint(this);
    this.enums = new EnumsEndpoint(this);
    this.taxonomy = new TaxonomyEndpoint(this);
    this.skills = new SkillsEndpoint(this);
    this.places = new PlacesEndpoint(this);
    this.streaks = new StreaksEndpoint(this);
    this.xpEvents = new XPEventsEndpoint(this);
    this.achievements = new AchievementsEndpoint(this);
    this.leaderboards = new LeaderboardsEndpoint(this);
    this.referrals = new ReferralsEndpoint(this);
    this.projectTokens = new ProjectTokensEndpoint(this);
    this.tokenBalances = new TokenBalancesEndpoint(this);
    this.payouts = new PayoutsEndpoint(this);
    this.treasury = new TreasuryEndpoint(this);
    this.projectGates = new ProjectGatesEndpoint(this);
    this.exchange = new ExchangeEndpoint(this);
    this.posts = new PostsEndpoint(this);
    this.feed = new FeedEndpoint(this);
    this.market = new MarketEndpoint(this);
    this.notifications = new NotificationsEndpoint(this);
    this.activities = new ActivitiesEndpoint(this);
    this.wallets = new WalletsEndpoint(this);
    this.attachments = new AttachmentsEndpoint(this);
    this.taskEscrows = new TaskEscrowsEndpoint(this);
    this.azoaCustodialAccount = new AzoaCustodialAccountEndpoint(this);
    this.fundingIntents = new FundingIntentsEndpoint(this);
    this.addFunds = new AddFundsEndpoint(this);
    this.nova = new NovaEndpoint(
      new BaseApiClient({ ...config, timeout: NOVA_TURN_TIMEOUT_MS }),
    );
  }

  health() {
    return this.get<{ status: string; timestamp: string }>("/health");
  }

  /**
   * Create an ArdaNova client with API Key authentication
   */
  static withApiKey(baseUrl: string, apiKey: string) {
    return new ArdaNovaApiClient({
      baseUrl,
      headers: { "X-Api-Key": apiKey },
    });
  }
}

// Export singleton instance configured from environment
export const apiClient = ArdaNovaApiClient.withApiKey(env.API_URL, env.API_KEY);

if (process.env.NODE_ENV === "development") {
  console.info("[ArdaNova] Server API base URL:", env.API_URL);
}
