namespace ArdaNova.Application.Feed;

using System.Text.Json;
using ArdaNova.Domain.Models.Enums;

/// <summary>
/// Product cards. The shop page reads any product with no viewer rule of its own, so the card is PUBLIC with the
/// product's project as target: never wider than the page, and a draft project's products stay with its team.
/// </summary>
public static partial class FeedProjectionRules
{
    /// <summary>An edit within this window of creation is the listing itself, not an update.</summary>
    private static readonly TimeSpan ProductEditGrace = TimeSpan.FromMinutes(1);

    private static FeedEnvelope? EnterProduct(ProductSource product)
        => product.IsActive
            ? SubjectEnvelope(PostType.SHOP_ITEM, product, Scoped(PostVisibility.PUBLIC, product.ProjectId, product.ProjectPublished), product.UserId, product.CreatedAt,
                product.Name, FeedEnvelopeCopy.ProductListed, ProductFacts(product))
            : null;

    /// <summary>A product taken off sale (sold out, unlisted) keeps its card with that state rather than vanishing.</summary>
    private static PostVisibility? RetainProduct(ProductSource product)
        => Scoped(PostVisibility.PUBLIC, product.ProjectId, product.ProjectPublished);

    private static FeedCardFacts ProductFacts(ProductSource product)
        => new(
            product.Ref,
            product.IsActive ? FeedStates.Listed : FeedStates.Unlisted,
            JsonSerializer.Serialize(new { name = product.Name, price = product.Price, category = product.Category }),
            product.IsActive ? product.CreatedAt : product.UpdatedAt,
            product.IsActive ? product.CreatedAt : product.UpdatedAt,
            product.UserId, null);

    private static IReadOnlyList<FeedActivityWrite> ProductActivities(ProductSource product)
    {
        if (!product.IsActive || product.UpdatedAt <= product.CreatedAt + ProductEditGrace)
            return [];

        // The edit time is the discriminator: a second edit is a second row, a re-read of the same edit is none.
        return [new FeedActivityWrite(
            product.Ref, FeedActivityKinds.Updated, FeedStates.Updated, SetsState: false, GuardsState: false,
            product.UserId, product.UpdatedAt,
            FeedActivityKeys.State(product.Ref, FeedStates.Updated, product.UpdatedAt))];
    }
}
