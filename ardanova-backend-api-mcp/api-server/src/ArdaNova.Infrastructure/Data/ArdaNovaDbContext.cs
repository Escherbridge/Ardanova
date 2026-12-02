namespace ArdaNova.Infrastructure.Data;

using ArdaNova.Domain.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

/// <summary>
/// EF Core DbContext for ArdaNova.
///
/// IMPORTANT: Prisma (in ardanova-client) owns the database schema and migrations.
/// This DbContext is read/write only - it does NOT run migrations.
///
/// When the schema changes:
/// 1. Edit ardanova-client/prisma/database-architecture.dbml (never schema.prisma directly)
/// 2. Run in ardanova-client: npm run generate:dbml, then npm run generate:csharp
/// 3. Add a timestamped directory under prisma/migrations; databases apply it with
///    npx prisma migrate deploy (never migrate dev or db push against shared data)
/// 4. generate:csharp fully rewrites every entity/enum file it owns - it strips hand-written
///    doc-comments and any other hand-added code from the 14 Domain/Models/Entities and
///    Domain/Models/Enums files that currently carry them (see Domain/Models/Entities/AGENTS.md).
///    After step 2, restore those files, e.g. `git checkout -- &lt;those 14 files&gt;`, for any file
///    whose generated output (columns/members) is otherwise unchanged from before the regen.
/// </summary>
public class ArdaNovaDbContext : DbContext
{
    public ArdaNovaDbContext(DbContextOptions<ArdaNovaDbContext> options) : base(options)
    {
    }

    // User entities
    public DbSet<User> Users => Set<User>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<VerificationToken> VerificationTokens => Set<VerificationToken>();
    public DbSet<UserSkill> UserSkills => Set<UserSkill>();
    public DbSet<UserExperience> UserExperiences => Set<UserExperience>();

    // Project entities
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectTask> ProjectTasks => Set<ProjectTask>();
    public DbSet<ProjectTaskDependency> ProjectTaskDependencies => Set<ProjectTaskDependency>();
    public DbSet<ProjectResource> ProjectResources => Set<ProjectResource>();
    public DbSet<ProjectMilestone> ProjectMilestones => Set<ProjectMilestone>();
    public DbSet<ProjectSupport> ProjectSupports => Set<ProjectSupport>();
    public DbSet<ProjectApplication> ProjectApplications => Set<ProjectApplication>();
    public DbSet<ProjectComment> ProjectComments => Set<ProjectComment>();
    public DbSet<ProjectUpdate> ProjectUpdates => Set<ProjectUpdate>();
    public DbSet<ProjectEquity> ProjectEquities => Set<ProjectEquity>();

    // Guild entities
    public DbSet<Guild> Guilds => Set<Guild>();
    public DbSet<GuildMember> GuildMembers => Set<GuildMember>();
    public DbSet<GuildReview> GuildReviews => Set<GuildReview>();


    // Business entities

    public DbSet<Product> Products => Set<Product>();


    // Wallet entities
    public DbSet<Wallet> Wallets => Set<Wallet>();
    public DbSet<WalletVerificationChallenge> WalletVerificationChallenges => Set<WalletVerificationChallenge>();
    public DbSet<ActorAssertionReplay> ActorAssertionReplays => Set<ActorAssertionReplay>();

    // Escrow entities
    public DbSet<TaskEscrow> TaskEscrows => Set<TaskEscrow>();

    // Gamification extended entities
    public DbSet<UserStreak> UserStreaks => Set<UserStreak>();
    public DbSet<Referral> Referrals => Set<Referral>();

    // Notification & Activity entities
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Activity> Activities => Set<Activity>();

    // Governance entities
    public DbSet<DelegatedVote> DelegatedVotes => Set<DelegatedVote>();

    // Exchange entities

    public DbSet<LiquidityPool> LiquidityPools => Set<LiquidityPool>();
    public DbSet<LiquidityProvider> LiquidityProviders => Set<LiquidityProvider>();
    public DbSet<XPEvent> XPEvents => Set<XPEvent>();
    public DbSet<Achievement> Achievements => Set<Achievement>();
    public DbSet<UserAchievement> UserAchievements => Set<UserAchievement>();
    public DbSet<Leaderboard> Leaderboards => Set<Leaderboard>();
    public DbSet<LeaderboardEntry> LeaderboardEntries => Set<LeaderboardEntry>();

