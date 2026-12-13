import {
  LegalDocument,
  LegalSection,
  OperatorContact,
} from "~/components/brand/legal-document";
import { JsonLd } from "~/components/brand/json-ld";
import { IDAHO_GOVERNING_LAW } from "~/lib/legal/governing-law";
import { TERMS_DESCRIPTION, TERMS_PAYMENTS_SENTENCE } from "~/lib/public-copy";
import { publicPageMetadata } from "~/lib/page-metadata";
import { breadcrumbList } from "~/lib/schema";

export const metadata = publicPageMetadata({
  path: "/terms",
  title: "Terms of use",
  description: TERMS_DESCRIPTION,
});

export default function TermsPage() {
  return (
    <>
      <JsonLd
        data={breadcrumbList([
          { name: "Home", path: "/" },
          { name: "Terms of use", path: "/terms" },
        ])}
      />
      <LegalDocument title="Terms of use">
        <LegalSection heading="Who operates ArdaNova">
          <p>
            Escherbridge, LLC operates the ArdaNova workspace. Questions about
            these terms go to the contact below.
          </p>
          <OperatorContact />
        </LegalSection>

        <LegalSection heading="What you are agreeing to">
          <p>
            ArdaNova is a workspace for describing a problem, coordinating work
            on it, and keeping records of decisions and activity. Creating an
            account, posting, voting, or saving a project record means you agree
            to these terms.
          </p>
        </LegalSection>

        <LegalSection heading="Payments and records">
          <p>
            {TERMS_PAYMENTS_SENTENCE} The minimum and maximum for each payment
            are shown at checkout. You receive ARDA at the published rate ($1 =
            100 ARDA at launch); any fee is shown at checkout before you pay.
            ARDA is held in a custodial account the platform operates for you.
          </p>
          <p>
            ARDA is a platform credit; ArdaNova makes no promise about its value
            or any return.
          </p>
          <p>
            Contact support about a payment that has not been credited; ARDA
            already credited cannot be recalled. ArdaNova is operated by
            Escherbridge, LLC, in Idaho.
          </p>
          <p>
            Balances, unit counts, and funding records are bookkeeping inside
            the workspace. Platform records do not automatically create legal
            ownership, equity, or payment rights. A record here is not a promise
            that anyone will pay you, and it does not transfer property.
          </p>
          <p>
            Selling units and sending money to a bank stay unavailable unless
            this deployment offers those steps. Ending a holding period on a
            record does not pay anyone. A recorded vote does not, by itself,
            move funds, change who is a member, or rewrite a project&apos;s
            terms.
          </p>
        </LegalSection>

        <LegalSection heading="Your account and what you post">
          <p>
            You sign in with Google. You are responsible for activity on the
            account that sign-in links here. Post only what you have permission
            to share. We may refuse an action the software is built to refuse; a
            refusal means that action did not happen.
          </p>
        </LegalSection>

        <LegalSection heading="Governing law">
          <p>{IDAHO_GOVERNING_LAW}</p>
        </LegalSection>
      </LegalDocument>
    </>
  );
}
