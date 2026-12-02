# Skills UI

`SkillPicker` (`skill-picker.tsx`) is the one skill input. It replaced the free-text inputs in the profile editor, the
opportunity form and the guild application panel.

- **Two ways in, one list.** Typing searches every tier at once (`skill.search { q }`, results show their path, e.g.
  "Design & Creative › UX & Product Design"); with the box empty it browses: categories, then a category's specialties,
  then a specialty's skills (`skill.search { parent }`). In browse mode a category or specialty opens; a skill is chosen.
  In search mode any tier can be chosen, so "UX & Product Design" can be required as a whole.
- **Add what is missing.** When the text is not already a result (case and spacing ignored, `offersCustomSkill`) the last row
  is "Add 'text' as a new skill"; it calls `skill.addCustom`, which returns the existing node if the API already knows
  it. If a specialty is open the new skill is filed under it. New skills show "Member added" until an admin reviews them.
- **Controlled and uniform.** `value` is `{ slug, label }[]`; the slug is what gets stored (`skillSlugs` on opportunities,
  `skillSlug` on a profile skill), the label is what is shown and what the legacy text column keeps. `showChips={false}` lets a
  caller list the chosen skills itself (the profile editor shows level beside each).
- **Keyboard and touch.** WAI-ARIA combobox: Arrow keys move, Enter picks, Escape goes up a level then closes, Backspace on an
  empty box goes up a level then removes the last chip. Rows and crumbs are at least 36 to 44 px tall; the list is inline,
  not a floating popover, so it never clips on small screens.
- Pure rules (normalization, toggle, when to offer "add") are in `skill-picker-state.ts`; the server-side design is in
  `ArdaNova.Application/Services/Implementations/AGENTS.md` section Skills and the seed in `prisma/skills/AGENTS.md`.
