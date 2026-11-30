import Link from "next/link";
import { Button } from "~/components/ui/button";

export default function PayoutsSettingsPage() {
  return (
    <main className="mx-auto max-w-2xl space-y-5 p-6">
      <h1 className="font-mono text-2xl font-semibold">Payouts &amp; links</h1>
      <p>
        Cash out, create signed access links, and download payout statements.
      </p>
      <p className="text-muted-foreground text-sm">
        You set up where payouts go yourself, signed in to your own AZOA
        account. Coming back to this site does not complete a payout.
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
