// Prints the migration's seed block; paste it between the SEED markers (see prisma/skills/AGENTS.md).
import { buildSkillSeedSql } from "../prisma/skills/skill-taxonomy";

console.log(buildSkillSeedSql());
