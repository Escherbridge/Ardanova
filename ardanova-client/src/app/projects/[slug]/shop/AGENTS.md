---
type: reference
---

# app/projects/[slug]/shop

- **Item page** (`[productId]/page.tsx`): name, price, category, description, availability and "Share to feed". Reads
  `project.getById` (the slug or id in the URL) and `product.getById`; an item of another project reads as missing, and an
  unlisted (`isActive: false`) item is shown only to the project's creator, the stricter rule the feed also applies
  (`FeedPublishService` PRODUCT row), because `product.getById` itself has no viewer rule.
- **Price** is `priceLabelOf` (`lib/shop/price-label.ts`): "$120" or "$12.50", the same words the feed card uses.
- **New item** (`new/page.tsx`): name, price, category, description, and the "Post to the feed" checkbox (default on).
  It calls the existing `product.create`, whose server rule is that only the project's creator may add items, so the form
  is offered to the creator and everyone else sees why not. Team members who did not create the project cannot add items
  until that server rule widens. The page is reached from "Add shop item" on the project header (creator only).
- **No shop list** exists on the project page; items are reached from their feed card ("View item"), the composer's
  "Share something of mine" list, and the redirect after creating one.
