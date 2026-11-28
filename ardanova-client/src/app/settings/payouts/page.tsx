import Link from "next/link";
import { Button } from "~/components/ui/button";

export default function PayoutsSettingsPage() {
  return (
    <main className="mx-auto max-w-2xl space-y-5 p-6">
      <h1 className="font-mono text-2xl font-semibold">Payouts &amp; links</h1>
      <p>
        Manage cash-out availability, create signed access links, and download
        payout statements.
      </p>
      <p className="text-muted-foreground text-sm">
        Bank account details stay on your custodial onboarding flow. Redirects
        back to this site do not finalize a settlement by themselves.
      </p>
      <div className="flex flex-wrap gap-3">
        <Button asChild>
          <Link href="/portfolio/withdraw">Continue to cash out</Link>
        </Button>
        <Button asChild variant="outline">
          <Link href="/portfolio#commercial-center">
            Access links &amp; statements
          </Link>
        </Button>
      </div>
    </main>
  );
}
