"use client";

import { useState, type FormEvent } from "react";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { useSession } from "next-auth/react";
import { ArrowLeft, Loader2 } from "lucide-react";

import {
  PostToFeedControls,
  afterCreateHref,
  usePostToFeed,
} from "~/components/feed/post-to-feed";
import { Button } from "~/components/ui/button";
import { Input } from "~/components/ui/input";
import { Label } from "~/components/ui/label";
import { PageFrame } from "~/components/ui/page-frame";
import { PageHeader } from "~/components/ui/page-header";
import { describeMutationError } from "~/components/ui/query-error-copy";
import { QueryRegion } from "~/components/ui/query-region";
import { Textarea } from "~/components/ui/textarea";
import { feedRoutes } from "~/lib/feed/routes";
import { api } from "~/trpc/react";

/** Add a shop item to a project (its owner only: the create write refuses anyone else). See ../AGENTS.md. */
export default function NewShopItemPage() {
  const params = useParams<{ slug: string }>();
  const router = useRouter();
  const { data: session } = useSession();
  const postToFeed = usePostToFeed("PRODUCT");

  const projectQuery = api.project.getById.useQuery(
    { id: params.slug },
    { retry: false },
  );
  const create = api.product.create.useMutation({
    onSuccess: (product) =>
      void postToFeed.afterCreate(product.id, () =>
        router.push(
          afterCreateHref(feedRoutes.product(params.slug, product.id)),
        ),
      ),
  });

  const [name, setName] = useState("");
  const [price, setPrice] = useState("");
  const [category, setCategory] = useState("");
  const [description, setDescription] = useState("");

  const priceValue = price.trim() === "" ? Number.NaN : Number(price);
  const priceValid = Number.isFinite(priceValue) && priceValue >= 0;
  const canSubmit =
    name.trim() !== "" &&
    priceValid &&
    !create.isPending &&
    !postToFeed.stalled;

  const submit = (event: FormEvent, projectId: string) => {
    event.preventDefault();
    if (!canSubmit) return;
    create.mutate({
      projectId,
      name: name.trim(),
      price: priceValue,
      ...(category.trim() ? { category: category.trim() } : {}),
      ...(description.trim() ? { description: description.trim() } : {}),
    });
  };

  return (
    <PageFrame variant="reading">
      <QueryRegion
        query={projectQuery}
        label="project"
        empty={{ title: "This project isn't available" }}
        isEmpty={(project) => !project.id}
      >
        {(project) =>
          project.createdById !== session?.user?.id ? (
            <PageHeader
              title="Only the project owner can add shop items"
              crumbs={
                <Link
                  href={feedRoutes.project(params.slug)}
                  className="hover:underline"
                >
                  {project.title}
                </Link>
              }
            />
          ) : (
            <form
              className="space-y-6"
              onSubmit={(event) => submit(event, project.id)}
            >
              <PageHeader
                title="Add a shop item"
                crumbs={
                  <Link
                    href={feedRoutes.project(params.slug)}
                    className="focus-visible:outline-ring inline-flex items-center gap-1 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2"
                  >
                    <ArrowLeft aria-hidden className="size-4" />
                    {project.title}
                  </Link>
                }
                actions={
                  <Button type="submit" disabled={!canSubmit}>
                    {create.isPending || postToFeed.publishing ? (
                      <Loader2 aria-hidden className="animate-spin" />
                    ) : null}
                    Add item
                  </Button>
                }
              />

              <div className="space-y-2">
                <Label htmlFor="shop-item-name">Name</Label>
                <Input
                  id="shop-item-name"
                  value={name}
                  maxLength={200}
                  required
                  onChange={(event) => setName(event.target.value)}
                />
              </div>
              <div className="space-y-2">
                <Label htmlFor="shop-item-price">Price</Label>
                <Input
                  id="shop-item-price"
                  type="number"
                  inputMode="decimal"
                  min={0}
                  step="0.01"
                  value={price}
                  required
                  onChange={(event) => setPrice(event.target.value)}
                />
              </div>
              <div className="space-y-2">
                <Label htmlFor="shop-item-category">Category</Label>
                <Input
                  id="shop-item-category"
                  value={category}
                  onChange={(event) => setCategory(event.target.value)}
                />
              </div>
              <div className="space-y-2">
                <Label htmlFor="shop-item-description">Description</Label>
                <Textarea
                  id="shop-item-description"
                  rows={5}
                  value={description}
                  onChange={(event) => setDescription(event.target.value)}
                />
              </div>

              {create.isError ? (
                <p role="alert" className="text-destructive text-sm">
                  {describeMutationError(create.error, "add the shop item")}
                </p>
              ) : null}

              <PostToFeedControls
                state={postToFeed}
                audienceLine="Visible to whoever can see the shop item."
              />
            </form>
          )
        }
      </QueryRegion>
    </PageFrame>
  );
}
