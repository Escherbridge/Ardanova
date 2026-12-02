"use client";

import {
  useEffect,
  useId,
  useRef,
  useState,
  type KeyboardEvent,
  type ReactNode,
} from "react";
import { Check, ChevronLeft, ChevronRight, Plus, X } from "lucide-react";

import { describeMutationError } from "~/components/ui/query-error-copy";
import { cn } from "~/lib/utils";
import type { SelectedSkill, SkillNode } from "~/lib/contracts/skill-contract";
import { api } from "~/trpc/react";

import {
  offersCustomSkill,
  opensChildren,
  toggleSkill,
} from "./skill-picker-state";

export interface SkillPickerProps {
  value: readonly SelectedSkill[];
  onChange: (next: SelectedSkill[]) => void;
  /** Id for the text input, so a <label htmlFor> names the picker. */
  id?: string;
  maxSelected?: number;
  disabled?: boolean;
  invalid?: boolean;
  describedBy?: string;
  placeholder?: string;
  /** Show "Add 'text' as a new skill" when nothing matches. Default true. */
  allowCustom?: boolean;
  /** Render the chosen skills as removable chips. Turn off when the caller lists them itself. Default true. */
  showChips?: boolean;
}

type Row = { kind: "node"; node: SkillNode } | { kind: "custom"; text: string };

const DEBOUNCE_MS = 150;

/**
 * Skill picker: type-ahead across all three tiers, or browse category > specialty > skill, with chips for
 * what is chosen and a way to add a skill nothing matches. See components/skills/AGENTS.md.
 */
