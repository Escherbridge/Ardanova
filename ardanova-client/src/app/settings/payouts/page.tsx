import Link from "next/link";
import { Button } from "~/components/ui/button";

export default function PayoutsSettingsPage() {
  return (
    <div className="container mx-auto max-w-3xl space-y-5 py-8">
      <h1 className="font-mono text-2xl font-semibold">Payouts &amp; links</h1>
      <p className="text-muted-foreground text-sm">
        You set up where payouts go yourself, in your own AZOA account. Coming
        back to this site does not complete a payout.
      </p>
      <div className="flex flex-wrap gap-3">
        <Button asChild>
          <Link href="/portfolio/withdraw">Continue to cash out</Link>
        </Button>
        <Button asChild variant="outline">
          <Link href="/portfolio#commercial-center">
            Secure links &amp; statements
          </Link>
        </Button>
      </div>
    </div>
  );
}
