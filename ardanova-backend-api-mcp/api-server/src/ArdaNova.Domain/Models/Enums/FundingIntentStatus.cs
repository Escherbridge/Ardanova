// Generated from database-architecture.dbml by generate:csharp - do not edit; member notes go in Enums/AGENTS.md
namespace ArdaNova.Domain.Models.Enums;

public enum FundingIntentStatus
{
    DRAFT,
    SETTLEMENT_PENDING,
    SETTLED,
    HOLDING,
    REJECTED,
    CANCELLED,
    FAILED,
    REVERSED
}
