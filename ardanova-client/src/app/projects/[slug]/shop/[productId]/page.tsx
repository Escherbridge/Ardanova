"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useSession } from "next-auth/react";
import { ArrowLeft } from "lucide-react";

import { ShareToFeedButton } from "~/components/feed/post-to-feed";
import { Button } from "~/components/ui/button";
import { PageFrame } from "~/components/ui/page-frame";
import { PageHeader } from "~/components/ui/page-header";
import { QueryRegion } from "~/components/ui/query-region";
import { StateBadge } from "~/components/ui/state-badge";
import { feedRoutes } from "~/lib/feed/routes";
import { priceLabelOf } from "~/lib/shop/price-label";
import { categoryLabel } from "~/lib/taxonomy/labels";
import { api } from "~/trpc/react";

/** One shop item under its project: name, description, price, category and availability. See ../AGENTS.md. */
export default function ShopItemPage() {
  const params = useParams<{ slug: string; productId: string }>();
  const { data: session } = useSession();
  const userId = session?.user?.id;

  const projectQuery = api.project.getById.useQuery(
    { id: params.slug },
    { retry: false },
  );
  const productQuery = api.product.getById.useQuery(
    { id: params.productId },
    { retry: false },
  );

  return (
    <PageFrame variant="reading">
      <QueryRegion
        query={projectQuery}
        label="shop item"
        empty={{ title: "This project isn't available" }}
        isEmpty={(project) => !project.id}
      >
        {(project) => (
          <QueryRegion
            query={productQuery}
            label="shop item"
            empty={{
              title: "This item isn't available",
              action: (
                <Button asChild variant="outline">
                  <Link href={feedRoutes.project(params.slug)}>
                    Back to {project.title}
                  </Link>
                </Button>
              ),
            }}
            // An item of another project, or an unlisted one a stranger may not see, reads as missing.
            isEmpty={(product) =>
              product.projectId !== project.id ||
              (!product.isActive && project.createdById !== userId)
            }
          >
            {(product) => {
              const isOwner = project.createdById === userId;
              const category =
                typeof product.category === "string" && product.category.trim()
                  ? categoryLabel(product.category.trim())
                  : null;
              return (
                <>
                  <PageHeader
                    title={product.name}
                    kicker="Shop item"
                    crumbs={
                      <Link
                        href={feedRoutes.project(params.slug)}
                        className="focus-visible:outline-ring inline-flex items-center gap-1 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2"
                      >
                        <ArrowLeft aria-hidden className="size-4" />
                        {project.title}
                      </Link>
                    }
                  />

                  <div className="flex flex-wrap items-center gap-2">
                    <StateBadge tone={product.isActive ? "success" : "neutral"}>
                      {product.isActive ? "Available" : "Not available"}
                    </StateBadge>
                  </div>

                  <dl className="grid gap-4 text-sm sm:grid-cols-2">
                    {typeof product.price === "number" ? (
                      <div>
                        <dt className="text-muted-foreground font-mono text-xs uppercase">
                          Price
                        </dt>
                        <dd className="text-lg font-semibold">
                          {priceLabelOf(product.price)}
                        </dd>
                      </div>
                    ) : null}
                    {category ? (
                      <div>
                        <dt className="text-muted-foreground font-mono text-xs uppercase">
                          Category
                        </dt>
                        <dd>{category}</dd>
                      </div>
                    ) : null}
                  </dl>

                  {product.description ? (
                    <p className="max-w-prose text-[15px] leading-relaxed whitespace-pre-wrap">
                      {product.description}
                    </p>
                  ) : null}

                  <ShareToFeedButton
                    subjectKind="PRODUCT"
                    subjectId={product.id}
                    canShare={isOwner && product.isActive}
                  />
                </>
              );
            }}
          </QueryRegion>
        )}
      </QueryRegion>
    </PageFrame>
  );
}
