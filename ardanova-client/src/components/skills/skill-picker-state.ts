// Pure rules for the skill picker; skill-picker.tsx wires them to the search query.
import type { SelectedSkill, SkillNode } from "~/lib/contracts/skill-contract";

/** The same spelling the API treats as one skill: case, spacing and commas do not matter. */
export function normalizeSkillText(text: string): string {
  return text.replace(/,/g, " ").trim().replace(/\s+/g, " ").toLowerCase();
}

/** Adds the node, or removes it when already selected. At the limit nothing new is added. */
export function toggleSkill(
  selected: readonly SelectedSkill[],
  node: Pick<SkillNode, "slug" | "label">,
  maxSelected: number,
): SelectedSkill[] {
  if (selected.some((skill) => skill.slug === node.slug)) {
    return selected.filter((skill) => skill.slug !== node.slug);
  }
  if (selected.length >= maxSelected) return [...selected];
  return [...selected, { slug: node.slug, label: node.label }];
}

/**
 * Whether to offer "Add 'text' as a new skill": there is text, and no result already is that text.
 * A result with the same normalized label means the member should pick it, not duplicate it.
 */
export function offersCustomSkill(
  text: string,
  results: readonly Pick<SkillNode, "label">[],
): boolean {
  const wanted = normalizeSkillText(text);
  if (!wanted) return false;
  return !results.some((node) => normalizeSkillText(node.label) === wanted);
}

/** In browse mode a category or specialty opens its children; a skill is picked. */
export function opensChildren(node: Pick<SkillNode, "tier">): boolean {
  return node.tier === "CATEGORY" || node.tier === "SPECIALTY";
}