export function SkillPicker({
  value,
  onChange,
  id,
  maxSelected = 20,
  disabled = false,
  invalid = false,
  describedBy,
  placeholder = "Search skills or browse",
  allowCustom = true,
  showChips = true,
}: SkillPickerProps) {
  const generatedId = useId();
  const inputId = id ?? `${generatedId}-input`;
  const listId = `${generatedId}-list`;
  const containerRef = useRef<HTMLDivElement>(null);

  const [open, setOpen] = useState(false);
  const [text, setText] = useState("");
  const [typed, setTyped] = useState("");
  const [trail, setTrail] = useState<SkillNode[]>([]);
  const [activeIndex, setActiveIndex] = useState(0);
  const [notice, setNotice] = useState<string | null>(null);

  useEffect(() => {
    const timer = setTimeout(() => setTyped(text.trim()), DEBOUNCE_MS);
    return () => clearTimeout(timer);
  }, [text]);

  const searching = typed.length > 0;
  const parent = trail[trail.length - 1];
  const search = api.skill.search.useQuery(
    searching ? { q: typed } : parent ? { parent: parent.slug } : {},
    { enabled: open, placeholderData: (previous) => previous },
  );
  const addCustom = api.skill.addCustom.useMutation();

  const nodes = search.data ?? [];
  const rows: Row[] = nodes.map((node) => ({ kind: "node", node }));
  const fileUnder = parent?.tier === "SPECIALTY" ? parent.slug : undefined;
  if (allowCustom && offersCustomSkill(text, nodes)) {
    rows.push({ kind: "custom", text: text.trim() });
  }
  const atLimit = value.length >= maxSelected;
  const selectedSlugs = new Set(value.map((skill) => skill.slug));

  const clampedIndex = Math.min(activeIndex, Math.max(rows.length - 1, 0));

  const close = () => {
    setOpen(false);
    setTrail([]);
    setText("");
    setTyped("");
    setNotice(null);
  };

  const pickNode = (node: SkillNode) => {
    setNotice(null);
    if (!searching && opensChildren(node)) {
      setTrail((current) => [...current, node]);
      setActiveIndex(0);
      return;
    }
    if (!selectedSlugs.has(node.slug) && atLimit) {
      setNotice(`You can choose up to ${maxSelected} skills.`);
      return;
    }
    onChange(toggleSkill(value, node, maxSelected));
    if (searching) {
      setText("");
      setTyped("");
    }
  };

  const pickCustom = (label: string) => {
    if (atLimit) {
      setNotice(`You can choose up to ${maxSelected} skills.`);
      return;
    }
    setNotice(null);
    addCustom.mutate(
      { label, parentSlug: fileUnder },
      {
        onSuccess: (node) => {
          onChange(toggleSkill(value, node, maxSelected));
          setText("");
          setTyped("");
        },
        onError: (error) =>
          setNotice(describeMutationError(error, "add the skill")),
      },
    );
  };

  const pickRow = (row: Row | undefined) => {
    if (!row) return;
    if (row.kind === "custom") pickCustom(row.text);
    else pickNode(row.node);
  };

  const goUp = (depth: number) => {
    setTrail((current) => current.slice(0, depth));
    setActiveIndex(0);
  };

  const onKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key === "ArrowDown") {
      event.preventDefault();
      setOpen(true);
      setActiveIndex(rows.length === 0 ? 0 : (clampedIndex + 1) % rows.length);
    } else if (event.key === "ArrowUp") {
      event.preventDefault();
      setActiveIndex(
        rows.length === 0 ? 0 : (clampedIndex - 1 + rows.length) % rows.length,
      );
    } else if (event.key === "Enter") {
      if (open && rows.length > 0) {
        event.preventDefault();
        pickRow(rows[clampedIndex]);
      }
    } else if (event.key === "Escape") {
      if (open) {
        event.preventDefault();
        if (trail.length > 0 && !searching) goUp(trail.length - 1);
        else close();
      }
    } else if (event.key === "Backspace" && text === "") {
      if (trail.length > 0) goUp(trail.length - 1);
      else if (value.length > 0) onChange(value.slice(0, -1));
    }
  };

  const activeId =
    open && rows.length > 0 ? `${listId}-${clampedIndex}` : undefined;

  return (
    <div
      ref={containerRef}
      className="space-y-2"
      onBlur={(event) => {
        if (!containerRef.current?.contains(event.relatedTarget as Node | null))
          close();
      }}
    >
      {showChips && value.length > 0 && (
        <ul className="flex flex-wrap gap-2" aria-label="Chosen skills">
          {value.map((skill) => (
            <li
              key={skill.slug}
              className="border-border bg-secondary inline-flex min-h-9 items-center gap-1 border pl-3 text-sm"
            >
              {skill.label}
              <button
                type="button"
                className="text-muted-foreground hover:text-foreground inline-flex size-9 items-center justify-center disabled:opacity-50"
                aria-label={`Remove ${skill.label}`}
                disabled={disabled}
                onClick={() =>
                  onChange(value.filter((other) => other.slug !== skill.slug))
                }
              >
                <X className="size-4" aria-hidden />
              </button>
            </li>
          ))}
        </ul>
      )}

      <input
        id={inputId}
        type="text"
        role="combobox"
        autoComplete="off"
        aria-expanded={open}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-activedescendant={activeId}
        aria-invalid={invalid || undefined}
        aria-describedby={describedBy}
        disabled={disabled}
        placeholder={placeholder}
        maxLength={100}
        value={text}
        className="border-input bg-background placeholder:text-muted-foreground focus:border-system focus:ring-system/20 aria-invalid:border-destructive flex h-11 w-full border px-3 text-sm focus:ring-2 focus:outline-none disabled:opacity-50"
        onFocus={() => setOpen(true)}
        onChange={(event) => {
          setText(event.target.value);
          setActiveIndex(0);
          setOpen(true);
        }}
        onKeyDown={onKeyDown}
      />

      {open && (
        <div className="border-border bg-background border">
          {!searching && (
            <nav
              aria-label="Skill categories"
              className="border-border text-muted-foreground flex flex-wrap items-center gap-1 border-b px-2 py-1 text-xs"
            >
              {trail.length > 0 && (
                <button
                  type="button"
                  className="hover:text-foreground inline-flex size-9 items-center justify-center"
                  aria-label="Back"
                  onMouseDown={(event) => event.preventDefault()}
                  onClick={() => goUp(trail.length - 1)}
                >
                  <ChevronLeft className="size-4" aria-hidden />
                </button>
              )}
              <Crumb onClick={() => goUp(0)} current={trail.length === 0}>
                All categories
              </Crumb>
              {trail.map((node, index) => (
                <span key={node.slug} className="inline-flex items-center">
                  <ChevronRight className="size-3" aria-hidden />
                  <Crumb
                    onClick={() => goUp(index + 1)}
                    current={index === trail.length - 1}
                  >
                    {node.label}
                  </Crumb>
                </span>
              ))}
            </nav>
          )}

          <ul
            id={listId}
            role="listbox"
            aria-label="Skills"
            aria-multiselectable="true"
            className="max-h-72 overflow-y-auto"
          >
            {rows.map((row, index) => {
              const active = index === clampedIndex;
              const optionId = `${listId}-${index}`;
              if (row.kind === "custom") {
                return (
                  <Option
                    key="custom"
                    id={optionId}
                    active={active}
                    onPick={() => pickRow(row)}
                  >
                    <Plus className="size-4 shrink-0" aria-hidden />
                    <span>
                      Add &ldquo;{row.text}&rdquo; as a new skill
                      {fileUnder && parent ? ` under ${parent.label}` : ""}
                    </span>
                  </Option>
                );
              }

              const { node } = row;
              const chosen = selectedSlugs.has(node.slug);
              const drills = !searching && opensChildren(node);
              return (
                <Option
                  key={node.slug}
                  id={optionId}
                  active={active}
                  selected={chosen}
                  onPick={() => pickNode(node)}
                >
                  <span className="min-w-0 flex-1">
                    <span className="block truncate">{node.label}</span>
                    {searching && node.path.length > 0 && (
                      <span className="text-muted-foreground block truncate text-xs">
                        {node.path.join(" › ")}
                      </span>
                    )}
                  </span>
                  {node.status === "UNREVIEWED" && (
                    <span className="text-muted-foreground shrink-0 text-xs">
                      Member added
                    </span>
                  )}
                  {chosen && <Check className="size-4 shrink-0" aria-hidden />}
                  {drills && (
                    <ChevronRight
                      className="text-muted-foreground size-4 shrink-0"
                      aria-hidden
                    />
                  )}
                </Option>
              );
            })}
          </ul>

          {rows.length === 0 && (
            <p
              className="text-muted-foreground px-3 py-3 text-sm"
              role="status"
            >
              {search.isError
                ? "Skills could not be loaded."
                : search.isFetching
                  ? "Searching…"
                  : "No skills here yet."}
            </p>
          )}
          {notice && (
            <p role="alert" className="text-destructive px-3 pb-3 text-sm">
              {notice}
            </p>
          )}
        </div>
      )}
    </div>
  );
}

function Crumb({
  children,
  current,
  onClick,
}: {
  children: ReactNode;
  current: boolean;
  onClick: () => void;
}) {
  return (
    <button
      type="button"
      aria-current={current ? "location" : undefined}
      className={cn(
        "hover:text-foreground inline-flex min-h-9 items-center px-1",
        current && "text-foreground font-semibold",
      )}
      onMouseDown={(event) => event.preventDefault()}
      onClick={onClick}
    >
      {children}
    </button>
  );
}

function Option({
  id,
  active,
  selected,
  onPick,
  children,
}: {
  id: string;
  active: boolean;
  selected?: boolean;
  onPick: () => void;
  children: ReactNode;
}) {
  return (
    <li
      id={id}
      role="option"
      aria-selected={selected ?? false}
      className={cn(
        "flex min-h-11 cursor-pointer items-center gap-2 px-3 py-2 text-sm",
        active ? "bg-secondary" : "hover:bg-secondary/60",
      )}
      // Keep focus in the input so typing and arrow keys keep working.
      onMouseDown={(event) => event.preventDefault()}
      onClick={onPick}
    >
      {children}
    </li>
  );
}
