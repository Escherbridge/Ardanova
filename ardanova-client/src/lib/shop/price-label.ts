/** "$120" or "$12.50": the shop lists no currency, so a price is the listed number with a dollar sign (as the feed card shows it). */
export function priceLabelOf(price: number): string {
  return `$${Number.isInteger(price) ? price.toFixed(0) : price.toFixed(2)}`;
}