    public DbSet<Epic> Epics => Set<Epic>();
    public DbSet<Sprint> Sprints => Set<Sprint>();
    public DbSet<ProductBacklogItem> ProductBacklogItems => Set<ProductBacklogItem>();

    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();
    public DbSet<TaskCompensation> TaskCompensations => Set<TaskCompensation>();
    public DbSet<TaskSubmission> TaskSubmissions => Set<TaskSubmission>();
    public DbSet<Proposal> Proposals => Set<Proposal>();
    public DbSet<Vote> Votes => Set<Vote>();
    public DbSet<ProposalExecution> ProposalExecutions => Set<ProposalExecution>();

    public DbSet<Treasury> Treasuries => Set<Treasury>();
    public DbSet<TreasuryTransaction> TreasuryTransactions => Set<TreasuryTransaction>();

    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationMember> ConversationMembers => Set<ConversationMember>();
    public DbSet<Attachment> Attachments => Set<Attachment>();

    public DbSet<ProjectInvitation> ProjectInvitations => Set<ProjectInvitation>();
    public DbSet<ProjectMembershipRequest> ProjectMembershipRequests => Set<ProjectMembershipRequest>();
    public DbSet<GuildInvitation> GuildInvitations => Set<GuildInvitation>();
    public DbSet<GuildApplication> GuildApplications => Set<GuildApplication>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<PostMedia> PostMedias => Set<PostMedia>();
    public DbSet<PostLike> PostLikes => Set<PostLike>();
    public DbSet<PostComment> PostComments => Set<PostComment>();
    public DbSet<PostBookmark> PostBookmarks => Set<PostBookmark>();
    public DbSet<PostShare> PostShares => Set<PostShare>();
    public DbSet<Event> Events => Set<Event>();
    public DbSet<EventAttendee> EventAttendees => Set<EventAttendee>();
    public DbSet<EventCoHost> EventCoHosts => Set<EventCoHost>();
    public DbSet<EventReminder> EventReminders => Set<EventReminder>();
    public DbSet<UserFollow> UserFollows => Set<UserFollow>();
    public DbSet<ProjectFollow> ProjectFollows => Set<ProjectFollow>();
    public DbSet<GuildFollow> GuildFollows => Set<GuildFollow>();
    public DbSet<Opportunity> Opportunities => Set<Opportunity>();
    public DbSet<OpportunityApplication> OpportunityApplications => Set<OpportunityApplication>();
    public DbSet<OpportunityUpdate> OpportunityUpdates => Set<OpportunityUpdate>();
    public DbSet<OpportunityComment> OpportunityComments => Set<OpportunityComment>();
    public DbSet<GuildUpdate> GuildUpdates => Set<GuildUpdate>();

