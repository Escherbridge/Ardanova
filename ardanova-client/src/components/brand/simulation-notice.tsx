import Link from "next/link";

type NoticeOptions = {
  includeAzoa?: boolean;
  includeLegalAdvice?: boolean;
};

/** Quiet footer legal notice. */
export function SimulationNotice({
  includeAzoa = false,
  includeLegalAdvice = false,
}: NoticeOptions) {
  return (
    <aside
      aria-label="Legal notice"
      className="text-muted-foreground space-y-2 border-t border-black/30 pt-5 text-sm leading-relaxed"
    >
      <p>
        Platform records inside the hosted ArdaNova workspace do not
        automatically create legal ownership, equity, or payment rights.
        {includeLegalAdvice
          ? " Pattern guides and statutory examples are engineering references, not legal advice."
          : null}{" "}
        See{" "}
        <Link className="underline underline-offset-4" href="/terms">
          Terms of use
        </Link>{" "}
        for governing Idaho terms.
        {includeAzoa ? (
          <>
            {" "}
            Companion workflow engine{" "}
            <a
              className="underline underline-offset-4"
              href="https://azoa.ardanova.com/workflows"
            >
              AZOA
            </a>
            .
          </>
        ) : null}
      </p>
    </aside>
  );
}
