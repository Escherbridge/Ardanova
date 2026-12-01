/** The signed-in person the composer's launcher shows (avatar and initials). */
export interface ComposerAuthor {
  id: string;
  name?: string | null;
  image?: string | null;
}