    public DbSet<ProjectShare> ProjectShares => Set<ProjectShare>();
    public DbSet<ShareHolder> ShareHolders => Set<ShareHolder>();
    public DbSet<ShareVesting> ShareVestings => Set<ShareVesting>();
    public DbSet<Fundraising> Fundraisings => Set<Fundraising>();
    public DbSet<FundraisingContribution> FundraisingContributions => Set<FundraisingContribution>();
    public DbSet<ShareSwap> ShareSwaps => Set<ShareSwap>();
    public DbSet<Feature> Features => Set<Feature>();
    public DbSet<OpportunityBid> OpportunityBids => Set<OpportunityBid>();
    public DbSet<MembershipCredential> MembershipCredentials => Set<MembershipCredential>();
    public DbSet<ProposalComment> ProposalComments => Set<ProposalComment>();
    public DbSet<KycSubmission> KycSubmissions => Set<KycSubmission>();
    public DbSet<KycDocument> KycDocuments => Set<KycDocument>();
    public DbSet<ProjectTokenConfig> ProjectTokenConfigs => Set<ProjectTokenConfig>();
    public DbSet<TokenAllocation> TokenAllocations => Set<TokenAllocation>();
    public DbSet<TokenBalance> TokenBalances => Set<TokenBalance>();
    public DbSet<PayoutRequest> PayoutRequests => Set<PayoutRequest>();
    public DbSet<PlatformTreasury> PlatformTreasuries => Set<PlatformTreasury>();
    public DbSet<PlatformTreasuryTransaction> PlatformTreasuryTransactions => Set<PlatformTreasuryTransaction>();
    public DbSet<ProjectInvestment> ProjectInvestments => Set<ProjectInvestment>();
    public DbSet<ProjectWallet> ProjectWallets => Set<ProjectWallet>();
    public DbSet<GuildWallet> GuildWallets => Set<GuildWallet>();
    public DbSet<EconomicSettlement> EconomicSettlements => Set<EconomicSettlement>();
    public DbSet<EconomicOutbox> EconomicOutboxes => Set<EconomicOutbox>();
    public DbSet<FundingIntent> FundingIntents => Set<FundingIntent>();
    public DbSet<FundingIntentVoid> FundingIntentVoids => Set<FundingIntentVoid>();
    public DbSet<TaskCommerceAgreement> TaskCommerceAgreements => Set<TaskCommerceAgreement>();
    public DbSet<AssetDefinition> AssetDefinitions => Set<AssetDefinition>();
    public DbSet<ProjectTokenPolicy> ProjectTokenPolicies => Set<ProjectTokenPolicy>();
    public DbSet<EquityOrRedemptionRightPolicy> EquityOrRedemptionRightPolicies => Set<EquityOrRedemptionRightPolicy>();
    public DbSet<EligibilityDecision> EligibilityDecisions => Set<EligibilityDecision>();
    public DbSet<EconomicSettlementLeg> EconomicSettlementLegs => Set<EconomicSettlementLeg>();
    public DbSet<SwapQuote> SwapQuotes => Set<SwapQuote>();
    public DbSet<SwapOrder> SwapOrders => Set<SwapOrder>();
    public DbSet<TaxonomyTerm> TaxonomyTerms => Set<TaxonomyTerm>();
    public DbSet<PayoutSaleQuote> PayoutSaleQuotes => Set<PayoutSaleQuote>();
    public DbSet<PayoutSaleVoid> PayoutSaleVoids => Set<PayoutSaleVoid>();
    public DbSet<CommercialInvoice> CommercialInvoices => Set<CommercialInvoice>();
    public DbSet<OwnershipReceiptRecord> OwnershipReceiptRecords => Set<OwnershipReceiptRecord>();
    public DbSet<AccountDocumentRecord> AccountDocumentRecords => Set<AccountDocumentRecord>();
    public DbSet<CashOutIntent> CashOutIntents => Set<CashOutIntent>();
    public DbSet<DisclosureVersion> DisclosureVersions => Set<DisclosureVersion>();
    public DbSet<DisclosureAcknowledgement> DisclosureAcknowledgements => Set<DisclosureAcknowledgement>();
    public DbSet<HoldOpenIntent> HoldOpenIntents => Set<HoldOpenIntent>();
    public DbSet<ReleaseMandateAttempt> ReleaseMandateAttempts => Set<ReleaseMandateAttempt>();
    public DbSet<AccountHandoffAttempt> AccountHandoffAttempts => Set<AccountHandoffAttempt>();
    public DbSet<ReleaseMandateAcknowledgement> ReleaseMandateAcknowledgements => Set<ReleaseMandateAcknowledgement>();
    public DbSet<ReleaseMandateRearmEvent> ReleaseMandateRearmEvents => Set<ReleaseMandateRearmEvent>();
    public DbSet<ReleaseTermsAcknowledgement> ReleaseTermsAcknowledgements => Set<ReleaseTermsAcknowledgement>();
    public DbSet<FeedActivity> FeedActivities => Set<FeedActivity>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<ProjectTag> ProjectTags => Set<ProjectTag>();
    public DbSet<SkillNode> SkillNodes => Set<SkillNode>();
    public DbSet<OpportunitySkill> OpportunitySkills => Set<OpportunitySkill>();
    public DbSet<Place> Places => Set<Place>();




























    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Note: Enums are mapped to PostgreSQL native enums via NpgsqlDataSourceBuilder
        // in DependencyInjection.cs (no string conversion needed)

        // Map jsonb columns that Prisma defines as Json
        modelBuilder.Entity<ChatMessage>()
            .Property(e => e.ChatReaction)
            .HasColumnType("jsonb");

        modelBuilder.Entity<Proposal>()
            .Property(e => e.options)
            .HasColumnType("jsonb");

        modelBuilder.Entity<ProposalExecution>()
            .Property(e => e.result)
            .HasColumnType("jsonb");

        var utcTimestamp = new ValueConverter<DateTime, DateTime>(
            value => DateTime.SpecifyKind(value, DateTimeKind.Unspecified),
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        modelBuilder.Entity<PayoutSaleQuote>().Property(q => q.createdAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<PayoutSaleQuote>().Property(q => q.expiresAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<PayoutSaleVoid>().Property(v => v.createdAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<PayoutRequest>().Property(p => p.requestedAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<PayoutRequest>().Property(p => p.processedAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<PayoutRequest>().Property(p => p.completedAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<PayoutRequest>().Property(p => p.exchangeAdmitBefore).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<CommercialInvoice>().Property(c => c.dueAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<CommercialInvoice>().Property(c => c.createdAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<CommercialInvoice>().Property(c => c.paidAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<CommercialInvoice>().Property(c => c.voidedAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<OwnershipReceiptRecord>().Property(r => r.issuedAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<AccountDocumentRecord>().Property(d => d.periodStart).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<AccountDocumentRecord>().Property(d => d.periodEnd).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<AccountDocumentRecord>().Property(d => d.generatedAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<PayoutRequest>().Property(p => p.reversedAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<PayoutRequest>().Property(p => p.sendStartedAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<Post>().Property(p => p.lastActivityAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        // Feed keyset: COALESCE across Post.lastActivityAt (timestamp(3)) and createdAt; see Application/Feed/AGENTS.md S4.
        modelBuilder.HasDbFunction(typeof(Application.Feed.FeedSql).GetMethod(nameof(Application.Feed.FeedSql.EffectiveAt))!);
        modelBuilder.Entity<FeedActivity>().Property(f => f.occurredAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<FeedActivity>().Property(f => f.createdAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<User>().Property(u => u.introDismissedAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        // Geospatial expand step: these columns exist in Prisma but are not mapped yet, so the backend never selects them (the follow-up PR maps them).
        modelBuilder.Entity<Project>().Ignore(e => e.workMode).Ignore(e => e.placeId);
        modelBuilder.Entity<ProjectTask>().Ignore(e => e.workMode).Ignore(e => e.placeId);
        modelBuilder.Entity<Opportunity>().Ignore(e => e.workMode).Ignore(e => e.placeId);
        modelBuilder.Entity<Guild>().Ignore(e => e.workMode).Ignore(e => e.placeId);
        modelBuilder.Entity<Event>().Ignore(e => e.placeId);
        modelBuilder.Entity<User>().Ignore(e => e.homePlaceId).Ignore(e => e.travelRadiusKm);
        modelBuilder.Entity<User>().Property(u => u.azoaStatusCheckedAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        // Skill taxonomy (Services/Implementations/AGENTS.md section Skills): UTC timestamps like the other hand-written rows.
        modelBuilder.Entity<SkillNode>().Property(n => n.createdAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<SkillNode>().Property(n => n.updatedAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);
        modelBuilder.Entity<OpportunitySkill>().Property(l => l.createdAt).HasColumnType("timestamp(3)").HasConversion(utcTimestamp);

        // Money records (Domain/Models/Entities/AGENTS.md, "Money records"): every timestamp is UTC in timestamp(3).
        foreach (var moneyRecord in new[] { typeof(CashOutIntent), typeof(DisclosureVersion), typeof(DisclosureAcknowledgement), typeof(HoldOpenIntent),
                     typeof(ReleaseMandateAttempt), typeof(AccountHandoffAttempt), typeof(ReleaseMandateAcknowledgement),
                     typeof(ReleaseMandateRearmEvent), typeof(ReleaseTermsAcknowledgement) })
        {
            foreach (var property in modelBuilder.Entity(moneyRecord).Metadata.GetProperties()
                         .Where(property => property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?)))
            {
                property.SetValueConverter(utcTimestamp);
                property.SetColumnType("timestamp(3)");
            }
        }

        // Composite indexes and other generated configurations
        modelBuilder.ApplyGeneratedConfigurations();
    }
}
